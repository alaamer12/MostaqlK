using MostaqlK.Core.Conventions;
using MostaqlK.Types.Primitives;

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
    public static bool TryParse<TEnum>(PlainString? raw, out TEnum parsed, PlainBool? ignoreCase = null)
        where TEnum : struct, Enum
    {
        PlainString v = raw ?? PlainString.Empty;
        if (Presence.IsBlank(v).Value)
        {
            parsed = default;
            return false;
        }

        return Enum.TryParse(v.Value.Trim(), ignoreCase?.Value ?? true, out parsed) && Enum.IsDefined(parsed);
    }

    /// <summary>
    /// Parses <paramref name="raw"/> into <typeparamref name="TEnum"/> and verifies that the
    /// value is defined by the enum; returns <paramref name="fallback"/> on blank, invalid,
    /// or undefined numeric inputs.
    /// </summary>
    public static TEnum TryParseOrDefault<TEnum>(PlainString? raw, TEnum fallback, PlainBool? ignoreCase = null)
        where TEnum : struct, Enum =>
        TryParse(raw, out TEnum parsed, ignoreCase) ? parsed : fallback;

    /// <summary>
    /// Strictly parses a configuration value for <paramref name="settingName"/>, throwing
    /// <see cref="ArgumentException"/> naming <paramref name="settingName"/> if the value
    /// is blank, unparseable, or not a defined member of <typeparamref name="TEnum"/>.
    /// </summary>
    public static TEnum ParseConfigStrict<TEnum>(PlainString? raw, PlainString settingName)
        where TEnum : struct, Enum
    {
        PlainString v = raw ?? PlainString.Empty;
        if (Presence.IsBlank(v).Value)
        {
            throw new ArgumentException(
                $"Configuration setting '{settingName}' cannot be blank for {typeof(TEnum).Name}.",
                settingName.Value);
        }

        if (!TryParse(v, out TEnum parsed))
        {
            throw new ArgumentException(
                $"Configuration setting '{settingName}' has invalid value '{v}' for {typeof(TEnum).Name}.",
                settingName.Value);
        }

        return parsed;
    }
}
