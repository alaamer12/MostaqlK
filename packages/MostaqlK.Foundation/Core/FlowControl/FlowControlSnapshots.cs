using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FlowControl;

/// <summary>
/// Immutable per-tributary flow telemetry snapshot for <c>GET /api/v1/flow/telemetry</c> and UI strips.
/// </summary>
public sealed record TributaryTelemetrySnapshot(
    NonEmptyString TributaryKey,
    NonNegativeInt ActiveInFlight,
    ConcurrencyPermitCount ConcurrencyCeiling,
    NonNegativeDouble EffectiveWorkRpm,
    NonNegativeDouble RttGradient,
    FlowReasonCode StateReason,
    UtcInstant NextReadyAtUtc,
    UtcInstant? BackoffUntilUtc);

/// <summary>
/// Immutable per-stage SEDA queue/throughput telemetry snapshot.
/// </summary>
public sealed record StageTelemetrySnapshot(
    FlowStageId Stage,
    NonNegativeInt QueueDepth,
    NonNegativeInt ActiveWorkers,
    NonNegativeLong TotalCompleted,
    NonNegativeLong TotalDeferred);

/// <summary>
/// Immutable host-wide flow-control telemetry snapshot.
/// </summary>
public sealed record FlowTelemetrySnapshot(
    UtcInstant CapturedAtUtc,
    HostResourcePressureSnapshot HostPressure,
    NonNegativeInt FloatingCreditsInUse,
    FlowCreditCount FloatingCreditsCapacity,
    IReadOnlyList<TributaryTelemetrySnapshot> Tributaries,
    IReadOnlyList<StageTelemetrySnapshot> Stages);
