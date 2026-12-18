using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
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
public sealed partial class PipelineDashboardViewModel : ObservableObject
{
    private const double RefreshMilliseconds = 500;
    private static readonly NonEmptyString TickerName = NonEmptyString.From(PlainString.From(nameof(PipelineDashboardViewModel)));

    private readonly GlobalAppStatusService _status;
    private readonly ISettingsRepository _settings;
    private readonly TokenBucketRateLimiter _rateLimiter;
    private IDispatcherTimer? _timer;

    public PipelineDashboardViewModel(
        GlobalAppStatusService status,
        ISettingsRepository settings,
        TokenBucketRateLimiter rateLimiter)
    {
        _status = status;
        _settings = settings;
        _rateLimiter = rateLimiter;
        Workers = [];
        _status.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null or "")
            {
                RefreshScalarProperties();
            }
        };
    }

    /// <summary>The live status service — scalar bindings go through <c>Status.X</c>.</summary>
    public GlobalAppStatusService Status => _status;

    /// <summary>Worker rows refreshed on each timer tick (telemetry has no INPC).</summary>
    public ObservableCollection<PipelineWorkerRow> Workers { get; }

    /// <summary>Active source's display name for the header chip (empty when unresolved).</summary>
    public string ActiveSourceName =>
        SourceRegistryProvider.DescriptorFor(_status.ActiveSource)?.DisplayNameAr.Value ?? string.Empty;

    public bool HasActiveSourceName => !string.IsNullOrEmpty(ActiveSourceName);

    /// <summary>"{n} طلب/دقيقة" — same source the feed header uses (per-source setting over limiter capacity).</summary>
    public string RateLimitText
    {
        get
        {
            var rpm = _settings.Get(_status.ActiveSource, SettingsKeys.MaxRequestsPerMinute, Math.Max(1, _rateLimiter.Capacity.Value));
            return $"{rpm} طلب/دقيقة";
        }
    }

    // Radar inputs (PipelineRadar bindable properties are doubles/ints/bool).
    public double DiscoveryProgress => _status.DiscoveryProgress.Value;
    public double QueuePressure => _status.QueuePressure.Value;
    public double EnrichmentActivity => _status.EnrichmentActivity.Value;
    public int QueueCount => _status.QueueCount.Value;
    public int QueueCapacity => Math.Max(1, _status.QueueCapacity.Value);
    public bool IsSnapshotActive => _status.IsSnapshotActive.Value;

    // Discovery card surface.
    public bool IsScanning => _status.IsScanning.Value;
    public bool LastScanFailed => _status.LastScanFailed.Value;
    public DateTimeOffset? LastScanCompletedAt => _status.LastScanCompletedAt?.Primitive.Value;
    public string? LastScanErrorMessage => _status.LastScanErrorMessage?.Value;
    public string? LastScanFixMessage => _status.LastScanFixMessage?.Value;
    public int ScanIntervalSeconds => _status.ScanIntervalSeconds.Primitive.Value;
    public bool HasScanError => LastScanFailed && !string.IsNullOrEmpty(LastScanErrorMessage);
    public bool HasScanFix => !string.IsNullOrEmpty(LastScanFixMessage);

    // Queue card surface (single-origin formatting via PipelineTelemetryFormatter).
    public string OldestQueuedText =>
        PipelineTelemetryFormatter.FormatSecondsSuffix(_status.OldestQueuedItemSeconds).Value;
    public string AverageWaitText =>
        PipelineTelemetryFormatter.FormatSecondsSuffix(_status.AverageQueueWaitSeconds).Value;

    // Text projections for the queue card header (brands → display strings).
    public string QueueCountText => _status.QueueCount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string QueueCapacityText => _status.QueueCapacity.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Starts the refresh timer; idempotent. Call when the page appears.</summary>
    public void Start()
    {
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
            RefreshWorkers();
            RefreshScalarProperties();
        });
        timer.Start();
    }

    /// <summary>Stops the refresh timer; idempotent. Call when the page disappears.</summary>
    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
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
    private WorkerState _state = WorkerState.Idle;

    /// <summary>Enum name as a string so XAML DataTriggers compare strings, not enums.</summary>
    [ObservableProperty]
    private string _stateName = nameof(WorkerState.Idle);

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _projectTitle = string.Empty;

    [ObservableProperty]
    private string _stateText = string.Empty;

    [ObservableProperty]
    private string _elapsedText = string.Empty;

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
