using MostaqlK.Core.Capabilities;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Access;

/// <summary>
/// Single composition point for the ADR-0021 access vessel: every host builds
/// the same six-soul fixed-tier ladder — <c>/ff</c> flag → security/RBAC →
/// host capability → <c>/fc</c> source capability → entitlement plan → usage
/// quota — in tier order. Souls whose backing probe/policy is absent are
/// omitted; an omitted soul is exactly a probe that always passes, so a host
/// without commercial plumbing behaves as ungated rather than failing open.
/// </summary>
public static class AccessPipelineComposition
{
    /// <summary>Builds the pipeline for a host.</summary>
    /// <param name="flags">Surface-scoped flag evaluator for the Tier-10 soul.</param>
    /// <param name="flagResolver">Maps the evaluated feature to its gate flag; <see langword="null"/> = ungated.</param>
    /// <param name="securityProbe">Tier-20 probe; <see langword="null"/> = no RBAC layer.</param>
    /// <param name="hostProbe">Tier-30 probe; <see langword="null"/> = every host passes.</param>
    /// <param name="capabilityEvaluator">Tier-40 resolver producing <see cref="CapabilityEvaluation"/>; <see langword="null"/> = no source gate.</param>
    /// <param name="entitlementPolicy">Tier-50 plan policy; <see langword="null"/> = no commercial gate.</param>
    /// <param name="quotaMetricResolver">Tier-60 metric mapping; <see langword="null"/> = unmetered.</param>
    /// <param name="quotaActionResolver">Tier-60 upgrade-action mapping.</param>
    /// <param name="extraSouls">Additional souls inserted by the builder's tier ordering.</param>
    public static AccessPipeline Create(
        IFeatureFlagEvaluator flags,
        Func<AccessContext, FeatureFlagKey?>? flagResolver = null,
        ISecurityPolicyProbe? securityProbe = null,
        IHostCapabilityProbe? hostProbe = null,
        Func<AccessContext, CapabilityEvaluation>? capabilityEvaluator = null,
        IEntitlementPolicy? entitlementPolicy = null,
        Func<AccessContext, QuotaMetricId?>? quotaMetricResolver = null,
        Func<AccessContext, UpgradeActionKey?>? quotaActionResolver = null,
        IEnumerable<IAccessSoul>? extraSouls = null)
    {
        ArgumentNullException.ThrowIfNull(flags);

        var builder = new AccessPipelineBuilder();

        if (flagResolver is not null)
        {
            builder.AddSoul(new FeatureFlagSoul(flags, flagResolver));
        }

        if (securityProbe is not null)
        {
            builder.AddSoul(new SecurityPolicySoul(securityProbe));
        }

        if (hostProbe is not null)
        {
            builder.AddSoul(new HostCapabilitySoul(hostProbe));
        }

        if (capabilityEvaluator is not null)
        {
            builder.AddSoul(new SourceCapabilitySoul(capabilityEvaluator));
        }

        if (entitlementPolicy is not null)
        {
            builder.AddSoul(new EntitlementPlanSoul(entitlementPolicy));
        }

        if (quotaMetricResolver is not null)
        {
            builder.AddSoul(new UsageQuotaSoul(quotaMetricResolver, quotaActionResolver ?? (_ => null)));
        }

        if (extraSouls is not null)
        {
            foreach (var soul in extraSouls)
            {
                builder.AddSoul(soul);
            }
        }

        return builder.Build();
    }
}
