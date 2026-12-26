using MostaqlK.Core.Capabilities;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Access;

/// <summary>Security-layer denial payload produced by an <see cref="ISecurityPolicyProbe"/>.</summary>
/// <param name="Policy">Policy code that refused the actor.</param>
/// <param name="Remediation">Required actor remediation.</param>
public sealed record SecurityDenial(PolicyCode Policy, RemediationAction Remediation);

/// <summary>
/// Tier-20 probe: answers "is this actor authorized & compliant?" Pure —
/// implementations read materialized claims from <see cref="AccessContext"/>,
/// never ambient auth state. Return <see langword="null"/> to pass.
/// </summary>
public interface ISecurityPolicyProbe
{
    /// <summary>Returns the denial, or <see langword="null"/> when the actor passes.</summary>
    public SecurityDenial? Evaluate(AccessContext context);
}

/// <summary>
/// Tier-30 probe: answers "does this host/transport support the requirement?"
/// Return the missing-requirement description to deny, <see langword="null"/> to pass.
/// </summary>
public interface IHostCapabilityProbe
{
    /// <summary>Returns the unmet requirement, or <see langword="null"/> when the host passes.</summary>
    public NonEmptyString? Evaluate(AccessContext context);
}

/// <summary>
/// Tier-50 policy lookup: which plan grants a feature, how to present the gate,
/// and which upgrade action to deep-link. <see langword="null"/> = the feature
/// is not commercially gated (no paywall may be shown).
/// </summary>
public interface IEntitlementPolicy
{
    /// <summary>Returns the commercial requirement for <paramref name="feature"/>, or <see langword="null"/> when ungated.</summary>
    public EntitlementRequirement? RequirementFor(FeatureId feature);
}

/// <summary>Commercial requirement row for one gated feature.</summary>
/// <param name="RequiredPlan">Lowest plan tier granting the feature.</param>
/// <param name="Presentation">How hosts render the gate.</param>
/// <param name="UpgradeActionKey">Deep-link/telemetry key for the upgrade CTA.</param>
public sealed record EntitlementRequirement(
    PlanTierId RequiredPlan,
    UpgradePresentationMode Presentation,
    UpgradeActionKey UpgradeActionKey);

/// <summary>
/// Tier-10 soul — ops release flags (<c>/ff</c>). OFF yields
/// <see cref="AccessVerdict.AccessHidden"/>: the feature renders as
/// nonexistent and is NEVER a paywall. The soul consumes
/// <see cref="IFeatureFlagEvaluator.Evaluate"/> so flag provenance flows into
/// the audit trail.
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

        return _flags.IsEnabled(key).Value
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
            _ => SoulStepOutcome.Pass,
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
        if (context.Entitlement is null || _policy.RequirementFor(context.Feature) is not { } requirement)
        {
            return SoulStepOutcome.Pass;
        }

        return context.Entitlement.FeatureGrants.Contains(context.Feature)
            ? SoulStepOutcome.Pass
            : SoulStepOutcome.Decide(new AccessVerdict.AccessRequiresUpgrade(
                requirement.RequiredPlan,
                requirement.Presentation,
                requirement.UpgradeActionKey,
                null,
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

        if (!context.Quota.Limits.TryGetValue(metric, out var limit) || limit.Value <= 0)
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
