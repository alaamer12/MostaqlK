using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Ports;

namespace MostaqlK.Telegram.Application;

/// <summary>
/// Polls the Platform API feed page-by-page, caches each project into
/// telegram_cached_projects, and enqueues matching delivery-ledger rows for every
/// active subscriber. The opaque nextPageToken is persisted as the feed cursor so a
/// restart resumes exactly where it left off — no project is delivered twice
/// (ledger PK is (chat_id, source_id, site_project_id) with INSERT OR IGNORE).
/// </summary>
public sealed class FeedSyncService(
    IPlatformApiClient platformApi,
    ICachedProjectRepository cache,
    IDeliveryLedgerRepository ledger,
    IFeedCursorRepository cursors,
    TelegramOptions options)
{
    public const string ProjectsFeedName = "projects";

    /// <summary>Syncs up to <paramref name="maxPages"/> pages; returns projects seen.</summary>
    public async Task<int> SyncOnceAsync(CancellationToken cancellationToken)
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
}
