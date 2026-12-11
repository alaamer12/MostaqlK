using MostaqlK.Core;
using MostaqlK.Models;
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
}
