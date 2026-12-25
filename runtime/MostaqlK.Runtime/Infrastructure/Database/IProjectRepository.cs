using System.Runtime.InteropServices;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Persists and queries projects (summary + enriched details) in the local SQLite store.
/// All identity is composite (<see cref="SourceProjectId"/>/<see cref="SourceId"/>): the same
/// numeric site id may exist on several sources, so no method takes a bare long as a key.
/// </summary>
public interface IProjectRepository
{
    [StructLayout(LayoutKind.Auto)]
    public readonly record struct BacklogCursor(UtcTimestamp DiscoveredAt, SiteProjectId ProjectId);
    public sealed record BacklogPage(IReadOnlyList<SourceProjectId> Items, BacklogCursor? NextCursor);

    public Task<Result<PlainBool>> InsertSummaryAsync(ProjectSummary project, CancellationToken cancellationToken = default);

    public Task<Result<PlainBool>> InsertSummaryAsync(
        ProjectSummary project,
        ProjectSummaryWritePolicy policy,
        DbWriteContext? context = null,
        CancellationToken cancellationToken = default);

    public Task<Result<PlainBool>> UpsertDetailsAsync(ProjectDetails details, CancellationToken cancellationToken = default);

    /// <summary>
    /// Details upsert participating in the caller's transaction. <c>project_status</c> is always
    /// reconciled as <c>COALESCE(incoming, stored)</c> — a degraded re-parse can never erase a
    /// known status, so no write-policy switch exists.
    /// </summary>
    public Task<Result<PlainBool>> UpsertDetailsAsync(
        ProjectDetails details,
        DbWriteContext? context,
        CancellationToken cancellationToken = default);

    public Task<Result<PlainBool>> MarkEnrichmentFailedAsync(
        SourceProjectId projectId,
        DomainError error,
        FailureDisposition disposition = FailureDisposition.Terminal,
        DbWriteContext? context = null,
        CancellationToken cancellationToken = default);

    public Task<Result<IReadOnlySet<SourceProjectId>>> GetKnownProjectIdsAsync(
        SourceId source,
        IReadOnlyCollection<SiteProjectId> siteProjectIds,
        CancellationToken cancellationToken = default);

    public Task<Result<IReadOnlyList<ProjectSummary>>> GetRecentAsync(SourceId source, PositiveInt limit, CancellationToken cancellationToken = default);

    public Task<Result<SourceProjectId?>> GetNewestProjectIdAsync(SourceId source, CancellationToken cancellationToken = default);

    public Task<Result<ProjectDetails?>> GetDetailsAsync(SourceProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts this source's projects whose `discovered_at` falls on today's date (UTC). Backs the
    /// "مشاريع مضافة اليوم" stat card in <c>SettingsPanel</c>.
    /// </summary>
    public Task<Result<NonNegativeInt>> CountAddedTodayAsync(SourceId source, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a project to the discovery backlog for recovery.
    /// </summary>
    public Task<Result<PlainBool>> AddToBacklogAsync(SourceProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a project from the discovery backlog (usually after successful enrichment).
    /// </summary>
    public Task<Result<PlainBool>> RemoveFromBacklogAsync(SourceProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches a bounded page of pending or retryable backlog work for one source.
    /// Terminal failures remain persisted for diagnosis but are not rehydrated automatically.
    /// </summary>
    public Task<Result<BacklogPage>> GetBacklogPageAsync(SourceId source, BacklogCursor? after, PositiveInt limit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists a failed backlog outcome without deleting the work item. Terminal failures stay
    /// visible; retryable failures are loaded again on the next startup.
    /// </summary>
    public Task<Result<PlainBool>> MarkBacklogFailedAsync(SourceProjectId projectId, DomainError error, FailureDisposition disposition, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes backlog items older than the specified number of days.
    /// </summary>
    public Task<Result<NonNegativeInt>> CleanOldBacklogAsync(PositiveInt days, CancellationToken cancellationToken = default);

    /// <summary>
    /// Total number of tracked projects for one source and, of those, how many are still unread.
    /// Backs the status bar's "N مشروع متتبَّع • N غير مقروء" pair, which counts the whole store
    /// rather than just the page of rows currently loaded into the feed.
    /// </summary>
    public Task<Result<(NonNegativeInt Tracked, NonNegativeInt Unread)>> CountTrackedAsync(SourceId source, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists read state for a single project (a <c>project_read_state</c> row since core v14).
    /// Called when a card is opened/selected so the read state survives past the next
    /// <c>LoadAsync</c>/pipeline-triggered reload instead of only living on the transient
    /// <c>ProjectCardViewModel</c> instance.
    /// </summary>
    public Task<Result<PlainBool>> MarkAsReadAsync(SourceProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists read state for every project of one source. Backs the feed footer's
    /// "تحديد الكل كمقروء" action — without this, the unread count used by
    /// <see cref="CountTrackedAsync"/> would resurrect the old unread rows on the very next
    /// reload (e.g. triggered by a newly discovered project), making the badge jump back up.
    /// </summary>
    public Task<Result<PlainBool>> MarkAllAsReadAsync(SourceId source, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes every project row (and its skills, assets and search-index entries). Only used by
    /// the design-parity seeder (<c>--seed-design-data</c>) to keep seeding idempotent — the
    /// pipeline itself never deletes, per the no-update policy.
    /// </summary>
    public Task<Result<PlainBool>> ClearAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes only the project rows (and their skills/assets/search-index entries) for one
    /// source whose <c>site_project_id</c> falls within <paramref name="minSiteProjectId"/>..
    /// <paramref name="maxSiteProjectId"/> (inclusive). Used by
    /// <c>DesignDataSeeder.PurgeSeededRowsAsync</c> to strip leftover seed rows out of an
    /// otherwise-live store without touching real scraped rows outside the range.
    /// </summary>
    public Task<Result<NonNegativeInt>> DeleteByProjectIdRangeAsync(SourceId source, SiteProjectId minSiteProjectId, SiteProjectId maxSiteProjectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches all enriched project details for debugging/export.
    /// </summary>
    public Task<Result<IReadOnlyList<ProjectDetails>>> GetAllDetailsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Resets one project back to <c>enrichment_status = 'Pending'</c> (clearing the error
    /// fields) and resets its <c>discovery_backlog</c> row to <c>status='pending',
    /// retry_count=0</c> inside a single transaction — the "retry enrichment" action.
    /// </summary>
    public Task<Result<PlainBool>> ResetEnrichmentToPendingAsync(SourceProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>Marks one project unread by removing its <c>project_read_state</c> row (swipe "mark unread" action).</summary>
    public Task<Result<PlainBool>> MarkAsUnreadAsync(SourceProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts this source's projects discovered at or after <paramref name="sinceUtc"/> —
    /// backs the rolling discovery-rate readout on Home and the pipeline radar.
    /// </summary>
    public Task<Result<NonNegativeInt>> CountDiscoveredSinceAsync(SourceId source, UtcTimestamp sinceUtc, CancellationToken cancellationToken = default);

    /// <summary>One page of this owner's projects (owner project-history on the details page).</summary>
    public Task<Result<IReadOnlyList<ProjectSummary>>> GetByOwnerAsync(SourceId source, OwnerId ownerId, PositiveInt limit, CancellationToken cancellationToken = default);

    /// <summary>Offset-paginated recent page — backs load-more beyond the 100-row cap.</summary>
    public Task<Result<IReadOnlyList<ProjectSummary>>> GetRecentPageAsync(SourceId source, PositiveInt limit, NonNegativeInt offset, CancellationToken cancellationToken = default);
}
