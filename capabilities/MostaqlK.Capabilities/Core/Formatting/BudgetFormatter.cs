using System.Globalization;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Primitives;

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
    /// <summary>Formats a raw budget string with the given currency suffix and placement.</summary>
    public static NonEmptyString Format(
        PlainString? rawBudget,
        PlainString currencySuffix,
        CurrencyPlacement placement = CurrencyPlacement.Suffix)
    {
        if (rawBudget is not { } raw || Presence.IsBlank(raw).Value)
        {
            return NonEmptyString.From(PlainString.From(Placeholder.Unknown));
        }

        DecimalRange? parsed = DecimalRangeParser.TryParseRange(raw);
        if (parsed is not { } range)
        {
            return NonEmptyString.From(PlainString.From(raw.Value.Trim()));
        }

        if (range.Min == range.Max)
        {
            return NonEmptyString.From(PlainString.From(WithCurrency(Amount(range.Min), currencySuffix.Value, placement)));
        }

        return NonEmptyString.From(PlainString.From(WithCurrency($"{Amount(range.Min)} - {Amount(range.Max)}", currencySuffix.Value, placement)));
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
