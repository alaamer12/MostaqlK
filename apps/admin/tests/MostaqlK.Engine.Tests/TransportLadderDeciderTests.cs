using MostaqlK.Core.Transport;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Ring 1 — mock-free pure core: Golden Matrix, 100% rung reachability, cross-tier conflict
/// (Tier-1 security denies always beat Tier-3 outcome rules), determinism, and totality.
/// The committed table is the spec: <c>docs/architecture/transport-ladder-rules.json</c>.
/// </summary>
public sealed class TransportLadderDeciderTests
{
    private static readonly IReadOnlySet<string> KnownRuleIds = new HashSet<string>(StringComparer.Ordinal)
    {
        "sec.approved_uri", "sec.https_cookies", "sec.no_downgrade", "sec.public_ip_only",
        "sec.max_redirects", "sec.max_body_bytes",
        "budget.cancelled", "budget.deadline", "budget.cost", "budget.retry_budget", "budget.rate_gate",
        "abort.security_violation", "abort.missing", "abort.rate_limited_429", "abort.server_error",
        "abort.transient", "abort.tls_or_waf", "abort.waf_mint_unavailable", "abort.waf_mint_exhausted",
        "abort.block_no_escalation", "abort.client_error",
        "retry.server_error", "retry.transient", "waf.mint_retry",
        "escalate.tls_or_waf", "escalate.block_threshold",
        "start.probe_requests", "start.requests", "start.stay_cffi",
        "win.clean", "terminal.exhausted",
    };

    public static IEnumerable<object[]> GoldenMatrix()
    {
        // ---- Tier 1 security denies (pre-attempt, Signal = null) ----
        yield return Row("sec.approved_uri", F(uriApproved: false), "sec.approved_uri", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("sec.https_cookies", F(cookieOnCleartext: true), "sec.https_cookies", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("sec.no_downgrade", F(tlsDowngradeBlocked: true), "sec.no_downgrade", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("sec.public_ip_only", F(publicIp: false), "sec.public_ip_only", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("sec.max_redirects", F(redirectCount: 4), "sec.max_redirects", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("sec.max_body_bytes", F(bodyBytes: 8_388_609L), "sec.max_body_bytes", LadderVerdictKind.Deny, LadderActionKind.Abort);

        // ---- Tier 2 budget denies ----
        yield return Row("budget.cancelled", F(cancelled: true), "budget.cancelled", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("budget.deadline", F(deadlineOk: false), "budget.deadline", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("budget.cost", F(costBudgetOk: false), "budget.cost", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("budget.retry_budget", F(retryBudgetOk: false), "budget.retry_budget", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("budget.rate_gate", F(ratePermitOk: false), "budget.rate_gate", LadderVerdictKind.Deny, LadderActionKind.Abort);

        // ---- Tier 3 aborts ----
        yield return Row("abort.security_violation", F(signal: TransportSignalKind.SecurityViolation), "abort.security_violation", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("abort.missing", F(signal: TransportSignalKind.Missing), "abort.missing", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("abort.rate_limited_429", F(signal: TransportSignalKind.RateLimited429), "abort.rate_limited_429", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("abort.server_error_non_idempotent", F(signal: TransportSignalKind.ServerError5xx, methodIdempotent: false), "abort.server_error", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("abort.server_error_no_attempts", F(signal: TransportSignalKind.ServerError5xx, attemptsRemaining: 0), "abort.server_error", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("abort.transient_non_idempotent", F(signal: TransportSignalKind.TransientNetwork, methodIdempotent: false), "abort.transient", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("abort.transient_no_attempts", F(signal: TransportSignalKind.TransientNetwork, attemptsRemaining: 0), "abort.transient", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("abort.tls_or_waf_no_escalation", F(signal: TransportSignalKind.TlsOrWafBlocked), "abort.tls_or_waf", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("abort.tls_or_waf_no_cffi", F(signal: TransportSignalKind.TlsOrWafBlocked, escalationEnabled: true, cffiAvailable: false), "abort.tls_or_waf", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("abort.waf_mint_unavailable", F(signal: TransportSignalKind.WafTokenRequired), "abort.waf_mint_unavailable", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("abort.waf_mint_exhausted", F(signal: TransportSignalKind.WafTokenRequired, wafMintAvailable: true, wafMintUsed: true), "abort.waf_mint_exhausted", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("abort.block_no_escalation", F(signal: TransportSignalKind.ClientError4xx, is403Block: true), "abort.block_no_escalation", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("abort.block_no_cffi", F(signal: TransportSignalKind.ClientError4xx, is403Block: true, escalationEnabled: true, cffiAvailable: false), "abort.block_no_escalation", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("abort.client_error", F(signal: TransportSignalKind.ClientError4xx), "abort.client_error", LadderVerdictKind.Deny, LadderActionKind.Abort);

        // ---- Tier 3 asks ----
        yield return Row("retry.server_error", F(signal: TransportSignalKind.ServerError5xx), "retry.server_error", LadderVerdictKind.Ask, LadderActionKind.RetrySameRung);
        yield return Row("retry.transient", F(signal: TransportSignalKind.TransientNetwork), "retry.transient", LadderVerdictKind.Ask, LadderActionKind.RetrySameRung);
        yield return Row("waf.mint_retry", F(signal: TransportSignalKind.WafTokenRequired, wafMintAvailable: true), "waf.mint_retry", LadderVerdictKind.Ask, LadderActionKind.MintAndRetryOnce);
        yield return Row("escalate.tls_or_waf", F(signal: TransportSignalKind.TlsOrWafBlocked, escalationEnabled: true, cffiAvailable: true), "escalate.tls_or_waf", LadderVerdictKind.Ask, LadderActionKind.EscalateNextTier);
        yield return Row("escalate.block_threshold", F(signal: TransportSignalKind.ClientError4xx, is403Block: true, escalationEnabled: true, cffiAvailable: true), "escalate.block_threshold", LadderVerdictKind.Ask, LadderActionKind.EscalateNextTier);

        // ---- Auto start selection (Signal = null) ----
        yield return Row("start.probe_requests", F(activeTier: EffectiveTransportTier.Cffi, probeDue: true), "start.probe_requests", LadderVerdictKind.Ask, LadderActionKind.ProbeRequestsOnce);
        yield return Row("start.requests", F(activeTier: EffectiveTransportTier.Requests), "start.requests", LadderVerdictKind.Allow, LadderActionKind.UseRequests);
        yield return Row("start.stay_cffi", F(activeTier: EffectiveTransportTier.Cffi), "start.stay_cffi", LadderVerdictKind.Allow, LadderActionKind.UseCffi);

        // ---- Win + terminal ----
        yield return Row("win.clean", F(signal: TransportSignalKind.Clean), "win.clean", LadderVerdictKind.Allow, LadderActionKind.Win);
        yield return Row("terminal.unstarted_custom", F(activeTier: EffectiveTransportTier.Custom), "terminal.exhausted", LadderVerdictKind.Deny, LadderActionKind.Exhausted);

        // ---- Cross-tier conflict: Tier-1 deny beats a Tier-3 allow on the same facts ----
        yield return Row("conflict.sec_beats_win", F(uriApproved: false, signal: TransportSignalKind.Clean), "sec.approved_uri", LadderVerdictKind.Deny, LadderActionKind.Abort);
        yield return Row("conflict.budget_beats_retry", F(deadlineOk: false, signal: TransportSignalKind.ServerError5xx), "budget.deadline", LadderVerdictKind.Deny, LadderActionKind.Abort);
    }

    [Theory]
    [MemberData(nameof(GoldenMatrix))]
    public void Golden_matrix_decision_matches_committed_table(
        string name, TransportLadderFacts facts, string expectedRule,
        LadderVerdictKind expectedVerdict, LadderActionKind expectedAction)
    {
        var decision = TransportLadderDecider.Decide(facts);

        Assert.False(string.IsNullOrEmpty(name));
        Assert.Equal(expectedRule, decision.RuleId.Primitive.Value);
        Assert.Equal(expectedVerdict, decision.Verdict);
        Assert.Equal(expectedAction, decision.Action);
    }

    [Fact]
    public void Every_rule_in_the_table_is_reachable()
    {
        var reached = GoldenMatrix()
            .Select(row => (string)row[2])
            .ToHashSet(StringComparer.Ordinal);

        // The matrix must exercise every declared rule id — a missing row is a coverage hole.
        Assert.Equal(KnownRuleIds.Count, reached.Count);
        Assert.True(KnownRuleIds.SetEquals(reached),
            $"Uncovered rules: {string.Join(", ", KnownRuleIds.Except(reached, StringComparer.Ordinal))}");
    }

    [Fact]
    public void Decide_is_total_and_deterministic_over_the_fact_space()
    {
        var signals = new TransportSignalKind?[]
        {
            null, TransportSignalKind.Clean, TransportSignalKind.RateLimited429,
            TransportSignalKind.TlsOrWafBlocked, TransportSignalKind.WafTokenRequired,
            TransportSignalKind.Missing, TransportSignalKind.ClientError4xx,
            TransportSignalKind.ServerError5xx, TransportSignalKind.TransientNetwork,
            TransportSignalKind.SecurityViolation,
        };
        var tiers = new[]
        {
            EffectiveTransportTier.Requests, EffectiveTransportTier.Cffi, EffectiveTransportTier.Custom,
        };

        foreach (var signal in signals)
        {
            foreach (var tier in tiers)
            {
                foreach (var probeDue in new[] { false, true })
                {
                    foreach (var escalation in new[] { false, true })
                    {
                        var facts = F(signal: signal, activeTier: tier, probeDue: probeDue, escalationEnabled: escalation);
                        var first = TransportLadderDecider.Decide(facts);
                        var second = TransportLadderDecider.Decide(facts);

                        Assert.Equal(first, second);
                        Assert.Contains(first.RuleId.Primitive.Value, KnownRuleIds);
                    }
                }
            }
        }
    }

    private static object[] Row(
        string name, TransportLadderFacts facts, string rule,
        LadderVerdictKind verdict, LadderActionKind action) =>
        [name, facts, rule, verdict, action];

    /// <summary>All-guards-pass baseline; each test flips only the facts under test.</summary>
    private static TransportLadderFacts F(
        bool uriApproved = true,
        bool cookieOnCleartext = false,
        bool tlsDowngradeBlocked = false,
        bool publicIp = true,
        int redirectCount = 0,
        long bodyBytes = 0,
        bool cancelled = false,
        bool deadlineOk = true,
        bool costBudgetOk = true,
        bool retryBudgetOk = true,
        bool ratePermitOk = true,
        TransportSignalKind? signal = null,
        bool methodIdempotent = true,
        int attemptsRemaining = 3,
        bool wafMintAvailable = false,
        bool wafMintUsed = false,
        bool is403Block = false,
        bool escalationEnabled = false,
        bool cffiAvailable = false,
        EffectiveTransportTier activeTier = EffectiveTransportTier.Requests,
        bool probeDue = false) =>
        new(
            PlainBool.From(uriApproved),
            PlainBool.From(cookieOnCleartext),
            PlainBool.From(tlsDowngradeBlocked),
            PlainBool.From(publicIp),
            NonNegativeInt.From(PlainInt.From(redirectCount)),
            NonNegativeLong.From(PlainLong.From(bodyBytes)),
            PlainBool.From(cancelled),
            PlainBool.From(deadlineOk),
            PlainBool.From(costBudgetOk),
            PlainBool.From(retryBudgetOk),
            PlainBool.From(ratePermitOk),
            signal,
            PlainBool.From(methodIdempotent),
            NonNegativeInt.From(PlainInt.From(attemptsRemaining)),
            PlainBool.From(wafMintAvailable),
            PlainBool.From(wafMintUsed),
            PlainBool.From(is403Block),
            PlainBool.From(escalationEnabled),
            PlainBool.From(cffiAvailable),
            activeTier,
            PlainBool.From(probeDue));
}
