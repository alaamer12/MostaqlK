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

    /// <summary>
    /// Built-in flag defaults. All declared flags are enabled (<see cref="PlainBool.True"/>) by default.
    /// </summary>
    public static IReadOnlyDictionary<FeatureFlagKey, PlainBool> Defaults { get; } =
        new Dictionary<FeatureFlagKey, PlainBool>
        {
            [CorePersonalization] = PlainBool.True,
            [CoreBidHistory] = PlainBool.True,
            [CoreParityMetrics] = PlainBool.True,
            [MobileBackgroundPolling] = PlainBool.True,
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
            "MOSTAQLK_FF_" + flagKey.ToString().ToUpperInvariant().Replace('.', '_').Replace('-', '_')));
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
