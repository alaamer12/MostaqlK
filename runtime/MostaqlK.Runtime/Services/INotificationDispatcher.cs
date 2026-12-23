using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// Sends grouped or single-project notifications to the user (Windows toasts in V1).
/// </summary>
public interface INotificationDispatcher
{
    public Task<Result<PlainBool>> NotifyNewProjectsAsync(IReadOnlyList<ProjectSummary> projects, CancellationToken cancellationToken = default);

    /// <summary>
    /// Bounded, newest-first in-memory history of recently dispatched notifications. Backs the
    /// recent-notifications flyout (see <c>NotificationCenterViewModel</c>).
    /// </summary>
    public IReadOnlyList<ProjectSummary> RecentHistory { get; }

    /// <summary>Raised whenever <see cref="RecentHistory"/> changes.</summary>
    public event Action? HistoryChanged;

    /// <summary>
    /// Flips <see cref="ProjectSummary.IsUnread"/> to <c>false</c> for every item currently in
    /// <see cref="RecentHistory"/>, so the recent-notifications flyout can render read vs. unread
    /// items differently and keeps that state after being reopened (until a new project arrives).
    /// </summary>
    public void MarkHistoryAsRead();

    /// <summary>
    /// Source-scoped variant of <see cref="MarkHistoryAsRead"/>: flips <see cref="ProjectSummary.IsUnread"/>
    /// to <c>false</c> only for rows belonging to <paramref name="source"/>, so marking Mostaql's inbox
    /// read never wipes Nafezly's unread rows (or desyncs the badge for the other platform).
    /// </summary>
    public void MarkHistoryAsRead(SourceId source);

    /// <summary>
    /// Flips <see cref="ProjectSummary.IsUnread"/> to <c>false</c> for the single history row matching
    /// the composite <paramref name="projectId"/> (source + site project id), raising
    /// <see cref="HistoryChanged"/> so open flyouts repaint that row.
    /// </summary>
    public void MarkItemAsRead(SourceProjectId projectId);

    /// <summary>
    /// Synchronizes the read flag of the history row matching <paramref name="projectId"/> with the
    /// feed's authoritative read state (reactive plan R4.2). Called from
    /// <c>SourceFeedStore.ApplyOptimisticRead</c>/<c>ApplyOptimisticUnread</c> so the bell badge,
    /// <c>MorePage</c> alert count, and <c>NotificationsPage</c> rows stay live across every
    /// mark-read/unread surface. Raises <see cref="HistoryChanged"/> only when a row actually changed.
    /// </summary>
    public void SyncProjectReadState(SourceProjectId projectId, PlainBool isUnread);

    /// <summary>
    /// Replaces the stored summary of the history row matching <paramref name="updated"/>'s
    /// (source, project id) identity — used when a newer projection (enrichment, budget, skills)
    /// lands so inbox rows never show a stale pre-enrichment card. Raises
    /// <see cref="HistoryChanged"/> only when a row actually changed.
    /// </summary>
    public void UpdateProjectSummary(ProjectSummary updated);

    /// <summary>
    /// Cold-restart hydration: loads the source's recent unread projects from persistence into
    /// <see cref="RecentHistory"/> so the inbox is not empty after an app restart when unread rows
    /// exist in SQLite. Deduped per source per process unless <paramref name="force"/> is set
    /// (pull-to-refresh passes true to re-check the DB).
    /// </summary>
    public Task HydrateForSourceAsync(SourceId source, PlainBool force = default, CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears the in-memory <see cref="RecentHistory"/> and resets the unread notification
    /// badge in <see cref="GlobalAppStatusService"/>. Used by "clear local data" flows that
    /// wipe persisted projects — the flyout must not keep showing items whose rows are gone.
    /// </summary>
    public void ClearHistory();
}
