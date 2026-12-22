using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Dispatching;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Sources;
using MostaqlK.Services;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.PlatformComponents;

namespace MostaqlK.Features.Pipeline.ViewModels;

/// <summary>
/// View-model for the mobile pipeline dashboard tab: wraps the singleton
/// <see cref="GlobalAppStatusService"/> and surfaces the radar inputs, the today/rate stats and a
/// periodically refreshed worker list. Worker telemetry (<see cref="WorkerTelemetry"/>) is mutable
/// without INPC, so rows refresh on a dispatcher timer while the page is visible — the same
/// pattern <c>PipelineDashboardPanel</c> uses on desktop.
/// </summary>
public sealed partial class PipelineDashboardViewModel : ObservableObject, IDisposable
{
    private const double RefreshMilliseconds = 500;
    private static readonly NonEmptyString TickerName = NonEmptyString.From(PlainString.From(nameof(PipelineDashboardViewModel)));

    private readonly GlobalAppStatusService _status;
    private readonly ISettingsRepository _settings;
    private readonly TokenBucketRateLimiter _rateLimiter;
    private readonly ActivePipeline? _activePipeline;
    private readonly PropertyChangedEventHandler _statusPropertyChangedHandler;
    private PlainBool _isSubscribed;
    private IDispatcherTimer? _timer;

    /// <summary>Initializes a new instance of <see cref="PipelineDashboardViewModel"/>.</summary>
    public PipelineDashboardViewModel(
        GlobalAppStatusService status,
        ISettingsRepository settings,
        TokenBucketRateLimiter rateLimiter,
        ActivePipeline? activePipeline = null)
    {
        _status = status;
        _settings = settings;
        _rateLimiter = rateLimiter;
        _activePipeline = activePipeline;
        Workers = [];
        _statusPropertyChangedHandler = (_, e) =>
        {
            if (e.PropertyName is null or "" or nameof(GlobalAppStatusService.ActiveSource))
            {
                RefreshScalarProperties();
            }
        };
        SubscribeStatus();
    }

    private TokenBucketRateLimiter CurrentLimiter =>
        (_activePipeline ?? IPlatformApplication.Current?.Services?.GetService<ActivePipeline>())?.Limiter ?? _rateLimiter;

    /// <summary>The live status service — scalar bindings go through <c>Status.X</c>.</summary>
    public GlobalAppStatusService Status => _status;

    /// <summary>Worker rows refreshed on each timer tick (telemetry has no INPC).</summary>
    public ObservableCollection<PipelineWorkerRow> Workers { get; }

    /// <summary>Active source's display name for the header chip (empty when unresolved).</summary>
    public string ActiveSourceName =>
        SourceRegistryProvider.DescriptorFor(_status.ActiveSource)?.DisplayNameAr.Value ?? string.Empty;

    /// <summary>Whether an active source display name is available.</summary>
    public bool HasActiveSourceName => !string.IsNullOrEmpty(ActiveSourceName);

    /// <summary>"{n} طلب/دقيقة" — same source the feed header uses (per-source setting over limiter capacity).</summary>
    public string RateLimitText
    {
        get
        {
            var rpm = _settings.Get(_status.ActiveSource, SettingsKeys.MaxRequestsPerMinute, Math.Max(1, CurrentLimiter.Capacity.Value));
            return $"{rpm} طلب/دقيقة";
        }
    }

    /// <summary>Normalized discovery cycle progress (0..1) for the pipeline radar.</summary>
    public double DiscoveryProgress => _status.DiscoveryProgress.Value;

    /// <summary>Normalized enrichment queue pressure (0..1) for the pipeline radar.</summary>
    public double QueuePressure => _status.QueuePressure.Value;

    /// <summary>Normalized worker enrichment activity (0..1) for the pipeline radar.</summary>
    public double EnrichmentActivity => _status.EnrichmentActivity.Value;

    /// <summary>Current number of items waiting in the enrichment queue.</summary>
    public int QueueCount => _status.QueueCount.Value;

    /// <summary>Maximum capacity of the active enrichment queue (at least 1).</summary>
    public int QueueCapacity => Math.Max(1, _status.QueueCapacity.Value);

    /// <summary>Whether a live pipeline snapshot is currently active.</summary>
    public bool IsSnapshotActive => _status.IsSnapshotActive.Value;

    /// <summary>Whether discovery polling is currently scanning.</summary>
    public bool IsScanning => _status.IsScanning.Value;

    /// <summary>Whether the most recent discovery scan failed.</summary>
    public bool LastScanFailed => _status.LastScanFailed.Value;

    /// <summary>UTC timestamp of the last completed discovery scan, if any.</summary>
    public DateTimeOffset? LastScanCompletedAt => _status.LastScanCompletedAt?.Primitive.Value;

    /// <summary>Arabic error message from the last failed discovery scan, if any.</summary>
    public string? LastScanErrorMessage => _status.LastScanErrorMessage?.Value;

    /// <summary>Suggested remediation message for the last scan failure, if any.</summary>
    public string? LastScanFixMessage => _status.LastScanFixMessage?.Value;

    /// <summary>Configured discovery scan interval in seconds.</summary>
    public int ScanIntervalSeconds => _status.ScanIntervalSeconds.Primitive.Value;

    /// <summary>Whether an error message is available for the last failed scan.</summary>
    public bool HasScanError => LastScanFailed && !string.IsNullOrEmpty(LastScanErrorMessage);

    /// <summary>Whether a remediation message is available for the last scan failure.</summary>
    public bool HasScanFix => !string.IsNullOrEmpty(LastScanFixMessage);

    /// <summary>Formatted age of the oldest item in the enrichment queue.</summary>
    public string OldestQueuedText =>
        PipelineTelemetryFormatter.FormatSecondsSuffix(_status.OldestQueuedItemSeconds).Value;

    /// <summary>Formatted average queue wait duration.</summary>
    public string AverageWaitText =>
        PipelineTelemetryFormatter.FormatSecondsSuffix(_status.AverageQueueWaitSeconds).Value;

    /// <summary>Invariant-culture text representation of <see cref="QueueCount"/>.</summary>
    public string QueueCountText => _status.QueueCount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Invariant-culture text representation of <see cref="QueueCapacity"/>.</summary>
    public string QueueCapacityText => _status.QueueCapacity.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Starts the refresh timer and subscribes to status changes; idempotent. Call when the page appears.</summary>
    public void Start()
    {
        SubscribeStatus();
        if (_timer is not null)
        {
            return;
        }

        RefreshWorkers();
        RefreshScalarProperties();
        _timer = Application.Current?.Dispatcher.CreateTimer();
        if (_timer is null)
        {
            return;
        }

        _timer.Interval = TimeSpan.FromMilliseconds(RefreshMilliseconds);
        var timer = _timer;
        timer.Tick += (_, _) => TickerGuard.Run(timer, TickerName, () =>
        {
            if (MotionPreferences.IsAmbientMotionSuspended)
            {
                return;
            }

            RefreshWorkers();
            RefreshScalarProperties();
        });
        timer.Start();
    }

    /// <summary>Stops the refresh timer and detaches singleton status subscriptions; idempotent. Call when the page disappears.</summary>
    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
        UnsubscribeStatus();
    }

    /// <summary>Stops the refresh timer and releases singleton <see cref="GlobalAppStatusService"/> subscriptions.</summary>
    public void Dispose() => Stop();

    private void SubscribeStatus()
    {
        if (_isSubscribed.Value)
        {
            return;
        }

        _status.PropertyChanged += _statusPropertyChangedHandler;
        _isSubscribed = PlainBool.True;
    }

    private void UnsubscribeStatus()
    {
        if (!_isSubscribed.Value)
        {
            return;
        }

        _status.PropertyChanged -= _statusPropertyChangedHandler;
        _isSubscribed = PlainBool.False;
    }

    private void RefreshWorkers()
    {
        var telemetry = _status.Workers;
        if (Workers.Count != telemetry.Length)
        {
            Workers.Clear();
            for (var i = 0; i < telemetry.Length; i++)
            {
                Workers.Add(new PipelineWorkerRow());
            }
        }

        for (var i = 0; i < telemetry.Length && i < Workers.Count; i++)
        {
            Workers[i].Update(telemetry[i]);
        }
    }

    private void RefreshScalarProperties()
    {
        OnPropertyChanged(nameof(ActiveSourceName));
        OnPropertyChanged(nameof(HasActiveSourceName));
        OnPropertyChanged(nameof(RateLimitText));
        OnPropertyChanged(nameof(DiscoveryProgress));
        OnPropertyChanged(nameof(QueuePressure));
        OnPropertyChanged(nameof(EnrichmentActivity));
        OnPropertyChanged(nameof(QueueCount));
        OnPropertyChanged(nameof(QueueCapacity));
        OnPropertyChanged(nameof(IsSnapshotActive));
        OnPropertyChanged(nameof(IsScanning));
        OnPropertyChanged(nameof(LastScanFailed));
        OnPropertyChanged(nameof(LastScanCompletedAt));
        OnPropertyChanged(nameof(LastScanErrorMessage));
        OnPropertyChanged(nameof(LastScanFixMessage));
        OnPropertyChanged(nameof(ScanIntervalSeconds));
        OnPropertyChanged(nameof(HasScanError));
        OnPropertyChanged(nameof(HasScanFix));
        OnPropertyChanged(nameof(OldestQueuedText));
        OnPropertyChanged(nameof(AverageWaitText));
        OnPropertyChanged(nameof(QueueCountText));
        OnPropertyChanged(nameof(QueueCapacityText));
    }
}

/// <summary>One worker row on the pipeline dashboard: identity + live telemetry snapshot.</summary>
public sealed partial class PipelineWorkerRow : ObservableObject
{
    [ObservableProperty]
    public partial WorkerState State { get; set; } = WorkerState.Idle;

    /// <summary>Enum name as a string so XAML DataTriggers compare strings, not enums.</summary>
    [ObservableProperty]
    public partial string StateName { get; set; } = nameof(WorkerState.Idle);

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ProjectTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StateText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ElapsedText { get; set; } = string.Empty;

    /// <summary>Projects a mutable <see cref="WorkerTelemetry"/> snapshot into observable row properties.</summary>
    public void Update(WorkerTelemetry telemetry)
    {
        State = telemetry.State;
        StateName = telemetry.State.ToString();
        Title = $"عامل {telemetry.Index.Value + 1}";
        var title = telemetry.CurrentProjectTitle.Value;
        ProjectTitle = string.IsNullOrWhiteSpace(title) ? "لا يوجد مشروع" : title;
        ElapsedText = PipelineTelemetryFormatter.FormatSecondsSuffix(telemetry.ElapsedSeconds).Value;
        StateText = PipelineTelemetryFormatter.FormatWorkerState(telemetry.State).Value;
    }
}
