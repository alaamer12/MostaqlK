using MostaqlK.Core.FeatureFlags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Cross-surface product flag catalog owned by <c>capabilities/MostaqlK.Capabilities</c>:
/// the master sources-module switch, personalization, analytics, diagnostics, and
/// per-source release rollouts. Host-only flags (<c>ops.mobile.*</c>,
/// <c>ops.platform_api.*</c>, <c>ops.telegram.*</c>) live in their owning apps —
/// never here. Scale-tier keys follow <c>&lt;type&gt;.&lt;domain&gt;.&lt;sub&gt;.&lt;scope&gt;</c>.
/// </summary>
public static class MostaqlKFlags
{
    private static FeatureFlagKey Key(string raw) => FeatureFlagKey.From(PlainString.From(raw));

    // owner: platform · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey OpsSourcesModule { get; } = Key("ops.sources.module.enabled");

    // owner: platform · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey OpsPersonalizationModule { get; } = Key("ops.personalization.module.enabled");

    // owner: platform · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey OpsAnalyticsBidHistory { get; } = Key("ops.analytics.bid_history.enabled");

    // owner: platform · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey OpsDiagnosticsParityMetrics { get; } = Key("ops.diagnostics.parity_metrics.enabled");

    // owner: core-pipeline · type: ops · review-by: 2027-06-30 · cleanup: FLOW-101
    public static FeatureFlagKey OpsFlowAdaptiveGovernor { get; } = Key("ops.flow.adaptive_governor.enabled");

    // owner: core-storage · type: ops · review-by: 2027-06-30 · cleanup: FLOW-102
    public static FeatureFlagKey OpsFlowWriteCoalescing { get; } = Key("ops.flow.write_coalescing.enabled");

    // owner: mobile-platform · type: release · review-by: 2027-09-30 · cleanup: FLOW-103
    public static FeatureFlagKey RelMobileCloudPushMode { get; } = Key("rel.mobile.cloud_push_mode.enabled");

    // owner: platform · type: release · review-by: 2027-06-01 · cleanup: SRC-001
    public static FeatureFlagKey RelSourcesMostaql { get; } = Key("rel.sources.mostaql.enabled");

    // owner: platform · type: release · review-by: 2027-06-01 · cleanup: SRC-002
    public static FeatureFlagKey RelSourcesNafezly { get; } = Key("rel.sources.nafezly.enabled");

    // owner: platform · type: release · review-by: 2027-06-01 · cleanup: SRC-101
    public static FeatureFlagKey RelSourcesUpwork { get; } = Key("rel.sources.upwork.enabled");

    // owner: platform · type: release · review-by: 2027-06-01 · cleanup: SRC-102
    public static FeatureFlagKey RelSourcesElharefa { get; } = Key("rel.sources.elharefa.enabled");

    private static FeatureFlagDefinition Def(
        FeatureFlagKey key,
        FlagType type,
        PlainBool safeDefault,
        FeatureFlagKey? parent = null,
        NonEmptyString? cleanupTicket = null,
        FlagStatus? status = null,
        string owner = "platform",
        string reviewBy = "2027-06-01") =>
        new(
            key,
            type,
            FlagMode.SoftGate,
            status ?? (type == FlagType.Release ? FlagStatus.RollingOut : FlagStatus.On),
            parent,
            NonEmptyString.From(PlainString.From(owner)),
            safeDefault,
            PlainString.From(reviewBy),
            cleanupTicket,
            NonEmptyString.From(PlainString.From($"Feature flag '{key}'.")));

    /// <summary>All cross-surface product definitions, in declaration order.</summary>
    public static IReadOnlyList<FeatureFlagDefinition> Definitions { get; } =
    [
        Def(OpsSourcesModule, FlagType.Ops, PlainBool.True),
        Def(OpsPersonalizationModule, FlagType.Ops, PlainBool.True),
        Def(OpsAnalyticsBidHistory, FlagType.Ops, PlainBool.True),
        Def(OpsDiagnosticsParityMetrics, FlagType.Ops, PlainBool.True),
        Def(OpsFlowAdaptiveGovernor, FlagType.Ops, PlainBool.True, OpsSourcesModule,
            NonEmptyString.From(PlainString.From("FLOW-101")),
            status: FlagStatus.On,
            owner: "core-pipeline",
            reviewBy: "2027-06-30"),
        Def(OpsFlowWriteCoalescing, FlagType.Ops, PlainBool.True, OpsSourcesModule,
            NonEmptyString.From(PlainString.From("FLOW-102")),
            status: FlagStatus.On,
            owner: "core-storage",
            reviewBy: "2027-06-30"),
        Def(RelMobileCloudPushMode, FlagType.Release, PlainBool.False, OpsSourcesModule,
            NonEmptyString.From(PlainString.From("FLOW-103")),
            status: FlagStatus.Draft,
            owner: "mobile-platform",
            reviewBy: "2027-09-30"),
        Def(RelSourcesMostaql, FlagType.Release, PlainBool.True, OpsSourcesModule,
            NonEmptyString.From(PlainString.From("SRC-001")),
            status: FlagStatus.On),
        Def(RelSourcesNafezly, FlagType.Release, PlainBool.True, OpsSourcesModule,
            NonEmptyString.From(PlainString.From("SRC-002")),
            status: FlagStatus.On),
        Def(RelSourcesUpwork, FlagType.Release, PlainBool.False, OpsSourcesModule,
            NonEmptyString.From(PlainString.From("SRC-101"))),
        Def(RelSourcesElharefa, FlagType.Release, PlainBool.False, OpsSourcesModule,
            NonEmptyString.From(PlainString.From("SRC-102"))),
    ];

    /// <summary>
    /// The compiled catalog for the cross-surface product flags. Additional
    /// per-host catalogs (<c>MobileFlags</c>, <c>AdminFlags</c>,
    /// <c>TelegramFlags</c>) merge in at the host composition root.
    /// </summary>
    public static FlagCatalog Catalog { get; } = FlagCatalog.Create(Definitions);
}
