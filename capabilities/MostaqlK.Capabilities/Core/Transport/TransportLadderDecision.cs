using MostaqlK.Types.Brands;

namespace MostaqlK.Core.Transport;

/// <summary>Combining verdict of a matched ladder rule (deny &gt; ask &gt; allow ordering).</summary>
public enum LadderVerdictKind
{
    /// <summary>Abort the ladder terminally — never retried, never escalated.</summary>
    Deny,

    /// <summary>Non-terminal step: retry same rung, mint-and-retry once, escalate, or emit the Auto probe.</summary>
    Ask,

    /// <summary>Accept: clean response wins, or the Auto start policy selects this rung.</summary>
    Allow,
}

/// <summary>The concrete next action a matched ladder rule commands the interpret boundary to take.</summary>
public enum LadderActionKind
{
    /// <summary>Terminal abort carrying the rule's <see cref="LadderRuleId"/> into the audit trail.</summary>
    Abort,

    /// <summary>Retry the same rung (bounded by <c>attempts_remaining</c>).</summary>
    RetrySameRung,

    /// <summary>Mint a fresh WAF token via <c>IWafTokenProvider</c> and retry this rung exactly once.</summary>
    MintAndRetryOnce,

    /// <summary>Escalate to the next effective tier (<c>Requests</c> → <c>Cffi</c>).</summary>
    EscalateNextTier,

    /// <summary>Emit exactly one <c>Requests</c> probe while persisted state says <c>Cffi</c>.</summary>
    ProbeRequestsOnce,

    /// <summary>Auto start: run the <c>Requests</c> rung.</summary>
    UseRequests,

    /// <summary>Auto start: run the <c>Cffi</c> rung.</summary>
    UseCffi,

    /// <summary>Attempt produced a clean response — the ladder wins.</summary>
    Win,

    /// <summary>Totality fallback — the ladder can never return without a typed decision.</summary>
    Exhausted,
}

/// <summary>
/// Verdict returned by <see cref="TransportLadderDecider.Decide"/>: which rule answered
/// (<see cref="RuleId"/> — the audit identifier persisted into <c>RungWitness</c>), the combining
/// verdict, and the action the interpret boundary must perform.
/// </summary>
public sealed record LadderDecision(LadderRuleId RuleId, LadderVerdictKind Verdict, LadderActionKind Action);
