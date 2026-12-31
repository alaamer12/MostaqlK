using System.ComponentModel;
using System.Runtime.CompilerServices;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline;

/// <summary>
/// Per-source pipeline telemetry: the radar/queue/worker/scan-outcome state one
/// <see cref="MostaqlK.Services.Pipeline.SourcePipeline"/> writes while it runs. Every pipeline
/// component (PollService, WorkerPool, EnrichmentWorker) writes its own source's instance, so a
/// second source never contaminates this source's visuals, and vice versa.
/// <see cref="GlobalAppStatusService"/> projects the active source's instance onto the UI.
/// </summary>
public sealed class SourcePipelineStatus : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>The source these metrics belong to.</summary>
    public SourceId Source { get; }

    /// <summary>
    /// Radar/worker tokens are the DB's globally-unique internal row ids
    /// (descriptor band + site id), so two sources' projects never alias each other
    /// in the pipeline visuals. Callers pass <see cref="SourceProjectId"/>; the
    /// conversion happens here, once.
    /// </summary>
    private readonly SourceRegistry _registry;
    private readonly Action<Action>? _marshal;
    private readonly TimeProvider _clock;

    public SourcePipelineStatus(SourceId source, SourceRegistry registry, Action<Action>? marshal = null, TimeProvider? clock = null)
    {
        Source = source;
        _registry = registry;
        _marshal = marshal;
        _clock = clock ?? TimeProvider.System;
    }

    private InternalProjectId Token(SourceProjectId key) => _registry.ToInternalProjectId(key);

    /// <summary>
    /// Every property here is written from the pipeline's own background loops (<c>PollService</c>,
    /// <c>EnrichmentWorker</c>), while the bindings that read them live in the footer and the pipeline
    /// dashboard. Raising <c>PropertyChanged</c> off the UI thread is a real crash risk on WinUI, so
    /// the notification is marshalled once, centrally, rather than at every call site.
    /// </summary>
    private void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        // FIX (fast-fail crash on window close, exit code -1073741189 / 0xC000027B): the pipeline's
        // background loops (PollService/EnrichmentWorker) keep raising property changes for a short
        // window after the user closes the app. By then WinUI has already torn down the native
        // DispatcherQueue, so `dispatcher.Dispatch` (and even `IsDispatchRequired`) can throw a WinRT
        // interop exception on a thread-pool thread that the runtime cannot recover from, which
        // Windows reports as a stack-buffer-overrun fast-fail rather than a normal .NET exception.
        // Swallowing it here keeps shutdown graceful instead of hard-crashing the process.
        try
        {
            if (_marshal is null)
            {
                PropertyChanged?.Invoke(this, e);
                return;
            }

            _marshal(() => PropertyChanged?.Invoke(this, e));
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Fault(PlainString.From("SourcePipelineStatus.OnPropertyChanged.DispatchFailed"), ex);
        }
    }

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

    private NonNegativeInt _projectsAddedTodayCount = NonNegativeInt.Zero;

    public NonNegativeInt ProjectsAddedTodayCount
    {
        get => _projectsAddedTodayCount;
        set
        {
            if (SetProperty(ref _projectsAddedTodayCount, value))
            {
                OnPropertyChanged(new PropertyChangedEventArgs(nameof(ProjectsAddedTodayText)));
            }
        }
    }

    // --- Pipeline Radar Metrics ---

    private UnitIntervalDouble _discoveryProgress = UnitIntervalDouble.Zero;

    /// <summary>Discovery Tier (Outer Ring): 0 to 1.0 represents scan progress.</summary>
    public UnitIntervalDouble DiscoveryProgress
    {
        get => _discoveryProgress;
        set => SetProperty(ref _discoveryProgress, value);
    }

    private UnitIntervalDouble _queuePressure = UnitIntervalDouble.Zero;

    /// <summary>Queue Tier (Middle Ring): 0 to 1.0 represents backlog pressure.</summary>
    public UnitIntervalDouble QueuePressure
    {
        get => _queuePressure;
        set => SetProperty(ref _queuePressure, value);
    }

    private UnitIntervalDouble _enrichmentActivity = UnitIntervalDouble.Zero;

    /// <summary>Enrichment Tier (Inner Ring): Bitmask or float representing worker activity.</summary>
    public UnitIntervalDouble EnrichmentActivity
    {
        get => _enrichmentActivity;
        set => SetProperty(ref _enrichmentActivity, value);
    }

    private readonly Lock _workerSync = new();
    private WorkerState[] _workerStates = new WorkerState[3];
    private long[] _workerAssignmentTokens = new long[3];
    private WorkerTelemetry[] _workers =
    [
        new WorkerTelemetry(NonNegativeInt.From(PlainInt.From(0))),
        new WorkerTelemetry(NonNegativeInt.From(PlainInt.From(1))),
        new WorkerTelemetry(NonNegativeInt.From(PlainInt.From(2))),
    ];

    public PositiveInt ConfiguredWorkerCount { get; private set; } = PositiveInt.From(PlainInt.From(3));

    public WorkerState[] WorkerStates => _workerStates;

    public WorkerTelemetry[] Workers => _workers;

    public void EnsureWorkerCapacity(PositiveInt workerCount)
    {
        var count = Math.Clamp(workerCount.Value, 1, 16);
        lock (_workerSync)
        {
            ConfiguredWorkerCount = PositiveInt.From(PlainInt.From(count));
            if (count <= _workerStates.Length)
            {
                return;
            }

            Array.Resize(ref _workerStates, count);
            Array.Resize(ref _workerAssignmentTokens, count);
            Array.Resize(ref _workers, count);
            for (var i = 0; i < count; i++)
            {
                _workers[i] ??= new WorkerTelemetry(NonNegativeInt.From(PlainInt.From(i)));
            }
        }
    }

    private PositiveInt _queueCapacity = PositiveInt.From(PlainInt.From(50));

    /// <summary>Backlog capacity the queue ring/utilisation percentage is measured against.</summary>
    public PositiveInt QueueCapacity
    {
        get => _queueCapacity;
        set => SetProperty(ref _queueCapacity, value);
    }

    private NonNegativeInt _queueCount = NonNegativeInt.Zero;

    /// <summary>Number of project ids currently waiting in the discovery backlog.</summary>
    public NonNegativeInt QueueCount
    {
        get => _queueCount;
        set => SetProperty(ref _queueCount, value);
    }

    private NonNegativeInt _projectsDiscoveredCount = NonNegativeInt.Zero;

    /// <summary>Total projects discovered since the app started (radar discovery tooltip).</summary>
    public NonNegativeInt ProjectsDiscoveredCount
    {
        get => _projectsDiscoveredCount;
        set => SetProperty(ref _projectsDiscoveredCount, value);
    }

    private UtcTimestamp? _lastScanCompletedAt;

    /// <summary>When the last listing scan completed, used for "Last scan: 1.4s ago".</summary>
    public UtcTimestamp? LastScanCompletedAt
    {
        get => _lastScanCompletedAt;
        set => SetProperty(ref _lastScanCompletedAt, value);
    }

    private PollIntervalSeconds _scanIntervalSeconds = SourceCadence.DefaultPollIntervalSeconds;

    /// <summary>Configured poll interval, mirrored from <c>PollService.PollIntervalSeconds</c>.</summary>
    public PollIntervalSeconds ScanIntervalSeconds
    {
        get => _scanIntervalSeconds;
        set => SetProperty(ref _scanIntervalSeconds, value);
    }

    private PlainBool _isScanning = PlainBool.False;

    /// <summary>True while a listing scan is in flight (drives the radar's scanning segment).</summary>
    public PlainBool IsScanning
    {
        get => _isScanning;
        set => SetProperty(ref _isScanning, value);
    }

    // --- Scan outcome ---
    // A scan that fails, and a scan that succeeds but finds nothing new, used to look identical to
    // the user: both left every number at zero. Only `LastScanCompletedAt` moved, and only on
    // success, so a permanently failing endpoint was indistinguishable from "no new projects".
    // These properties make the outcome of the *attempt* visible.

    private UtcTimestamp? _lastScanAttemptedAt;

    /// <summary>When the last scan attempt started, successful or not.</summary>
    public UtcTimestamp? LastScanAttemptedAt
    {
        get => _lastScanAttemptedAt;
        set => SetProperty(ref _lastScanAttemptedAt, value);
    }

    private NonNegativeInt _scanAttemptCount = NonNegativeInt.Zero;

    /// <summary>Number of scan attempts since the app started.</summary>
    public NonNegativeInt ScanAttemptCount
    {
        get => _scanAttemptCount;
        set => SetProperty(ref _scanAttemptCount, value);
    }

    private NonNegativeInt _lastScanSeenCount = NonNegativeInt.Zero;

    /// <summary>Projects returned by the last successful listing fetch (new + already known).</summary>
    public NonNegativeInt LastScanSeenCount
    {
        get => _lastScanSeenCount;
        set => SetProperty(ref _lastScanSeenCount, value);
    }

    private NonNegativeInt _lastScanNewCount = NonNegativeInt.Zero;

    /// <summary>Genuinely new projects enqueued by the last successful scan.</summary>
    public NonNegativeInt LastScanNewCount
    {
        get => _lastScanNewCount;
        set => SetProperty(ref _lastScanNewCount, value);
    }

    private PlainBool _lastScanFailed = PlainBool.False;

    /// <summary>True when the most recent scan attempt failed; drives the panel's error line.</summary>
    public PlainBool LastScanFailed
    {
        get => _lastScanFailed;
        set
        {
            if (SetProperty(ref _lastScanFailed, value))
            {
                OnPropertyChanged(new PropertyChangedEventArgs(nameof(ConnectionText)));
                OnPropertyChanged(new PropertyChangedEventArgs(nameof(IsConnectionHealthy)));
            }
        }
    }

    private PlainBool _isPlatformDisabled = PlainBool.False;

    /// <summary>
    /// True while the user has this platform switched off in Settings. The footer needs its own word
    /// for this: "last scan 3 hours ago" next to a green dot reads like a slow poll, not like a switch,
    /// and a red one reads like a fault, which this is not.
    /// </summary>
    public PlainBool IsPlatformDisabled
    {
        get => _isPlatformDisabled;
        set
        {
            if (SetProperty(ref _isPlatformDisabled, value))
            {
                OnPropertyChanged(new PropertyChangedEventArgs(nameof(ConnectionText)));
            }
        }
    }

    /// <summary>
    /// Footer connection line. It used to be the hard-coded string "الاتصال: متصل" next to a
    /// permanently green dot, so the app cheerfully claimed to be connected while every single scan
    /// was being rejected.
    /// </summary>
    public NonEmptyString ConnectionText => NonEmptyString.From(PlainString.From(IsPlatformDisabled.Value
        ? "الاتصال: المنصة معطّلة"
        : LastScanFailed.Value ? "الاتصال: فشل الفحص" : "الاتصال: متصل"));

    /// <summary>Drives which of the two footer dots is shown (green vs red).</summary>
    public PlainBool IsConnectionHealthy => !LastScanFailed;

    private NonEmptyString? _lastScanErrorCode;

    /// <summary>The failing error's code (e.g. <c>HTTP.UNEXPECTED_STATUS</c>) for the log/diagnostics.</summary>
    public NonEmptyString? LastScanErrorCode
    {
        get => _lastScanErrorCode;
        set => SetProperty(ref _lastScanErrorCode, value);
    }

    private NonEmptyString? _lastScanErrorMessage;

    /// <summary>The user-facing half of the failing <see cref="Core.DomainError"/>.</summary>
    public NonEmptyString? LastScanErrorMessage
    {
        get => _lastScanErrorMessage;
        set => SetProperty(ref _lastScanErrorMessage, value);
    }

    private NonEmptyString? _lastScanFixMessage;

    /// <summary>The failing error's remediation hint, when it carries one.</summary>
    public NonEmptyString? LastScanFixMessage
    {
        get => _lastScanFixMessage;
        set => SetProperty(ref _lastScanFixMessage, value);
    }

    /// <summary>
    /// Publishes a failed scan attempt. Callers must also log through
    /// <c>InteractionLogger.Failure</c> - this is the on-screen half, not a replacement for the log.
    /// </summary>
    public void NotifyScanFailed(Core.DomainError error)
    {
        LastScanFailed = PlainBool.True;
        LastScanErrorCode = error.Code;
        LastScanErrorMessage = error.ExternalMessage;
        LastScanFixMessage = error.FixMessage;
    }

    /// <summary>Publishes a successful scan attempt, clearing any previous failure.</summary>
    public void NotifyScanSucceeded(NonNegativeInt seenCount, NonNegativeInt newCount)
    {
        LastScanFailed = PlainBool.False;
        LastScanErrorCode = null;
        LastScanErrorMessage = null;
        LastScanFixMessage = null;
        LastScanSeenCount = seenCount;
        LastScanNewCount = newCount;
        LastScanCompletedAt = UtcTimestamp.Now(_clock);
    }

    // Enqueue timestamps, so the queue tooltip can report the oldest item and the average wait.
    private readonly Dictionary<long, DateTimeOffset> _queueEnqueuedAt = new();
    private const int MaxTrackedQueuedItems = 1024;
    private readonly Lock _queueSync = new();

    /// <summary>
    /// Project id -> title, remembered from the discovery listing so every later pipeline stage can
    /// name a project semantically. Guarded by <c>_queueSync</c>.
    /// </summary>
    private readonly Dictionary<long, string> _projectTitles = new();
    private const int MaxRememberedTitles = 512;
    private double _waitSecondsTotal;
    private int _waitSamples;

    /// <summary>Age of the oldest item still waiting in the backlog, in seconds.</summary>
    public NonNegativeDouble OldestQueuedItemSeconds
    {
        get
        {
            lock (_queueSync)
            {
                if (_queueEnqueuedAt.Count == 0)
                {
                    return NonNegativeDouble.Zero;
                }

                var oldest = _queueEnqueuedAt.Values.Min();

                return NonNegativeDouble.From(PlainDouble.From(Math.Max(0, (_clock.GetUtcNow() - oldest).TotalSeconds)));
            }
        }
    }

    /// <summary>Rolling average time a project spent queued before a worker claimed it.</summary>
    public NonNegativeDouble AverageQueueWaitSeconds
    {
        get
        {
            lock (_queueSync)
            {
                return _waitSamples == 0
                    ? NonNegativeDouble.Zero
                    : NonNegativeDouble.From(PlainDouble.From(Math.Max(0, _waitSecondsTotal / _waitSamples)));
            }
        }
    }

    public event Action<NonNegativeInt, WorkerState>? WorkerStateChanged;

    public void UpdateWorkerState(NonNegativeInt index, WorkerState state)
    {
        if (index.Value >= _workerStates.Length) return;
        if (WorkerStates[index.Value] == state) return;

        WorkerStates[index.Value] = state;
        var worker = Workers[index.Value];
        worker.State = state;

        switch (state)
        {
            case WorkerState.Processing:
                worker.ProcessingStartedAt = UtcTimestamp.Now(_clock);
                break;

            case WorkerState.Completed:
                worker.CompletedCount = NonNegativeInt.From(PlainInt.From(worker.CompletedCount.Value + 1));
                worker.LastProcessingSeconds = worker.ElapsedSeconds;
                worker.ProcessingStartedAt = null;
                break;

            case WorkerState.Error:
                worker.ErrorCount = NonNegativeInt.From(PlainInt.From(worker.ErrorCount.Value + 1));
                worker.LastProcessingSeconds = worker.ElapsedSeconds;
                worker.ProcessingStartedAt = null;
                break;

            default:
                worker.ProcessingStartedAt = null;
                worker.CurrentProjectTitle = PlainString.Empty;
                worker.CurrentProjectId = null;
                break;
        }

        WorkerStateChanged?.Invoke(index, state);
    }

    /// <summary>Raised directly when a project finishes enrichment (success or failure), carrying its identity without worker-index correlation.</summary>
    public event Action<SourceProjectId, PlainBool>? ProjectEnrichmentFinished;

    public void NotifyProjectEnrichmentFinished(SourceProjectId projectId, PlainBool succeeded) =>
        ProjectEnrichmentFinished?.Invoke(projectId, succeeded);

    /// <summary>Returns the monotonic assignment token for the given worker slot.</summary>
    public NonNegativeLong CurrentWorkerAssignmentToken(NonNegativeInt workerIndex)
    {
        lock (_workerSync)
        {
            var raw = workerIndex.Value < _workerAssignmentTokens.Length
                ? _workerAssignmentTokens[workerIndex.Value]
                : 0L;
            return NonNegativeLong.From(PlainLong.From(raw));
        }
    }

    /// <summary>Resets a worker to <see cref="WorkerState.Idle"/> only if no newer project was assigned since <paramref name="expectedToken"/>.</summary>
    public void ResetWorkerToIdleIfTokenMatches(NonNegativeInt workerIndex, NonNegativeLong expectedToken)
    {
        lock (_workerSync)
        {
            if (workerIndex.Value >= _workerAssignmentTokens.Length
                || _workerAssignmentTokens[workerIndex.Value] != expectedToken.Value)
            {
                return;
            }
        }

        UpdateWorkerState(workerIndex, WorkerState.Idle);
    }

    /// <summary>Raised when a brand new project id enters the pipeline (discovery -> backlog).</summary>
    public event Action<InternalProjectId, PlainString>? ProjectDiscovered;

    /// <summary>Raised when a worker claims a queued project (backlog -> enrichment).</summary>
    public event Action<NonNegativeInt, InternalProjectId, PlainString>? ProjectAssignedToWorker;

    /// <summary>Raised when a queued project leaves the pipeline without being enriched.</summary>
    public event Action<InternalProjectId>? ProjectRemovedFromQueue;

    public void NotifyProjectDiscovered(SourceProjectId projectId, PlainString? title = null)
    {
        ProjectsDiscoveredCount = NonNegativeInt.From(PlainInt.From(ProjectsDiscoveredCount.Value + 1));
        var token = Token(projectId);
        var plainTitle = title ?? PlainString.Empty;
        lock (_queueSync)
        {
            _queueEnqueuedAt[token.Primitive.Value] = _clock.GetUtcNow();
            if (_queueEnqueuedAt.Count > MaxTrackedQueuedItems)
            {
                var overflow = _queueEnqueuedAt.Count - MaxTrackedQueuedItems;
                foreach (var stale in _queueEnqueuedAt.OrderBy(static kv => kv.Value).Take(overflow).Select(static kv => kv.Key).ToList())
                {
                    _queueEnqueuedAt.Remove(stale);
                }
            }

            RegisterTitle(token.Primitive.Value, plainTitle.Value);
        }

        ProjectDiscovered?.Invoke(token, plainTitle);
    }

    /// <summary>
    /// Remembers the human-readable title a project was discovered with, so every later stage can
    /// name it. The pipeline only writes a project row once it has been *enriched*, so between
    /// discovery and completion the listing snapshot is the single place a title exists at all -
    /// which is why the worker cards used to show a bare `#1267826` instead of the project name.
    /// Must be called while holding <c>_queueSync</c>.
    /// </summary>
    private void RegisterTitle(long projectId, string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        _projectTitles[projectId] = title.Trim();

        // Bounded: a long-running session discovers thousands of projects and only the in-flight
        // ones are ever asked about, so the oldest entries are dropped rather than kept forever.
        if (_projectTitles.Count > MaxRememberedTitles)
        {
            foreach (var stale in _projectTitles.Keys.Take(_projectTitles.Count - MaxRememberedTitles).ToList())
            {
                _projectTitles.Remove(stale);
            }
        }
    }

    /// <summary>The remembered title for a project, or an empty string when we never saw one.</summary>
    public PlainString TitleOf(InternalProjectId projectId)
    {
        lock (_queueSync)
        {
            return _projectTitles.TryGetValue(projectId.Primitive.Value, out var title)
                ? PlainString.From(title)
                : PlainString.Empty;
        }
    }

    public void NotifyProjectAssignedToWorker(NonNegativeInt workerIndex, SourceProjectId projectId, PlainString? title = null)
    {
        if (workerIndex.Value >= _workerStates.Length) return;

        var token = Token(projectId);
        lock (_queueSync)
        {
            if (_queueEnqueuedAt.Remove(token.Primitive.Value, out var enqueuedAt))
            {
                _waitSecondsTotal += Math.Max(0, (_clock.GetUtcNow() - enqueuedAt).TotalSeconds);
                _waitSamples++;
            }
        }

        var rawTitle = title?.Value;
        var resolved = string.IsNullOrWhiteSpace(rawTitle) ? TitleOf(token).Value : rawTitle.Trim();

        var worker = Workers[workerIndex.Value];
        lock (_workerSync)
        {
            if (workerIndex.Value < _workerAssignmentTokens.Length)
            {
                _workerAssignmentTokens[workerIndex.Value]++;
            }
        }
        worker.CurrentProjectId = projectId.ProjectId;
        // The id is only a last resort now: the caller's title wins, then the title remembered from
        // discovery, and `#id` only remains for a project recovered from the persisted backlog whose
        // listing row this process never saw (it is replaced by the real title the moment the detail
        // page is parsed - see UpdateWorkerProjectTitle).
        worker.CurrentProjectTitle = PlainString.From(string.IsNullOrEmpty(resolved) ? $"#{token.Primitive.Value}" : resolved);

        ProjectAssignedToWorker?.Invoke(workerIndex, token, worker.CurrentProjectTitle);
    }

    /// <summary>
    /// Replaces a worker's current project title once a better one is known (the enriched detail
    /// page). Ignored if the worker has already moved on to another project.
    /// </summary>
    public void UpdateWorkerProjectTitle(NonNegativeInt workerIndex, SourceProjectId projectId, NonEmptyString title)
    {
        if (workerIndex.Value >= _workerStates.Length) return;

        var token = Token(projectId);
        lock (_queueSync)
        {
            RegisterTitle(token.Primitive.Value, title.Value);
        }

        var worker = Workers[workerIndex.Value];
        if (worker.CurrentProjectId != projectId.ProjectId) return;

        worker.CurrentProjectTitle = PlainString.From(title.Value.Trim());
        ProjectAssignedToWorker?.Invoke(workerIndex, token, worker.CurrentProjectTitle);
    }

    public void NotifyProjectRemovedFromQueue(SourceProjectId projectId)
    {
        var token = Token(projectId);
        lock (_queueSync)
        {
            _queueEnqueuedAt.Remove(token.Primitive.Value);
        }

        ProjectRemovedFromQueue?.Invoke(token);
    }

    /// <summary>Publishes the backlog size, keeping <see cref="QueuePressure"/> in sync with it.</summary>
    public void UpdateQueueCount(NonNegativeInt count)
    {
        QueueCount = count;
        QueuePressure = UnitIntervalDouble.ClampFrom(
            FiniteDouble.From(PlainDouble.From(QueueCapacity.Value <= 0 ? 0.0 : QueueCount.Value / (double)QueueCapacity.Value)));
    }

    private PlainBool _isSnapshotActive = PlainBool.False;

    /// <summary>Triggered whenever a snapshot is taken, driving the radar sweep.</summary>
    public PlainBool IsSnapshotActive
    {
        get => _isSnapshotActive;
        set => SetProperty(ref _isSnapshotActive, value);
    }

    public NonEmptyString ProjectsAddedTodayText => NonEmptyString.From(PlainString.From(ProjectsAddedTodayCount.ToString()));

    public void IncrementProjectsAddedToday()
    {
        ProjectsAddedTodayCount = NonNegativeInt.From(PlainInt.From(ProjectsAddedTodayCount.Value + 1));
    }

    public void SetProjectsAddedToday(NonNegativeInt count)
    {
        ProjectsAddedTodayCount = count;
    }
}
