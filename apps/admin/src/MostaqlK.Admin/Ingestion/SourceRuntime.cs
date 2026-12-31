using MostaqlK.Admin.Components;
using MostaqlK.Admin.Configuration;
using MostaqlK.Core.ConfigBounds;
using MostaqlK.Core.Configuration;
using MostaqlK.Core.Environment;
using MostaqlK.Core.FlowControl;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Shorthands;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Services.FlowControl;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Ingestion;

/// <summary>
/// Per-source dual-valve rate controller backed by independent <see cref="GcraValve"/> instances
/// for P1 discovery and detail/lifecycle work (ADR-0024 Root Cause 1 &amp; Root Cause 8).
/// Discovery and Work share only the short minimum wire-spacing floor, never the 60s discovery
/// cadence floor, and a single 429 never zeroes out a multi-RPM source's work budget.
/// </summary>
public sealed class SourceRateController : ISourceRequestGate
{
    private const double NonZeroWorkRpmFloor = 0.5;

    // ADR-0021: the ceiling is the Admin surface envelope's RPM bound — the same
    // data EffectiveConfigResolver intersects — not a private literal.
    private static readonly int CeilingRpm = SurfaceConfigEnvelopes.Admin.Bounds
        .First(row => row.Key == SettingsKeys.MaxRequestsPerMinute).Bound.Max!.Value.Value;

    private readonly Lock _policyGate = new();
    private readonly TimeProvider _clock;
    private readonly bool _paceRequests;
    private readonly AsyncLocal<ReservedPermit?> _reservedPermit = new();
    private readonly GcraValve _discoveryValve;
    private readonly GcraValve _workValve;
    private readonly PositiveInt _burstAllowance = PositiveInt.From(PlainInt.From(1));

    private int _baseRpm;
    private int _discoveryRpm = 1;
    private double _currentWorkRpm;
    private TimeSpan _minimumSpacing = TimeSpan.FromMilliseconds(1500);
    private TimeSpan _discoveryFloor = TimeSpan.FromSeconds(60);
    private TimeSpan _backoff = TimeSpan.FromMinutes(10);
    private double _jitterFraction = 0.10;
    private DateTimeOffset? _backoffUntilUtc;
    private DateTimeOffset? _cleanWindowStartedAtUtc;
    private DateTimeOffset _lastWireSendAtUtc = DateTimeOffset.MinValue;
    private Action<SourceRequestKind>? _requestKindSelected;

    public SourceRateController(
        RateLimitRpm baseRpm,
        PlainBool? paceRequests = null,
        Action<SourceRequestKind>? requestKindSelected = null,
        AdminRuntimeSettings? settings = null,
        TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _baseRpm = Math.Clamp(baseRpm.Primitive.Value, 1, CeilingRpm);
        _paceRequests = paceRequests?.Value ?? true;
        _requestKindSelected = requestKindSelected;
        _currentWorkRpm = Math.Max(ComputeMinWorkFloor(_baseRpm), _baseRpm - _discoveryRpm);

        _discoveryValve = new GcraValve(
            NonNegativeDouble.From(PlainDouble.From(_discoveryRpm)),
            ToSpacingMs(_discoveryFloor),
            _burstAllowance,
            SampleJitter);
        _workValve = new GcraValve(
            NonNegativeDouble.From(PlainDouble.From(_currentWorkRpm)),
            ToSpacingMs(_minimumSpacing),
            _burstAllowance,
            SampleJitter);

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
                return PlainBool.From(_backoffUntilUtc is { } until && _clock.GetUtcNow() < until);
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
            var nowUtc = UtcInstant.From(_clock.GetUtcNow());
            var previousWorkCeiling = Math.Max(0, _baseRpm - _discoveryRpm);
            _minimumSpacing = TimeSpan.FromMilliseconds(settings.MinSpacingMs);
            _discoveryFloor = TimeSpan.FromSeconds(settings.P1FloorSeconds);
            _backoff = TimeSpan.FromMinutes(settings.BackoffMinutes);
            _jitterFraction = settings.JitterPercent / 100.0;
            _discoveryRpm = Math.Min(
                _baseRpm,
                Math.Max(1, (int)Math.Ceiling(60.0 / settings.P1FloorSeconds)));
            _discoveryValve.Reconfigure(
                NonNegativeDouble.From(PlainDouble.From(_discoveryRpm)),
                ToSpacingMs(_discoveryFloor > _minimumSpacing ? _discoveryFloor : _minimumSpacing),
                _burstAllowance,
                nowUtc);

            var nextWorkCeiling = Math.Max(0, _baseRpm - _discoveryRpm);
            var minFloor = ComputeMinWorkFloor(_baseRpm);
            var adaptivePenalty = Math.Max(0, previousWorkCeiling - _currentWorkRpm);
            _currentWorkRpm = Math.Clamp(nextWorkCeiling - adaptivePenalty, minFloor, Math.Max(minFloor, nextWorkCeiling));
            if (_currentWorkRpm >= nextWorkCeiling)
            {
                _cleanWindowStartedAtUtc = null;
            }
            else if (nextWorkCeiling > previousWorkCeiling)
            {
                _cleanWindowStartedAtUtc = nowUtc.Value;
            }

            _workValve.Reconfigure(
                NonNegativeDouble.From(PlainDouble.From(_currentWorkRpm)),
                ToSpacingMs(_minimumSpacing),
                _burstAllowance,
                nowUtc);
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
                return PlainBool.From(_currentWorkRpm > 0.0);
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

            var nowUtc = UtcInstant.From(_clock.GetUtcNow());
            var previousCeiling = Math.Max(0, _baseRpm - _discoveryRpm);
            var nextDiscoveryRpm = Math.Min(
                next,
                Math.Max(1, (int)Math.Ceiling(60.0 / _discoveryFloor.TotalSeconds)));
            var nextCeiling = Math.Max(0, next - nextDiscoveryRpm);
            var minFloor = ComputeMinWorkFloor(next);
            var adaptivePenalty = Math.Max(0, previousCeiling - _currentWorkRpm);
            var increased = next > _baseRpm;

            _baseRpm = next;
            _discoveryRpm = nextDiscoveryRpm;
            _discoveryValve.Reconfigure(
                NonNegativeDouble.From(PlainDouble.From(_discoveryRpm)),
                ToSpacingMs(_discoveryFloor > _minimumSpacing ? _discoveryFloor : _minimumSpacing),
                _burstAllowance,
                nowUtc);

            _currentWorkRpm = Math.Clamp(nextCeiling - adaptivePenalty, minFloor, Math.Max(minFloor, nextCeiling));
            if (_currentWorkRpm >= nextCeiling)
            {
                _cleanWindowStartedAtUtc = null;
            }
            else if (increased)
            {
                _cleanWindowStartedAtUtc = nowUtc.Value;
            }

            _workValve.Reconfigure(
                NonNegativeDouble.From(PlainDouble.From(_currentWorkRpm)),
                ToSpacingMs(_minimumSpacing),
                _burstAllowance,
                nowUtc);
        }
    }

    /// <summary>
    /// Reserves the discovery permit before pause/disable checks. The HTTP executor consumes this
    /// one-shot reservation immediately before the first send; redirects acquire fresh permits.
    /// </summary>
    public Task WaitForDiscoveryAsync(CancellationToken cancellationToken)
    {
        var reservation = Reserve(SourceRequestKind.Discovery, cancellationToken);
        return reservation.Acquisition;
    }

    /// <summary>
    /// Reserves the detail/lifecycle permit before pause/disable checks.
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
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (kind == SourceRequestKind.Work)
            {
                MaybeRecover(UtcTimestamp.Now(_clock));
            }

            TimeSpan? waitDelay = null;
            lock (_policyGate)
            {
                var nowUtc = UtcInstant.From(_clock.GetUtcNow());
                if (kind == SourceRequestKind.Work && _currentWorkRpm <= 0.0)
                {
                    throw new InvalidOperationException("The adaptive detail-request budget is frozen.");
                }

                if (_paceRequests && _lastWireSendAtUtc > DateTimeOffset.MinValue)
                {
                    var earliestWire = _lastWireSendAtUtc + _minimumSpacing;
                    if (earliestWire > nowUtc.Value)
                    {
                        waitDelay = earliestWire - nowUtc.Value;
                    }
                }

                if (waitDelay is null)
                {
                    var valve = kind == SourceRequestKind.Discovery ? _discoveryValve : _workValve;
                    var applyJitter = PlainBool.From(_paceRequests && _jitterFraction > 0);
                    var verdict = valve.TryAcquire(nowUtc, PositiveInt.From(PlainInt.From(1)), applyJitter);
                    if (verdict is ValveVerdict.Granted)
                    {
                        _lastWireSendAtUtc = nowUtc.Value;
                        return;
                    }

                    var deferred = (ValveVerdict.Deferred)verdict;
                    waitDelay = deferred.RetryAtUtc.Value - nowUtc.Value;
                }
            }

            var boundedWait = waitDelay.Value < TimeSpan.FromMilliseconds(10)
                ? TimeSpan.FromMilliseconds(10)
                : waitDelay.Value;
            await Task.Delay(boundedWait, _clock, cancellationToken).ConfigureAwait(false);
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
            var nowUtc = _clock.GetUtcNow();
            _cleanWindowStartedAtUtc = null;
            _backoffUntilUtc = nowUtc + _backoff;
            var ceiling = Math.Max(0, _baseRpm - _discoveryRpm);
            var minFloor = ceiling >= 6 ? 6.0 : ComputeMinWorkFloor(_baseRpm);
            var halvedTotal = Math.Max(_discoveryRpm, (_discoveryRpm + _currentWorkRpm) / 2.0);
            _currentWorkRpm = Math.Max(minFloor, halvedTotal - _discoveryRpm);

            _workValve.Reconfigure(
                NonNegativeDouble.From(PlainDouble.From(_currentWorkRpm)),
                ToSpacingMs(_minimumSpacing),
                _burstAllowance,
                UtcInstant.From(nowUtc));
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
            _workValve.Reconfigure(
                NonNegativeDouble.From(PlainDouble.From(_currentWorkRpm)),
                ToSpacingMs(_minimumSpacing),
                _burstAllowance,
                UtcInstant.From(now));
            _cleanWindowStartedAtUtc = _currentWorkRpm >= ceiling ? null : now;
        }
    }

    private PlainDouble SampleJitter(PlainDouble amplitude)
    {
        double frac;
        lock (_policyGate)
        {
            frac = _jitterFraction;
        }

        if (frac <= 0)
        {
            return PlainDouble.From(0.0);
        }

        var effectiveAmp = Math.Min(Math.Abs(amplitude.Value), frac);
        var jittered = Jitter.Apply(
            FiniteDouble.From(PlainDouble.From(1.0)),
            NonNegativeDouble.From(PlainDouble.From(effectiveAmp))).Value;
        return PlainDouble.From(Math.Clamp(jittered - 1.0, -effectiveAmp, effectiveAmp));
    }

    private static double ComputeMinWorkFloor(int baseRpm) =>
        baseRpm >= 2 ? NonZeroWorkRpmFloor : 0.0;

    private static SpacingMilliseconds ToSpacingMs(TimeSpan span) =>
        SpacingMilliseconds.From(PlainInt.From(Math.Clamp((int)Math.Round(span.TotalMilliseconds), 0, 3_600_000)));

    private sealed record ReservedPermit(SourceRequestKind Kind, Task Acquisition);
}

public sealed class SourceRuntime
{
    private readonly Lock _stateGate = new();
    private int _activeWorkers;

    public SourceRuntime(
        ISourceDescriptor descriptor,
        SourceRateController rate,
        AdminRuntimeSettings? settings = null,
        TimeProvider? clock = null)
    {
        Descriptor = descriptor;
        Source = descriptor.Id;
        Rate = rate;
        Settings = settings?.Clone() ?? new AdminRuntimeSettings();
        Scheduler = new DwrrScheduler(
            rateLimitFreezeDuration: TimeSpan.FromMinutes(Settings.BackoffMinutes),
            clock: clock);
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
        EffectiveConfigResolver? boundsResolver = null,
        FlowCoordinator? flowCoordinator = null,
        TimeProvider? clock = null)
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
        ConfiguredIoConcurrency = PositiveInt.From(PlainInt.From(
            ResolveBoundedInt(
                SurfaceConfigEnvelopes.AdminIngestionConcurrencyKey,
                options.IngestionIoConcurrency,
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
                    requestKindSelected: kind => httpClientPolicyFactory?.SetCurrentRequestKind(descriptor.Id, kind),
                    clock: clock);
            rate.Configure(snapshot);
            if (rateControllerFactory is null)
            {
                rate.RefreshBase(rpm);
            }

            if (httpClientPolicyFactory is not null)
            {
                rate.SetRequestKindSelector(kind => httpClientPolicyFactory.SetCurrentRequestKind(descriptor.Id, kind));
                ISourceRequestGate gate = flowCoordinator is not null
                    ? new FlowRequestGate(flowCoordinator, descriptor.Id)
                    : rate;
                httpClientPolicyFactory.RegisterRequestGate(descriptor.Id, gate);
            }

            _runtimes[descriptor.Id] = new SourceRuntime(descriptor, rate, snapshot, clock);
        }

        All = registry.All.Select(descriptor => _runtimes[descriptor.Id]).ToList().AsReadOnly();
        _runtimeSettings.Changed += OnRuntimeSettingsChanged;
    }

    public PositiveInt ConfiguredWorkers { get; }
    public PositiveInt ConfiguredIoConcurrency { get; }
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
