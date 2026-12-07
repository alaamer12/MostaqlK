using System.Globalization;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;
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
public static class BudgetFormatter
{
    public static string Format(
        string? rawBudget,
        string currencySuffix,
        CurrencyPlacement placement = CurrencyPlacement.Suffix)
    {
        if (Presence.IsBlank(rawBudget))
        {
            return Placeholder.Unknown;
        }

        DecimalRange? parsed = DecimalRangeParser.TryParseRange(rawBudget);
        if (parsed is not { } range)
        {
            return rawBudget.Trim();
        }

        if (range.Min == range.Max)
        {
            return WithCurrency(Amount(range.Min), currencySuffix, placement);
        }

        return WithCurrency($"{Amount(range.Min)} - {Amount(range.Max)}", currencySuffix, placement);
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
