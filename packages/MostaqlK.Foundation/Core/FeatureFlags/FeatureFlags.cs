using MostaqlK.Core.Primitives;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Canonical feature flag keys, safe defaults, and key-mapping helpers (<c>lite</c> tier).
/// </summary>
public static class FeatureFlags
{
    // owner: platform · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey CorePersonalization { get; } =
        FeatureFlagKey.From(PlainString.From("core.personalization"));

    // owner: platform · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey CoreBidHistory { get; } =
        FeatureFlagKey.From(PlainString.From("core.bid_history"));

    // owner: platform · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey CoreParityMetrics { get; } =
        FeatureFlagKey.From(PlainString.From("core.parity_metrics"));

    // owner: mobile · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey MobileBackgroundPolling { get; } =
        FeatureFlagKey.From(PlainString.From("mobile.background_polling"));

    // owner: admin · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey PlatformApiV1 { get; } =
        FeatureFlagKey.From(PlainString.From("platform.api_v1"));

    // owner: telegram · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey TelegramBotDelivery { get; } =
        FeatureFlagKey.From(PlainString.From("telegram.bot_delivery"));

    // owner: telegram · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey TelegramNewSignups { get; } =
        FeatureFlagKey.From(PlainString.From("telegram.new_signups"));

    // owner: telegram · type: release · review-by: 2027-06-01
    public static FeatureFlagKey TelegramDigestBatching { get; } =
        FeatureFlagKey.From(PlainString.From("telegram.digest_batching"));

    // owner: telegram · type: release · review-by: 2027-06-01
    public static FeatureFlagKey TelegramWebhookMode { get; } =
        FeatureFlagKey.From(PlainString.From("telegram.webhook_mode"));

    // owner: telegram · type: release · review-by: 2027-06-01
    public static FeatureFlagKey TelegramSavedQueries { get; } =
        FeatureFlagKey.From(PlainString.From("telegram.saved_queries"));

    /// <summary>
    /// Built-in flag defaults. Ops flags default enabled; release flags default disabled.
    /// </summary>
    public static IReadOnlyDictionary<FeatureFlagKey, PlainBool> Defaults { get; } =
        new Dictionary<FeatureFlagKey, PlainBool>
        {
            [CorePersonalization] = PlainBool.True,
            [CoreBidHistory] = PlainBool.True,
            [CoreParityMetrics] = PlainBool.True,
            [MobileBackgroundPolling] = PlainBool.True,
            [PlatformApiV1] = PlainBool.True,
            [TelegramBotDelivery] = PlainBool.True,
            [TelegramNewSignups] = PlainBool.True,
            [TelegramDigestBatching] = PlainBool.False,
            [TelegramWebhookMode] = PlainBool.False,
            [TelegramSavedQueries] = PlainBool.False,
        }.AsReadOnly();

    /// <summary>
    /// Maps a typed <paramref name="flagKey"/> to its environment variable override name.
    /// </summary>
    public static NonEmptyString ToEnvironmentVariableName(FeatureFlagKey flagKey)
    {
        if (flagKey == default)
        {
            throw new ArgumentException("FeatureFlagKey must be initialized.", nameof(flagKey));
        }

        return NonEmptyString.From(PlainString.From(
            Core.Environment.EnvironmentVariableNames.FeatureFlagPrefix
            + flagKey.ToString().ToUpperInvariant().Replace('.', '_').Replace('-', '_')));
    }

    /// <summary>
    /// Maps a typed <paramref name="flagKey"/> to its global settings key in <c>preferences.dat</c>.
    /// </summary>
    public static SettingKey ToSettingsKey(FeatureFlagKey flagKey)
    {
        if (flagKey == default)
        {
            throw new ArgumentException("FeatureFlagKey must be initialized.", nameof(flagKey));
        }

        return SettingKey.From(PlainString.From(
            "ff_" + TextNormalization.CanonicalKey(flagKey.AsPlain()).Value.Replace('.', '_').Replace('-', '_')));
    }
}
