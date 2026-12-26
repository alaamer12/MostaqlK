using MostaqlK.Types.Brands;

namespace MostaqlK.Types.Shapes;

/// <summary>
/// Tier 3 immutable per-rung audit witness inside <see cref="TransportAuditTrail"/> —
/// records which effective tier ran, which ladder rule decided its outcome, the
/// classified signal, and the cost units spent. Composes strictly from Tier 2 brands.
/// </summary>
public sealed record RungWitness(
    EffectiveTransportTier Tier,
    LadderRuleId RuleId,
    RungOutcomeKind Outcome,
    TransportSignalKind? Signal,
    TransportCostUnits CostUnits);

/// <summary>
/// Tier 3 total audit trail returned on every <c>TransportAttemptOutcome</c> —
/// the winner (nullable when the ladder exhausted), the winning ladder rule,
/// every rung witness in order, and the budget/cost actually spent.
/// Anti-silent-downgrade: <c>Winner != preferred</c> is always visible here and
/// emits <c>transport_escalation_total</c> metrics at the interpret boundary.
/// </summary>
public sealed record TransportAuditTrail(
    EffectiveTransportTier? Winner,
    LadderRuleId WinningRuleId,
    IReadOnlyList<RungWitness> Witnesses,
    DeadlineBudgetMs TotalBudget,
    TransportCostUnits SpentCost);

/// <summary>
/// Tier 3 per-source declared transport preference carried on
/// <c>ISourceDescriptor.Transport</c>. <see cref="TransportTier.Auto"/> is
/// resolved to an <see cref="EffectiveTransportTier"/> by
/// <c>AutoTransportLadderPolicy</c> before any plugin dispatch.
/// </summary>
public sealed record TransportRequirement(
    TransportTier Tier,
    ImpersonationProfile? PreferredImpersonation,
    TransportPluginKey? CustomPluginKey)
{
    /// <summary>Baseline managed-HTTP requirement — the default for sources that declare nothing.</summary>
    public static TransportRequirement Requests { get; } =
        new(TransportTier.Requests, null, null);
}
