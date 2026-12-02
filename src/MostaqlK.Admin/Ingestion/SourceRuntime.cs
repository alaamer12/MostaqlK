using MostaqlK.Admin.Components;
using MostaqlK.Admin.Configuration;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Services.Pipeline;

namespace MostaqlK.Admin.Ingestion;

/// <summary>
/// Two Engine token buckets per source: one reserved exclusively for P1 discovery,
/// and one for detail/lifecycle work. Their configured capacities always sum to the source RPM.
/// The gate is invoked by the canonical HTTP executor immediately before every actual send, so
/// redirects and retries consume permits too and both lanes share one per-source spacing clock.
/// </summary>
public sealed class SourceRateController : ISourceRequestGate
{
    private const int CeilingRpm = 28;
    private TokenBucketRateLimiter _discovery;
    private readonly SemaphoreSlim _requestGate = new(1, 1);
    private readonly object _policyGate = new();
    private readonly bool _paceRequests;
    private readonly AsyncLocal<ReservedPermit?> _reservedPermit = new();
    private TokenBucketRateLimiter? _work;
    private int _baseRpm;
    private int _discoveryRpm = 1;
    private double _currentWorkRpm;
    private TimeSpan _minimumSpacing = TimeSpan.FromMilliseconds(1500);
    private TimeSpan _discoveryFloor = TimeSpan.FromSeconds(60);
    private TimeSpan _backoff = TimeSpan.FromMinutes(10);
    private double _jitterFraction = 0.10;
    private DateTimeOffset? _backoffUntilUtc;
    private DateTimeOffset? _cleanWindowStartedAtUtc;
    private DateTimeOffset _nextRequestAtUtc = DateTimeOffset.MinValue;
    private Action<SourceRequestKind>? _requestKindSelected;

    public SourceRateController(
        int baseRpm,
        bool paceRequests = true,
        Action<SourceRequestKind>? requestKindSelected = null,
        AdminRuntimeSettings? settings = null)
    {
        _baseRpm = Math.Clamp(baseRpm, 1, CeilingRpm);
        _paceRequests = paceRequests;
        _requestKindSelected = requestKindSelected;
        _discovery = new TokenBucketRateLimiter(1, safeRequests: true);
        _currentWorkRpm = Math.Max(0, _baseRpm - 1);
        if (_currentWorkRpm > 0)
        {
            _work = new TokenBucketRateLimiter((int)_currentWorkRpm, safeRequests: true);
        }

        if (settings is not null)
        {
            Configure(settings);
        }
    }

    public TimeSpan MinimumSpacing
    {
        get
        {
            lock (_policyGate)
            {
                return _minimumSpacing;
            }
        }
    }

    public TimeSpan DiscoveryFloor
    {
        get
        {
            lock (_policyGate)
            {
                return _discoveryFloor;
            }
        }
    }

    public TimeSpan Backoff
    {
        get
        {
            lock (_policyGate)
            {
                return _backoff;
            }
        }
    }

    public double JitterFraction
    {
        get
        {
            lock (_policyGate)
            {
                return _jitterFraction;
            }
        }
    }

    public bool IsBackingOff
    {
        get
        {
            lock (_policyGate)
            {
                return _backoffUntilUtc is { } until && DateTimeOffset.UtcNow < until;
            }
        }
    }

    public DateTimeOffset? RateLimitedUntilUtc
    {
        get
        {
            lock (_policyGate)
            {
                return _backoffUntilUtc;
            }
        }
    }

    public void Configure(AdminRuntimeSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var errors = settings.Validate().ToArray();
        if (errors.Length > 0)
        {
            throw new InvalidOperationException(string.Join(" ", errors));
        }

        lock (_policyGate)
        {
            var previousWorkCeiling = Math.Max(0, _baseRpm - _discoveryRpm);
            _minimumSpacing = TimeSpan.FromMilliseconds(settings.MinSpacingMs);
            _discoveryFloor = TimeSpan.FromSeconds(settings.P1FloorSeconds);
            _backoff = TimeSpan.FromMinutes(settings.BackoffMinutes);
            _jitterFraction = settings.JitterPercent / 100.0;
            _discoveryRpm = Math.Min(
                _baseRpm,
                Math.Max(1, (int)Math.Ceiling(60.0 / settings.P1FloorSeconds)));
            _discovery.Reconfigure(_discoveryRpm, safeRequests: true);

            var nextWorkCeiling = Math.Max(0, _baseRpm - _discoveryRpm);
            var adaptivePenalty = Math.Max(0, previousWorkCeiling - _currentWorkRpm);
            _currentWorkRpm = Math.Clamp(nextWorkCeiling - adaptivePenalty, 0, nextWorkCeiling);
            if (_currentWorkRpm >= nextWorkCeiling)
            {
                _cleanWindowStartedAtUtc = null;
            }
            else if (nextWorkCeiling > previousWorkCeiling)
            {
                _cleanWindowStartedAtUtc = DateTimeOffset.UtcNow;
            }

            if (_currentWorkRpm > 0)
            {
                _work ??= new TokenBucketRateLimiter((int)_currentWorkRpm, safeRequests: true);
                _work.Reconfigure(Math.Max(1, (int)Math.Round(_currentWorkRpm)), safeRequests: true);
            }
        }
    }

    internal void SetRequestKindSelector(Action<SourceRequestKind> requestKindSelected)
        => _requestKindSelected = requestKindSelected;

    public bool HasWorkBudget
    {
        get
        {
            lock (_policyGate)
            {
                return _currentWorkRpm >= 1;
            }
        }
    }

    public double EffectiveRpm
    {
        get
        {
            lock (_policyGate)
            {
                return _discoveryRpm + _currentWorkRpm;
            }
        }
    }

    public void RefreshBase(int requestsPerMinute)
    {
        lock (_policyGate)
        {
            var next = Math.Clamp(requestsPerMinute, 1, CeilingRpm);
            if (next == _baseRpm)
            {
                return;
            }

            var previousCeiling = Math.Max(0, _baseRpm - _discoveryRpm);
            var nextDiscoveryRpm = Math.Min(
                next,
                Math.Max(1, (int)Math.Ceiling(60.0 / _discoveryFloor.TotalSeconds)));
            var nextCeiling = Math.Max(0, next - nextDiscoveryRpm);
            var adaptivePenalty = Math.Max(0, previousCeiling - _currentWorkRpm);
            var increased = next > _baseRpm;

            _baseRpm = next;
            _discoveryRpm = nextDiscoveryRpm;
            _discovery.Reconfigure(_discoveryRpm, safeRequests: true);
            _currentWorkRpm = Math.Clamp(nextCeiling - adaptivePenalty, 0, nextCeiling);
            if (_currentWorkRpm >= nextCeiling)
            {
                _cleanWindowStartedAtUtc = null;
            }
            else if (increased)
            {
                // An operator-requested increase gets a fresh clean window. Preserve the
                // existing adaptive penalty in RPM rather than carrying a frozen old budget
                // into the larger ceiling or erasing the penalty entirely.
                _cleanWindowStartedAtUtc = DateTimeOffset.UtcNow;
            }

            if (_currentWorkRpm > 0)
            {
                _work ??= new TokenBucketRateLimiter((int)_currentWorkRpm, safeRequests: true);
                _work.Reconfigure(Math.Max(1, (int)Math.Round(_currentWorkRpm)), safeRequests: true);
            }
        }
    }

    /// <summary>
    /// Reserves the discovery permit before the caller performs its pause/disable checks. The
    /// canonical HTTP executor consumes this one-shot reservation immediately before the first
    /// actual send; redirects and retries acquire fresh permits at their own send boundaries.
    /// </summary>
    public Task WaitForDiscoveryAsync(CancellationToken cancellationToken)
    {
        var reservation = Reserve(SourceRequestKind.Discovery, cancellationToken);
        return reservation.Acquisition;
    }

    /// <summary>
    /// Reserves the detail/lifecycle permit before the caller performs its pause/disable checks.
    /// The HTTP executor consumes it for the first send and every later send acquires another.
    /// </summary>
    public Task WaitForWorkAsync(CancellationToken cancellationToken)
    {
        if (!HasWorkBudget)
        {
            return Task.FromException(new InvalidOperationException("No detail-request budget is configured."));
        }

        var reservation = Reserve(SourceRequestKind.Work, cancellationToken);
        return reservation.Acquisition;
    }

    private ReservedPermit Reserve(SourceRequestKind kind, CancellationToken cancellationToken)
    {
        _requestKindSelected?.Invoke(kind);
        var reservation = new ReservedPermit(kind, AcquireAsync(kind, cancellationToken));
        _reservedPermit.Value = reservation;
        return reservation;
    }

    public Task WaitAsync(SourceRequestKind kind, CancellationToken cancellationToken = default)
    {
        if (kind is not (SourceRequestKind.Discovery or SourceRequestKind.Work))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown source request kind.");
        }

        var reserved = _reservedPermit.Value;
        if (reserved is not null && reserved.Kind == kind)
        {
            _reservedPermit.Value = null;
            return reserved.Acquisition;
        }

        return AcquireAsync(kind, cancellationToken);
    }

    private async Task AcquireAsync(SourceRequestKind kind, CancellationToken cancellationToken)
    {
        await _requestGate.WaitAsync(cancellationToken);
        try
        {
            TimeSpan spacing;
            if (kind == SourceRequestKind.Discovery)
            {
                TimeSpan floor;
                double jitterFraction;
                lock (_policyGate)
                {
                    floor = _discoveryFloor > _minimumSpacing ? _discoveryFloor : _minimumSpacing;
                    jitterFraction = _jitterFraction;
                }

                spacing = ApplyJitter(floor, floor, jitterFraction);
                await WaitForSpacingAsync(spacing, cancellationToken);
                await _discovery.WaitForTokenAsync(cancellationToken);
            }
            else
            {
                MaybeRecover(DateTimeOffset.UtcNow);
                double currentRpm;
                TimeSpan minimumSpacing;
                double jitterFraction;
                lock (_policyGate)
                {
                    currentRpm = _currentWorkRpm;
                    minimumSpacing = _minimumSpacing;
                    jitterFraction = _jitterFraction;
                    if (currentRpm < 1)
                    {
                        throw new InvalidOperationException("The adaptive detail-request budget is frozen.");
                    }
                }

                _work ??= new TokenBucketRateLimiter(Math.Max(1, (int)Math.Round(currentRpm)), safeRequests: true);
                _work.Reconfigure(Math.Max(1, (int)Math.Round(currentRpm)), safeRequests: true);
                var targetSeconds = Math.Max(minimumSpacing.TotalSeconds, 60.0 / Math.Max(1, currentRpm));
                spacing = ApplyJitter(
                    TimeSpan.FromSeconds(targetSeconds),
                    minimumSpacing,
                    jitterFraction);
                await WaitForSpacingAsync(spacing, cancellationToken);
                await _work.WaitForTokenAsync(cancellationToken);
            }

            _nextRequestAtUtc = DateTimeOffset.UtcNow + spacing;
        }
        finally
        {
            _requestGate.Release();
        }
    }

    private static TimeSpan ApplyJitter(TimeSpan target, TimeSpan minimum, double jitterFraction)
    {
        if (jitterFraction <= 0)
        {
            return target < minimum ? minimum : target;
        }

        var factor = 1.0 - jitterFraction + (Random.Shared.NextDouble() * (2 * jitterFraction));
        var jittered = TimeSpan.FromSeconds(target.TotalSeconds * factor);
        return jittered < minimum ? minimum : jittered;
    }

    private async Task WaitForSpacingAsync(TimeSpan spacing, CancellationToken cancellationToken)
    {
        if (!_paceRequests)
        {
            return;
        }

        while (true)
        {
            var now = DateTimeOffset.UtcNow;
            var next = _nextRequestAtUtc;
            if (now >= next)
            {
                return;
            }

            await Task.Delay(next - now, cancellationToken);
        }
    }

    public void OnSuccess(DateTimeOffset nowUtc)
    {
        lock (_policyGate)
        {
            if (_cleanWindowStartedAtUtc is null && _currentWorkRpm < Math.Max(0, _baseRpm - _discoveryRpm))
            {
                _cleanWindowStartedAtUtc = nowUtc;
            }
        }
    }

    public void OnRateLimited()
    {
        lock (_policyGate)
        {
            _cleanWindowStartedAtUtc = null;
            _backoffUntilUtc = DateTimeOffset.UtcNow + _backoff;
            var ceiling = Math.Max(0, _baseRpm - _discoveryRpm);
            var floor = ceiling >= 6 ? 6 : 0;
            var halvedTotal = Math.Max(_discoveryRpm, (_discoveryRpm + _currentWorkRpm) / 2.0);
            _currentWorkRpm = Math.Max(floor, halvedTotal - _discoveryRpm);
            if (_currentWorkRpm < 1)
            {
                _currentWorkRpm = 0;
            }

            _work?.Reconfigure(Math.Max(1, (int)Math.Round(_currentWorkRpm)), safeRequests: true);
        }
    }

    public void MaybeRecover(DateTimeOffset nowUtc)
    {
        lock (_policyGate)
        {
            var ceiling = Math.Max(0, _baseRpm - _discoveryRpm);
            if (_currentWorkRpm >= ceiling || _cleanWindowStartedAtUtc is not { } started)
            {
                return;
            }

            if (nowUtc - started < TimeSpan.FromMinutes(5))
            {
                return;
            }

            var recovered = Math.Max(_currentWorkRpm * 1.10, _currentWorkRpm + (ceiling * 0.10));
            if (_currentWorkRpm < 1)
            {
                recovered = Math.Max(1, recovered);
            }

            _currentWorkRpm = Math.Min(ceiling, recovered);
            _work?.Reconfigure(Math.Max(1, (int)Math.Round(_currentWorkRpm)), safeRequests: true);
            _cleanWindowStartedAtUtc = _currentWorkRpm >= ceiling ? null : nowUtc;
        }
    }

    private sealed record ReservedPermit(SourceRequestKind Kind, Task Acquisition);
}

public sealed class SourceRuntime
{
    private readonly object _stateGate = new();
    private int _activeWorkers;

    public SourceRuntime(
        ISourceDescriptor descriptor,
        SourceRateController rate,
        AdminRuntimeSettings? settings = null)
    {
        Descriptor = descriptor;
        Source = descriptor.Id;
        Rate = rate;
        Settings = settings?.Clone() ?? new AdminRuntimeSettings();
        Scheduler = new DwrrScheduler(
            rateLimitFreezeDuration: TimeSpan.FromMinutes(Settings.BackoffMinutes));
    }

    public ISourceDescriptor Descriptor { get; }
    public SourceId Source { get; }
    public SourceRateController Rate { get; }
    public DwrrScheduler Scheduler { get; }
    public AdminRuntimeSettings Settings { get; private set; }
    public int ActiveWorkers => Volatile.Read(ref _activeWorkers);
    public DateTimeOffset? LastSuccessUtc { get; private set; }
    public DateTimeOffset? LastDiscoveryUtc { get; private set; }
    public string? LastErrorCode { get; private set; }
    public string AuthMode { get; private set; } = "unconfigured";

    public void UpdateSettings(AdminRuntimeSettings settings)
    {
        Settings = settings.Clone();
        Scheduler.ConfigureBackoff(TimeSpan.FromMinutes(Settings.BackoffMinutes));
    }

    public void IncrementWorkers() => Interlocked.Increment(ref _activeWorkers);
    public void DecrementWorkers() => Interlocked.Decrement(ref _activeWorkers);

    public void MarkSuccess(DateTimeOffset nowUtc, bool discovery)
    {
        lock (_stateGate)
        {
            LastSuccessUtc = nowUtc;
            if (discovery)
            {
                LastDiscoveryUtc = nowUtc;
            }

            LastErrorCode = null;
        }
    }

    public void MarkDiscovery(DateTimeOffset nowUtc)
    {
        lock (_stateGate)
        {
            LastDiscoveryUtc = nowUtc;
        }
    }

    public void MarkError(string? code)
    {
        lock (_stateGate)
        {
            LastErrorCode = code;
        }
    }

    public void MarkAuthMode(string authMode)
    {
        lock (_stateGate)
        {
            AuthMode = authMode;
        }
    }
}

public sealed class SourceRuntimeCollection : IDisposable
{
    private readonly Dictionary<SourceId, SourceRuntime> _runtimes;
    private readonly ISettingsRepository _settings;
    private readonly AdminRuntimeSettingsState _runtimeSettings;
    private readonly bool _usesDefaultRateControllers;

    public SourceRuntimeCollection(
        SourceRegistry registry,
        AdminOptions options,
        ISettingsRepository settings,
        Func<ISourceDescriptor, SourceRateController>? rateControllerFactory = null,
        IHttpClientPolicyFactory? httpClientPolicyFactory = null,
        AdminRuntimeSettingsState? runtimeSettings = null)
    {
        _settings = settings;
        _runtimeSettings = runtimeSettings ?? new AdminRuntimeSettingsState(settings);
        _usesDefaultRateControllers = rateControllerFactory is null;
        ConfiguredWorkers = _runtimeSettings.HasSavedValue
            ? _runtimeSettings.Current.WorkerCount
            : Math.Clamp(options.HangfireWorkerCount, 1, 4);
        _runtimes = new Dictionary<SourceId, SourceRuntime>();
        var snapshot = _runtimeSettings.Current;

        foreach (var descriptor in registry.All)
        {
            var rpm = ReadRpm(descriptor, snapshot);
            var rate = rateControllerFactory?.Invoke(descriptor)
                ?? new SourceRateController(
                    rpm,
                    settings: snapshot,
                    requestKindSelected: kind => httpClientPolicyFactory?.SetCurrentRequestKind(descriptor.Id, kind));
            rate.Configure(snapshot);
            if (rateControllerFactory is null)
            {
                rate.RefreshBase(rpm);
            }

            if (httpClientPolicyFactory is not null)
            {
                rate.SetRequestKindSelector(kind => httpClientPolicyFactory.SetCurrentRequestKind(descriptor.Id, kind));
                httpClientPolicyFactory.RegisterRequestGate(descriptor.Id, rate);
            }

            _runtimes[descriptor.Id] = new SourceRuntime(descriptor, rate, snapshot);
        }

        All = registry.All.Select(descriptor => _runtimes[descriptor.Id]).ToList().AsReadOnly();
        _runtimeSettings.Changed += OnRuntimeSettingsChanged;
    }

    public int ConfiguredWorkers { get; }
    public int SavedWorkerCount => _runtimeSettings.HasSavedValue
        ? _runtimeSettings.Current.WorkerCount
        : ConfiguredWorkers;
    public bool WorkerRestartRequired => SavedWorkerCount != ConfiguredWorkers;
    public IReadOnlyList<SourceRuntime> All { get; }

    public SourceRuntime For(SourceId source) => _runtimes[source];

    public void RefreshFromSettings() => _runtimeSettings.RefreshFromRepository();

    private void OnRuntimeSettingsChanged(object? sender, AdminRuntimeSettings settings) => Apply(settings);

    private void Apply(AdminRuntimeSettings settings)
    {
        foreach (var runtime in All)
        {
            runtime.Rate.Configure(settings);
            if (_usesDefaultRateControllers)
            {
                runtime.Rate.RefreshBase(ReadRpm(runtime.Descriptor, settings));
            }

            runtime.UpdateSettings(settings);
        }
    }

    private int ReadRpm(ISourceDescriptor descriptor, AdminRuntimeSettings settings)
    {
        var configured = _settings.Get(descriptor.Id, SettingsKeys.MaxRequestsPerMinute, descriptor.DefaultRequestsPerMinute);
        // Two independent bounds: the descriptor's own ceiling (ADR-0005's "source capability"), which
        // no operator setting may out-run, and the global steady cap.
        return Math.Min(descriptor.ClampRequestsPerMinute(Math.Clamp(configured, 1, 28)), settings.SteadyMaxRpm);
    }

    public void Dispose() => _runtimeSettings.Changed -= OnRuntimeSettingsChanged;
}
