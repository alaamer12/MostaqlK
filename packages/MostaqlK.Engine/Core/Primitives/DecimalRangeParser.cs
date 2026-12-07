using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MostaqlK.Core.Conventions;

namespace MostaqlK.Core.Primitives;

/// <summary>
/// Ordered inclusive numeric range extracted from raw amount text.
/// </summary>
public readonly record struct DecimalRange(decimal Min, decimal Max);

/// <summary>
/// Single-origin parser for extracting ordered <see cref="DecimalRange"/> values from raw text
/// (including comma-grouped decimals and Arabic-Indic numerals).
/// </summary>
public static partial class DecimalRangeParser
{
    [GeneratedRegex(@"\d[\d,]*(?:\.\d+)?", RegexOptions.CultureInvariant)]
    private static partial Regex AmountPattern();

    /// <summary>
    /// Extracts up to the first two numeric amounts from <paramref name="raw"/> using
    /// <see cref="CultureInfo.InvariantCulture"/>. Returns <see langword="null"/> on blank or
    /// numberless input, <c>(single, single)</c> for one number, or <c>(Min, Max)</c> ordered
    /// low-to-high for two or more numbers.
    /// </summary>
    public static DecimalRange? TryParseRange(string? raw)
    {
        if (Presence.IsBlank(raw))
        {
            return null;
        }

        string ascii = NormalizeDigits(raw);
        var amounts = new List<decimal>(2);

        foreach (Match match in AmountPattern().Matches(ascii))
        {
            string normalized = match.Value.Replace(",", string.Empty, StringComparison.Ordinal);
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

    private static string NormalizeDigits(string value)
    {
        StringBuilder? builder = null;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            char? ascii = c switch
            {
                >= '\u0660' and <= '\u0669' => (char)('0' + (c - '\u0660')),
                >= '\u06F0' and <= '\u06F9' => (char)('0' + (c - '\u06F0')),
                _ => null,
            };

            if (ascii is { } replacement)
            {
                builder ??= new StringBuilder(value, 0, i, value.Length);
                builder.Append(replacement);
            }
            else if (builder is not null)
            {
                builder.Append(c);
            }
        }

        return builder is null ? value : builder.ToString();
    }
}
