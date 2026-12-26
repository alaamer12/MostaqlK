using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Access;

/// <summary>
/// The fixed-tier access vessel: evaluates an <see cref="AccessContext"/>
/// through ordered <see cref="IAccessSoul"/>s until a soul decides or the
/// ladder completes. Pure — zero I/O, zero clocks, zero exceptions for
/// business denials. Registration invariants (unique soul id, unique tier
/// rank, non-null souls) are enforced at build time by
/// <see cref="AccessPipelineBuilder"/>.
/// </summary>
public sealed class AccessPipeline
{
    private readonly IReadOnlyList<IAccessSoul> _souls;

    internal AccessPipeline(IReadOnlyList<IAccessSoul> souls) => _souls = souls;

    /// <summary>Registered souls in evaluation order (ascending tier, then registration order).</summary>
    public IReadOnlyList<IAccessSoul> Souls => _souls;

    /// <summary>
    /// Runs the ladder: souls evaluate in tier order; the first
    /// <see cref="SoulStepOutcome.SoulDecide"/> short-circuits;
    /// <see cref="SoulStepOutcome.SoulPassWithCaveat"/> outcomes are collected.
    /// If every soul passes, the verdict is
    /// <see cref="AccessVerdict.AccessAllowed"/> or
    /// <see cref="AccessVerdict.AccessDegraded"/> (when caveats exist) carrying
    /// the full <see cref="AccessAuditTrail"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">A soul returned an outcome outside the union — a wiring defect, never silently passed.</exception>
    public AccessVerdict Evaluate(AccessContext context)
    {
        var steps = new List<AccessSoulTrace>(_souls.Count);
        var caveats = new List<AccessCaveat>();

        foreach (var soul in _souls)
        {
            var outcome = soul.Evaluate(context);
            switch (outcome)
            {
                case SoulStepOutcome.SoulPass:
                    steps.Add(new AccessSoulTrace(soul.Id, soul.Tier, AccessStepOutcomeKind.Pass));
                    break;
                case SoulStepOutcome.SoulPassWithCaveat withCaveat:
                    steps.Add(new AccessSoulTrace(soul.Id, soul.Tier, AccessStepOutcomeKind.PassWithCaveat, withCaveat.Message));
                    caveats.Add(new AccessCaveat(withCaveat.Soul, withCaveat.Message));
                    break;
                case SoulStepOutcome.SoulDecide decide:
                    steps.Add(new AccessSoulTrace(soul.Id, soul.Tier, AccessStepOutcomeKind.Decide, OutcomeDetail(decide.Verdict)));
                    return WithTrail(decide.Verdict, new AccessAuditTrail(steps, caveats));
                default:
                    // Fail-fast, never fail-open: an outcome outside the Dunet union means a
                    // soul bypassed the contract — treat as a wiring defect, not a pass.
                    throw new InvalidOperationException(
                        $"Soul '{soul.Id}' returned an unrecognized SoulStepOutcome.");
            }
        }

        var trail = new AccessAuditTrail(steps, caveats);
        return caveats.Count == 0
            ? new AccessVerdict.AccessAllowed(trail)
            : new AccessVerdict.AccessDegraded(caveats, trail);
    }

    private static AccessVerdict WithTrail(AccessVerdict verdict, AccessAuditTrail trail) => verdict switch
    {
        AccessVerdict.AccessAllowed => new AccessVerdict.AccessAllowed(trail),
        AccessVerdict.AccessDegraded degraded => new AccessVerdict.AccessDegraded(degraded.Caveats, trail),
        AccessVerdict.AccessRequiresUpgrade u => new AccessVerdict.AccessRequiresUpgrade(u.RequiredPlan, u.Presentation, u.UpgradeActionKey, u.Message, trail),
        AccessVerdict.AccessQuotaExceeded q => new AccessVerdict.AccessQuotaExceeded(q.Metric, q.Used, q.Limit, q.ResetAtUtc, q.UpgradeActionKey, trail),
        AccessVerdict.AccessUnavailableBySource s => new AccessVerdict.AccessUnavailableBySource(s.Reason, s.SuggestedSources, trail),
        AccessVerdict.AccessUnsupportedOnHost h => new AccessVerdict.AccessUnsupportedOnHost(h.Requirement, trail),
        AccessVerdict.AccessForbidden f => new AccessVerdict.AccessForbidden(f.Policy, f.Remediation, trail),
        _ => verdict,
    };

    private static NonEmptyString? OutcomeDetail(AccessVerdict verdict) => verdict switch
    {
        AccessVerdict.AccessHidden => NonEmptyString.From(PlainString.From("hidden")),
        AccessVerdict.AccessForbidden f => NonEmptyString.From(PlainString.From($"forbidden:{f.Policy}")),
        AccessVerdict.AccessRequiresUpgrade u => NonEmptyString.From(PlainString.From($"requires_upgrade:{u.RequiredPlan}")),
        AccessVerdict.AccessQuotaExceeded q => NonEmptyString.From(PlainString.From($"quota_exceeded:{q.Metric}")),
        AccessVerdict.AccessUnavailableBySource => NonEmptyString.From(PlainString.From("unavailable_by_source")),
        AccessVerdict.AccessUnsupportedOnHost => NonEmptyString.From(PlainString.From("unsupported_on_host")),
        _ => null,
    };
}
