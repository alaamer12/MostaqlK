using System.Collections.Concurrent;
using MostaqlK.Core.Authority;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.FlowControl;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Services.FlowControl;

/// <summary>
/// Registration descriptor for one monitored source managed by <see cref="FlowCoordinator"/>.
/// </summary>
public sealed record SourceFlowRegistration(
    SourceId Source,
    NonNegativeDouble BaseWorkRpm,
    NonNegativeDouble MaxWorkRpm,
    NonNegativeDouble DiscoveryRpm,
    SpacingMilliseconds DiscoveryCadenceFloorMs,
    SpacingMilliseconds MinWireSpacingMs,
    PositiveInt BurstAllowance,
    NonNegativeDouble MinWorkRpmFloor,
    ConcurrencyPermitCount DefaultConcurrency,
    ConcurrencyPermitCount MaxConcurrency,
    TributaryWeight InitialWeight,
    FlowCreditCount ExclusiveCredits,
    FlowCreditCount CreditCeiling,
    PlainBool IsEnabled);

/// <summary>
/// Non-blocking admission outcome returned by <see cref="FlowCoordinator.TryAdmit"/>.
/// </summary>
public abstract record FlowAdmissionResult
{
    private FlowAdmissionResult()
    {
    }

    /// <summary>Admission granted with permit lease and Flink credit reservation.</summary>
    public sealed record Granted(
        FlowPermitLease Lease,
        CreditToken Credit,
        UtcInstant NextAvailableAtUtc) : FlowAdmissionResult;

    /// <summary>Admission deferred; caller must yield until <paramref name="RetryAtUtc"/>.</summary>
    public sealed record Deferred(
        UtcInstant RetryAtUtc,
        FlowReasonCode Reason) : FlowAdmissionResult;
}

/// <summary>
/// Host-level flow-control coordinator owning per-source separated <c>DiscoveryValve</c> and
/// <c>WorkValve</c> (sharing ONLY short <c>MinWireSpacingMs</c> — eliminating Root Cause 1),
/// <see cref="DualLoopAdaptiveController"/>, <see cref="HtbCreditPool{TKey}"/>,
/// <see cref="FrontierScheduler{TKey}"/>, <see cref="CoDelQueueGuard"/>,
/// <see cref="IHostResourceProbePlugin"/>, and live <see cref="IAuthorityBus"/> subscriptions.
/// </summary>
public sealed class FlowCoordinator : IDisposable
{
    private readonly TimeProvider _clock;
    private readonly Func<PlainDouble, PlainDouble>? _jitterSource;
    private readonly IFlowGovernorPlugin _adaptiveGovernor;
    private readonly IFlowGovernorPlugin _staticGovernor = new StaticClampedGovernor();
    private readonly List<IDisposable> _subscriptions = [];
    private readonly ConcurrentDictionary<SourceId, SourceFlowState> _sources = new();

    private long _leaseSequence;
    private int _adaptiveEnabled;
    private bool _disposed;

    /// <summary>Creates a new <see cref="FlowCoordinator"/>.</summary>
    public FlowCoordinator(
        FlowCreditCount floatingCreditCapacity,
        IHostResourceProbePlugin? pressureProbe = null,
        IFlowGovernorPlugin? adaptiveGovernor = null,
        IAuthorityBus? authorityBus = null,
        TimeProvider? clock = null,
        CoDelQueueGuard? codel = null,
        PlainBool? adaptiveGovernorEnabled = null,
        Func<PlainDouble, PlainDouble>? jitterSource = null)
    {
        _clock = clock ?? TimeProvider.System;
        _jitterSource = jitterSource;
        _adaptiveGovernor = adaptiveGovernor ?? new DualLoopGradient2AimdGovernor();
        _adaptiveEnabled = (adaptiveGovernorEnabled ?? PlainBool.True).Value ? 1 : 0;

        Credits = new HtbCreditPool<SourceId>(floatingCreditCapacity);
        FloatingCapacity = floatingCreditCapacity;
        Frontier = new FrontierScheduler<SourceId>();
        CoDel = codel ?? new CoDelQueueGuard();
        PressureProbe = pressureProbe ?? new GcHostResourcePressureProvider();

        if (authorityBus is not null)
        {
            _subscriptions.Add(authorityBus.Subscribe<FlowPolicyChanged>(OnFlowPolicyChanged));
            _subscriptions.Add(authorityBus.Subscribe<SourceEnablementChanged>(OnSourceEnablementChanged));
            _subscriptions.Add(authorityBus.Subscribe<FeatureFlagOverridden>(OnFeatureFlagOverridden));
        }
    }

    /// <summary>Shared HTB + Flink credit pool across registered sources.</summary>
    public HtbCreditPool<SourceId> Credits { get; }

    /// <summary>Configured floating credit pool capacity.</summary>
    public FlowCreditCount FloatingCapacity { get; }

    /// <summary>Shared Mercator/Heritrix frontier scheduler across registered sources.</summary>
    public FrontierScheduler<SourceId> Frontier { get; }

    /// <summary>Shared CoDel sojourn-time guard protecting queue latency.</summary>
    public CoDelQueueGuard CoDel { get; }

    /// <summary>Host/device Loop B health probe.</summary>
    public IHostResourceProbePlugin PressureProbe { get; }

    /// <summary>Whether adaptive Loop A governance is currently active.</summary>
    public PlainBool IsAdaptiveGovernorEnabled => PlainBool.From(Volatile.Read(ref _adaptiveEnabled) != 0);

    /// <summary>Registers a source tributary with separated Discovery and Work GCRA valves.</summary>
    public void RegisterSource(SourceFlowRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        var governor = IsAdaptiveGovernorEnabled.Value ? _adaptiveGovernor : _staticGovernor;
        var state = new SourceFlowState(registration, governor, _jitterSource);
        if (!_sources.TryAdd(registration.Source, state))
        {
            throw FlowControlErrors.DuplicateTributary(NonEmptyString.From(PlainString.From(registration.Source.ToString())));
        }

        Credits.RegisterTributary(registration.Source, registration.ExclusiveCredits, registration.CreditCeiling);
        Frontier.RegisterTributary(registration.Source, registration.InitialWeight, registration.MaxConcurrency);
        Frontier.UpdateReadiness(
            registration.Source,
            registration.IsEnabled,
            PlainBool.False,
            UtcInstant.From(_clock.GetUtcNow()),
            registration.DefaultConcurrency);
    }

    /// <summary>
    /// Attempts to admit one HTTP exchange for <paramref name="source"/> and <paramref name="kind"/>
    /// without blocking or sleeping. Discovery and Work valves are strictly independent and share
    /// only the short <c>MinWireSpacingMs</c> politeness floor.
    /// </summary>
    public FlowAdmissionResult TryAdmit(
        SourceId source,
        SourceRequestKind kind,
        PositiveInt? cost = null)
    {
        var nowUtc = UtcInstant.From(_clock.GetUtcNow());
        if (!_sources.TryGetValue(source, out var state))
        {
            return new FlowAdmissionResult.Deferred(
                UtcInstant.From(nowUtc.Value.AddSeconds(5)),
                FlowReasonCode.Idle);
        }

        var pressure = PressureProbe.ReadSnapshot(nowUtc);
        if (pressure.Level == ResourcePressureLevel.Hard)
        {
            return new FlowAdmissionResult.Deferred(
                UtcInstant.From(nowUtc.Value.AddSeconds(5)),
                FlowReasonCode.HardPressure);
        }

        var permitCost = cost ?? PositiveInt.From(PlainInt.From(1));
        var creditCost = FlowCreditCount.From(PlainInt.From(Math.Clamp(permitCost.Value, 1, 4096)));

        lock (state.Gate)
        {
            if (!state.IsEnabled.Value)
            {
                return new FlowAdmissionResult.Deferred(
                    UtcInstant.From(nowUtc.Value.AddSeconds(30)),
                    FlowReasonCode.Idle);
            }

            if (state.BackoffUntilUtc is { } backoff && backoff.Value > nowUtc.Value)
            {
                return new FlowAdmissionResult.Deferred(backoff, FlowReasonCode.RetryAfter);
            }

            if (state.LastWireSendAtUtc is { } lastWire)
            {
                var earliestWire = UtcInstant.From(lastWire.Value.AddMilliseconds(state.EffectiveMinWireSpacingMs.Value));
                if (earliestWire.Value > nowUtc.Value)
                {
                    return new FlowAdmissionResult.Deferred(earliestWire, FlowReasonCode.GcraDeferred);
                }
            }

            var valve = kind == SourceRequestKind.Discovery ? state.DiscoveryValve : state.WorkValve;
            var verdict = valve.TryAcquire(nowUtc, permitCost, applyJitter: PlainBool.True);
            if (verdict is ValveVerdict.Deferred deferred)
            {
                state.LastReason = deferred.Reason;
                return new FlowAdmissionResult.Deferred(deferred.RetryAtUtc, deferred.Reason);
            }

            if (!Credits.TryAcquire(source, creditCost, pressure.Level, out var credit))
            {
                state.LastReason = FlowReasonCode.CreditsExhausted;
                return new FlowAdmissionResult.Deferred(
                    UtcInstant.From(nowUtc.Value.AddMilliseconds(250)),
                    FlowReasonCode.CreditsExhausted);
            }

            state.LastWireSendAtUtc = nowUtc;
            state.ActiveInFlight = PlainInt.From(state.ActiveInFlight.Value + 1);
            state.LastReason = pressure.Level == ResourcePressureLevel.Soft
                ? FlowReasonCode.SoftPressure
                : FlowReasonCode.Granted;

            var granted = (ValveVerdict.Granted)verdict;
            var lease = new FlowPermitLease(
                FlowPermitLeaseId.From(PlainString.From($"flow-{Interlocked.Increment(ref _leaseSequence)}")),
                source,
                FlowStageId.FetchIo,
                creditCost);

            return new FlowAdmissionResult.Granted(lease, credit, granted.NextAvailableAtUtc);
        }
    }

    /// <summary>
    /// Asynchronously waits outside all locks until a permit and Flink credit are granted for
    /// <paramref name="source"/> and <paramref name="kind"/>.
    /// </summary>
    public async Task<FlowPermitLease> AcquireAsync(
        SourceId source,
        SourceRequestKind kind,
        PositiveInt? cost = null,
        CancellationToken cancellationToken = default)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = TryAdmit(source, kind, cost);
            if (result is FlowAdmissionResult.Granted granted)
            {
                return granted.Lease;
            }

            var deferred = (FlowAdmissionResult.Deferred)result;
            var nowUtc = _clock.GetUtcNow();
            var wait = deferred.RetryAtUtc.Value - nowUtc;
            if (wait < TimeSpan.FromMilliseconds(10))
            {
                wait = TimeSpan.FromMilliseconds(10);
            }

            await Task.Delay(wait, _clock, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Releases a previously granted permit and optional Flink credit.</summary>
    public void ReleasePermit(SourceId source, FlowPermitLease lease, CreditToken? credit = null)
    {
        ArgumentNullException.ThrowIfNull(lease);

        if (_sources.TryGetValue(source, out var state))
        {
            lock (state.Gate)
            {
                state.ActiveInFlight = PlainInt.From(Math.Max(0, state.ActiveInFlight.Value - 1));
            }
        }

        if (credit is { } token)
        {
            Credits.Release(source, token);
        }
    }

    /// <summary>
    /// Records one HTTP transport outcome, updating Loop A EWMA RTT / AIMD backoff and
    /// reconfiguring <c>WorkValve</c> without affecting <c>DiscoveryValve</c>.
    /// </summary>
    public void RecordOutcome(
        SourceId source,
        SourceRequestKind kind,
        NonNegativeLong latencyMs,
        TransportSignalKind signal,
        UtcInstant? retryAfterUntilUtc = null)
    {
        if (!_sources.TryGetValue(source, out var state))
        {
            return;
        }

        var nowUtc = UtcInstant.From(_clock.GetUtcNow());
        var pressure = PressureProbe.ReadSnapshot(nowUtc).Level;

        lock (state.Gate)
        {
            state.ActiveInFlight = PlainInt.From(Math.Max(0, state.ActiveInFlight.Value - 1));

            if (signal == TransportSignalKind.Clean)
            {
                state.Controller.RecordSuccess(nowUtc, latencyMs);
                if (state.BackoffUntilUtc is { } active && active.Value <= nowUtc.Value)
                {
                    state.BackoffUntilUtc = null;
                }
            }
            else if (IsRateLimitOrBlock(signal))
            {
                state.Controller.RecordFailure(nowUtc, PlainBool.True, retryAfterUntilUtc);
                var floor = retryAfterUntilUtc is { } explicitFloor && explicitFloor.Value > nowUtc.Value
                    ? explicitFloor
                    : UtcInstant.From(nowUtc.Value.AddSeconds(30));

                if (state.BackoffUntilUtc is null || floor.Value > state.BackoffUntilUtc.Value.Value)
                {
                    state.BackoffUntilUtc = floor;
                }

                // Honor hard Retry-After / block floor on WorkValve (and DiscoveryValve on explicit Retry-After).
                state.WorkValve.EnforceExternalFloor(floor);
                if (retryAfterUntilUtc is not null)
                {
                    state.DiscoveryValve.EnforceExternalFloor(floor);
                }

                var freezeDuration = floor.Value - nowUtc.Value;
                Frontier.FreezeColdLane(source, freezeDuration, nowUtc);
            }

            var decision = state.Controller.Evaluate(nowUtc, pressure);
            state.LastDecision = decision;
            state.LastReason = decision.Reason;

            // Only WorkValve tracks adaptive RPM — Discovery keeps its isolated cadence floor.
            state.WorkValve.Reconfigure(
                decision.EffectiveWorkRpm,
                SpacingMilliseconds.From(state.EffectiveMinWireSpacingMs),
                state.BurstAllowance,
                nowUtc);

            Frontier.UpdateReadiness(
                source,
                state.IsEnabled,
                PlainBool.True,
                NextWakeAtUtcInternal(state, SourceRequestKind.Work, nowUtc),
                decision.EffectiveConcurrency);
        }
    }

    /// <summary>Computes the earliest instant at which <paramref name="source"/> can send <paramref name="kind"/>.</summary>
    public UtcInstant? NextWakeAtUtc(SourceId source, SourceRequestKind kind)
    {
        if (!_sources.TryGetValue(source, out var state))
        {
            return null;
        }

        var nowUtc = UtcInstant.From(_clock.GetUtcNow());
        lock (state.Gate)
        {
            return NextWakeAtUtcInternal(state, kind, nowUtc);
        }
    }

    /// <summary>Returns an immutable telemetry snapshot for <c>GET /api/v1/flow/telemetry</c> and UI strips.</summary>
    public FlowTelemetrySnapshot GetTelemetrySnapshot(IReadOnlyList<StageTelemetrySnapshot>? stages = null)
    {
        var nowUtc = UtcInstant.From(_clock.GetUtcNow());
        var pressure = PressureProbe.ReadSnapshot(nowUtc);
        var tributaries = new List<TributaryTelemetrySnapshot>(_sources.Count);

        foreach (var (sourceId, state) in _sources)
        {
            lock (state.Gate)
            {
                var decision = state.LastDecision;
                var nextReady = NextWakeAtUtcInternal(state, SourceRequestKind.Work, nowUtc);
                tributaries.Add(new TributaryTelemetrySnapshot(
                    NonEmptyString.From(PlainString.From(sourceId.ToString())),
                    NonNegativeInt.From(state.ActiveInFlight),
                    decision.EffectiveConcurrency,
                    decision.EffectiveWorkRpm,
                    decision.RttGradient,
                    state.LastReason,
                    nextReady,
                    state.BackoffUntilUtc));
            }
        }

        return new FlowTelemetrySnapshot(
            nowUtc,
            pressure,
            NonNegativeInt.From(Credits.FloatingInUse),
            FloatingCapacity,
            tributaries,
            stages ?? []);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var sub in _subscriptions)
        {
            sub.Dispose();
        }

        _subscriptions.Clear();
    }

    private void OnFlowPolicyChanged(AuthorityEnvelope<FlowPolicyChanged> envelope)
    {
        var signal = envelope.Signal;
        var nowUtc = UtcInstant.From(_clock.GetUtcNow());
        var targets = signal.Source is { } single
            ? (_sources.TryGetValue(single, out var found) ? [found] : Array.Empty<SourceFlowState>())
            : _sources.Values.ToArray();

        foreach (var state in targets)
        {
            lock (state.Gate)
            {
                var baseRpm = signal.RequestedRpm is { } rpm
                    ? NonNegativeDouble.From(PlainDouble.From(Math.Max(0.0, rpm.Primitive.Value)))
                    : state.BaseWorkRpm;
                var maxRpm = NonNegativeDouble.From(PlainDouble.From(Math.Max(baseRpm.Value, state.MaxWorkRpm.Value)));
                var defaultConc = signal.RequestedConcurrency ?? state.DefaultConcurrency;
                var maxConc = ConcurrencyPermitCount.From(PlainInt.From(Math.Max(defaultConc.Primitive.Value, state.MaxConcurrency.Primitive.Value)));

                state.BaseWorkRpm = baseRpm;
                if (signal.SafeRequests is { } safe)
                {
                    state.EffectiveMinWireSpacingMs = PlainInt.From(safe.Value ? state.MinWireSpacingMs.Primitive.Value : Math.Min(state.MinWireSpacingMs.Primitive.Value, 250));
                }

                state.Controller.Reconfigure(baseRpm, maxRpm, state.MinWorkRpmFloor, defaultConc, maxConc);
                state.WorkValve.Reconfigure(
                    baseRpm,
                    SpacingMilliseconds.From(state.EffectiveMinWireSpacingMs),
                    state.BurstAllowance,
                    nowUtc);
                state.LastDecision = state.Controller.Evaluate(nowUtc, PressureProbe.ReadSnapshot(nowUtc).Level);
            }
        }
    }

    private void OnSourceEnablementChanged(AuthorityEnvelope<SourceEnablementChanged> envelope)
    {
        var signal = envelope.Signal;
        if (!_sources.TryGetValue(signal.Source, out var state))
        {
            return;
        }

        var nowUtc = UtcInstant.From(_clock.GetUtcNow());
        lock (state.Gate)
        {
            state.IsEnabled = signal.IsEnabled;
            Frontier.UpdateReadiness(
                signal.Source,
                signal.IsEnabled,
                state.IsEnabled,
                NextWakeAtUtcInternal(state, SourceRequestKind.Work, nowUtc),
                state.LastDecision.EffectiveConcurrency);
        }
    }

    private void OnFeatureFlagOverridden(AuthorityEnvelope<FeatureFlagOverridden> envelope)
    {
        var signal = envelope.Signal;
        if (signal.Flag != MostaqlKFlags.OpsFlowAdaptiveGovernor)
        {
            return;
        }

        var enabled = signal.IsEnabled.Value;
        Volatile.Write(ref _adaptiveEnabled, enabled ? 1 : 0);
        var governor = enabled ? _adaptiveGovernor : _staticGovernor;

        foreach (var state in _sources.Values)
        {
            lock (state.Gate)
            {
                state.Controller.SetGovernor(governor);
            }
        }
    }

    private static UtcInstant NextWakeAtUtcInternal(SourceFlowState state, SourceRequestKind kind, UtcInstant nowUtc)
    {
        var valve = kind == SourceRequestKind.Discovery ? state.DiscoveryValve : state.WorkValve;
        var next = valve.PeekNextReadyAtUtc(nowUtc);

        if (state.BackoffUntilUtc is { } backoff && backoff.Value > next.Value)
        {
            next = backoff;
        }

        if (state.LastWireSendAtUtc is { } lastWire)
        {
            var wireFloor = UtcInstant.From(lastWire.Value.AddMilliseconds(state.EffectiveMinWireSpacingMs.Value));
            if (wireFloor.Value > next.Value)
            {
                next = wireFloor;
            }
        }

        return next;
    }

    private static bool IsRateLimitOrBlock(TransportSignalKind signal) =>
        signal is TransportSignalKind.RateLimited429
            or TransportSignalKind.TlsOrWafBlocked;

    private sealed class SourceFlowState
    {
        public SourceFlowState(
            SourceFlowRegistration registration,
            IFlowGovernorPlugin governor,
            Func<PlainDouble, PlainDouble>? jitterSource)
        {
            BaseWorkRpm = registration.BaseWorkRpm;
            MaxWorkRpm = registration.MaxWorkRpm;
            MinWorkRpmFloor = registration.MinWorkRpmFloor;
            MinWireSpacingMs = registration.MinWireSpacingMs;
            EffectiveMinWireSpacingMs = registration.MinWireSpacingMs.Primitive;
            BurstAllowance = registration.BurstAllowance;
            DefaultConcurrency = registration.DefaultConcurrency;
            MaxConcurrency = registration.MaxConcurrency;
            IsEnabled = registration.IsEnabled;

            DiscoveryValve = new GcraValve(
                registration.DiscoveryRpm,
                registration.DiscoveryCadenceFloorMs,
                PositiveInt.From(PlainInt.From(1)),
                jitterSource);

            WorkValve = new GcraValve(
                registration.BaseWorkRpm,
                registration.MinWireSpacingMs,
                registration.BurstAllowance,
                jitterSource);

            Controller = new DualLoopAdaptiveController(
                governor,
                registration.BaseWorkRpm,
                registration.MaxWorkRpm,
                registration.MinWorkRpmFloor,
                registration.DefaultConcurrency,
                registration.MaxConcurrency);

            LastDecision = new AdaptiveDecisionSnapshot(
                registration.BaseWorkRpm,
                registration.DefaultConcurrency,
                NonNegativeDouble.From(PlainDouble.From(1.0)),
                FlowReasonCode.Granted,
                null);
        }

        public Lock Gate { get; } = new();
        public GcraValve DiscoveryValve { get; }
        public GcraValve WorkValve { get; }
        public DualLoopAdaptiveController Controller { get; }
        public NonNegativeDouble BaseWorkRpm { get; set; }
        public NonNegativeDouble MaxWorkRpm { get; }
        public NonNegativeDouble MinWorkRpmFloor { get; }
        public SpacingMilliseconds MinWireSpacingMs { get; }
        public PlainInt EffectiveMinWireSpacingMs { get; set; }
        public PositiveInt BurstAllowance { get; }
        public ConcurrencyPermitCount DefaultConcurrency { get; }
        public ConcurrencyPermitCount MaxConcurrency { get; }
        public PlainBool IsEnabled { get; set; }
        public PlainInt ActiveInFlight { get; set; } = PlainInt.From(0);
        public UtcInstant? LastWireSendAtUtc { get; set; }
        public UtcInstant? BackoffUntilUtc { get; set; }
        public FlowReasonCode LastReason { get; set; } = FlowReasonCode.Idle;
        public AdaptiveDecisionSnapshot LastDecision { get; set; }
    }
}
