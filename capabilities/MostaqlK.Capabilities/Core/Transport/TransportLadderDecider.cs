using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Transport;

/// <summary>
/// Pure transport ladder (<c>docs/architecture/transport-ladder-rules.json</c>): an ordered,
/// first-match rule table evaluated by <see cref="Decide"/>. Zero I/O, zero clocks, zero logs,
/// zero exceptions — the Runtime interpret boundary (<c>SourceTransportPipeline</c>) is the sole
/// place effects happen. Rule order IS the policy: security denies, then budget denies, then
/// outcome aborts/retries/escalations, then Auto start selection, then the clean win, then the
/// mandatory terminal rung (totality — a decision is always returned).
/// </summary>
public static class TransportLadderDecider
{
    private const int MaxRedirectHops = 3;
    private const long MaxBodyBytes = 8_388_608L;

    private readonly record struct TransportLadderRule(
        LadderRuleId Id,
        LadderVerdictKind Verdict,
        LadderActionKind Action,
        Func<TransportLadderFacts, PlainBool> When);

    private static PlainBool Yes(bool value) => PlainBool.From(value);

    private static readonly TransportLadderRule[] Rules =
    [
        // Tier 1 — security guards (deny; evaluated before every attempt AND before start selection).
        new(LadderRuleId.From(PlainString.From("sec.approved_uri")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(!f.UriApproved.Value)),
        new(LadderRuleId.From(PlainString.From("sec.https_cookies")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(f.CookieOnCleartext.Value)),
        new(LadderRuleId.From(PlainString.From("sec.no_downgrade")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(f.TlsDowngradeBlocked.Value)),
        new(LadderRuleId.From(PlainString.From("sec.public_ip_only")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(!f.PublicIp.Value)),
        new(LadderRuleId.From(PlainString.From("sec.max_redirects")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(f.RedirectCount.Value > MaxRedirectHops)),
        new(LadderRuleId.From(PlainString.From("sec.max_body_bytes")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(f.BodyBytes.Value > MaxBodyBytes)),

        // Tier 2 — budget guards (deny; caps only tighten, never loosen).
        new(LadderRuleId.From(PlainString.From("budget.cancelled")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(f.Cancelled.Value)),
        new(LadderRuleId.From(PlainString.From("budget.deadline")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(!f.DeadlineOk.Value)),
        new(LadderRuleId.From(PlainString.From("budget.cost")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(!f.CostBudgetOk.Value)),
        new(LadderRuleId.From(PlainString.From("budget.retry_budget")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(!f.RetryBudgetOk.Value)),
        new(LadderRuleId.From(PlainString.From("budget.rate_gate")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(!f.RatePermitOk.Value)),

        // Tier 3 — outcome classification (3-way error class; signal rules only match post-attempt).
        new(LadderRuleId.From(PlainString.From("abort.security_violation")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(f.Signal == TransportSignalKind.SecurityViolation)),
        new(LadderRuleId.From(PlainString.From("abort.missing")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(f.Signal == TransportSignalKind.Missing)),
        new(LadderRuleId.From(PlainString.From("abort.rate_limited_429")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(f.Signal == TransportSignalKind.RateLimited429)),
        new(LadderRuleId.From(PlainString.From("abort.server_error")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(f.Signal == TransportSignalKind.ServerError5xx && (!f.MethodIdempotent.Value || f.AttemptsRemaining.Value == 0))),
        new(LadderRuleId.From(PlainString.From("abort.transient")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(f.Signal == TransportSignalKind.TransientNetwork && (!f.MethodIdempotent.Value || f.AttemptsRemaining.Value == 0))),
        new(LadderRuleId.From(PlainString.From("abort.tls_or_waf")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(f.Signal == TransportSignalKind.TlsOrWafBlocked && (!f.EscalationEnabled.Value || !f.CffiAvailable.Value))),
        new(LadderRuleId.From(PlainString.From("abort.waf_mint_unavailable")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(f.Signal == TransportSignalKind.WafTokenRequired && !f.WafMintAvailable.Value)),
        new(LadderRuleId.From(PlainString.From("abort.waf_mint_exhausted")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(f.Signal == TransportSignalKind.WafTokenRequired && f.WafMintAvailable.Value && f.WafMintUsed.Value)),
        new(LadderRuleId.From(PlainString.From("abort.block_no_escalation")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(f.Signal == TransportSignalKind.ClientError4xx && f.Is403Block.Value && (!f.EscalationEnabled.Value || !f.CffiAvailable.Value))),
        new(LadderRuleId.From(PlainString.From("abort.client_error")), LadderVerdictKind.Deny, LadderActionKind.Abort,
            f => Yes(f.Signal == TransportSignalKind.ClientError4xx && !f.Is403Block.Value)),

        new(LadderRuleId.From(PlainString.From("retry.server_error")), LadderVerdictKind.Ask, LadderActionKind.RetrySameRung,
            f => Yes(f.Signal == TransportSignalKind.ServerError5xx && f.MethodIdempotent.Value && f.AttemptsRemaining.Value > 0)),
        new(LadderRuleId.From(PlainString.From("retry.transient")), LadderVerdictKind.Ask, LadderActionKind.RetrySameRung,
            f => Yes(f.Signal == TransportSignalKind.TransientNetwork && f.MethodIdempotent.Value && f.AttemptsRemaining.Value > 0)),
        new(LadderRuleId.From(PlainString.From("waf.mint_retry")), LadderVerdictKind.Ask, LadderActionKind.MintAndRetryOnce,
            f => Yes(f.Signal == TransportSignalKind.WafTokenRequired && f.WafMintAvailable.Value && !f.WafMintUsed.Value)),
        new(LadderRuleId.From(PlainString.From("escalate.tls_or_waf")), LadderVerdictKind.Ask, LadderActionKind.EscalateNextTier,
            f => Yes(f.Signal == TransportSignalKind.TlsOrWafBlocked && f.EscalationEnabled.Value && f.CffiAvailable.Value)),
        new(LadderRuleId.From(PlainString.From("escalate.block_threshold")), LadderVerdictKind.Ask, LadderActionKind.EscalateNextTier,
            f => Yes(f.Signal == TransportSignalKind.ClientError4xx && f.Is403Block.Value && f.EscalationEnabled.Value && f.CffiAvailable.Value)),

        // Auto start selection — only reachable pre-attempt (Signal is null), so a completed
        // probe that returns Clean can never be swallowed by a start rule.
        new(LadderRuleId.From(PlainString.From("start.probe_requests")), LadderVerdictKind.Ask, LadderActionKind.ProbeRequestsOnce,
            f => Yes(f.Signal is null && f.ProbeDue.Value && f.ActiveTier == EffectiveTransportTier.Cffi)),
        new(LadderRuleId.From(PlainString.From("start.requests")), LadderVerdictKind.Allow, LadderActionKind.UseRequests,
            f => Yes(f.Signal is null && f.ActiveTier == EffectiveTransportTier.Requests)),
        new(LadderRuleId.From(PlainString.From("start.stay_cffi")), LadderVerdictKind.Allow, LadderActionKind.UseCffi,
            f => Yes(f.Signal is null && f.ActiveTier == EffectiveTransportTier.Cffi && !f.ProbeDue.Value)),

        new(LadderRuleId.From(PlainString.From("win.clean")), LadderVerdictKind.Allow, LadderActionKind.Win,
            f => Yes(f.Signal == TransportSignalKind.Clean)),

        // Terminal rung — totality: every fact set terminates here with a typed decision.
        new(LadderRuleId.From(PlainString.From("terminal.exhausted")), LadderVerdictKind.Deny, LadderActionKind.Exhausted,
            _ => PlainBool.True),
    ];

    /// <summary>
    /// Evaluates the ordered rule table against <paramref name="facts"/> and returns the first
    /// matching <see cref="LadderDecision"/>. Total by construction: the terminal rung matches
    /// unconditionally, so this never throws and never returns null.
    /// </summary>
    public static LadderDecision Decide(TransportLadderFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        foreach (TransportLadderRule rule in Rules)
        {
            if (rule.When(facts).Value)
            {
                return new LadderDecision(rule.Id, rule.Verdict, rule.Action);
            }
        }

        // Unreachable — the terminal rung is unconditional — but the compiler cannot prove it.
        return new LadderDecision(
            LadderRuleId.From(PlainString.From("terminal.exhausted")),
            LadderVerdictKind.Deny,
            LadderActionKind.Exhausted);
    }
}
