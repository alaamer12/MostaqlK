using MostaqlK.Admin.Api.Platform;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Security;
using MostaqlK.Core;
using MostaqlK.Core.Business;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Services;

/// <summary>
/// Polls due saved-search queries (<c>api_saved_queries</c>) on the query-discovery cadence.
/// Each poll is one listing fetch through the source's own
/// <see cref="ISourceDiscovery"/> under the SAME guards as primary discovery —
/// <see cref="SourceAccessPolicy.PrepareAsync"/> for session/auth, the shared
/// <c>runtime.Rate.WaitForDiscoveryAsync</c> budget, and source/global enablement re-checks —
/// so saved searches can never out-run a site's tolerance. Results flow into the normal
/// <see cref="AdminIngestionStore.SaveDiscoveryBatchAsync"/> lane (enrichment included) and
/// every surfaced project is attributed in <c>api_project_query_hits</c> for the per-query feed.
/// </summary>
public sealed class SavedQueryPoller(
    SavedQueryStore queries,
    AdminIngestionStore ingestion,
    IEnumerable<ISourceDiscovery> discoveries,
    SourceRegistry registry,
    SourceRuntimeCollection runtimes,
    SourceAccessPolicy access,
    PlatformEnablement enablement,
    ISettingsRepository settings,
    IngestionWorkSignal signal,
    ILogger<SavedQueryPoller> logger,
    TimeProvider? clock = null)
{
    /// <summary>Queries fetched per scheduler tick; the rest rotate in on later ticks.</summary>
    public const int MaxQueriesPerTick = 10;

    /// <summary>Minimum age of <c>last_polled_at_utc</c> before a query is due again.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Dictionary<SourceId, ISourceDiscovery> _discoveries =
        discoveries.ToDictionary(service => service.Source, service => service);

    /// <summary>Polls one batch of due queries; returns how many listings were fetched.</summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "per-query store/claim failures are logged; the tick continues and Hangfire owns retry")]
    public async Task<NonNegativeInt> PollDueAsync(CancellationToken cancellationToken = default)
    {
        if (!settings.GetGlobal(SettingsKeys.IsPollingActive, true))
        {
            return NonNegativeInt.Zero;
        }

        var now = _clock.GetUtcNow();
        var dueBefore = CanonicalTimestamp.FormatUtc(
            UtcInstant.From(now - PollInterval));
        var nowUtc = CanonicalTimestamp.FormatUtc(UtcInstant.From(now));

        IReadOnlyList<SavedQueryStore.SavedQueryRow> due;
        try
        {
            due = await queries.ListDueAsync(dueBefore, MaxQueriesPerTick, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Saved-query poll could not list due queries.");
            return NonNegativeInt.Zero;
        }

        var polled = 0;
        var groups = due.GroupBy(row => row.SourceId, StringComparer.Ordinal).ToArray();
        if (groups.Length <= 1)
        {
            foreach (var row in due)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!await TryClaimAsync(row, dueBefore, nowUtc, cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                polled++;
                await PollOneAsync(row, cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            // Fan out across distinct sources in parallel bounded by ConfiguredIoConcurrency;
            // queries within the same source stay sequential to respect its politeness spacing.
            using var fanOutGate = new SemaphoreSlim(Math.Max(1, runtimes.ConfiguredIoConcurrency.Value));
            var tasks = groups.Select(async group =>
            {
                await fanOutGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    foreach (var row in group)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!await TryClaimAsync(row, dueBefore, nowUtc, cancellationToken).ConfigureAwait(false))
                        {
                            continue;
                        }

                        Interlocked.Increment(ref polled);
                        await PollOneAsync(row, cancellationToken).ConfigureAwait(false);
                    }
                }
                finally
                {
                    fanOutGate.Release();
                }
            }).ToArray();

            await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        return NonNegativeInt.From(PlainInt.From(polled));
    }

    /// <summary>
    /// Claims the poll slot, then fetches + persists. Every failure path lands on
    /// <see cref="SavedQueryStore.RecordPollOutcomeAsync"/> so a broken query quarantines
    /// itself; source-level rate limiting still feeds the shared runtime backoff.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "batch-save/hit-attribution failures are logged and stamped on the query row; the poll itself still resolves")]
    private async Task PollOneAsync(SavedQueryStore.SavedQueryRow row, CancellationToken cancellationToken)
    {
        var queryId = row.QueryId;
        if (!SourceId.TryFrom(PlainString.From(row.SourceId), out var source)
            || !registry.Contains(source).Value
            || !_discoveries.TryGetValue(source, out var discovery))
        {
            await RecordOutcomeAsync(queryId, succeeded: false, cancellationToken).ConfigureAwait(false);
            return;
        }

        // Operator-disabled sources are skipped WITHOUT a failure stamp — the query is fine,
        // the source is just off; it becomes due again naturally on the next tick.
        if (!enablement.IsEnabled(source).Value)
        {
            return;
        }

        var runtime = runtimes.For(source);
        var prepared = await access.PrepareAsync(source, cancellationToken).ConfigureAwait(false);
        if (prepared.IsError.Value)
        {
            await RecordOutcomeAsync(queryId, succeeded: false, cancellationToken).ConfigureAwait(false);
            return;
        }

        runtime.Rate.MaybeRecover(UtcTimestamp.Now(_clock));
        await runtime.Rate.WaitForDiscoveryAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        // Re-check after the rate wait: enablement or the global pause may have flipped mid-wait.
        if (!enablement.IsEnabled(source).Value
            || !settings.GetGlobal(SettingsKeys.IsPollingActive, true))
        {
            return;
        }

        var result = await discovery
            .DiscoverAsync(MostaqlK.Types.Brands.QueryString.From(PlainString.From(row.QueryText)), cancellationToken)
            .ConfigureAwait(false);
        if (result.IsError.Value)
        {
            // The query's fault stays on the query row; only genuine rate limiting feeds the
            // shared source budget — same split SavedQueryValidator applies to validation pings.
            var assessment = HttpFailurePolicy.ClassifyTransport(result.Error);
            if (assessment.Signal == TransportSignalKind.RateLimited429)
            {
                runtime.Rate.OnRateLimited();
                runtime.Scheduler.FreezeColdLane(runtime.Rate.Backoff);
            }

            await RecordOutcomeAsync(queryId, succeeded: false, cancellationToken).ConfigureAwait(false);
            return;
        }

        var summaries = result.Value
            .Where(summary => summary.Source == source && summary.ProjectId.Primitive.Value > 0)
            .GroupBy(summary => summary.ProjectId)
            .Select(group => group.First())
            .Take(AdminIngestionStore.MaxDiscoveryRows)
            .ToArray();

        DiscoveryBatchOutcome batch;
        try
        {
            batch = await ingestion.SaveDiscoveryBatchAsync(
                source,
                summaries,
                new HashSet<SourceProjectId>(),
                prepared.Value,
                cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Saved-query {QueryId} batch save failed.", queryId);
            await RecordOutcomeAsync(queryId, succeeded: false, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (batch.Fenced.Value)
        {
            await RecordOutcomeAsync(queryId, succeeded: false, cancellationToken).ConfigureAwait(false);
            return;
        }

        var hitsRecorded = false;
        try
        {
            await queries.RecordHitsAsync(
                queryId,
                source,
                summaries.Select(summary => summary.ProjectId.Primitive.Value).ToArray(),
                cancellationToken).ConfigureAwait(false);
            hitsRecorded = true;
        }
        catch (Exception exception)
        {
            // Hits are self-healing (next poll rewrites them); the projects are already saved,
            // so the poll itself still counts as successful.
            logger.LogWarning(exception, "Saved-query {QueryId} hit attribution failed; will retry next poll.", queryId);
        }

        var expedited = NonNegativeInt.Zero;
        if (hitsRecorded)
        {
            // Subscribers are waiting on these projects: expedite their enrichment so query
            // alerts do not queue behind the entire discovery backlog. Re-ordering only —
            // the items still pass through lane scheduling and the shared rate budget.
            try
            {
                expedited = await ingestion.ExpeditePendingEnrichmentAsync(
                    source,
                    summaries.Select(summary => summary.ProjectId).ToArray(),
                    WorkPriority.Expedited,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Saved-query {QueryId} enrichment expedite failed; hits are already attributed.", queryId);
            }
        }

        await RecordOutcomeAsync(queryId, succeeded: true, cancellationToken).ConfigureAwait(false);
        runtime.Rate.OnSuccess(UtcTimestamp.Now(_clock));
        if (batch.New.Value > 0 || batch.Reopened.Value > 0 || expedited.Value > 0)
        {
            signal.Pulse(runtimes.ConfiguredWorkers);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "claim failure skips this query; it stays due for the next tick")]
    private async Task<bool> TryClaimAsync(
        SavedQueryStore.SavedQueryRow row,
        string dueBeforeUtc,
        string nowUtc,
        CancellationToken cancellationToken)
    {
        try
        {
            return await queries.TryClaimPollAsync(row.QueryId, dueBeforeUtc, nowUtc, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Saved-query {QueryId} poll claim failed.", row.QueryId);
            return false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "outcome-record failure is logged only; last_polled already fenced the slot")]
    private async Task RecordOutcomeAsync(string queryId, bool succeeded, CancellationToken cancellationToken)
    {
        try
        {
            await queries.RecordPollOutcomeAsync(queryId, succeeded, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Saved-query {QueryId} poll outcome could not be recorded.", queryId);
        }
    }
}
