using MostaqlK.Types.Brands;

namespace MostaqlK.Types.Shapes;

/// <summary>
/// Tier 3 immutable lease witness describing an admitted flow-control permit across SEDA stages.
/// Composes strictly from Tier 2 brands (zero <c>Primitives/</c> dependency).
/// </summary>
public sealed record FlowPermitLease(
    FlowPermitLeaseId LeaseId,
    SourceId Source,
    FlowStageId Stage,
    FlowCreditCount CreditsReserved);

/// <summary>
/// Tier 3 immutable wake envelope delivered over FCM HTTP v1 / APNs HTTP/2 (<c>CloudPush</c> mode).
/// Composes strictly from Tier 2 brands (zero <c>Primitives/</c> dependency).
/// </summary>
public sealed record PushWakeEnvelope(
    PushEventId EventId,
    SourceId Source,
    FlowReasonCode Reason);
