using MostaqlK.Core.FeatureFlags;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;
using MostaqlK.Telegram.FeatureFlags;

namespace MostaqlK.Telegram.Application;

/// <summary>
/// Polls the Platform API feed page-by-page, caches each project into
/// telegram_cached_projects, and enqueues matching delivery-ledger rows for every
/// active subscriber. The opaque nextPageToken is persisted as the feed cursor so a
/// restart resumes exactly where it left off — no project is delivered twice
/// (ledger PK is (chat_id, source_id, site_project_id) with INSERT OR IGNORE).
/// <para>
/// When <see cref="TelegramFlags.RelTelegramSavedQueries"/> is on, each distinct saved query
/// gets its own cursor (<c>query:{id}</c>) and feed (<c>/queries/{id}/projects</c>);
/// matches enqueue for the subscribers HOLDING that query — the query IS the filter,
/// so source/category prefs do not apply on this channel.
/// </para>
/// </summary>
public sealed class FeedSyncService(
    IPlatformApiClient platformApi,
    ICachedProjectRepository cache,
    IDeliveryLedgerRepository ledger,
    IFeedCursorRepository cursors,
    ISubscriberQueryRepository subscriberQueries,
    IFeatureFlagEvaluator flags,
    TelegramOptions options)
{
    public const string ProjectsFeedName = "projects";

    /// <summary>
    /// Round-robin offset into the distinct-query list: each cycle syncs at most
    /// <see cref="TelegramOptions.MaxQueryFeedsPerCycle"/> feeds starting here, so a
    /// large query set cannot blow the cycle interval or the consumer rate limit and
    /// every query is still polled within ceil(N / cap) cycles.
    /// </summary>
    private int _queryFeedOffset;

    /// <summary>Syncs up to <paramref name="maxPages"/> pages; returns projects seen.</summary>
    public async Task<int> SyncOnceAsync(CancellationToken cancellationToken)
    {
        var (seen, _) = await SyncGlobalFeedAsync(cancellationToken);
        if (flags.IsEnabled(TelegramFlags.RelTelegramSavedQueries).Value)
        {
            seen += await SyncQueryFeedsAsync(cancellationToken);
        }

        return seen;
    }

    private Task<(int Seen, bool FeedGone)> SyncGlobalFeedAsync(CancellationToken cancellationToken) =>
        SyncFeedPagesAsync(
            ProjectsFeedName,
            (token, ct) => platformApi.FetchProjectsPageAsync(token, options.FeedFilter, ct),
            (project, ct) => ledger.EnqueueMatchesAsync(project, ct),
            cancellationToken);

    /// <summary>Cursor feed-name for one saved query's project feed.</summary>
    public static string QueryFeedName(string queryId) => $"query:{queryId}";

    private async Task<int> SyncQueryFeedsAsync(CancellationToken cancellationToken)
    {
        var queryIds = await subscriberQueries.ListDistinctQueryIdsAsync(cancellationToken);
        if (queryIds.Count == 0)
        {
            return 0;
        }

        var cap = Math.Max(1, options.MaxQueryFeedsPerCycle);
        var start = _queryFeedOffset % queryIds.Count;
        _queryFeedOffset = (start + cap) % queryIds.Count;

        var seen = 0;
        for (var i = 0; i < Math.Min(cap, queryIds.Count); i++)
        {
            var queryId = queryIds[(start + i) % queryIds.Count];
            var (feedSeen, feedGone) = await SyncQueryFeedAsync(queryId, cancellationToken);
            seen += feedSeen;
            if (feedGone)
            {
                // The admin reports this query feed as gone — expire every local link so
                // dead queries stop consuming a feed slot and API quota forever (F2),
                // then mirror the unlink admin-side so subscriber_count cannot drift
                // high and keep a phantom poll lane alive. Best-effort: a failed adjust
                // only leaves the count stale, never corrupts local state.
                var removed = await subscriberQueries.RemoveAllForQueryAsync(queryId, cancellationToken);
                if (removed > 0)
                {
                    // Admin contract bounds delta to ±100 — larger link sets leave a
                    // bounded residual count rather than failing the whole expiry.
                    await platformApi.AdjustQuerySubscribersAsync(
                        queryId, delta: Math.Clamp(-removed, -100, -1), cancellationToken);
                }
            }
        }

        return seen;
    }

    private Task<(int Seen, bool FeedGone)> SyncQueryFeedAsync(string queryId, CancellationToken cancellationToken) =>
        SyncFeedPagesAsync(
            QueryFeedName(queryId),
            (token, ct) => platformApi.FetchQueryProjectsPageAsync(queryId, token, ct),
            (project, ct) => ledger.EnqueueQueryMatchesAsync(project, queryId, ct),
            cancellationToken);

    /// <summary>
    /// The single feed-paging engine shared by the global and per-query lanes: page until the
    /// token terminates (empty or repeated), cache each page, enqueue each project, and persist
    /// the cursor per page so a crash replays at most one page. Lane differences are only the
    /// fetch delegate and the enqueue delegate — paging/termination/cursor decisions live here
    /// once. <c>FeedGone</c> reports a 404 from the feed endpoint so callers can expire dead
    /// resources (saved-query links) instead of retrying them every cycle.
    /// </summary>
    private async Task<(int Seen, bool FeedGone)> SyncFeedPagesAsync(
        string feedName,
        Func<string?, CancellationToken, Task<PlatformApiResult<ProjectPage>>> fetchPage,
        Func<CachedProject, CancellationToken, Task<int>> enqueueProject,
        CancellationToken cancellationToken)
    {
        var token = await cursors.GetTokenAsync(feedName, cancellationToken);
        var seen = 0;

        for (var page = 0; page < options.MaxFeedPagesPerCycle; page++)
        {
            var result = await fetchPage(token, cancellationToken);
            if (!result.Success || result.Value is null)
            {
                return (seen, result.NotFound);
            }

            var projects = result.Value.Projects;
            if (projects.Count > 0)
            {
                await cache.UpsertProjectsAsync(projects, cancellationToken);
                foreach (var project in projects)
                {
                    await enqueueProject(project, cancellationToken);
                }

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
