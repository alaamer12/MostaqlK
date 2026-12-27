using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Elharefa.Persistence;

/// <summary>
/// Single owner of Elharefa → canonical shape derivation (ADR-0023). Used by
/// both the live enrichment mapping and the Bronze projector so the two paths
/// can never disagree: the API's <c>0/0</c> budget sentinel is 'unset', the
/// <c>duration</c> enum is an engagement bucket (never day arithmetic),
/// <c>jobType=3</c> is a monthly recurring engagement, and client profiles are
/// auth-gated (401) so identity is honestly withheld.
/// </summary>
internal static class ElharefaShapes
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
    /// Derives shapes from the native API facts. <paramref name="budgetFrom"/>/
    /// <paramref name="budgetTo"/> use the API's sentinel convention: both 0 or
    /// both absent means the client set no budget.
    /// </summary>
    public static Shapes Derive(
        decimal? budgetFrom,
        decimal? budgetTo,
        int? currencyCode,
        int? jobTypeCode,
        int? durationCode,
        bool hasClientName)
    {
        var (budgetShape, min, max) = DeriveBudget(budgetFrom, budgetTo);
        return new Shapes(
            budgetShape,
            min,
            max,
            // Currency describes the budget's denomination — non-numeric shapes
            // ('unset', 'qualitative') have no bounds, and the Silver bounds
            // trigger rejects currency under a non-numeric shape. The raw code
            // stays lossless in Bronze.
            budgetShape is BudgetShapeKind.Exact or BudgetShapeKind.Range or BudgetShapeKind.HourlyRange
                ? CurrencyFor(currencyCode)
                : null,
            DeriveDuration(jobTypeCode, durationCode),
            hasClientName ? ClientIdentityState.Named : ClientIdentityState.AuthGated);
    }

    private static (BudgetShapeKind Shape, NonNegativeDecimal? Min, NonNegativeDecimal? Max) DeriveBudget(
        decimal? budgetFrom,
        decimal? budgetTo)
    {
        var from = budgetFrom is > 0 ? budgetFrom.Value : (decimal?)null;
        var to = budgetTo is > 0 ? budgetTo.Value : (decimal?)null;
        if (from is null && to is null)
        {
            return (BudgetShapeKind.Unset, null, null);
        }

        var min = from ?? to!.Value;
        var max = to ?? from!.Value;
        NonNegativeDecimal? lo = NonNegativeDecimal.TryFrom(PlainDecimal.From(min), out var l) ? l : null;
        NonNegativeDecimal? hi = NonNegativeDecimal.TryFrom(PlainDecimal.From(max), out var h) ? h : null;
        return (BudgetShapeKind.Range, lo, hi);
    }

    private static DurationShapeKind DeriveDuration(int? jobTypeCode, int? durationCode)
    {
        // jobType=3 is a monthly engagement — recurring, not a day count.
        if (jobTypeCode == 3)
        {
            return DurationShapeKind.Recurring;
        }

        // The duration enum is an engagement bucket label (Immediately …
        // More than 6 months) — honest 'bucket', never synthesized days.
        return durationCode is >= 1 and <= 5 ? DurationShapeKind.Bucket : DurationShapeKind.Unset;
    }

    /// <summary>Raw API currency code → ISO-4217 (verified: 1=EGP 2=USD 3=SAR 4=AED).</summary>
    public static CurrencyIso? CurrencyFor(int? code) => code switch
    {
        1 => CurrencyIso.Egp,
        2 => CurrencyIso.Usd,
        3 => CurrencyIso.Sar,
        4 => CurrencyIso.From(PlainString.From("AED")),
        _ => null,
    };
}
