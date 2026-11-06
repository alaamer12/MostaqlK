using System.Text.Json;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;

namespace MostaqlK.Services.Pipeline;

/// <summary>
/// Turns one source's own-profile read into a <c>profile_snapshots</c> row (v4 R2.8). One instance per
/// pipeline, holding that source's read — which is why this is a constructed object rather than a
/// service that iterates every registered read: a poll cycle on source A must never crawl source B's
/// profile, and per-source isolation (I3) is a property of the wiring, not of good intentions.
/// <para>
/// The cadence is deliberately <b>not its own timer</b>. The repo has one scheduler
/// (<c>PollService</c>) and the v4 documents name no profile interval, so inventing a second loop would
/// be inventing a number <i>and</i> a second thing to go wrong. Instead the existing poll loop counts
/// its own cycles and asks this runner, on the Nth, whether a read is due — so profile reads inherit
/// the platform gate, the pause, the manual «check now», and above all the shared
/// <c>TokenBucketRateLimiter</c>, which is the part that keeps a crawl from becoming the reason the
/// listing poll gets rate-limited.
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
    public const int SnapshotsKeptPerSource = 20;

    private readonly ISourceProfileRead? _read;
    private readonly IProfileSnapshotRepository _snapshots;
    private readonly int _everyNCycles;

    public ProfileCrawlRunner(ISourceProfileRead? read, IProfileSnapshotRepository snapshots, int everyNCycles)
    {
        _read = read;
        _snapshots = snapshots;
        _everyNCycles = everyNCycles;
    }

    /// <summary>False when the source ships no read, or when its descriptor turns the crawl off by
    /// asking for zero cycles. Reported so a surface can say «never read» instead of «read failed».</summary>
    public bool IsEnabled => _read is not null && _everyNCycles > 0;

    /// <summary>
    /// Called after every completed poll cycle. Does nothing unless this is the Nth one, so the cost of
    /// asking on every cycle is one modulo.
    /// </summary>
    public async Task RunIfDueAsync(long cycleOrdinal, CancellationToken cancellationToken)
    {
        if (!IsEnabled || cycleOrdinal <= 0 || cycleOrdinal % _everyNCycles != 0)
        {
            return;
        }

        try
        {
            var result = await _read!.ReadOwnProfileAsync(cancellationToken);
            if (result is null)
            {
                // Nothing to read it as: no stored username/session. Not a failure, and deliberately
                // not a row — a user who never linked an account must not appear to have a broken crawl.
                InteractionLogger.Mark("ProfileCrawl.NotAttempted", "S", new { source = _read.Source.Value });
                return;
            }

            var row = new ProfileSnapshot(
                Id: 0,
                Source: _read.Source,
                Ok: result.Ok,
                FieldsJson: result.Ok ? Serialize(result.Fields) : null,
                ErrorKind: result.Ok ? null : result.ErrorKind,
                HttpStatus: result.HttpStatus,
                BodyBytes: result.BodyBytes,
                PagesRead: result.PagesRead,
                CrawledAt: DateTimeOffset.UtcNow);

            var inserted = await _snapshots.InsertAsync(row, cancellationToken);
            if (inserted.IsError)
            {
                InteractionLogger.Failure("ProfileCrawl.Insert", inserted.Error,
                    new { source = _read.Source.Value, ok = result.Ok, kind = result.ErrorKind });
                return;
            }

            var pruned = await _snapshots.PruneToNewestAsync(_read.Source, SnapshotsKeptPerSource, cancellationToken);
            if (pruned.IsError)
            {
                InteractionLogger.Failure("ProfileCrawl.Prune", pruned.Error, new { source = _read.Source.Value });
            }

            // Counts and shapes only. The field values are the user's profile data and the cookie that
            // made them readable is never in here at all (R2.8, G-nosecret).
            InteractionLogger.Mark("ProfileCrawl", result.Ok ? "OK" : "E",
                new
                {
                    source = _read.Source.Value,
                    fields = result.Fields.Count,
                    kind = result.ErrorKind,
                    status = result.HttpStatus,
                    bytes = result.BodyBytes,
                    snapshot = inserted.Value,
                });
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // A crawl is never a reason to lose a poll cycle: the listing work already completed, and
            // an exception escaping here would take the caller's loop down with it.
            InteractionLogger.Mark("ProfileCrawl", "FAULT", new { error = ex.GetType().Name });
            CrashReporter.Report("ProfileCrawlRunner.RunIfDueAsync", ex, isFatal: false);
        }
    }

    /// <summary>
    /// Canon-keyed values, in the derived shape manual entry produces (R1.6), so the two writers are
    /// indistinguishable to the reader. Arabic text survives as escaped JSON, which parses back
    /// identical; the reader is <see cref="ProfileFacts.ParseScrapedFields"/> and it tolerates exactly
    /// this shape.
    /// </summary>
    private static string Serialize(IReadOnlyDictionary<string, string?> fields)
        => JsonSerializer.Serialize(new Dictionary<string, string?>(
            fields, StringComparer.Ordinal));
}
