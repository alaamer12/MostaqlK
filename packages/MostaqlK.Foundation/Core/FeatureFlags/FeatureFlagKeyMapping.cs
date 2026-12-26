using MostaqlK.Core.Primitives;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Derives the transport names for a flag key: the <c>MOSTAQLK_FF_*</c>
/// environment variable and the <c>ff_*</c> global settings key. Generic over any
/// <see cref="FeatureFlagKey"/> — contains no product flag names, so it stays
/// legal inside the zero-domain Foundation tier.
/// </summary>
public static class FeatureFlagKeyMapping
{
    /// <summary>
    /// Maps <paramref name="flagKey"/> to its environment variable override name
    /// (<c>MOSTAQLK_FF_</c> + uppercased key with <c>.'</c>/<c>'-'</c> → <c>'_'</c>).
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
    /// Maps <paramref name="flagKey"/> to its global settings key in
    /// <c>preferences.dat</c> (<c>ff_</c> + canonicalized key).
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
