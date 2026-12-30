using MostaqlK.Admin.Components;
using MostaqlK.Admin.Configuration;
using MostaqlK.Core.ConfigBounds;
using MostaqlK.Core.Configuration;
using MostaqlK.Core.Environment;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Shorthands;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Ingestion;

/// <summary>
/// Two Engine token buckets per source: one reserved exclusively for P1 discovery,
/// and one for detail/lifecycle work. Their configured capacities always sum to the source RPM.
/// The gate is invoked by the canonical HTTP executor immediately before every actual send, so
/// redirects and retries consume permits too and both lanes share one per-source spacing clock.
/// </summary>
public sealed class SourceRateController : ISourceRequestGate
{
    // ADR-0021: the ceiling is the Admin surface envelope's RPM bound — the same
    // data EffectiveConfigResolver intersects — not a private literal.
    private static readonly int CeilingRpm = SurfaceConfigEnvelopes.Admin.Bounds
        .First(row => row.Key == SettingsKeys.MaxRequestsPerMinute).Bound.Max!.Value.Value;
    private readonly TokenBucketRateLimiter _discovery;
    private readonly SemaphoreSlim _requestGate = new(1, 1);
    private readonly Lock _policyGate = new();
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
        RateLimitRpm baseRpm,
        PlainBool? paceRequests = null,
        Action<SourceRequestKind>? requestKindSelected = null,
        AdminRuntimeSettings? settings = null)
    {
        _baseRpm = Math.Clamp(baseRpm.Primitive.Value, 1, CeilingRpm);
        _paceRequests = paceRequests?.Value ?? true;
        _requestKindSelected = requestKindSelected;
        _discovery = new TokenBucketRateLimiter(RateLimitRpm.From(PlainInt.From(1)), safeRequests: PlainBool.True);
        _currentWorkRpm = Math.Max(0, _baseRpm - 1);
        if (_currentWorkRpm > 0)
        {
            _work = new TokenBucketRateLimiter(RateLimitRpm.From(PlainInt.From((int)_currentWorkRpm)), safeRequests: PlainBool.True);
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

    public UnitIntervalDouble JitterFraction
    {
        get
        {
            lock (_policyGate)
            {
                return UnitIntervalDouble.From(PlainDouble.From(Math.Clamp(_jitterFraction, 0.0, 1.0)));
            }
        }
    }

    public PlainBool IsBackingOff
    {
        get
        {
            lock (_policyGate)
            {
                return PlainBool.From(_backoffUntilUtc is { } until && DateTimeOffset.UtcNow < until);
            }
        }
    }

    public UtcTimestamp? RateLimitedUntilUtc
    {
        get
        {
            lock (_policyGate)
            {
                return _backoffUntilUtc is { } until ? UtcTimestamp.From(UtcInstant.From(until)) : null;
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
            _discovery.Reconfigure(RateLimitRpm.From(PlainInt.From(_discoveryRpm)), safeRequests: PlainBool.True);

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
                var rpm = RateLimitRpm.From(PlainInt.From(Math.Max(1, (int)Math.Round(_currentWorkRpm))));
                _work ??= new TokenBucketRateLimiter(rpm, safeRequests: PlainBool.True);
                _work.Reconfigure(rpm, safeRequests: PlainBool.True);
            }
        }
    }

    internal void SetRequestKindSelector(Action<SourceRequestKind> requestKindSelected)
        => _requestKindSelected = requestKindSelected;

    public PlainBool HasWorkBudget
    {
        get
        {
            lock (_policyGate)
            {
                return PlainBool.From(_currentWorkRpm >= 1);
            }
        }
    }

    public NonNegativeDouble EffectiveRpm
    {
        get
        {
            lock (_policyGate)
            {
                return NonNegativeDouble.From(PlainDouble.From(Math.Max(0.0, _discoveryRpm + _currentWorkRpm)));
            }
        }
    }

    public void RefreshBase(RateLimitRpm requestsPerMinute)
    {
        lock (_policyGate)
        {
            var next = Math.Clamp(requestsPerMinute.Primitive.Value, 1, CeilingRpm);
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
            _discovery.Reconfigure(RateLimitRpm.From(PlainInt.From(_discoveryRpm)), safeRequests: PlainBool.True);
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
                var rpm = RateLimitRpm.From(PlainInt.From(Math.Max(1, (int)Math.Round(_currentWorkRpm))));
                _work ??= new TokenBucketRateLimiter(rpm, safeRequests: PlainBool.True);
                _work.Reconfigure(rpm, safeRequests: PlainBool.True);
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
        if (!HasWorkBudget.Value)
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
#pragma warning disable VSTHRD003 // The permit task was already started by Reserve; returning it preserves the single acquisition.
            return reserved.Acquisition;
#pragma warning restore VSTHRD003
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
                await WaitForSpacingAsync(cancellationToken);
                await _discovery.WaitForTokenAsync(cancellationToken);
            }
            else
            {
                MaybeRecover(UtcTimestamp.Now());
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

                var rpm = RateLimitRpm.From(PlainInt.From(Math.Max(1, (int)Math.Round(currentRpm))));
                _work ??= new TokenBucketRateLimiter(rpm, safeRequests: PlainBool.True);
                _work.Reconfigure(rpm, safeRequests: PlainBool.True);
                var targetSeconds = Math.Max(minimumSpacing.TotalSeconds, 60.0 / Math.Max(1, currentRpm));
                spacing = ApplyJitter(
                    TimeSpan.FromSeconds(targetSeconds),
                    minimumSpacing,
                    jitterFraction);
                await WaitForSpacingAsync(cancellationToken);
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

        var jittered = TimeSpan.FromSeconds(Jitter.Apply(FiniteDouble.From(PlainDouble.From(target.TotalSeconds)), NonNegativeDouble.From(PlainDouble.From(jitterFraction))).Value);
        return jittered < minimum ? minimum : jittered;
    }

    private async Task WaitForSpacingAsync(CancellationToken cancellationToken)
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

    public void OnSuccess(UtcTimestamp nowUtc)
    {
        lock (_policyGate)
        {
            if (_cleanWindowStartedAtUtc is null && _currentWorkRpm < Math.Max(0, _baseRpm - _discoveryRpm))
            {
                _cleanWindowStartedAtUtc = nowUtc.Primitive.Value;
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

            _work?.Reconfigure(RateLimitRpm.From(PlainInt.From(Math.Max(1, (int)Math.Round(_currentWorkRpm)))), safeRequests: PlainBool.True);
        }
    }

    public void MaybeRecover(UtcTimestamp nowUtc)
    {
        lock (_policyGate)
        {
            var now = nowUtc.Primitive.Value;
            var ceiling = Math.Max(0, _baseRpm - _discoveryRpm);
            if (_currentWorkRpm >= ceiling || _cleanWindowStartedAtUtc is not { } started)
            {
                return;
            }

            if (now - started < TimeSpan.FromMinutes(5))
            {
                return;
            }

            var recovered = Math.Max(_currentWorkRpm * 1.10, _currentWorkRpm + (ceiling * 0.10));
            if (_currentWorkRpm < 1)
            {
                recovered = Math.Max(1, recovered);
            }

            _currentWorkRpm = Math.Min(ceiling, recovered);
            _work?.Reconfigure(RateLimitRpm.From(PlainInt.From(Math.Max(1, (int)Math.Round(_currentWorkRpm)))), safeRequests: PlainBool.True);
            _cleanWindowStartedAtUtc = _currentWorkRpm >= ceiling ? null : now;
        }
    }

    private sealed record ReservedPermit(SourceRequestKind Kind, Task Acquisition);
}

public sealed class SourceRuntime
{
    private readonly Lock _stateGate = new();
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
    public NonNegativeInt ActiveWorkers => NonNegativeInt.From(PlainInt.From(Math.Max(0, Volatile.Read(ref _activeWorkers))));
    public UtcTimestamp? LastSuccessUtc { get; private set; }
    public UtcTimestamp? LastDiscoveryUtc { get; private set; }
    public FailureCode? LastErrorCode { get; private set; }
    public AuthMode AuthMode { get; private set; } = AuthMode.Unconfigured;

    public void UpdateSettings(AdminRuntimeSettings settings)
    {
        Settings = settings.Clone();
        Scheduler.ConfigureBackoff(TimeSpan.FromMinutes(Settings.BackoffMinutes));
    }

    public void IncrementWorkers() => Interlocked.Increment(ref _activeWorkers);
    public void DecrementWorkers() => Interlocked.Decrement(ref _activeWorkers);

    public void MarkSuccess(UtcTimestamp nowUtc, PlainBool discovery)
    {
        lock (_stateGate)
        {
            LastSuccessUtc = nowUtc;
            if (discovery.Value)
            {
                LastDiscoveryUtc = nowUtc;
            }

            LastErrorCode = null;
        }
    }

    public void MarkDiscovery(UtcTimestamp nowUtc)
    {
        lock (_stateGate)
        {
            LastDiscoveryUtc = nowUtc;
        }
    }

    public void MarkError(FailureCode? code)
    {
        lock (_stateGate)
        {
            LastErrorCode = code;
        }
    }

    public void MarkAuthMode(AuthMode authMode)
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
    private readonly EffectiveConfigResolver? _boundsResolver;
    private readonly bool _usesDefaultRateControllers;

    public SourceRuntimeCollection(
        SourceRegistry registry,
        AdminOptions options,
        ISettingsRepository settings,
        Func<ISourceDescriptor, SourceRateController>? rateControllerFactory = null,
        IHttpClientPolicyFactory? httpClientPolicyFactory = null,
        AdminRuntimeSettingsState? runtimeSettings = null,
        EffectiveConfigResolver? boundsResolver = null)
    {
        _settings = settings;
        _runtimeSettings = runtimeSettings ?? new AdminRuntimeSettingsState(settings);
        _boundsResolver = boundsResolver;
        _usesDefaultRateControllers = rateControllerFactory is null;
        ConfiguredWorkers = PositiveInt.From(PlainInt.From(
            ResolveBoundedInt(
                SurfaceConfigEnvelopes.AdminWorkerCountKey,
                _runtimeSettings.HasSavedValue ? _runtimeSettings.Current.WorkerCount : options.HangfireWorkerCount,
                source: null)));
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

    public PositiveInt ConfiguredWorkers { get; }
    public PositiveInt SavedWorkerCount => _runtimeSettings.HasSavedValue
        ? PositiveInt.From(PlainInt.From(ResolveBoundedInt(
            SurfaceConfigEnvelopes.AdminWorkerCountKey,
            _runtimeSettings.Current.WorkerCount,
            source: null)))
        : ConfiguredWorkers;
    public PlainBool WorkerRestartRequired => PlainBool.From(SavedWorkerCount != ConfiguredWorkers);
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

    private RateLimitRpm ReadRpm(ISourceDescriptor descriptor, AdminRuntimeSettings settings)
    {
        var configured = _settings.Get(descriptor.Id, SettingsKeys.MaxRequestsPerMinute, descriptor.DefaultRequestsPerMinute.Primitive.Value);
        // ADR-0021: per-source RPM resolves through the six-layer intersection —
        // the descriptor's own ceiling (ADR-0005's "source capability"), the Admin
        // surface envelope, channel/environment, plan bounds, and the global steady
        // cap — instead of the retired 1..28 literal that capped every source alike.
        var sourceEffective = ResolveBoundedInt(
            SettingsKeys.MaxRequestsPerMinute, configured, descriptor.Id);
        var steadyEffective = ResolveBoundedInt(
            SettingsKeys.MaxRequestsPerMinute, settings.SteadyMaxRpm, source: null);
        // EffectiveConfigResolver already applies SourceConfigBoundsContributor when wired;
        // only fall back to descriptor.ClampRequestsPerMinute when no resolver is supplied.
        var clamped = _boundsResolver is not null
            ? sourceEffective
            : descriptor.ClampRequestsPerMinute(RateLimitRpm.From(PlainInt.From(sourceEffective))).Primitive.Value;
        return RateLimitRpm.From(PlainInt.From(Math.Min(clamped, steadyEffective)));
    }

    /// <summary>
    /// Resolves one numeric setting through <see cref="EffectiveConfigResolver"/>;
    /// without a wired resolver the value passes through with only the positivity
    /// floor (mirrors <c>SourcePipelineFactory</c>'s unresourced path).
    /// </summary>
    private int ResolveBoundedInt(SettingKey key, int requested, SourceId? source) =>
        _boundsResolver is null
            ? Math.Max(1, requested)
            : _boundsResolver.Resolve(new ConfigResolutionRequest(
                key,
                PlainInt.From(requested),
                FeatureSurface.AdminWeb,
                ChannelIdentity.IsCanary ? ReleaseChannel.Canary : ReleaseChannel.Stable,
                EnvironmentContext.Mode,
                source,
                Entitlement: null,
                ConfigBoundDirection.LowerIsSafer)).Effective.Value;

    public void Dispose() => _runtimeSettings.Changed -= OnRuntimeSettingsChanged;
}
