using System.Globalization;
using System.Text;
using MostaqlK.Core.Conventions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Primitives;

/// <summary>
/// Canonical identifier, digit, BiDi-control, and Unicode diacritic text normalization.
/// </summary>
public static class TextNormalization
{
    /// <summary>
    /// Converts <paramref name="value"/> to its canonical trimmed lowercase key form,
    /// or <see cref="PlainString.Empty"/> when blank.
    /// </summary>
    public static PlainString CanonicalKey(PlainString? value)
    {
        PlainString v = value ?? PlainString.Empty;
        return Presence.IsBlank(v).Value
            ? PlainString.Empty
            : PlainString.From(v.Value.Trim().ToLowerInvariant());
    }

    /// <summary>
    /// Converts Unicode decimal digits across all scripts (Arabic-Indic, Extended Arabic-Indic/Persian,
    /// Devanagari, Thai, Bengali, Fullwidth, etc.) to ASCII <c>'0'..'9'</c>.
    /// Uses a zero-allocation fast path when all characters are 7-bit ASCII.
    /// </summary>
    public static PlainString ToAsciiDigits(PlainString? value)
    {
        string s = (value ?? PlainString.Empty).Value;
        if (s.Length == 0)
        {
            return PlainString.Empty;
        }

        bool allAscii = true;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] > '\x7F')
            {
                allAscii = false;
                break;
            }
        }

        if (allAscii)
        {
            return value ?? PlainString.Empty;
        }

        var builder = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c > '\x7F')
            {
                int digit = CharUnicodeInfo.GetDecimalDigitValue(c);
                if (digit is >= 0 and <= 9)
                {
                    builder.Append((char)('0' + digit));
                    continue;
                }
            }

            builder.Append(c);
        }

        return PlainString.From(builder.ToString());
    }

    /// <summary>
    /// Removes Unicode bidirectional formatting controls, zero-width joiners/spaces,
    /// and BOM markers (<c>U+200B..U+200F</c>, <c>U+202A..U+202E</c>,
    /// <c>U+2066..U+2069</c>, <c>U+FEFF</c>).
    /// </summary>
    public static PlainString StripBidiControls(PlainString? value)
    {
        string s = (value ?? PlainString.Empty).Value;
        if (s.Length == 0)
        {
            return PlainString.Empty;
        }

        int firstControlIndex = -1;
        for (int i = 0; i < s.Length; i++)
        {
            if (IsBidiOrBomControl(s[i]))
            {
                firstControlIndex = i;
                break;
            }
        }

        if (firstControlIndex < 0)
        {
            return value ?? PlainString.Empty;
        }

        var builder = new StringBuilder(s, 0, firstControlIndex, s.Length);
        for (int i = firstControlIndex + 1; i < s.Length; i++)
        {
            char c = s[i];
            if (!IsBidiOrBomControl(c))
            {
                builder.Append(c);
            }
        }

        return PlainString.From(builder.ToString());
    }

    /// <summary>
    /// Strips BiDi/BOM controls, decomposes compatibility diacritics via <see cref="NormalizationForm.FormKD"/>,
    /// removes <see cref="UnicodeCategory.NonSpacingMark"/> characters, folds Latin special letters
    /// (<c>ß/ẞ→ss</c>, <c>ł/Ł→l</c>, <c>ø/Ø→o</c>, <c>đ/Đ→d</c>, <c>æ/Æ→ae</c>, <c>œ/Œ→oe</c>),
    /// and recomposes via <see cref="NormalizationForm.FormC"/>.
    /// </summary>
    public static PlainString FoldUnicodeDiacritics(PlainString? value)
    {
        string stripped = StripBidiControls(value).Value;
        if (stripped.Length == 0)
        {
            return PlainString.Empty;
        }

        string decomposed = stripped.Normalize(NormalizationForm.FormKD);
        var builder = new StringBuilder(decomposed.Length);
        for (int i = 0; i < decomposed.Length; i++)
        {
            char c = decomposed[i];
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            switch (c)
            {
                case 'ß':
                case 'ẞ':
                    builder.Append("ss");
                    break;
                case 'ł':
                case 'Ł':
                    builder.Append('l');
                    break;
                case 'ø':
                case 'Ø':
                    builder.Append('o');
                    break;
                case 'đ':
                case 'Đ':
                    builder.Append('d');
                    break;
                case 'æ':
                case 'Æ':
                    builder.Append("ae");
                    break;
                case 'œ':
                case 'Œ':
                    builder.Append("oe");
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return PlainString.From(builder.ToString().Normalize(NormalizationForm.FormC));
    }

    private static bool IsBidiOrBomControl(char c) =>
        c is '\u200E' or '\u200F'
            or (>= '\u202A' and <= '\u202E')
            or (>= '\u2066' and <= '\u2069')
            or '\uFEFF'
            or (>= '\u200B' and <= '\u200D');
}
