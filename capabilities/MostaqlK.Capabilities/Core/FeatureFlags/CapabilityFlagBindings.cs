using MostaqlK.Core.FeatureFlags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Capabilities;

/// <summary>
/// External capability → <c>/ff</c> flag bindings. Keeps <see cref="SourceCapabilityManifest"/>
/// declarations pure (zero flag knowledge): a manifest states what a source structurally exposes,
/// this registry states which runtime flag gates a capability. Composition happens only in
/// <see cref="CapabilityEvaluator.EvaluateEffective"/>.
/// </summary>
public static class CapabilityFlagBindings
{
    private static readonly IReadOnlyDictionary<CapabilityId, FeatureFlagKey> Bindings =
        new Dictionary<CapabilityId, FeatureFlagKey>
        {
            // The sources module kill-switch gates every catalog surface capability.
            [CapabilityCatalog.CatalogProjects] = MostaqlKFlags.OpsSourcesModule,
            [CapabilityCatalog.CatalogServices] = MostaqlKFlags.OpsSourcesModule,
            // Analytics/personalization capabilities gate behind their owning ops flags.
            [CapabilityCatalog.BidderProfiles] = MostaqlKFlags.OpsAnalyticsBidHistory,
            [CapabilityCatalog.SniperScoring] = MostaqlKFlags.OpsPersonalizationModule,
        };

    /// <summary>All registered capability → flag bindings.</summary>
    public static IReadOnlyDictionary<CapabilityId, FeatureFlagKey> All => Bindings;

    /// <summary>
    /// Returns the <see cref="FeatureFlagKey"/> gating <paramref name="capabilityId"/>,
    /// or <see langword="null"/> when the capability is not flag-bound.
    /// </summary>
    public static FeatureFlagKey? FlagFor(CapabilityId capabilityId) =>
        Bindings.TryGetValue(capabilityId, out FeatureFlagKey flag) ? flag : null;

    /// <summary>
    /// Returns the flag that gates <paramref name="capabilityId"/> — the explicit
    /// <paramref name="gateFlag"/> when supplied, else the registered binding.
    /// </summary>
    public static FeatureFlagKey? ResolveGateFlag(CapabilityId capabilityId, FeatureFlagKey? gateFlag = null) =>
        gateFlag ?? FlagFor(capabilityId);
}
