using System.Globalization;
using System.Text.RegularExpressions;
using MostaqlK.Core.Conventions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Primitives;

/// <summary>
/// Ordered inclusive numeric range extracted from raw amount text.
/// </summary>
public readonly record struct DecimalRange(decimal Min, decimal Max);

/// <summary>
/// Single-origin parser for extracting ordered <see cref="DecimalRange"/> values from raw text
/// (including comma/space/NBSP-grouped decimals and Unicode numerals).
/// </summary>
public static partial class DecimalRangeParser
{
    [GeneratedRegex(@"(?:\d{1,3}(?:[,\u00A0\u202F ]\d{3})+(?!\d)|\d[\d,]*)(?:\.\d+)?", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex AmountPattern();

    /// <summary>
    /// Extracts up to the first two numeric amounts from <paramref name="raw"/> using
    /// <see cref="CultureInfo.InvariantCulture"/>. Returns <see langword="null"/> on blank or
    /// numberless input, <c>(single, single)</c> for one number, or <c>(Min, Max)</c> ordered
    /// low-to-high for two or more numbers.
    /// </summary>
    public static DecimalRange? TryParseRange(PlainString? raw)
    {
        if (Presence.IsBlank(raw ?? PlainString.Empty).Value)
        {
            return null;
        }

        string ascii = TextNormalization.ToAsciiDigits(raw).Value;
        var amounts = new List<decimal>(2);

        foreach (Match match in AmountPattern().Matches(ascii))
        {
            string normalized = match.Value
                .Replace(",", string.Empty, StringComparison.Ordinal)
                .Replace(" ", string.Empty, StringComparison.Ordinal)
                .Replace("\u00A0", string.Empty, StringComparison.Ordinal)
                .Replace("\u202F", string.Empty, StringComparison.Ordinal);
            if (decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal amount))
            {
                amounts.Add(amount);
                if (amounts.Count == 2)
                {
                    break;
                }
            }
        }

        if (amounts.Count == 0)
        {
            return null;
        }

        if (amounts.Count == 1)
        {
            return new DecimalRange(amounts[0], amounts[0]);
        }

        decimal low = Math.Min(amounts[0], amounts[1]);
        decimal high = Math.Max(amounts[0], amounts[1]);
        return new DecimalRange(low, high);
    }
}
