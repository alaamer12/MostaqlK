using MostaqlK.Core.Environment;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Runtime.Features.Flags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Test-side flag catalog: the cross-surface <see cref="MostaqlKFlags"/> catalog
/// plus host-owned key definitions mirroring <c>MobileFlags</c>/<c>AdminFlags</c>/
/// <c>TelegramFlags</c> (the test project cannot reference the app assemblies).
/// Exposes the canonical keys under their retired lite names so migrated tests
/// keep reading naturally.
/// </summary>
internal static class TestFlags
{
    private static FeatureFlagKey Key(string raw) => FeatureFlagKey.From(PlainString.From(raw));

    public static FeatureFlagKey CorePersonalization { get; } = MostaqlKFlags.OpsPersonalizationModule;
    public static FeatureFlagKey CoreBidHistory { get; } = MostaqlKFlags.OpsAnalyticsBidHistory;
    public static FeatureFlagKey CoreParityMetrics { get; } = MostaqlKFlags.OpsDiagnosticsParityMetrics;
    public static FeatureFlagKey MobileBackgroundPolling { get; } = Key("ops.mobile.background_polling.enabled");
    public static FeatureFlagKey PlatformApiV1 { get; } = Key("ops.platform_api.v1.enabled");
    public static FeatureFlagKey TelegramBotDelivery { get; } = Key("ops.telegram.delivery.enabled");
    public static FeatureFlagKey TelegramNewSignups { get; } = Key("ops.telegram.signups.enabled");
    public static FeatureFlagKey TelegramDigestBatching { get; } = Key("rel.telegram.delivery.digest_batching");
    public static FeatureFlagKey TelegramWebhookMode { get; } = Key("rel.telegram.transport.webhook_mode");
    public static FeatureFlagKey TelegramSavedQueries { get; } = Key("rel.telegram.queries.saved_queries");

    private static FeatureFlagDefinition Def(
        FeatureFlagKey key,
        FlagType type,
        PlainBool safeDefault,
        FeatureFlagKey? parent = null,
        string owner = "test") =>
        new(
            key,
            type,
            FlagMode.SoftGate,
            type == FlagType.Release ? FlagStatus.RollingOut : FlagStatus.On,
            parent,
            NonEmptyString.From(PlainString.From(owner)),
            safeDefault,
            PlainString.From("2027-06-01"),
            type == FlagType.Release ? NonEmptyString.From(PlainString.From("TEST-1")) : null,
            NonEmptyString.From(PlainString.From($"Test flag '{key}'.")));

    /// <summary>Catalog covering every key the engine tests exercise.</summary>
    public static FlagCatalog Catalog { get; } = MostaqlKFlags.Catalog.Merge(FlagCatalog.Create(
    [
        Def(MobileBackgroundPolling, FlagType.Ops, PlainBool.True, owner: "mobile"),
        Def(PlatformApiV1, FlagType.Ops, PlainBool.True, owner: "admin"),
        Def(Key("ops.telegram.module.enabled"), FlagType.Ops, PlainBool.True, owner: "telegram"),
        Def(TelegramBotDelivery, FlagType.Ops, PlainBool.True, Key("ops.telegram.module.enabled"), "telegram"),
        Def(TelegramNewSignups, FlagType.Ops, PlainBool.True, Key("ops.telegram.module.enabled"), "telegram"),
        Def(TelegramDigestBatching, FlagType.Release, PlainBool.False, TelegramBotDelivery, "telegram"),
        Def(TelegramWebhookMode, FlagType.Release, PlainBool.False, Key("ops.telegram.module.enabled"), "telegram"),
        Def(TelegramSavedQueries, FlagType.Release, PlainBool.False, Key("ops.telegram.module.enabled"), "telegram"),
    ]));

    /// <summary>
    /// Creates a <see cref="RuntimeFeatureFlagEvaluator"/> over <see cref="Catalog"/>.
    /// Constructs under <see cref="EnvironmentMode.Test"/> ambient so the settings
    /// <c>ff_*</c> override source is permitted (production/staging hosts ignore it);
    /// the previous ambient mode is restored immediately after construction.
    /// </summary>
    public static RuntimeFeatureFlagEvaluator Create(
        FeatureSurface surface,
        ISettingsRepository? settings = null,
        IReadOnlyDictionary<FeatureFlagKey, PlainBool>? runtimeOverrides = null,
        Func<NonEmptyString, PlainString?>? readEnv = null)
    {
        var previous = EnvironmentContext.Mode;
        EnvironmentContext.Use(EnvironmentMode.Test);
        try
        {
            return new RuntimeFeatureFlagEvaluator(
                surface,
                Catalog,
                settings: settings,
                runtimeOverrides: runtimeOverrides,
                readEnv: readEnv);
        }
        finally
        {
            EnvironmentContext.Use(previous);
        }
    }
}
