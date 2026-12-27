using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Upwork.Persistence;

/// <summary>
/// Single owner of Upwork → canonical shape derivation (ADR-0023). Used by
/// both the live Nuxt-payload mapping and the Bronze projector so the two
/// paths can never disagree: hourly bounds are <c>hourly_range</c>, a fixed
/// payload amount is <c>exact</c>, a non-amount descriptor (engagement type
/// fallback or "Budget hidden") is <c>qualitative</c>, and absent data is
/// <c>unset</c> — never coerced to zero. Engagement weeks are an
/// upstream-provided estimate recorded as <c>exact_days</c>; Upwork hides
/// client names from anonymous visitors, so missing company names are
/// honestly <c>anonymous</c>.
/// </summary>
internal static class UpworkShapes
{
    /// <summary>Resolved canonical shape metadata for one job.</summary>
    public readonly record struct Shapes(
        BudgetShapeKind BudgetShape,
        NonNegativeDecimal? BudgetMin,
        NonNegativeDecimal? BudgetMax,
        CurrencyIso? BudgetCurrency,
        DurationShapeKind DurationShape,
        ClientIdentityState ClientIdentity);

    /// <summary>
    /// Derives shapes from the native payload facts.
    /// <paramref name="hasBudgetText"/> is true when the canonical budget text
    /// carries a non-amount descriptor; <paramref name="engagementWeeks"/> is
    /// the payload's engagement-duration estimate; <paramref name="hasClientName"/>
    /// is true when the buyer company/name is exposed.
    /// </summary>
    public static Shapes Derive(
        decimal? budgetAmount,
        decimal? hourlyMin,
        decimal? hourlyMax,
        string? currencyCode,
        bool hasBudgetText,
        decimal? engagementWeeks,
        bool hasClientName)
    {
        var iso = !string.IsNullOrWhiteSpace(currencyCode)
            && CurrencyIso.TryFrom(PlainString.From(currencyCode), out var parsed)
                ? parsed
                : (CurrencyIso?)null;

        var (budgetShape, min, max) = DeriveBudget(budgetAmount, hourlyMin, hourlyMax, hasBudgetText);
        return new Shapes(
            budgetShape,
            min,
            max,
            // Currency denotes a numeric budget's denomination — 'unset' and
            // 'qualitative' shapes carry no bounds, and the Silver bounds
            // trigger rejects currency under a non-numeric shape.
            budgetShape is BudgetShapeKind.Exact or BudgetShapeKind.Range or BudgetShapeKind.HourlyRange
                ? iso
                : null,
            engagementWeeks is > 0 ? DurationShapeKind.ExactDays : DurationShapeKind.Unset,
            hasClientName ? ClientIdentityState.Named : ClientIdentityState.Anonymous);
    }

    private static (BudgetShapeKind Shape, NonNegativeDecimal? Min, NonNegativeDecimal? Max) DeriveBudget(
        decimal? amount, decimal? hourlyMin, decimal? hourlyMax, bool hasBudgetText)
    {
        static NonNegativeDecimal? Dec(decimal? v) =>
            v is > 0 && NonNegativeDecimal.TryFrom(PlainDecimal.From(v.Value), out var d) ? d : null;

        var lo = Dec(hourlyMin);
        var hi = Dec(hourlyMax);
        if (lo is not null || hi is not null)
        {
            return (BudgetShapeKind.HourlyRange, lo, hi);
        }

        if (Dec(amount) is { } exact)
        {
            return (BudgetShapeKind.Exact, exact, exact);
        }

        return hasBudgetText
            ? (BudgetShapeKind.Qualitative, null, null)
            : (BudgetShapeKind.Unset, null, null);
    }
}
