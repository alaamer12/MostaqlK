using MostaqlK.Core.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Canonical feature flag keys, safe defaults, and key-mapping helpers (<c>lite</c> tier).
/// </summary>
public static class FeatureFlags
{
    // owner: platform · type: ops · review-by: 2027-06-01
    public const string CorePersonalization = "core.personalization";

    // owner: platform · type: ops · review-by: 2027-06-01
    public const string CoreBidHistory = "core.bid_history";

    /// <summary>
    /// Built-in flag defaults. All declared flags are enabled (<see langword="true"/>) by default.
    /// </summary>
    public static IReadOnlyDictionary<string, bool> Defaults { get; } =
        new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            [CorePersonalization] = true,
            [CoreBidHistory] = true
        }.AsReadOnly();

    /// <summary>
    /// Maps a flag key to its environment variable override name.
    /// </summary>
    public static string ToEnvironmentVariableName(string flagKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(flagKey);
        return "MOSTAQLK_FF_" + flagKey.Trim().ToUpperInvariant().Replace('.', '_').Replace('-', '_');
    }

    /// <summary>
    /// Maps a flag key to its global settings key in <c>preferences.dat</c>.
    /// </summary>
    public static string ToSettingsKey(string flagKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(flagKey);
        return "ff_" + TextNormalization.CanonicalKey(flagKey).Replace('.', '_');
    }
}
