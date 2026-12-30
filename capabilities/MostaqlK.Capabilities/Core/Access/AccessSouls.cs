using MostaqlK.Core.Capabilities;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Access;

/// <summary>
/// Tier-10 soul — ops release flags (<c>/ff</c>). OFF yields
/// <see cref="AccessVerdict.AccessHidden"/>: the feature renders as
/// nonexistent and is NEVER a paywall.
/// </summary>
public sealed class FeatureFlagSoul : IAccessSoul
{
    private readonly IFeatureFlagEvaluator _flags;
    private readonly Func<AccessContext, FeatureFlagKey?> _flagResolver;

    /// <summary>Creates the soul.</summary>
    /// <param name="flags">Surface-scoped flag evaluator.</param>
    /// <param name="flagResolver">Maps the evaluated feature to its gate flag; <see langword="null"/> = ungated.</param>
    public FeatureFlagSoul(IFeatureFlagEvaluator flags, Func<AccessContext, FeatureFlagKey?> flagResolver)
    {
        _flags = flags ?? throw new ArgumentNullException(nameof(flags));
        _flagResolver = flagResolver ?? throw new ArgumentNullException(nameof(flagResolver));
    }

    /// <inheritdoc />
    public AccessSoulId Id { get; } = AccessSoulId.From(PlainString.From("ops.ff"));

    /// <inheritdoc />
    public AccessTierRank Tier => AccessTierRanks.FeatureFlag;

    /// <inheritdoc />
    public SoulStepOutcome Evaluate(AccessContext context)
    {
        if (_flagResolver(context) is not { } key || key == default)
        {
            return SoulStepOutcome.Pass;
        }

        var evaluation = _flags.Evaluate(key);
        return evaluation.IsEnabled.Value
            ? SoulStepOutcome.Pass
            : SoulStepOutcome.Decide(new AccessVerdict.AccessHidden());
    }
}

/// <summary>
/// Tier-20 soul — security/RBAC. Denials are <see cref="AccessVerdict.AccessForbidden"/>
/// with <see cref="RemediationAction.ContactAdmin"/> or
/// <see cref="RemediationAction.VerifyAccount"/> — never a paywall.
/// </summary>
public sealed class SecurityPolicySoul : IAccessSoul
{
    private readonly ISecurityPolicyProbe _probe;

    /// <summary>Creates the soul.</summary>
    public SecurityPolicySoul(ISecurityPolicyProbe probe) =>
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));

    /// <inheritdoc />
    public AccessSoulId Id { get; } = AccessSoulId.From(PlainString.From("sec.rbac"));

    /// <inheritdoc />
    public AccessTierRank Tier => AccessTierRanks.SecurityPolicy;

    /// <inheritdoc />
    public SoulStepOutcome Evaluate(AccessContext context) =>
        _probe.Evaluate(context) is { } denial
            ? SoulStepOutcome.Decide(new AccessVerdict.AccessForbidden(denial.Policy, denial.Remediation, AccessAuditTrail.Empty))
            : SoulStepOutcome.Pass;
}

/// <summary>
/// Tier-30 soul — host capability. A host that cannot satisfy the requirement
/// denies with <see cref="AccessVerdict.AccessUnsupportedOnHost"/>; higher
/// commercial tiers never see the request.
/// </summary>
public sealed class HostCapabilitySoul : IAccessSoul
{
    private readonly IHostCapabilityProbe _probe;

    /// <summary>Creates the soul.</summary>
    public HostCapabilitySoul(IHostCapabilityProbe probe) =>
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));

    /// <inheritdoc />
    public AccessSoulId Id { get; } = AccessSoulId.From(PlainString.From("host.cap"));

    /// <inheritdoc />
    public AccessTierRank Tier => AccessTierRanks.HostCapability;

    /// <inheritdoc />
    public SoulStepOutcome Evaluate(AccessContext context) =>
        _probe.Evaluate(context) is { } requirement
            ? SoulStepOutcome.Decide(new AccessVerdict.AccessUnsupportedOnHost(requirement, AccessAuditTrail.Empty))
            : SoulStepOutcome.Pass;
}

/// <summary>
/// Tier-40 soul — source capability (<c>/fc</c>). <see cref="CapabilityCoverageMode.Unavailable"/>
/// short-circuits with <see cref="AccessVerdict.AccessUnavailableBySource"/>
/// (higher tiers never run); <see cref="CapabilityCoverageMode.Partial"/>
/// continues as <see cref="SoulStepOutcome.PassWithCaveat"/> so plan/quota
/// souls still apply.
/// </summary>
public sealed class SourceCapabilitySoul : IAccessSoul
{
    private readonly Func<AccessContext, CapabilityEvaluation> _evaluate;

    /// <summary>Creates the soul.</summary>
    /// <param name="evaluate">Resolves the <see cref="CapabilityEvaluation"/> for the context's feature/source scope.</param>
    public SourceCapabilitySoul(Func<AccessContext, CapabilityEvaluation> evaluate) =>
        _evaluate = evaluate ?? throw new ArgumentNullException(nameof(evaluate));

    /// <inheritdoc />
    public AccessSoulId Id { get; } = AccessSoulId.From(PlainString.From("cap.fc"));

    /// <inheritdoc />
    public AccessTierRank Tier => AccessTierRanks.SourceCapability;

    /// <inheritdoc />
    public SoulStepOutcome Evaluate(AccessContext context)
    {
        var evaluation = _evaluate(context);
        return evaluation.CoverageMode switch
        {
            CapabilityCoverageMode.Full => SoulStepOutcome.Pass,
            CapabilityCoverageMode.Partial => SoulStepOutcome.PassWithCaveat(
                Id,
                NonEmptyString.From(PlainString.From("Partial source capability coverage."))),
            CapabilityCoverageMode.Unavailable => SoulStepOutcome.Decide(
                new AccessVerdict.AccessUnavailableBySource(
                    BuildReason(evaluation),
                    evaluation.SuggestedSourcesToAdd.Select(s => s.Id).ToList(),
                    AccessAuditTrail.Empty)),
            _ => throw new ArgumentOutOfRangeException(
                nameof(evaluation), evaluation.CoverageMode, "Unhandled CapabilityCoverageMode."),
        };
    }

    private static NonEmptyString BuildReason(CapabilityEvaluation evaluation) =>
        evaluation.UnsupportedSources.Count == 0
            ? NonEmptyString.From(PlainString.From("No selected source supports this capability."))
            : evaluation.UnsupportedSources[0].Reason;
}

/// <summary>
/// Tier-50 soul — entitlement plan. Missing snapshot = non-commercial context,
/// passes. Ungated feature (no <see cref="IEntitlementPolicy"/> row) passes —
/// a paywall is never invented. Denial is
/// <see cref="AccessVerdict.AccessRequiresUpgrade"/> carrying plan,
/// presentation mode, and upgrade action.
/// </summary>
public sealed class EntitlementPlanSoul : IAccessSoul
{
    private readonly IEntitlementPolicy _policy;

    /// <summary>Creates the soul.</summary>
    public EntitlementPlanSoul(IEntitlementPolicy policy) =>
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));

    /// <inheritdoc />
    public AccessSoulId Id { get; } = AccessSoulId.From(PlainString.From("ent.plan"));

    /// <inheritdoc />
    public AccessTierRank Tier => AccessTierRanks.EntitlementPlan;

    /// <inheritdoc />
    public SoulStepOutcome Evaluate(AccessContext context)
    {
        // Policy check runs FIRST: a commercially gated feature with a missing
        // entitlement snapshot MUST fail closed to AccessRequiresUpgrade (never pass open).
        if (_policy.RequirementFor(context.Feature) is not { } requirement)
        {
            return SoulStepOutcome.Pass;
        }

        if (context.Entitlement is null)
        {
            return SoulStepOutcome.Decide(new AccessVerdict.AccessRequiresUpgrade(
                requirement.RequiredPlan,
                requirement.Presentation,
                requirement.UpgradeActionKey,
                requirement.Message,
                AccessAuditTrail.Empty));
        }

        // A snapshot materialized for a different subject carries no authority for this
        // context — wiring defect, fail fast rather than silently pass or deny.
        if (context.Subject is { } subject && context.Entitlement.Subject != subject)
        {
            throw new InvalidOperationException(
                $"Entitlement snapshot subject '{context.Entitlement.Subject}' does not match context subject '{subject}'.");
        }

        return context.Entitlement.FeatureGrants.Contains(context.Feature)
            ? SoulStepOutcome.Pass
            : SoulStepOutcome.Decide(new AccessVerdict.AccessRequiresUpgrade(
                requirement.RequiredPlan,
                requirement.Presentation,
                requirement.UpgradeActionKey,
                requirement.Message,
                AccessAuditTrail.Empty));
    }
}

/// <summary>
/// Tier-60 soul — usage quota. Missing snapshot or unmapped metric passes
/// (unmetered). Denial is <see cref="AccessVerdict.AccessQuotaExceeded"/>
/// with used/limit/reset and the upgrade action key.
/// </summary>
public sealed class UsageQuotaSoul : IAccessSoul
{
    private readonly Func<AccessContext, QuotaMetricId?> _metricResolver;
    private readonly Func<AccessContext, UpgradeActionKey?> _actionResolver;

    /// <summary>Creates the soul.</summary>
    /// <param name="metricResolver">Maps the feature to its quota metric; <see langword="null"/> = unmetered.</param>
    /// <param name="actionResolver">Maps the feature to its quota-upgrade action key.</param>
    public UsageQuotaSoul(
        Func<AccessContext, QuotaMetricId?> metricResolver,
        Func<AccessContext, UpgradeActionKey?> actionResolver)
    {
        _metricResolver = metricResolver ?? throw new ArgumentNullException(nameof(metricResolver));
        _actionResolver = actionResolver ?? throw new ArgumentNullException(nameof(actionResolver));
    }

    /// <inheritdoc />
    public AccessSoulId Id { get; } = AccessSoulId.From(PlainString.From("ent.quota"));

    /// <inheritdoc />
    public AccessTierRank Tier => AccessTierRanks.UsageQuota;

    /// <inheritdoc />
    public SoulStepOutcome Evaluate(AccessContext context)
    {
        if (context.Quota is null || _metricResolver(context) is not { } metric || metric == default)
        {
            return SoulStepOutcome.Pass;
        }

        // Same subject-authority guard as the entitlement soul.
        if (context.Subject is { } subject && context.Quota.Subject != subject)
        {
            throw new InvalidOperationException(
                $"Quota snapshot subject '{context.Quota.Subject}' does not match context subject '{subject}'.");
        }

        // Absent metric = unmetered (pass). A present limit of 0 is a real bound:
        // deny-all — used(>=0) always meets it.
        if (!context.Quota.Limits.TryGetValue(metric, out var limit))
        {
            return SoulStepOutcome.Pass;
        }

        var used = context.Quota.Used(metric);
        return used.Value >= limit.Value
            ? SoulStepOutcome.Decide(new AccessVerdict.AccessQuotaExceeded(
                metric,
                used,
                limit,
                context.Quota.ResetAtUtc,
                _actionResolver(context) ?? UpgradeActionKey.From(PlainString.From("upgrade_plan")),
                AccessAuditTrail.Empty))
            : SoulStepOutcome.Pass;
    }
}
