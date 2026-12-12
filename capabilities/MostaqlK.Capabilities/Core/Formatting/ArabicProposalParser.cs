using System.Globalization;
using System.Text.RegularExpressions;
using MostaqlK.Core.Utilities;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Formatting;

/// <summary>
/// Authoritative single ground for parsing and canonical Arabic pluralization of proposal counts.
/// Handles singular, dual, and plural forms ("عرض واحد", "عرضان", "3-10 عروض", "11+ عرضاً").
/// </summary>
public static class ArabicProposalParser
{
    private static readonly Regex DigitRegex = new(@"\d+", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    /// <summary>
    /// Formats a proposal count into canonical Arabic wording:
    /// 0 -> "0 عرض"
    /// 1 -> "عرض واحد"
    /// 2 -> "عرضان"
    /// 3..10 -> "{count} عروض"
    /// 11+ -> "{count} عرضاً"
    /// </summary>
    public static NonEmptyString Format(ProposalCount count)
    {
        int value = count.Primitive.Value;
        string num = value.ToString(CultureInfo.InvariantCulture);
        string formatted = value switch
        {
            <= 0 => "0 عرض",
            1 => "عرض واحد",
            2 => "عرضان",
            >= 3 and <= 10 => $"{num} عروض",
            _ => $"{num} عرضاً",
        };
        return NonEmptyString.From(PlainString.From(formatted));
    }

    /// <summary>
    /// Parses an Arabic proposal count string into a numeric value and the original text.
    /// Handles cases like "عرض واحد", "عرضان", "3 عروض", "أضف أول عرض".
    /// </summary>
    public static (ProposalCount Number, PlainString Text) Parse(PlainString? input)
    {
        if (input is not { } rawInput || rawInput.IsNullOrWhiteSpace)
        {
            return (ProposalCount.From(PlainInt.From(0)), PlainString.Empty);
        }

        // 0. Clean input from HTML tags and common surrounding symbols/quotes that might
        // leak from attribute-heavy or redesigned markup.
        string text = StringNormalization.CleanHtml(rawInput).Value;
        PlainString plainText = PlainString.From(text);

        string normalizedText = StringNormalization.NormalizeLabel(plainText).Value;
        string asciiText = StringNormalization.ToAsciiDigits(PlainString.From(normalizedText)).Value;

        // 1. Check for specific non-numeric markers
        if (normalizedText.Contains("اضف اول عرض"))
        {
            return (ProposalCount.From(PlainInt.From(0)), plainText);
        }

        // 2. Check for singular/dual words
        if (normalizedText.Contains("عرض واحد") || string.Equals(normalizedText, "عرض", StringComparison.Ordinal))
        {
            return (ProposalCount.From(PlainInt.From(1)), plainText);
        }

        if (normalizedText.Contains("عرضان") || normalizedText.Contains("عرضين"))
        {
            return (ProposalCount.From(PlainInt.From(2)), plainText);
        }

        // 3. Extract digits for cases like "5 عروض" or "10 عرض"
        Match match = DigitRegex.Match(asciiText);
        if (match.Success && int.TryParse(match.Value, System.Globalization.CultureInfo.InvariantCulture, out int number))
        {
            return (ProposalCount.From(PlainInt.From(Math.Max(0, number))), plainText);
        }

        // 4. Last resort: if it contains "عرض" but no digits/markers, it might be 1?
        // But Mostaql is usually explicit. 
        if (text.Contains("عرض"))
        {
            // If we didn't match digits, and it's not "واحد" or dual, it might just be "عرض" (1)
            // or some other form. Let's be conservative.
            return (ProposalCount.From(PlainInt.From(0)), plainText);
        }

        return (ProposalCount.From(PlainInt.From(0)), plainText);
    }
}
