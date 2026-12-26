using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Total boolean parser for flag transport values (env vars, settings, wire
/// payloads). Accepts <c>true/1/on</c> and <c>false/0/off</c> case-insensitively
/// after trimming; every other input — including unset — returns
/// <see langword="false"/> with <see langword="false"/> from
/// <see cref="TryParse"/> so callers fall through the precedence chain instead
/// of throwing on messy input.
/// </summary>
public static class FlagBooleanParser
{
    /// <summary>Attempts to parse <paramref name="raw"/> as a flag boolean.</summary>
    public static bool TryParse(PlainString? raw, out PlainBool value)
    {
        if (raw is not { } text)
        {
            value = PlainBool.False;
            return false;
        }

        var normalized = text.Trim().Value;
        if (normalized.Length == 0)
        {
            value = PlainBool.False;
            return false;
        }

        if (string.Equals(normalized, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "1", StringComparison.Ordinal)
            || string.Equals(normalized, "on", StringComparison.OrdinalIgnoreCase))
        {
            value = PlainBool.True;
            return true;
        }

        if (string.Equals(normalized, "false", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "0", StringComparison.Ordinal)
            || string.Equals(normalized, "off", StringComparison.OrdinalIgnoreCase))
        {
            value = PlainBool.False;
            return true;
        }

        value = PlainBool.False;
        return false;
    }
}
