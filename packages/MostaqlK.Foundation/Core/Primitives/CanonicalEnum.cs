using MostaqlK.Core.Conventions;

namespace MostaqlK.Core.Primitives;

/// <summary>
/// Single-origin enum parsing with distinct contracts for untrusted data (total fallback)
/// versus startup/settings configuration (fail-fast).
/// </summary>
public static class CanonicalEnum
{
    /// <summary>
    /// Attempts to parse <paramref name="raw"/> into <typeparamref name="TEnum"/> and verifies
    /// that the value is defined by <typeparamref name="TEnum"/>. Rejects blank strings and
    /// undefined numeric values.
    /// </summary>
    public static bool TryParse<TEnum>(string? raw, out TEnum parsed, bool ignoreCase = true)
        where TEnum : struct, Enum
    {
        if (Presence.IsBlank(raw))
        {
            parsed = default;
            return false;
        }

        return Enum.TryParse(raw.Trim(), ignoreCase, out parsed) && Enum.IsDefined(parsed);
    }

    /// <summary>
    /// Parses <paramref name="raw"/> into <typeparamref name="TEnum"/> and verifies that the
    /// value is defined by the enum; returns <paramref name="fallback"/> on blank, invalid,
    /// or undefined numeric inputs.
    /// </summary>
    public static TEnum TryParseOrDefault<TEnum>(string? raw, TEnum fallback, bool ignoreCase = true)
        where TEnum : struct, Enum =>
        TryParse(raw, out TEnum parsed, ignoreCase) ? parsed : fallback;

    /// <summary>
    /// Strictly parses a configuration value for <paramref name="settingName"/>, throwing
    /// <see cref="ArgumentException"/> naming <paramref name="settingName"/> if the value
    /// is blank, unparseable, or not a defined member of <typeparamref name="TEnum"/>.
    /// </summary>
    public static TEnum ParseConfigStrict<TEnum>(string? raw, string settingName)
        where TEnum : struct, Enum
    {
        if (Presence.IsBlank(raw))
        {
            throw new ArgumentException(
                $"Configuration setting '{settingName}' cannot be blank for {typeof(TEnum).Name}.",
                settingName);
        }

        if (!TryParse(raw, out TEnum parsed, ignoreCase: true))
        {
            throw new ArgumentException(
                $"Configuration setting '{settingName}' has invalid value '{raw}' for {typeof(TEnum).Name}.",
                settingName);
        }

        return parsed;
    }
}
