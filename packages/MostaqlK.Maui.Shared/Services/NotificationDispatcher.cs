using MostaqlK.Core;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <inheritdoc cref="INotificationDispatcher"/>
public sealed class NotificationDispatcher : INotificationDispatcher, IDisposable
{
    /// <summary>Per-source history bound: high-volume activity on one platform never evicts another's rows.</summary>
    private const int MaxHistoryPerSource = 25;

    private readonly INotificationSender _toastSender;
    private readonly NotificationGrouper _grouper;
    private readonly GlobalAppStatusService _globalStatus;
    private readonly ISettingsRepository _settings;
    private readonly PlatformEnablement _enablement;
    private readonly IProjectRepository? _projectRepository;
    private readonly Action<Action> _marshal;
    private readonly IDisposable? _enablementSubscription;
    private readonly IDisposable? _policySubscription;
    private readonly Lock _historyGate = new();
    private readonly Lock _hydrateGate = new();
    private readonly List<ProjectSummary> _history = [];
    private readonly HashSet<SourceId> _hydratedSources = [];

    /// <summary>
    /// Bounded (last <see cref="MaxHistoryPerSource"/> PER SOURCE) in-memory history of dispatched
    /// notifications, newest first. Backs <c>NotificationCenterViewModel</c>'s recent-notifications
    /// flyout. Hydrated from SQLite on first inbox open per source (cold restart), then kept live
    /// by <see cref="NotifyNewProjectsAsync"/>.
    /// </summary>
    public IReadOnlyList<ProjectSummary> RecentHistory
    {
        get
        {
            lock (_historyGate)
            {
                return _history.ToList();
            }
        }
    }

    /// <summary>Raised after a batch is added to <see cref="RecentHistory"/>, so the UI can refresh.</summary>
    public event Action? HistoryChanged;

    public NotificationDispatcher(
        INotificationSender toastSender,
        NotificationGrouper grouper,
        GlobalAppStatusService globalStatus,
        ISettingsRepository settings,
        PlatformEnablement enablement,
        IAuthorityBus? authorityBus = null,
        IProjectRepository? projectRepository = null,
        Action<Action>? marshal = null)
    {
        _toastSender = toastSender;
        _grouper = grouper;
        _globalStatus = globalStatus;
        _settings = settings;
        _enablement = enablement;
        _projectRepository = projectRepository;
        _marshal = marshal ?? (static action => action());
        _grouper.OnFlush += HandleFlush;

        if (authorityBus is not null)
        {
            _enablementSubscription = authorityBus.Subscribe<SourceEnablementChanged>(OnSourceEnablementChanged);
            _policySubscription = authorityBus.Subscribe<NotificationPolicyChanged>(OnNotificationPolicyChanged);
        }
    }

    private void OnSourceEnablementChanged(AuthorityEnvelope<SourceEnablementChanged> envelope)
    {
        InteractionLogger.Mark(PlainString.From("NotificationDispatcher.AuthorityEnablement"), PlainString.From("A"), new
        {
            sequence = envelope.Sequence.Value,
            source = envelope.Signal.Source.ToString(),
            enabled = envelope.Signal.IsEnabled.Value,
        });

        // A disabled platform must not flush toasts it buffered before the switch flipped.
        if (!envelope.Signal.IsEnabled.Value)
        {
            _grouper.PurgeSource(envelope.Signal.Source);
        }
    }

    private void OnNotificationPolicyChanged(AuthorityEnvelope<NotificationPolicyChanged> envelope)
    {
        InteractionLogger.Mark(PlainString.From("NotificationDispatcher.AuthorityPolicy"), PlainString.From("A"), new
        {
            sequence = envelope.Sequence.Value,
            source = envelope.Signal.Source?.ToString() ?? "global",
            muted = envelope.Signal.IsMuted.Value,
        });

        // Same purge for the per-platform "تنبيهات هذه المنصة" mute — pending items for a
        // just-muted source (or every source on a global mute) must not fire later.
        if (envelope.Signal.IsMuted.Value)
        {
            if (envelope.Signal.Source is { } mutedSource)
            {
                _grouper.PurgeSource(mutedSource);
            }
            else
            {
                _grouper.PurgeAll();
            }
        }
    }

    /// <summary>Disposes authority bus and grouper subscriptions created by this dispatcher.</summary>
    public void Dispose()
    {
        _grouper.OnFlush -= HandleFlush;
        _enablementSubscription?.Dispose();
        _policySubscription?.Dispose();
    }

    public Task<Result<PlainBool>> NotifyNewProjectsAsync(IReadOnlyList<ProjectSummary> projects, CancellationToken cancellationToken = default)
    {
        // Each project is fed into the grouper, which owns the timing/count thresholds and the
        // single-item bypass rule (system-components.md #12): whatever batch size it ends up
        // flushing with is what `WindowsToastSender` renders as either an individual or grouped
        // toast. Delivery itself happens asynchronously off `OnFlush`, so this always succeeds
        // as far as the caller is concerned — actual toast failures are reported/logged from
        // `HandleFlush`.
        // "تنبيهات هذه المنصة" is enforced HERE. The row existed and persisted since the multi-source
        // work, but nothing ever read it — flipping it off changed a number on disk while every toast
        // still arrived. Two independent authorities are asked, never merged: that per-platform
        // toggle, and the platform being switched off at all (a disabled platform emits nothing
        // whatever its toggle says). Both gate the TOAST BUFFER ONLY: the unread badge and the flyout
        // history below keep counting, because silencing a platform's popups must not hide its projects.
        var mutedSources = projects
            .Select(project => project.Source)
            .Distinct()
            .Where(source => _settings.IsMuted(source).Value || !_enablement.IsEnabled(source).Value)
            .ToList();

        foreach (var project in projects)
        {
            if (mutedSources.Contains(project.Source))
            {
                continue;
            }

            _grouper.Add(project);
        }

        if (mutedSources.Count > 0)
        {
            InteractionLogger.Mark(PlainString.From("NotificationDispatcher.NotifyNewProjectsAsync"), PlainString.From("B"), new
            {
                Reason = "platform-notifications-muted",
                Muted = string.Join(",", mutedSources.Select(source => source.ToString())),
                Count = projects.Count
            });
        }

        // FIX (unread badge desync - e.g. mark-all-as-read resets it to 0, then a single new
        // project arrives but the badge jumps straight to 9): the badge used to be incremented
        // from HandleFlush, which only fires whenever the toast grouper decides to flush. The
        // default grouping mode (EndOfMinute, always enabled per SettingsViewModel.LoadFromPreferences
        // -> ApplyGroupingSettings) buffers every project that becomes unread over the course of a
        // whole minute before flushing them together. If the user marks everything as read before
        // that buffer flushes, the still-pending items were never counted toward the badge - so
        // when the timer eventually fires (possibly together with a brand-new project), the badge
        // jumps by the entire stale batch instead of by just the new item. A project becomes
        // unread the instant it's enriched, so the badge must count it right here, immediately,
        // independent of whenever its toast happens to be batched/shown.
        //
        // The flyout's history is written in the SAME place, for the same reason: it used to be
        // appended only on the grouper's flush, so opening the bell during the EndOfMinute window
        // showed a non-zero badge over an EMPTY recent list (the exact reported "empty dropdown").
        if (projects.Count > 0)
        {
            lock (_historyGate)
            {
                // Newest first; the per-source cap keeps one busy platform from evicting another's rows.
                _history.InsertRange(0, projects);
                EnforcePerSourceCap();
            }

            _globalStatus.IncrementUnreadNotificationCount(PositiveInt.From(PlainInt.From(projects.Count)));
            RaiseHistoryChanged();
        }

        return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
    }

    private void HandleFlush(IReadOnlyList<ProjectSummary> batch)
    {
        InteractionLogger.Mark(PlainString.From("NotificationDispatcher.HandleFlush"), PlainString.From("A"), new { Count = batch.Count });

        // History + unread badge are written by NotifyNewProjectsAsync the instant a project
        // becomes unread (see the FIX comment there); this handler owns toast delivery only.
        // Writing them here as well would double-count every flushed project.

        // Fire-and-forget: the flush originates from either a background timer callback or the
        // synchronous Add() call above, neither of which can usefully await the toast delivery.
        // WindowsToastSender already logs both success and (crucially) failure via
        // InteractionLogger, but the outcome is checked here too so a failed send is never
        // silently invisible even if that internal logging were ever bypassed.
        //
        // The call itself is guarded because `SendAsync` is synchronous up to the point it
        // returns a Task: a WinRT failure (0x80004002 from the toast interop on some desktop
        // layouts) throws on THIS thread, before any continuation can observe it, and an
        // unobserved throw on the UI thread is a process death. Notifications are a nice-to-have;
        // they must never be able to take the app down.
        try
        {
            _ = _toastSender.SendAsync(batch).ContinueWith(task =>
            {
                if (task.IsCompletedSuccessfully && task.Result.IsError.Value)
                {
                    // No null-conditional here: `Result.Error` throws rather than returning null, so
                    // `?.` would not protect anything — it would only hide the fact that the guard
                    // above is what makes this access safe.
                    InteractionLogger.Mark(PlainString.From("NotificationDispatcher.HandleFlush"), PlainString.From("B"), new { Reason = "toast-send-failed", Error = task.Result.Error.ToString() });
                }
                else if (task.IsFaulted)
                {
                    InteractionLogger.Fault(PlainString.From("NotificationDispatcher.HandleFlush"), task.Exception ?? new Exception("Unknown toast send failure"));
                }
            }, TaskScheduler.Default);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("NotificationDispatcher.HandleFlush"), ex);
        }
    }

    /// <summary>Drops the oldest rows of any source that exceeds <see cref="MaxHistoryPerSource"/>. Caller holds <c>_historyGate</c>.</summary>
    private void EnforcePerSourceCap()
    {
        var counts = new Dictionary<SourceId, int>();
        for (var i = 0; i < _history.Count;)
        {
            var source = _history[i].Source;
            var seen = counts.TryGetValue(source, out var count) ? count + 1 : 1;
            counts[source] = seen;
            if (seen > MaxHistoryPerSource)
            {
                _history.RemoveAt(i);
            }
            else
            {
                i++;
            }
        }
    }

    private void RaiseHistoryChanged()
    {
        try
        {
            _marshal(() =>
            {
                var handler = HistoryChanged;
                if (handler is null)
                {
                    return;
                }

                foreach (var subscriber in handler.GetInvocationList())
                {
                    try
                    {
                        ((Action)subscriber)();
                    }
                    catch (Exception ex)
                    {
                        InteractionLogger.Fault(PlainString.From("NotificationDispatcher.HistoryChanged"), ex);
                    }
                }
            });
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("NotificationDispatcher.HistoryChanged.Marshal"), ex);
        }
    }

    /// <inheritdoc cref="INotificationDispatcher.MarkHistoryAsRead()"/>
    public void MarkHistoryAsRead()
    {
        var unreadRemoved = 0;
        lock (_historyGate)
        {
            foreach (var project in _history)
            {
                if (project.IsUnread.Value)
                {
                    project.IsUnread = PlainBool.False;
                    unreadRemoved++;
                }
            }
        }

        if (unreadRemoved > 0)
        {
            _globalStatus.DecrementUnreadNotificationCount(PositiveInt.From(PlainInt.From(unreadRemoved)));
        }

        RaiseHistoryChanged();
    }

    /// <inheritdoc cref="INotificationDispatcher.MarkHistoryAsRead(SourceId)"/>
    public void MarkHistoryAsRead(SourceId source)
    {
        var unreadRemoved = 0;
        lock (_historyGate)
        {
            foreach (var project in _history)
            {
                if (project.Source == source && project.IsUnread.Value)
                {
                    project.IsUnread = PlainBool.False;
                    unreadRemoved++;
                }
            }
        }

        if (unreadRemoved > 0)
        {
            _globalStatus.DecrementUnreadNotificationCount(PositiveInt.From(PlainInt.From(unreadRemoved)));
        }

        RaiseHistoryChanged();
    }

    /// <inheritdoc cref="INotificationDispatcher.MarkItemAsRead"/>
    public void MarkItemAsRead(SourceProjectId projectId)
    {
        var changed = false;
        lock (_historyGate)
        {
            foreach (var project in _history)
            {
                if (project.Source == projectId.Source && project.ProjectId == projectId.ProjectId && project.IsUnread.Value)
                {
                    project.IsUnread = PlainBool.False;
                    changed = true;
                }
            }
        }

        if (changed)
        {
            _globalStatus.DecrementUnreadNotificationCount(PositiveInt.From(PlainInt.From(1)));
            RaiseHistoryChanged();
        }
    }

    /// <inheritdoc cref="INotificationDispatcher.SyncProjectReadState"/>
    public void SyncProjectReadState(SourceProjectId projectId, PlainBool isUnread)
    {
        var delta = 0;
        var changed = false;
        lock (_historyGate)
        {
            foreach (var project in _history)
            {
                if (project.Source == projectId.Source
                    && project.ProjectId == projectId.ProjectId
                    && project.IsUnread.Value != isUnread.Value)
                {
                    project.IsUnread = isUnread;
                    delta += isUnread.Value ? 1 : -1;
                    changed = true;
                }
            }
        }

        if (delta > 0)
        {
            _globalStatus.IncrementUnreadNotificationCount(PositiveInt.From(PlainInt.From(delta)));
        }
        else if (delta < 0)
        {
            _globalStatus.DecrementUnreadNotificationCount(PositiveInt.From(PlainInt.From(-delta)));
        }

        if (changed)
        {
            RaiseHistoryChanged();
        }
    }

    /// <inheritdoc cref="INotificationDispatcher.UpdateProjectSummary"/>
    public void UpdateProjectSummary(ProjectSummary updated)
    {
        if (UpdateSummaryInLock(updated))
        {
            RaiseHistoryChanged();
        }
    }

    /// <summary>
    /// Batched summary refresh: updates all matching history rows under one lock and raises
    /// <see cref="HistoryChanged"/> at most once if any display-relevant field actually changed.
    /// </summary>
    public void UpdateProjectSummaries(IReadOnlyList<ProjectSummary> updates)
    {
        if (updates.Count == 0)
        {
            return;
        }

        var changed = false;
        lock (_historyGate)
        {
            foreach (var updated in updates)
            {
                if (UpdateSummaryLocked(updated))
                {
                    changed = true;
                }
            }
        }

        if (changed)
        {
            RaiseHistoryChanged();
        }
    }

    private bool UpdateSummaryInLock(ProjectSummary updated)
    {
        lock (_historyGate)
        {
            return UpdateSummaryLocked(updated);
        }
    }

    private bool UpdateSummaryLocked(ProjectSummary updated)
    {
        var changed = false;
        for (var i = 0; i < _history.Count; i++)
        {
            var row = _history[i];
            if (row.Source != updated.Source || row.ProjectId != updated.ProjectId)
            {
                continue;
            }

            if (HasSummaryDelta(row, updated))
            {
                _history[i] = updated;
                changed = true;
            }
        }

        return changed;
    }

    private static bool HasSummaryDelta(ProjectSummary current, ProjectSummary next) =>
        current.IsUnread.Value != next.IsUnread.Value
        || current.EnrichmentStatus != next.EnrichmentStatus
        || !string.Equals(current.Title.Primitive.Value, next.Title.Primitive.Value, StringComparison.Ordinal)
        || !string.Equals(current.Budget?.Primitive.Value, next.Budget?.Primitive.Value, StringComparison.Ordinal)
        || !string.Equals(current.SkillsText.Value, next.SkillsText.Value, StringComparison.Ordinal)
        || !string.Equals(current.Description.Value, next.Description.Value, StringComparison.Ordinal)
        || !string.Equals(current.ProposalCountText.Value, next.ProposalCountText.Value, StringComparison.Ordinal)
        || !string.Equals(current.PublishTimeText.Value, next.PublishTimeText.Value, StringComparison.Ordinal);

    /// <inheritdoc cref="INotificationDispatcher.HydrateForSourceAsync"/>
    public async Task HydrateForSourceAsync(SourceId source, PlainBool force = default, CancellationToken cancellationToken = default)
    {
        if (_projectRepository is null)
        {
            return;
        }

        if (!force.Value)
        {
            lock (_hydrateGate)
            {
                if (!_hydratedSources.Add(source))
                {
                    return;
                }
            }
        }

        var result = await _projectRepository.GetRecentAsync(
            source,
            PositiveInt.From(PlainInt.From(MaxHistoryPerSource)),
            cancellationToken).ConfigureAwait(false);
        if (!result.IsOk.Value)
        {
            lock (_hydrateGate)
            {
                _hydratedSources.Remove(source);
            }
            return;
        }

        var unread = result.Value.Where(project => project.IsUnread.Value).ToList();
        if (unread.Count == 0)
        {
            return;
        }

        var added = false;
        lock (_historyGate)
        {
            var known = _history.Select(project => (project.Source, project.ProjectId)).ToHashSet();
            var fresh = unread.Where(project => known.Add((project.Source, project.ProjectId))).ToList();
            if (fresh.Count > 0)
            {
                // Repo returns newest-first; keep that order at the head of the merged history.
                _history.InsertRange(0, fresh);
                EnforcePerSourceCap();
                added = true;
            }
        }

        if (added)
        {
            RaiseHistoryChanged();
        }
    }

    /// <inheritdoc cref="INotificationDispatcher.ClearHistory"/>
    public void ClearHistory()
    {
        lock (_historyGate)
        {
            _history.Clear();
        }

        _globalStatus.ResetUnreadNotificationCount();
        RaiseHistoryChanged();
    }
}
