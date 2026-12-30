using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Access;

/// <summary>Security-layer denial payload produced by an <see cref="ISecurityPolicyProbe"/>.</summary>
/// <param name="Policy">Policy code that refused the actor.</param>
/// <param name="Remediation">Required actor remediation.</param>
public sealed record SecurityDenial(PolicyCode Policy, RemediationAction Remediation);

/// <summary>
/// Tier-20 probe: answers "is this actor authorized &amp; compliant?" Pure —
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
/// <param name="Message">Optional operator-configured upgrade message.</param>
public sealed record EntitlementRequirement(
    PlanTierId RequiredPlan,
    UpgradePresentationMode Presentation,
    UpgradeActionKey UpgradeActionKey,
    NonEmptyString? Message = null);
