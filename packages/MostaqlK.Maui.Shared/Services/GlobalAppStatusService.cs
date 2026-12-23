using System.ComponentModel;
using System.Runtime.CompilerServices;
using MostaqlK.Core.Sources;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// Singleton UI-facing status. Per-source pipeline telemetry lives in
/// <see cref="SourcePipelineStatus"/> instances owned by each <see cref="SourcePipeline"/>;
/// this service projects the ACTIVE source's instance (property-changed events and pipeline
/// events are re-raised verbatim, so every existing XAML binding and radar/dashboard
/// subscription resolves unchanged) and keeps the genuinely global state (the unread
/// notification badge) plus cross-source aggregates for the tray.
/// </summary>
public sealed class GlobalAppStatusService : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private readonly Dictionary<SourceId, SourcePipelineStatus> _statuses = new();
    private readonly Dictionary<SourcePipelineStatus, EventBridge> _bridges = new();
    private readonly Lock _gate = new();

    /// <summary>
    /// Before the orchestrator attaches the real pipelines, the projection targets a private
    /// detached instance so early-constructed consumers (transient VMs during startup) never
    /// null-ref; it simply shows zeros.
    /// </summary>
    private SourcePipelineStatus _active;
    private readonly Action<Action> _marshal;

    /// <summary>The source the projection (and therefore the visible UI) currently follows.</summary>
    public SourceId ActiveSource
    {
        get
        {
            lock (_gate)
            {
                return _active.Source;
            }
        }
    }

    /// <summary>
    /// <paramref name="marshal"/> is the UI-dispatch seam: device hosts inject the Application
    /// dispatcher marshal at DI registration, headless hosts (and any host that omits it) get the
    /// identity marshal so the service links and runs without MAUI.
    /// </summary>
    public GlobalAppStatusService(SourceRegistry registry, Action<Action>? marshal = null)
    {
        _active = new SourcePipelineStatus(SourceId.LegacyDefaultSource, registry);
        _marshal = marshal ?? (static action => action());
    }

    /// <summary>The projected source's status; use <see cref="StatusFor"/> for any other source.</summary>
    public SourcePipelineStatus Active => _active;

    public SourcePipelineStatus StatusFor(SourceId source)
    {
        lock (_gate)
        {
            return _statuses.TryGetValue(source, out var status)
                ? status
                : throw new KeyNotFoundException($"No pipeline status for source '{source}'.");
        }
    }

    public IReadOnlyCollection<SourcePipelineStatus> All
    {
        get
        {
            lock (_gate)
            {
                return _statuses.Values.ToList();
            }
        }
    }

    /// <summary>Called once by <see cref="SourcePipelineOrchestrator"/> while it builds the pipelines.</summary>
    public void Attach(IEnumerable<SourcePipelineStatus> statuses, SourceId activeSource)
    {
        lock (_gate)
        {
            foreach (var status in statuses)
            {
                _statuses[status.Source] = status;
            }

            if (!_statuses.TryGetValue(activeSource, out var active))
            {
                throw new KeyNotFoundException($"Active source '{activeSource}' has no pipeline status.");
            }

            SwitchProjection(active);
        }
    }

    /// <summary>
    /// Switches which source the UI projection follows (the v3 rail will call this). Only the
    /// active source's events are bridged, so a background source can never paint this source's
    /// radar.
    /// </summary>
    public void SetActiveProjection(SourceId source)
    {
        lock (_gate)
        {
            if (_statuses.TryGetValue(source, out var next) && !ReferenceEquals(next, _active))
            {
                SwitchProjection(next);
            }
        }
    }

    private void SwitchProjection(SourcePipelineStatus next)
    {
        _active.PropertyChanged -= OnActivePropertyChanged;
        if (_bridges.Remove(_active, out var oldBridge))
        {
            oldBridge.Detach();
        }

        _active = next;
        _active.PropertyChanged += OnActivePropertyChanged;
        _bridges[_active] = new EventBridge(this, _active);
        // Empty property name = "everything changed", so all bindings re-read from the new target.
        OnPropertyChanged(new PropertyChangedEventArgs(string.Empty));
    }

    // --- Cross-source aggregates (tray) ---

    /// <summary>Any source scanning right now.</summary>
    public PlainBool AnyScanning
    {
        get
        {
            lock (_gate)
            {
                return _statuses.Count == 0
                    ? _active.IsScanning
                    : PlainBool.From(_statuses.Values.Any(s => s.IsScanning.Value));
            }
        }
    }

    /// <summary>Any source whose last scan attempt failed.</summary>
    public PlainBool AnyScanFailed
    {
        get
        {
            lock (_gate)
            {
                return _statuses.Count == 0
                    ? _active.LastScanFailed
                    : PlainBool.From(_statuses.Values.Any(s => s.LastScanFailed.Value));
            }
        }
    }

    /// <summary>
    /// Same dispatcher-marshalling + teardown guard as <see cref="SourcePipelineStatus"/>,
    /// because re-raised notifications arrive on the pipeline's background threads too.
    /// </summary>
    private void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        // Dispatcher teardown (WinUI fast-fail 0xC000027B on window close) is guarded inside the
        // injected marshal — device hosts wrap dispatch in try/catch + InteractionLogger.Fault;
        // headless hosts get the identity marshal which cannot throw interop.
        _marshal(() => PropertyChanged?.Invoke(this, e));
    }

    private void OnActivePropertyChanged(object? sender, PropertyChangedEventArgs e)
        => OnPropertyChanged(e);

    private bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(new PropertyChangedEventArgs(propertyName));
        return true;
    }

    // --- Global state (not per source) ---

    private NonNegativeInt _unreadNotificationCount = NonNegativeInt.Zero;

    public NonNegativeInt UnreadNotificationCount
    {
        get => _unreadNotificationCount;
        set
        {
            if (SetProperty(ref _unreadNotificationCount, value))
            {
                OnPropertyChanged(new PropertyChangedEventArgs(nameof(UnreadNotificationCountText)));
            }
        }
    }

    public NonEmptyString UnreadNotificationCountText =>
        NonEmptyString.From(PlainString.From(UnreadNotificationCount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    public void IncrementUnreadNotificationCount(PositiveInt? by = null)
    {
        var delta = by ?? PositiveInt.From(PlainInt.From(1));
        UnreadNotificationCount = NonNegativeInt.From(PlainInt.From(UnreadNotificationCount.Value + delta.Value));
    }

    public void ResetUnreadNotificationCount()
    {
        UnreadNotificationCount = NonNegativeInt.Zero;
    }

    /// <summary>
    /// Decrements the app-wide unread badge by <paramref name="by"/> (default 1), clamped at zero —
    /// the counterpart of <see cref="IncrementUnreadNotificationCount"/> for mark-read flows, so a
    /// single read item never drives the counter negative.
    /// </summary>
    public void DecrementUnreadNotificationCount(PositiveInt? by = null)
    {
        var delta = by ?? PositiveInt.From(PlainInt.From(1));
        var next = UnreadNotificationCount.Value - delta.Value;
        UnreadNotificationCount = NonNegativeInt.From(PlainInt.From(Math.Max(0, next)));
    }

    // --- Active-source projection (get/set pass through; notifications re-raised) ---

    public NonNegativeInt ProjectsAddedTodayCount
    {
        get => _active.ProjectsAddedTodayCount;
        set => _active.ProjectsAddedTodayCount = value;
    }

    public NonEmptyString ProjectsAddedTodayText => _active.ProjectsAddedTodayText;

    public UnitIntervalDouble DiscoveryProgress
    {
        get => _active.DiscoveryProgress;
        set => _active.DiscoveryProgress = value;
    }

    public UnitIntervalDouble QueuePressure
    {
        get => _active.QueuePressure;
        set => _active.QueuePressure = value;
    }

    public UnitIntervalDouble EnrichmentActivity
    {
        get => _active.EnrichmentActivity;
        set => _active.EnrichmentActivity = value;
    }

    public WorkerState[] WorkerStates => _active.WorkerStates;

    public WorkerTelemetry[] Workers => _active.Workers;

    public PositiveInt QueueCapacity
    {
        get => _active.QueueCapacity;
        set => _active.QueueCapacity = value;
    }

    public NonNegativeInt QueueCount => _active.QueueCount;

    public NonNegativeInt ProjectsDiscoveredCount => _active.ProjectsDiscoveredCount;

    public UtcTimestamp? LastScanCompletedAt => _active.LastScanCompletedAt;

    public PollIntervalSeconds ScanIntervalSeconds => _active.ScanIntervalSeconds;

    public PlainBool IsScanning => _active.IsScanning;

    public UtcTimestamp? LastScanAttemptedAt => _active.LastScanAttemptedAt;

    public NonNegativeInt ScanAttemptCount => _active.ScanAttemptCount;

    public NonNegativeInt LastScanSeenCount => _active.LastScanSeenCount;

    public NonNegativeInt LastScanNewCount => _active.LastScanNewCount;

    public PlainBool LastScanFailed => _active.LastScanFailed;

    public NonEmptyString ConnectionText => _active.ConnectionText;

    public PlainBool IsConnectionHealthy => _active.IsConnectionHealthy;

    public NonEmptyString? LastScanErrorCode => _active.LastScanErrorCode;

    public NonEmptyString? LastScanErrorMessage => _active.LastScanErrorMessage;

    public NonEmptyString? LastScanFixMessage => _active.LastScanFixMessage;

    public NonNegativeDouble OldestQueuedItemSeconds => _active.OldestQueuedItemSeconds;

    public NonNegativeDouble AverageQueueWaitSeconds => _active.AverageQueueWaitSeconds;

    public PlainBool IsSnapshotActive => _active.IsSnapshotActive;

    // The pipeline components write their own SourcePipelineStatus now; these remain for any
    // non-pipeline caller and forward to the active source.

    public void NotifyScanFailed(Core.DomainError error) => _active.NotifyScanFailed(error);

    public void NotifyScanSucceeded(NonNegativeInt seenCount, NonNegativeInt newCount) =>
        _active.NotifyScanSucceeded(seenCount, newCount);

    public void UpdateWorkerState(NonNegativeInt index, WorkerState state) =>
        _active.UpdateWorkerState(index, state);

    public void NotifyProjectDiscovered(SourceProjectId projectId, PlainString? title = null) =>
        _active.NotifyProjectDiscovered(projectId, title);

    public void NotifyProjectAssignedToWorker(NonNegativeInt workerIndex, SourceProjectId projectId, PlainString? title = null) =>
        _active.NotifyProjectAssignedToWorker(workerIndex, projectId, title);

    public void UpdateWorkerProjectTitle(NonNegativeInt workerIndex, SourceProjectId projectId, NonEmptyString title) =>
        _active.UpdateWorkerProjectTitle(workerIndex, projectId, title);

    public void NotifyProjectRemovedFromQueue(SourceProjectId projectId) => _active.NotifyProjectRemovedFromQueue(projectId);

    public void UpdateQueueCount(NonNegativeInt count) =>
        _active.UpdateQueueCount(count);

    public PlainString TitleOf(InternalProjectId projectId) =>
        _active.TitleOf(projectId);

    public void IncrementProjectsAddedToday() => _active.IncrementProjectsAddedToday();

    public void SetProjectsAddedToday(NonNegativeInt count) =>
        _active.SetProjectsAddedToday(count);

    /// <summary>
    /// Event pass-through: radar/dashboard components subscribe here and receive the active
    /// source's events only; the bridge re-attaches whenever the projection target changes.
    /// </summary>
    public event Action<NonNegativeInt, WorkerState>? WorkerStateChanged;

    public event Action<InternalProjectId, PlainString>? ProjectDiscovered;

    public event Action<NonNegativeInt, InternalProjectId, PlainString>? ProjectAssignedToWorker;

    public event Action<InternalProjectId>? ProjectRemovedFromQueue;

    private sealed class EventBridge
    {
        private readonly GlobalAppStatusService _owner;
        private readonly SourcePipelineStatus _status;

        public EventBridge(GlobalAppStatusService owner, SourcePipelineStatus status)
        {
            _owner = owner;
            _status = status;
            status.WorkerStateChanged += OnWorkerStateChanged;
            status.ProjectDiscovered += OnProjectDiscovered;
            status.ProjectAssignedToWorker += OnProjectAssignedToWorker;
            status.ProjectRemovedFromQueue += OnProjectRemovedFromQueue;
        }

        public void Detach()
        {
            _status.WorkerStateChanged -= OnWorkerStateChanged;
            _status.ProjectDiscovered -= OnProjectDiscovered;
            _status.ProjectAssignedToWorker -= OnProjectAssignedToWorker;
            _status.ProjectRemovedFromQueue -= OnProjectRemovedFromQueue;
        }

        private void OnWorkerStateChanged(NonNegativeInt index, WorkerState state) =>
            _owner.WorkerStateChanged?.Invoke(index, state);

        private void OnProjectDiscovered(InternalProjectId id, PlainString title) =>
            _owner.ProjectDiscovered?.Invoke(id, title);

        private void OnProjectAssignedToWorker(NonNegativeInt workerIndex, InternalProjectId id, PlainString title) =>
            _owner.ProjectAssignedToWorker?.Invoke(workerIndex, id, title);

        private void OnProjectRemovedFromQueue(InternalProjectId id) =>
            _owner.ProjectRemovedFromQueue?.Invoke(id);
    }
}
