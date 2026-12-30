using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MostaqlK.Core.Collections;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.Notifications.ViewModels;

/// <summary>
/// View-model for the recent notifications flyout, listing recently discovered/enriched
/// projects the user has not yet acknowledged (badge count next to "التنبيهات" in the sidebar).
/// Sourced from <see cref="INotificationDispatcher.RecentHistory"/> (bounded, in-memory, no
/// DB persistence per V1 scope).
/// </summary>
public sealed partial class NotificationCenterViewModel : ObservableObject, IDisposable
{
    private readonly INotificationDispatcher _notificationDispatcher;
    private readonly GlobalAppStatusService _globalStatus;
    private readonly IProjectRepository? _projectRepository;
    private readonly SourceFeedStore? _feedStore;
    private PropertyChangedEventHandler? _statusPropertyChangedHandler;
    private PlainBool _isInboxOpen;
    private bool _disposed;

    public ObservableCollection<NotificationItemViewModel> RecentNotifications { get; } = [];

    /// <summary>
    /// Unread rows in the ACTIVE source's inbox — the number the rail's bell must show. The
    /// service-level <c>GlobalAppStatusService.UnreadNotificationCount</c> is app-wide, so binding
    /// the bell to it made the badge promise items the source-scoped flyout could never list
    /// (badge &gt; 0 over an empty dropdown). Counting the same rows the flyout renders keeps
    /// badge and list in lockstep.
    /// </summary>
    [ObservableProperty]
    public partial int UnreadBadgeCount { get; set; }

    public GlobalAppStatusService GlobalStatus => _globalStatus;

    public NotificationCenterViewModel(
        INotificationDispatcher notificationDispatcher,
        GlobalAppStatusService globalStatus,
        IProjectRepository? projectRepository = null,
        SourceFeedStore? feedStore = null)
    {
        _notificationDispatcher = notificationDispatcher;
        _globalStatus = globalStatus;
        _projectRepository = projectRepository;
        _feedStore = feedStore;
        Subscribe();
        RefreshBadge();
    }

    private void Subscribe()
    {
        _notificationDispatcher.HistoryChanged += OnHistoryChanged;
        if (_statusPropertyChangedHandler is null)
        {
            _statusPropertyChangedHandler = (_, e) =>
            {
                // The flyout is live UI: re-scope rows when the morph changes the projected source.
                if (e.PropertyName is null or "" or nameof(GlobalAppStatusService.ActiveSource))
                {
                    MainThread.BeginInvokeOnMainThread(RefreshForCurrentVisibility);
                }
            };
            _globalStatus.PropertyChanged += _statusPropertyChangedHandler;
        }
    }

    private void Unsubscribe()
    {
        _notificationDispatcher.HistoryChanged -= OnHistoryChanged;
        if (_statusPropertyChangedHandler is not null)
        {
            _globalStatus.PropertyChanged -= _statusPropertyChangedHandler;
        }
    }

    /// <summary>
    /// Re-subscribes a previously <see cref="Dispose"/>d instance — pages that dispose the VM on
    /// disappear and re-resolve/reuse it on the next visit need the singleton event handlers back.
    /// </summary>
    public void Resume()
    {
        if (_disposed)
        {
            _disposed = false;
            Subscribe();
        }
    }

    /// <summary>
    /// Host hook: while the flyout is closed only the badge is kept current; the row collection is
    /// rebuilt when it is actually opened (the CollectionView is still in the visual tree when
    /// hidden, so repopulating it on every background notification churned native row objects).
    /// </summary>
    public void SetInboxOpen(PlainBool isOpen)
    {
        _isInboxOpen = isOpen;
        if (_isInboxOpen.Value)
        {
            RefreshFromHistory();
        }
        else
        {
            RefreshBadge();
        }
    }

    private void RefreshForCurrentVisibility()
    {
        if (_isInboxOpen.Value)
        {
            RefreshFromHistory();
        }
        else
        {
            RefreshBadge();
        }
    }

    private void OnHistoryChanged()
    {
        // HistoryChanged is raised off the grouper's flush path (a background timer callback
        // or a poll-cycle continuation), never guaranteed to be the UI thread.
        // NOTE: the unread badge itself is now incremented once, from the singleton
        // `NotificationDispatcher.HandleFlush` - not here. This view-model is `AddTransient`, so a
        // new instance (and a new subscription to `HistoryChanged`) is created every time the
        // flyout/window is recreated; incrementing a shared counter from here meant every leaked
        // instance counted the same flush again, inflating the badge far past +1 per new project.
        MainThread.BeginInvokeOnMainThread(RefreshForCurrentVisibility);
    }

    /// <summary>Badge only — no row collection churn while the flyout is closed.</summary>
    private void RefreshBadge()
    {
        var active = _globalStatus.ActiveSource;
        UnreadBadgeCount = _notificationDispatcher.RecentHistory
            .Count(project => project.Source == active && project.IsUnread.Value);
    }

    private void RefreshFromHistory()
    {
        // v3 §6: the inbox is scoped to the ACTIVE source (the same live projection the rail
        // morph drives) — a mostaql inbox never mixes in nafezly discoveries. History itself
        // keeps every source's rows, so switching back shows them again untouched.
        var active = _globalStatus.ActiveSource;
        var existingById = new Dictionary<SourceProjectId, NotificationItemViewModel>();
        foreach (var existing in RecentNotifications)
        {
            existingById[new SourceProjectId(existing.Source, existing.Project.ProjectId)] = existing;
        }

        var desired = new List<NotificationItemViewModel>();
        foreach (var project in _notificationDispatcher.RecentHistory)
        {
            if (project.Source != active)
            {
                continue;
            }

            var key = new SourceProjectId(project.Source, project.ProjectId);
            if (existingById.TryGetValue(key, out var item))
            {
                item.Project = project;
                item.NotifyReadStateChanged();
                desired.Add(item);
            }
            else
            {
                desired.Add(new NotificationItemViewModel(project));
            }
        }

        KeyedCollectionSync.Sync(RecentNotifications, desired);
        UnreadBadgeCount = RecentNotifications.Count(item => item.IsUnread);

        // Cold-restart hydration: when the in-memory history has NO rows for the active source
        // (fresh process — history is memory-only), pull its recent unread projects from SQLite
        // once. The dispatcher's HistoryChanged re-enters RefreshFromHistory when rows land.
        if (RecentNotifications.Count == 0)
        {
            _ = _notificationDispatcher.HydrateForSourceAsync(active);
        }
    }

    /// <summary>
    /// Source-scoped mark-all: flips only the ACTIVE source's history rows and persists the same
    /// scope to SQLite (<see cref="IProjectRepository.MarkAllAsReadAsync"/>) + the feed store, so
    /// read state survives restarts and never touches the other platform's unread rows.
    /// </summary>
    public async Task MarkAllAsSeenAsync()
    {
        var active = _globalStatus.ActiveSource;

        _notificationDispatcher.MarkHistoryAsRead(active);

        if (_projectRepository is not null)
        {
            var markAll = await _projectRepository.MarkAllAsReadAsync(active, CancellationToken.None).ConfigureAwait(false);
            if (!markAll.IsOk.Value)
            {
                MostaqlK.Services.Diagnostics.InteractionLogger.Failure(PlainString.From("NotificationCenterViewModel.MarkAllAsSeen"), markAll.Error);
            }
        }

        if (_feedStore is not null)
        {
            await _feedStore.RefreshAsync(active, cancellationToken: CancellationToken.None).ConfigureAwait(false);
        }

        await MainThread.InvokeOnMainThreadAsync(RefreshFromHistory).ConfigureAwait(false);
    }

    /// <summary>Unsubscribes from the singleton dispatcher and status service so this transient instance can be collected
    /// without leaving dangling <see cref="INotificationDispatcher.HistoryChanged"/> or <see cref="GlobalAppStatusService.PropertyChanged"/> handlers behind.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Unsubscribe();
    }

    [RelayCommand]
    public async Task OpenProjectAsync(NotificationItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        await MainThread.InvokeOnMainThreadAsync(() =>
            AppRoutes.NavigateAsync(AppRoutes.ProjectDetails(item.Source, item.Project.ProjectId))).ConfigureAwait(false);
    }
}
