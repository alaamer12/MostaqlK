using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Transport;

/// <summary>
/// Pure input facts for <see cref="TransportLadderDecider.Decide"/> — computed once by the
/// Runtime interpret boundary (<c>SourceTransportPipeline</c>) per rung attempt. Every field is
/// a Tier-1 primitive or closed enum so the ladder stays deterministic, total, and auditable
/// (<c>docs/architecture/transport-ladder-rules.json</c> is the machine-readable twin of the
/// rule table inside the decider).
/// <para>
/// <see cref="Signal"/> is null BEFORE any attempt runs (ladder-start phase: only the security,
/// budget, and start-tier rules can match) and carries the classified outcome AFTER an attempt
/// (outcome phase: abort/retry/escalate/win rules). This single nullable field is what keeps one
/// ordered table honest across both phases.
/// </para>
/// </summary>
public sealed record TransportLadderFacts(
    PlainBool UriApproved,
    PlainBool CookieOnCleartext,
    PlainBool TlsDowngradeBlocked,
    PlainBool PublicIp,
    NonNegativeInt RedirectCount,
    NonNegativeLong BodyBytes,
    PlainBool Cancelled,
    PlainBool DeadlineOk,
    PlainBool CostBudgetOk,
    PlainBool RetryBudgetOk,
    PlainBool RatePermitOk,
    TransportSignalKind? Signal,
    PlainBool MethodIdempotent,
    NonNegativeInt AttemptsRemaining,
    PlainBool WafMintAvailable,
    PlainBool WafMintUsed,
    PlainBool Is403Block,
    PlainBool EscalationEnabled,
    PlainBool CffiAvailable,
    EffectiveTransportTier ActiveTier,
    PlainBool ProbeDue);
