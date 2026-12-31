using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.FeatureFlags;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Application;

/// <summary>
/// Polls the Platform API feed page-by-page, caches each project into
/// telegram_cached_projects, and enqueues matching delivery-ledger rows for every
/// active subscriber. Resets cursor cleanly on expired-token 400 (TG-006) rather than
/// stalling forever, and never wipes local subscriber query datasets on global kill-switch
/// or transient 404 responses.
/// </summary>
public sealed class FeedSyncService(
    IPlatformApiClient platformApi,
    ICachedProjectRepository cache,
    IDeliveryLedgerRepository ledger,
    IFeedCursorRepository cursors,
    ISubscriberQueryRepository subscriberQueries,
    ITelegramFeatureFacade flags,
    TelegramOptions options)
{
    public const string ProjectsFeedName = "projects";

    /// <summary>Maximum number of saved-query feeds synced concurrently per cycle.</summary>
    public const int MaxQuerySyncConcurrency = 4;

    private int _queryFeedOffset;

    /// <summary>Syncs global + saved-query feeds; returns total projects seen.</summary>
    public async Task<NonNegativeInt> SyncOnceAsync(CancellationToken cancellationToken)
    {
        var (seen, globalNotFound) = await SyncGlobalFeedAsync(cancellationToken);
        // If the global feed returned 404 (ops.platform_api.v1 kill-switch OFF), skip
        // saved-query syncing completely so transient kill-switch 404s NEVER wipe local
        // subscriber query links.
        if (!globalNotFound && flags.AreSavedQueriesEnabled.Value)
        {
            seen += await SyncQueryFeedsAsync(cancellationToken);
        }

        return NonNegativeInt.From(PlainInt.From(seen));
    }

    private Task<(int Seen, bool FeedGone)> SyncGlobalFeedAsync(CancellationToken cancellationToken) =>
        SyncFeedPagesAsync(
            ProjectsFeedName,
            (token, ct) => platformApi.FetchProjectsPageAsync(token, options.FeedFilter, ct),
            (projects, ct) => ledger.EnqueueMatchesBatchAsync(projects, ct),
            cancellationToken);

    /// <summary>Cursor feed-name for one saved query's project feed.</summary>
    public static NonEmptyString QueryFeedName(NonEmptyString queryId) =>
        NonEmptyString.From(PlainString.From($"query:{queryId.Value}"));

    private async Task<int> SyncQueryFeedsAsync(CancellationToken cancellationToken)
    {
        var queryIds = await subscriberQueries.ListDistinctQueryIdsAsync(cancellationToken).ConfigureAwait(false);
        if (queryIds.Count == 0)
        {
            return 0;
        }

        var cap = Math.Max(1, options.MaxQueryFeedsPerCycle);
        var take = Math.Min(cap, queryIds.Count);
        var start = Interlocked.Exchange(ref _queryFeedOffset, 0) % queryIds.Count;
        var nextOffset = (start + cap) % queryIds.Count;
        Interlocked.Exchange(ref _queryFeedOffset, nextOffset);

        var selected = new string[take];
        for (var i = 0; i < take; i++)
        {
            selected[i] = queryIds[(start + i) % queryIds.Count];
        }

        using var throttle = new SemaphoreSlim(MaxQuerySyncConcurrency, MaxQuerySyncConcurrency);
        var seen = 0;
        var tasks = selected.Select(async queryId =>
        {
            await throttle.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var (feedSeen, feedGone) = await SyncQueryFeedAsync(queryId, cancellationToken).ConfigureAwait(false);
                Interlocked.Add(ref seen, feedSeen);
                // Per W5.1 #5: never wipe local subscriber datasets on transient 404/kill-switch
                // responses. Stale/deleted query pruning is handled explicitly outside transient polling.
                _ = feedGone;
            }
            finally
            {
                throttle.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return seen;
    }

    private Task<(int Seen, bool FeedGone)> SyncQueryFeedAsync(string queryId, CancellationToken cancellationToken) =>
        SyncFeedPagesAsync(
            QueryFeedName(NonEmptyString.From(PlainString.From(queryId))).Value,
            (token, ct) => platformApi.FetchQueryProjectsPageAsync(queryId, token, ct),
            (projects, ct) => ledger.EnqueueQueryMatchesBatchAsync(projects, queryId, ct),
            cancellationToken);

    private async Task<(int Seen, bool FeedGone)> SyncFeedPagesAsync(
        string feedName,
        Func<string?, CancellationToken, Task<PlatformApiResult<ProjectPage>>> fetchPage,
        Func<IReadOnlyList<CachedProject>, CancellationToken, Task<int>> enqueueBatch,
        CancellationToken cancellationToken)
    {
        var token = await cursors.GetTokenAsync(feedName, cancellationToken);
        if (string.IsNullOrEmpty(token))
        {
            token = null;
        }

        var seen = 0;
        var retriedAfterReset = false;

        for (var page = 0; page < options.MaxFeedPagesPerCycle; page++)
        {
            var result = await fetchPage(token, cancellationToken);
            if (!result.Success || result.Value is null)
            {
                // Expired/filter-mismatched page token (400 / TG-006): reset cursor once
                // and re-sync from head instead of halting forever.
                if (!retriedAfterReset
                    && token is not null
                    && string.Equals(result.Error?.Code.Value, TelegramErrors.CodePlatformBadRequest, StringComparison.Ordinal))
                {
                    retriedAfterReset = true;
                    token = null;
                    await cursors.ResetTokenAsync(feedName, cancellationToken);
                    page--;
                    continue;
                }

                return (seen, result.NotFound);
            }

            var projects = result.Value.Projects;
            if (projects.Count > 0)
            {
                await cache.UpsertProjectsAsync(projects, cancellationToken).ConfigureAwait(false);
                await enqueueBatch(projects, cancellationToken).ConfigureAwait(false);
                seen += projects.Count;
            }

            var next = result.Value.NextPageToken;
            if (string.IsNullOrEmpty(next) || string.Equals(next, token, StringComparison.Ordinal))
            {
                break;
            }

            token = next;
            await cursors.SaveTokenAsync(feedName, token, cancellationToken);
        }

        return (seen, false);
    }
}
