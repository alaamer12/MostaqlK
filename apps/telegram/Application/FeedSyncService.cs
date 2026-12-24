using MostaqlK.Core.FeatureFlags;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;

namespace MostaqlK.Telegram.Application;

/// <summary>
/// Polls the Platform API feed page-by-page, caches each project into
/// telegram_cached_projects, and enqueues matching delivery-ledger rows for every
/// active subscriber. The opaque nextPageToken is persisted as the feed cursor so a
/// restart resumes exactly where it left off — no project is delivered twice
/// (ledger PK is (chat_id, source_id, site_project_id) with INSERT OR IGNORE).
/// <para>
/// When <see cref="FeatureFlags.TelegramSavedQueries"/> is on, each distinct saved query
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

    /// <summary>Syncs up to <paramref name="maxPages"/> pages; returns projects seen.</summary>
    public async Task<int> SyncOnceAsync(CancellationToken cancellationToken)
    {
        var seen = await SyncGlobalFeedAsync(cancellationToken);
        if (flags.IsEnabled(FeatureFlags.TelegramSavedQueries).Value)
        {
            seen += await SyncQueryFeedsAsync(cancellationToken);
        }

        return seen;
    }

    private async Task<int> SyncGlobalFeedAsync(CancellationToken cancellationToken)
    {
        var token = await cursors.GetTokenAsync(ProjectsFeedName, cancellationToken);
        var seen = 0;

        for (var page = 0; page < options.MaxFeedPagesPerCycle; page++)
        {
            var result = await platformApi.FetchProjectsPageAsync(token, options.FeedFilter, cancellationToken);
            if (!result.Success || result.Value is null)
            {
                return seen;
            }

            var projects = result.Value.Projects;
            if (projects.Count > 0)
            {
                await cache.UpsertProjectsAsync(projects, cancellationToken);
                foreach (var project in projects)
                {
                    await ledger.EnqueueMatchesAsync(project, cancellationToken);
                }

                seen += projects.Count;
            }

            var next = result.Value.NextPageToken;
            if (string.IsNullOrEmpty(next) || string.Equals(next, token, StringComparison.Ordinal))
            {
                break;
            }

            token = next;
            await cursors.SaveTokenAsync(ProjectsFeedName, token, cancellationToken);
        }

        return seen;
    }

    /// <summary>Cursor feed-name for one saved query's project feed.</summary>
    public static string QueryFeedName(string queryId) => $"query:{queryId}";

    private async Task<int> SyncQueryFeedsAsync(CancellationToken cancellationToken)
    {
        var queryIds = await subscriberQueries.ListDistinctQueryIdsAsync(cancellationToken);
        var seen = 0;
        foreach (var queryId in queryIds)
        {
            seen += await SyncQueryFeedAsync(queryId, cancellationToken);
        }

        return seen;
    }

    private async Task<int> SyncQueryFeedAsync(string queryId, CancellationToken cancellationToken)
    {
        var feedName = QueryFeedName(queryId);
        var token = await cursors.GetTokenAsync(feedName, cancellationToken);
        var seen = 0;

        for (var page = 0; page < options.MaxFeedPagesPerCycle; page++)
        {
            var result = await platformApi.FetchQueryProjectsPageAsync(queryId, token, cancellationToken);
            if (!result.Success || result.Value is null)
            {
                return seen;
            }

            var projects = result.Value.Projects;
            if (projects.Count > 0)
            {
                await cache.UpsertProjectsAsync(projects, cancellationToken);
                foreach (var project in projects)
                {
                    await ledger.EnqueueQueryMatchesAsync(project, queryId, cancellationToken);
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

        return seen;
    }
}
