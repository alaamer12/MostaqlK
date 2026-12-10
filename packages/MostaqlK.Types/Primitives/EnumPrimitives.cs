namespace MostaqlK.Types.Primitives;

/// <summary>
/// Tier 1 single-origin enum parser rejecting blank text and undefined numeric values.
/// </summary>
public static class EnumPrimitives
{
    /// <summary>Attempts to parse <paramref name="raw"/> into a defined member of <typeparamref name="TEnum"/>.</summary>
    public static bool TryParse<TEnum>(PlainString raw, out TEnum parsed, bool ignoreCase = true)
        where TEnum : struct, Enum
    {
        if (!NonEmptyString.TryFrom(raw.Trim(), out NonEmptyString nonEmpty))
        {
            parsed = default;
            return false;
        }

        return Enum.TryParse(nonEmpty.Value, ignoreCase, out parsed) && Enum.IsDefined(parsed);
    }

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/> when blank or invalid.</summary>
    public static TEnum TryParseOrDefault<TEnum>(PlainString raw, TEnum fallback, bool ignoreCase = true)
        where TEnum : struct, Enum =>
        TryParse(raw, out TEnum parsed, ignoreCase) ? parsed : fallback;
}
