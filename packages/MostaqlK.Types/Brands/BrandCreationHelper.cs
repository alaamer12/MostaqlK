using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Shared creation and regex-pattern validation helpers for Tier 2 branded primitives.
/// </summary>
internal static class BrandCreationHelper
{
    public static bool TryParseLowercasePattern(PlainString input, Regex pattern, out LowercaseString result)
    {
        if (!LowercaseString.TryFromNormalized(input.Trim(), out LowercaseString lowered)
            || !lowered.Matches(pattern))
        {
            result = default;
            return false;
        }

        result = lowered;
        return true;
    }

    public static LowercaseString ParseLowercasePattern(PlainString input, Regex pattern, NonEmptyString label)
    {
        if (!LowercaseString.TryFromNormalized(input.Trim(), out LowercaseString lowered))
        {
            throw new ArgumentException($"{label} must be non-blank.", nameof(input));
        }

        if (!lowered.Matches(pattern))
        {
            throw new ArgumentException($"Invalid {label} '{input}'.", nameof(input));
        }

        return lowered;
    }

    public static bool TryParseUppercasePattern(PlainString input, Regex pattern, out UppercaseString result)
    {
        if (!UppercaseString.TryFromNormalized(input.Trim(), out UppercaseString upper)
            || !upper.Matches(pattern))
        {
            result = default;
            return false;
        }

        result = upper;
        return true;
    }

    public static UppercaseString ParseUppercasePattern(PlainString input, Regex pattern, NonEmptyString label)
    {
        if (!UppercaseString.TryFromNormalized(input.Trim(), out UppercaseString upper))
        {
            throw new ArgumentException($"{label} must be non-blank.", nameof(input));
        }

        if (!upper.Matches(pattern))
        {
            throw new ArgumentException($"Invalid {label} '{input}'.", nameof(input));
        }

        return upper;
    }

    public static bool TryParseTrimmedNonEmpty(PlainString input, out NonEmptyString result) =>
        NonEmptyString.TryFrom(input.Trim(), out result);

    /// <summary>
    /// UTF-16 well-formedness: unpaired surrogates are not valid Unicode —
    /// <c>Uri.TryCreate</c> accepts them, but every downstream sink (SQLite UTF-8 binding,
    /// JSON, HTML) either rejects or silently rewrites them, so URL brands refuse them.
    /// </summary>
    public static PlainBool IsWellFormedUtf16(PlainString value)
    {
        var text = value.Value;
        var i = 0;
        while (i < text.Length)
        {
            if (char.IsHighSurrogate(text[i]))
            {
                if (i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1]))
                {
                    return PlainBool.False;
                }

                i += 2;
            }
            else if (char.IsLowSurrogate(text[i]))
            {
                return PlainBool.False;
            }
            else
            {
                i++;
            }
        }

        return PlainBool.True;
    }

    public static NonEmptyString ParseTrimmedNonEmpty(PlainString input, NonEmptyString label)
    {
        if (!NonEmptyString.TryFrom(input.Trim(), out NonEmptyString nonEmpty))
        {
            throw new ArgumentException($"{label} must be non-blank.", nameof(input));
        }

        return nonEmpty;
    }
}
