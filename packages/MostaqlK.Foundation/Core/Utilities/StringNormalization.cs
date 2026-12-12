using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Utilities;

/// <summary>
/// Authoritative single ground for string normalization, Arabic orthographic folding,
/// digit conversion, diacritic stripping, and HTML cleaning.
/// </summary>
public static class StringNormalization
{
    private static readonly Regex ArabicDiacriticsRegex = new(@"[\u064B-\u065F\u0670\u0640]", RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    public static readonly char[] LabelTrimChars = [':', '\uFF1A', '\u061B', ';', '.', '\u060C', ',', '-', '\u2013', '\u2014', ' '];
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex HtmlTagsRegex = new(@"<.*?>", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    /// <summary>Collapse runs of whitespace to a single space and trim.</summary>
    public static PlainString Normalize(PlainString s) =>
        s.IsEmpty ? PlainString.Empty : PlainString.From(WhitespaceRegex.Replace(s.Value, " ").Trim());

    /// <summary>
    /// Converts Unicode decimal digits (Arabic-Indic, Extended Arabic-Indic/Persian, and other scripts)
    /// to ASCII digits (<c>0-9</c>) via <see cref="TextNormalization.ToAsciiDigits"/>.
    /// </summary>
    public static PlainString ToAsciiDigits(PlainString s) =>
        TextNormalization.ToAsciiDigits(s);

    /// <summary>
    /// Removes Arabic diacritics (tashkeel and tatweel).
    /// </summary>
    public static PlainString StripDiacritics(PlainString s) =>
        s.IsEmpty ? PlainString.Empty : PlainString.From(ArabicDiacriticsRegex.Replace(s.Value, string.Empty));

    /// <summary>
    /// Canonical form used to compare Arabic labels regardless of orthographic variations,
    /// trailing colons/punctuation, diacritics, or alef/ya/ta-marbuta spellings.
    /// </summary>
    public static PlainString NormalizeLabel(PlainString s)
    {
        var text = Normalize(s).Value;
        if (text.Length == 0)
        {
            return PlainString.Empty;
        }

        text = StripDiacritics(PlainString.From(text)).Value;
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            sb.Append(c switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ى' => 'ي',
                'ة' => 'ه',
                'ؤ' => 'و',
                'ئ' => 'ي',
                _ => c,
            });
        }

        return PlainString.From(sb.ToString().Trim(LabelTrimChars));
    }

    /// <summary>
    /// De-entitizes HTML entities, removes markup tags, and trims quotes and whitespace.
    /// </summary>
    public static PlainString CleanHtml(PlainString input)
    {
        if (input.IsNullOrWhiteSpace)
        {
            return PlainString.Empty;
        }

        var text = WebUtility.HtmlDecode(input.Value).Trim();
        text = HtmlTagsRegex.Replace(text, string.Empty);
        return PlainString.From(text.Trim('"', '\'', ' ', '\t', '\r', '\n'));
    }
}
