using Dunet;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Access;

/// <summary>
/// The typed verdict of one access-pipeline evaluation. Exactly one member is
/// produced: denials carry their remediation intent; <c>Allowed</c>/
/// <c>Degraded</c> carry the audit trail. UI and HTTP layers interpret via
/// exhaustive <c>.Match(...)</c> — they never re-derive precedence.
/// </summary>
[Union]
public abstract partial record AccessVerdict
{
    /// <summary>True when the feature may be used (<c>Allowed</c> or <c>Degraded</c>).</summary>
    public virtual PlainBool IsUsable => PlainBool.False;

    /// <summary>The remediation intent this verdict implies for presentation layers.</summary>
    public virtual RemediationAction ToRemediation() => RemediationAction.None;

    /// <summary>The audit trail embedded in the verdict, when present.</summary>
    public virtual AccessAuditTrail? GetTrail() => null;

    /// <summary>All souls passed with no caveats.</summary>
    /// <param name="Trail">Ordered soul-step audit trail.</param>
    public partial record AccessAllowed(AccessAuditTrail Trail)
    {
        /// <inheritdoc />
        public override PlainBool IsUsable => PlainBool.True;

        /// <inheritdoc />
        public override AccessAuditTrail? GetTrail() => Trail;
    }

    /// <summary>All souls passed but at least one recorded a capability caveat (e.g. <c>/fc</c> Partial).</summary>
    /// <param name="Caveats">Non-fatal caveats explaining degraded support.</param>
    /// <param name="Trail">Ordered soul-step audit trail.</param>
    public partial record AccessDegraded(IReadOnlyList<AccessCaveat> Caveats, AccessAuditTrail Trail)
    {
        /// <inheritdoc />
        public override PlainBool IsUsable => PlainBool.True;

        /// <inheritdoc />
        public override AccessAuditTrail? GetTrail() => Trail;
    }

    /// <summary>Tier-50 denial: the subject's plan does not include the feature.</summary>
    /// <param name="RequiredPlan">Lowest plan tier that grants the feature.</param>
    /// <param name="Presentation">How hosts should render the gate.</param>
    /// <param name="UpgradeActionKey">Deep-link/telemetry key for the upgrade flow.</param>
    /// <param name="Message">Optional human-readable explanation.</param>
    /// <param name="Trail">Ordered soul-step audit trail.</param>
    public partial record AccessRequiresUpgrade(
        PlanTierId RequiredPlan,
        UpgradePresentationMode Presentation,
        UpgradeActionKey UpgradeActionKey,
        NonEmptyString? Message,
        AccessAuditTrail Trail)
    {
        /// <inheritdoc />
        public override RemediationAction ToRemediation() => RemediationAction.TriggerUpgrade;

        /// <inheritdoc />
        public override AccessAuditTrail? GetTrail() => Trail;
    }

    /// <summary>Tier-60 denial: the subject's usage quota for a metric is exhausted.</summary>
    /// <param name="Metric">Quota metric that was exhausted.</param>
    /// <param name="Used">Units consumed in the current window.</param>
    /// <param name="Limit">Units allowed in the current window.</param>
    /// <param name="ResetAtUtc">UTC instant the window resets.</param>
    /// <param name="UpgradeActionKey">Deep-link/telemetry key for top-up/upgrade.</param>
    /// <param name="Trail">Ordered soul-step audit trail.</param>
    public partial record AccessQuotaExceeded(
        QuotaMetricId Metric,
        NonNegativeInt Used,
        NonNegativeInt Limit,
        UtcTimestamp ResetAtUtc,
        UpgradeActionKey UpgradeActionKey,
        AccessAuditTrail Trail)
    {
        /// <inheritdoc />
        public override RemediationAction ToRemediation() => RemediationAction.ShowQuotaUpgrade;

        /// <inheritdoc />
        public override AccessAuditTrail? GetTrail() => Trail;
    }

    /// <summary>
    /// Tier-40 short-circuit: no selected source structurally supports the feature.
    /// Higher tiers never run — a paywall is never shown for a structurally
    /// unavailable capability.
    /// </summary>
    /// <param name="Reason">Why the capability is unavailable on the selected sources.</param>
    /// <param name="SuggestedSources">Alternative sources that do support it.</param>
    /// <param name="Trail">Ordered soul-step audit trail.</param>
    public partial record AccessUnavailableBySource(
        NonEmptyString Reason,
        IReadOnlyList<SourceId> SuggestedSources,
        AccessAuditTrail Trail)
    {
        /// <inheritdoc />
        public override RemediationAction ToRemediation() => RemediationAction.SuggestSources;

        /// <inheritdoc />
        public override AccessAuditTrail? GetTrail() => Trail;
    }

    /// <summary>Tier-30 denial: the host/transport cannot satisfy the requirement.</summary>
    /// <param name="Requirement">What the host lacks (e.g. transport tier, OS capability).</param>
    /// <param name="Trail">Ordered soul-step audit trail.</param>
    public partial record AccessUnsupportedOnHost(NonEmptyString Requirement, AccessAuditTrail Trail)
    {
        /// <inheritdoc />
        public override AccessAuditTrail? GetTrail() => Trail;
    }

    /// <summary>Tier-20 denial: security/RBAC policy refused the actor.</summary>
    /// <param name="Policy">Policy code that produced the denial.</param>
    /// <param name="Remediation">Required actor remediation (contact admin, verify account).</param>
    /// <param name="Trail">Ordered soul-step audit trail.</param>
    public partial record AccessForbidden(PolicyCode Policy, RemediationAction Remediation, AccessAuditTrail Trail)
    {
        /// <inheritdoc />
        public override RemediationAction ToRemediation() => Remediation;

        /// <inheritdoc />
        public override AccessAuditTrail? GetTrail() => Trail;
    }

    /// <summary>
    /// Tier-10 denial: the ops flag is OFF. The feature must render as nonexistent —
    /// 404-equivalent, never a paywall, never enumerated.
    /// </summary>
    public partial record AccessHidden();
}
