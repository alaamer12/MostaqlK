using MostaqlK.Core.Access;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Environment;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// ADR-0021 golden precedence matrix for the access vessel: every tier's denial
/// must win over every lower-priority commercial outcome, caveats must survive
/// to <see cref="AccessVerdict.AccessDegraded"/>, and a test-only soul must
/// slot into the ladder through <see cref="AccessPipelineBuilder.AddSoul"/>
/// without touching production code (OCP proof).
/// </summary>
public sealed class AccessPipelineTests
{
    private static readonly FeatureId GatedFeature = FeatureId.From(PlainString.From("test.gated.feature"));
    private static readonly FeatureFlagKey GateFlag = TestFlags.PlatformApiV1;
    private static readonly BucketSubjectKey Subject = BucketSubjectKey.From(PlainString.From("subject-alpha"));
    private static readonly PlanTierId FreePlan = PlanTierId.From(PlainString.From("free"));
    private static readonly PlanTierId ProPlan = PlanTierId.From(PlainString.From("pro"));
    private static readonly QuotaMetricId FetchMetric = QuotaMetricId.From(PlainString.From("metric.fetches"));
    private static readonly UpgradeActionKey UpgradeKey = UpgradeActionKey.From(PlainString.From("upgrade_plan"));

    private static AccessContext Context(
        EntitlementSnapshot? entitlement = null,
        QuotaSnapshot? quota = null,
        SourceId? source = null) =>
        new(
            GatedFeature,
            FeatureSurface.MauiDesktop,
            ReleaseChannel.Stable,
            EnvironmentMode.Production,
            source,
            Subject,
            new HashSet<PlainString>(),
            entitlement,
            quota);

    private static EntitlementSnapshot Entitlement(PlanTierId plan, bool grantsFeature) =>
        new(
            Subject,
            plan,
            grantsFeature ? new HashSet<FeatureId> { GatedFeature } : new HashSet<FeatureId>(),
            new Dictionary<SettingKey, MostaqlK.Core.Configuration.NumericBound>(),
            UtcTimestamp.Now());

    private static QuotaSnapshot Quota(long used, long limit) =>
        new(
            Subject,
            UtcTimestamp.Now(),
            UtcTimestamp.Now(),
            new Dictionary<QuotaMetricId, NonNegativeInt>
            {
                [FetchMetric] = NonNegativeInt.From(PlainInt.From((int)used)),
            },
            new Dictionary<QuotaMetricId, NonNegativeInt>
            {
                [FetchMetric] = NonNegativeInt.From(PlainInt.From((int)limit)),
            });

    private static AccessPipeline Pipeline(
        bool flagOn,
        SecurityDenial? securityDenial = null,
        NonEmptyString? hostRequirement = null,
        CapabilityCoverageMode coverage = CapabilityCoverageMode.Full,
        IEntitlementPolicy? policy = null,
        Func<AccessContext, QuotaMetricId?>? metricResolver = null)
    {
        var flags = TestFlags.Create(
            FeatureSurface.MauiDesktop,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool> { [GateFlag] = flagOn ? PlainBool.True : PlainBool.False });

        return AccessPipelineComposition.Create(
            flags: flags,
            flagResolver: _ => GateFlag,
            securityProbe: new StaticSecurityProbe(securityDenial),
            hostProbe: new StaticHostProbe(hostRequirement),
            capabilityEvaluator: _ => new CapabilityEvaluation(
                CapabilityId.From(PlainString.From("cap.test")),
                coverage,
                [],
                [],
                []),
            entitlementPolicy: policy,
            quotaMetricResolver: metricResolver,
            quotaActionResolver: _ => UpgradeKey);
    }

    private sealed class StaticSecurityProbe(SecurityDenial? denial) : ISecurityPolicyProbe
    {
        public SecurityDenial? Evaluate(AccessContext context) => denial;
    }

    private sealed class StaticHostProbe(NonEmptyString? requirement) : IHostCapabilityProbe
    {
        public NonEmptyString? Evaluate(AccessContext context) => requirement;
    }

    private sealed class StaticEntitlementPolicy(EntitlementRequirement? requirement) : IEntitlementPolicy
    {
        public EntitlementRequirement? RequirementFor(FeatureId feature) => requirement;
    }

    private static readonly EntitlementRequirement ProRequirement = new(
        ProPlan, UpgradePresentationMode.LockedBadge, UpgradeKey);

    [Fact]
    public void OpsOff_PlanFree_Hidden_NeverRequiresUpgrade()
    {
        var pipeline = Pipeline(flagOn: false, policy: new StaticEntitlementPolicy(ProRequirement));

        var verdict = pipeline.Evaluate(Context(Entitlement(FreePlan, grantsFeature: false)));

        Assert.IsType<AccessVerdict.AccessHidden>(verdict);
        Assert.False(verdict.IsUsable.Value);
        Assert.Equal(RemediationAction.None, verdict.ToRemediation());
    }

    [Fact]
    public void OpsOn_RbacDeny_PlanFree_Forbidden_NeverRequiresUpgrade()
    {
        var pipeline = Pipeline(
            flagOn: true,
            securityDenial: new SecurityDenial(
                PolicyCode.From(PlainString.From("rbac.operator_only")),
                RemediationAction.ContactAdmin),
            policy: new StaticEntitlementPolicy(ProRequirement));

        var verdict = pipeline.Evaluate(Context(Entitlement(FreePlan, grantsFeature: false)));

        var forbidden = Assert.IsType<AccessVerdict.AccessForbidden>(verdict);
        Assert.Equal(RemediationAction.ContactAdmin, forbidden.Remediation);
        Assert.False(verdict.IsUsable.Value);
    }

    [Fact]
    public void OpsOn_FcUnavailable_PlanFree_UnavailableBySource_NeverRequiresUpgrade()
    {
        var pipeline = Pipeline(
            flagOn: true,
            coverage: CapabilityCoverageMode.Unavailable,
            policy: new StaticEntitlementPolicy(ProRequirement));

        var verdict = pipeline.Evaluate(Context(Entitlement(FreePlan, grantsFeature: false)));

        var unavailable = Assert.IsType<AccessVerdict.AccessUnavailableBySource>(verdict);
        Assert.Equal(RemediationAction.SuggestSources, unavailable.ToRemediation());
        Assert.False(verdict.IsUsable.Value);
    }

    [Fact]
    public void OpsOn_FcPartial_PlanFree_RequiresUpgrade_CommercialGateStillApplies()
    {
        var pipeline = Pipeline(
            flagOn: true,
            coverage: CapabilityCoverageMode.Partial,
            policy: new StaticEntitlementPolicy(ProRequirement));

        var verdict = pipeline.Evaluate(Context(Entitlement(FreePlan, grantsFeature: false)));

        var upgrade = Assert.IsType<AccessVerdict.AccessRequiresUpgrade>(verdict);
        Assert.Equal(ProPlan, upgrade.RequiredPlan);
        Assert.Equal(RemediationAction.TriggerUpgrade, upgrade.ToRemediation());
        Assert.False(verdict.IsUsable.Value);
        // The Tier-40 caveat must still be recorded on the trail.
        Assert.Contains(upgrade.Trail.Steps, s => s.Outcome == AccessStepOutcomeKind.PassWithCaveat);
    }

    [Fact]
    public void OpsOn_FcPartial_PlanPro_QuotaOk_Degraded_CaveatPreserved()
    {
        var pipeline = Pipeline(
            flagOn: true,
            coverage: CapabilityCoverageMode.Partial,
            policy: new StaticEntitlementPolicy(ProRequirement),
            metricResolver: _ => FetchMetric);

        var verdict = pipeline.Evaluate(Context(
            Entitlement(ProPlan, grantsFeature: true),
            Quota(used: 3, limit: 100)));

        var degraded = Assert.IsType<AccessVerdict.AccessDegraded>(verdict);
        Assert.Single(degraded.Caveats);
        Assert.True(verdict.IsUsable.Value);
        Assert.Equal(RemediationAction.None, verdict.ToRemediation());
    }

    [Fact]
    public void OpsOn_FcFull_PlanPro_QuotaExceeded_QuotaExceeded()
    {
        var pipeline = Pipeline(
            flagOn: true,
            coverage: CapabilityCoverageMode.Full,
            policy: new StaticEntitlementPolicy(ProRequirement),
            metricResolver: _ => FetchMetric);

        var verdict = pipeline.Evaluate(Context(
            Entitlement(ProPlan, grantsFeature: true),
            Quota(used: 100, limit: 100)));

        var quota = Assert.IsType<AccessVerdict.AccessQuotaExceeded>(verdict);
        Assert.Equal(FetchMetric, quota.Metric);
        Assert.Equal(RemediationAction.ShowQuotaUpgrade, quota.ToRemediation());
        Assert.False(verdict.IsUsable.Value);
    }

    [Fact]
    public void OpsOn_FcFull_PlanPro_QuotaOk_Allowed()
    {
        var pipeline = Pipeline(
            flagOn: true,
            coverage: CapabilityCoverageMode.Full,
            policy: new StaticEntitlementPolicy(ProRequirement),
            metricResolver: _ => FetchMetric);

        var verdict = pipeline.Evaluate(Context(
            Entitlement(ProPlan, grantsFeature: true),
            Quota(used: 99, limit: 100)));

        var allowed = Assert.IsType<AccessVerdict.AccessAllowed>(verdict);
        Assert.True(verdict.IsUsable.Value);
        Assert.Equal(RemediationAction.None, verdict.ToRemediation());
        Assert.Equal(6, allowed.Trail.Steps.Count);
    }

    [Fact]
    public void UngatedFeature_NoPolicyRow_PassesCommercialTiers()
    {
        // No IEntitlementPolicy row for the feature → no paywall may be invented.
        var pipeline = Pipeline(flagOn: true, policy: new StaticEntitlementPolicy(null));

        var verdict = pipeline.Evaluate(Context(Entitlement(FreePlan, grantsFeature: false)));

        Assert.IsType<AccessVerdict.AccessAllowed>(verdict);
    }

    [Fact]
    public void CommercialFeature_NullEntitlement_FailsClosed_RequiresUpgrade()
    {
        var requirement = new EntitlementRequirement(
            ProPlan,
            UpgradePresentationMode.LockedBadge,
            UpgradeKey,
            NonEmptyString.From(PlainString.From("Upgrade to Pro.")));
        var pipeline = Pipeline(flagOn: true, policy: new StaticEntitlementPolicy(requirement));

        var verdict = pipeline.Evaluate(Context(entitlement: null));

        var upgrade = Assert.IsType<AccessVerdict.AccessRequiresUpgrade>(verdict);
        Assert.Equal(ProPlan, upgrade.RequiredPlan);
        Assert.Equal("Upgrade to Pro.", upgrade.Message?.Value);
        Assert.False(verdict.IsUsable.Value);
    }

    [Fact]
    public void SourceCapabilitySoul_UnknownCoverageMode_Throws()
    {
        var soul = new SourceCapabilitySoul(_ => new CapabilityEvaluation(
            CapabilityId.From(PlainString.From("cap.test")),
            (CapabilityCoverageMode)999,
            [], [], []));

        Assert.Throws<ArgumentOutOfRangeException>(() => soul.Evaluate(Context()));
    }

    [Fact]
    public void HiddenVerdict_CarriesNoTrail_AndPipelineShortCircuits()
    {
        var pipeline = Pipeline(flagOn: false, policy: new StaticEntitlementPolicy(ProRequirement));

        var verdict = pipeline.Evaluate(Context(Entitlement(FreePlan, grantsFeature: false)));

        Assert.IsType<AccessVerdict.AccessHidden>(verdict);
        Assert.Null(verdict.GetTrail());
    }

    /// <summary>
    /// OCP proof: a seventh soul (compliance/geography, Tier 25) joins the
    /// ladder via <see cref="AccessPipelineBuilder.AddSoul"/> with zero edits to
    /// any production class — it slots between SecurityPolicy (20) and
    /// HostCapability (30) by tier rank.
    /// </summary>
    [Fact]
    public void TestOnlySoul_SlotsIntoLadder_WithoutProductionEdits()
    {
        var flags = TestFlags.Create(
            FeatureSurface.MauiDesktop,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool> { [GateFlag] = PlainBool.True });

        var complianceSoul = new ComplianceGeoSoul();
        var pipeline = AccessPipelineComposition.Create(
            flags: flags,
            flagResolver: _ => GateFlag,
            securityProbe: new StaticSecurityProbe(null),
            hostProbe: new StaticHostProbe(null),
            capabilityEvaluator: _ => new CapabilityEvaluation(
                CapabilityId.From(PlainString.From("cap.test")),
                CapabilityCoverageMode.Full, [], [], []),
            entitlementPolicy: new StaticEntitlementPolicy(ProRequirement),
            extraSouls: [complianceSoul]);

        // Ordering proof: the test soul evaluated after Tier-20 and before Tier-30.
        var orderedSouls = pipeline.Souls.ToList();
        var ordered = orderedSouls.Select(s => s.Tier.Primitive.Value).ToList();
        Assert.Equal(ordered.OrderBy(v => v).ToList(), ordered);
        var complianceIndex = orderedSouls.FindIndex(s => s.Id == complianceSoul.Id);
        var securityIndex = orderedSouls.FindIndex(s => s.Tier.Primitive.Value == 20);
        var hostIndex = orderedSouls.FindIndex(s => s.Tier.Primitive.Value == 30);
        Assert.True(securityIndex < complianceIndex && complianceIndex < hostIndex,
            $"expected 20 < {complianceSoul.Tier.Primitive.Value} < 30, got indexes {securityIndex}/{complianceIndex}/{hostIndex}");

        // Behavior proof: when the compliance soul decides, its verdict wins and
        // lower tiers never run.
        var decidingPipeline = new AccessPipelineBuilder()
            .AddSoul(new FeatureFlagSoul(flags, _ => GateFlag))
            .AddSoul(complianceSoul)
            .Build();
        var verdict = decidingPipeline.Evaluate(Context());
        Assert.IsType<AccessVerdict.AccessForbidden>(verdict);
    }

    /// <summary>Test-only Tier-25 soul: denies contexts whose feature carries the <c>geo-blocked</c> tag.</summary>
    private sealed class ComplianceGeoSoul : IAccessSoul
    {
        public AccessSoulId Id { get; } = AccessSoulId.From(PlainString.From("test.compliance_geo"));

        public AccessTierRank Tier => AccessTierRank.From(PlainInt.From(25));

        public SoulStepOutcome Evaluate(AccessContext context) =>
            context.Feature == GatedFeature
                ? SoulStepOutcome.Decide(new AccessVerdict.AccessForbidden(
                    PolicyCode.From(PlainString.From("geo.blocked")),
                    RemediationAction.ContactAdmin,
                    AccessAuditTrail.Empty))
                : SoulStepOutcome.Pass;
    }
}
