using System.Globalization;
using System.Text.RegularExpressions;
using MostaqlK.Core.Sources;

namespace MostaqlK.Core.Formatting;

/// <summary>
/// Renders the raw <c>projects.budget</c> text (stored verbatim as scraped, e.g.
/// <c>"$250.00 - $500.00"</c>) in the presentation form the mockups specify:
/// <c>"2,500 - 5,500 {currency}"</c> — thousands separator, no decimal places, low value first,
/// then the currency marker supplied by the project's own source descriptor (storage keeps
/// the source string untouched per the no-update policy; only the display layer normalises).
/// <para>
/// The marker's PLACEMENT is descriptor data too, because the two monitored sites print it on opposite
/// sides of the amount (§4.1's measured strings, cited there rather than repeated here): a formatter that
/// always appends silently mislabels the first site's dollars, which is the defect D49 folded into v4 as
/// a requirement instead of a footnote.
/// </para>
/// </summary>
public static partial class BudgetFormatter
{
    private const string EmptyPlaceholder = "—";

    [GeneratedRegex(@"\d[\d,]*(?:\.\d+)?", RegexOptions.CultureInvariant)]
    private static partial Regex AmountPattern();

    public static string Format(
        string? rawBudget,
        string currencySuffix,
        CurrencyPlacement placement = CurrencyPlacement.Suffix)
    {
        if (string.IsNullOrWhiteSpace(rawBudget))
        {
            return EmptyPlaceholder;
        }

        var amounts = new List<decimal>();
        foreach (Match match in AmountPattern().Matches(rawBudget))
        {
            var normalized = match.Value.Replace(",", string.Empty);
            if (decimal.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out var value))
            {
                amounts.Add(value);
            }
        }

        if (amounts.Count == 0)
        {
            return rawBudget.Trim();
        }

        if (amounts.Count == 1)
        {
            return WithCurrency(Amount(amounts[0]), currencySuffix, placement);
        }

        var low = Math.Min(amounts[0], amounts[1]);
        var high = Math.Max(amounts[0], amounts[1]);
        return WithCurrency($"{Amount(low)} - {Amount(high)}", currencySuffix, placement);
    }

    private static string WithCurrency(
        string amounts,
        string currencySuffix,
        CurrencyPlacement placement) =>
        string.IsNullOrEmpty(currencySuffix)
            ? amounts
            : placement == CurrencyPlacement.Prefix
                ? $"{currencySuffix} {amounts}"
                : $"{amounts} {currencySuffix}";

    private static string Amount(decimal value) => value.ToString("#,##0", CultureInfo.InvariantCulture);
}
