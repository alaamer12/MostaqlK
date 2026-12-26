using MostaqlK.Core;
using MostaqlK.Core.Authority;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline;

/// <summary>
/// Turns one source's own-profile read into a <c>profile_snapshots</c> row (v4 R2.8). One instance per
/// pipeline, holding that source's read — which is why this is a constructed object rather than a
/// service that iterates every registered read: a poll cycle on source A must never crawl source B's
/// profile, and per-source isolation (I3) is a property of the wiring, not of good intentions.
/// <para>
/// The cadence is deliberately <b>not its own timer</b>. The repo has one scheduler
/// (<c>PollService</c>) and the v4 documents name no profile interval, so inventing a second loop would
/// be inventing a number <i>and</i> a second thing to go wrong. Instead the existing poll loop calls
/// this runner after each completed cycle, and the runner keeps its own clock: a read happens on a tick
/// only once the descriptor's minimum interval has elapsed. Profile reads therefore inherit the
/// platform gate, the pause, the manual «check now», and above all the shared
/// <c>TokenBucketRateLimiter</c>, which is the part that keeps a crawl from becoming the reason the
/// listing poll gets rate-limited.
/// <para>
/// The clock is wall time rather than a cycle count because measuring it here proved a count is not a
/// freshness guarantee: a poll cycle takes as long as the listing fetch plus the rate-limited backlog
/// behind it, observed at ~35 s per cycle against a 2 s interval. Same reasoning, better unit.
/// </para>
/// </para>
/// <para>
/// Append-only, and the retention prune is per source: a failure inserts a row and overwrites nothing,
/// so the profile keeps showing the last good read with its age («لقطة #14») rather than going blank
/// because one crawl died (D39).
/// </para>
/// </summary>
public sealed class ProfileCrawlRunner
{
    /// <summary>R2.8's retention: the newest twenty attempts per source, enough history to see a
    /// session that keeps dying without letting the table grow unbounded.</summary>
    public static PositiveInt SnapshotsKeptPerSource { get; } = PositiveInt.From(PlainInt.From(20));

    private readonly ISourceProfileRead? _read;
    private readonly IProfileSnapshotRepository _snapshots;
    private readonly NonNegativeInt _minIntervalMinutes;
    private readonly TimeProvider _clock;
    private readonly IFeatureFlagEvaluator? _featureFlags;
    private readonly IAuthorityBus? _authorityBus;
    private UtcTimestamp? _lastAttemptUtc;

    /// <summary>Initializes a per-source own-profile crawl runner.</summary>
    public ProfileCrawlRunner(
        ISourceProfileRead? read,
        IProfileSnapshotRepository snapshots,
        NonNegativeInt minIntervalMinutes,
        TimeProvider? clock = null,
        IFeatureFlagEvaluator? featureFlags = null,
        IAuthorityBus? authorityBus = null)
    {
        _read = read;
        _snapshots = snapshots;
        _minIntervalMinutes = minIntervalMinutes;
        _clock = clock ?? TimeProvider.System;
        _featureFlags = featureFlags;
        _authorityBus = authorityBus;
    }

    /// <summary>False when the source ships no read, or when its descriptor turns the crawl off by
    /// asking for zero minutes. Reported so a surface can say «never read» instead of «read failed».</summary>
    public PlainBool IsEnabled => PlainBool.From(_read is not null && _minIntervalMinutes.Value > 0);

    /// <summary>
    /// Called after every completed poll cycle. Does nothing until the descriptor's minimum interval
    /// has elapsed, so the cost of asking on every tick is one comparison.
    /// <para>
    /// Gated on the attempt, not on the outcome, and deliberately so: a crawl that failed because the
    /// session expired is retried on the same interval as one that succeeded. Retrying a known-dead
    /// session faster would spend quota to learn the same thing twice, and would make the «last good
    /// read» age in a way the UI cannot explain.
    /// </para>
    /// </summary>
    public async Task RunIfDueAsync(CancellationToken cancellationToken)
    {
        if (!IsEnabled.Value)
        {
            return;
        }

        if (!FeatureEnabled())
        {
            return;
        }

        var now = UtcTimestamp.Now(_clock);
        if (_lastAttemptUtc is { } lastAttempt
            && now.Primitive.Value - lastAttempt.Primitive.Value < TimeSpan.FromMinutes(_minIntervalMinutes.Value))
        {
            return;
        }

        _lastAttemptUtc = now;
        _ = await CrawlOnceAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Forces one own-profile read immediately, bypassing the cadence gate — the user-facing
    /// «مزامنة الآن» path (<see cref="IPollService.SyncProfileNowAsync"/>). Same gates as the
    /// scheduled path (enabled read, feature flag, attempt clock); the returned snapshot is the
    /// row this attempt produced so the caller can show «what just happened» without re-querying.
    /// </summary>
    public async Task<Result<ProfileSnapshot?>> RunNowAsync(CancellationToken cancellationToken)
    {
        if (!IsEnabled.Value || !FeatureEnabled())
        {
            return Result<ProfileSnapshot?>.Ok(null);
        }

        _lastAttemptUtc = UtcTimestamp.Now(_clock);
        return await CrawlOnceAsync(cancellationToken).ConfigureAwait(false);
    }

    private bool FeatureEnabled()
    {
        if (_featureFlags is not null && !_featureFlags.IsEnabled(MostaqlKFlags.OpsPersonalizationModule).Value)
        {
            InteractionLogger.Mark(
                PlainString.From("ProfileCrawl.DisabledByFlag"),
                PlainString.From("S"),
                new { source = _read!.Source.ToString(), flag = MostaqlKFlags.OpsPersonalizationModule.ToString() });
            return false;
        }

        return true;
    }

    /// <summary>
    /// One read → one row. Returns the stored snapshot (with its assigned id), <c>null</c> when
    /// there was nothing to read as, or the failure as a value — the scheduled path discards the
    /// result, the on-demand path surfaces it.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProfileCrawlRunner.CrawlOnceAsync")]
    private async Task<Result<ProfileSnapshot?>> CrawlOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await _read!.ReadOwnProfileAsync(cancellationToken).ConfigureAwait(false);
            if (result is null)
            {
                // Nothing to read it as: no stored username/session. Not a failure, and deliberately
                // not a row — a user who never linked an account must not appear to have a broken crawl.
                InteractionLogger.Mark(PlainString.From("ProfileCrawl.NotAttempted"), PlainString.From("S"), new { source = _read.Source.ToString() });
                return Result<ProfileSnapshot?>.Ok(null);
            }

            // The mapping from "what the read answered" to "what the store keeps" lives on the result
            // itself, because that is the line a failed crawl must not be able to cross (D39) and
            // because keeping it pure lets the headless store tests prove it without a pipeline.
            var row = result.ToSnapshot(_read.Source);

            var inserted = await _snapshots.InsertAsync(row, cancellationToken).ConfigureAwait(false);
            if (inserted.IsError.Value)
            {
                InteractionLogger.Failure(PlainString.From("ProfileCrawl.Insert"), inserted.Error, new { source = _read.Source.ToString(), ok = result.Ok, kind = result.ErrorKind });
                return Result<ProfileSnapshot?>.Err(inserted.Error);
            }

            var stored = row with { Id = inserted.Value };
            _authorityBus?.Publish(new ProfileSnapshotRecorded(_read.Source, PlainBool.From(result.Ok.Value)));
            var pruned = await _snapshots.PruneToNewestAsync(_read.Source, SnapshotsKeptPerSource, cancellationToken).ConfigureAwait(false);
            if (pruned.IsError.Value)
            {
                InteractionLogger.Failure(PlainString.From("ProfileCrawl.Prune"), pruned.Error, new { source = _read.Source.ToString() });
            }

            // Counts and shapes only. The field values are the user's profile data and the cookie that
            // made them readable is never in here at all (R2.8, G-nosecret).
            InteractionLogger.Mark(PlainString.From("ProfileCrawl"), PlainString.From(result.Ok.Value ? "OK" : "E"), new
            {
                source = _read.Source.ToString(),
                fields = result.Fields.Count,
                kind = result.ErrorKind,
                status = result.HttpStatus,
                bytes = result.BodyBytes,
                snapshot = inserted.Value,
            });
            return Result<ProfileSnapshot?>.Ok(stored);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // A crawl is never a reason to lose a poll cycle: the listing work already completed, and
            // an exception escaping here would take the caller's loop down with it.
            InteractionLogger.Mark(PlainString.From("ProfileCrawl"), PlainString.From("FAULT"), new { error = ex.GetType().Name });
            EngineCrashReporter.Report(PlainString.From("ProfileCrawlRunner.CrawlOnceAsync"), ex);
            return Result<ProfileSnapshot?>.Err(ProfileErrors.ProfileCrawlFailed(_read!.Source, ex));
        }
    }
}
