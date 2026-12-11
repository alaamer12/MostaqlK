using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Canonical;

/// <summary>
/// Canonical normalized representation of a project budget or monetary amount.
/// </summary>
/// <param name="Shape">Canonical structural shape of the monetary value.</param>
/// <param name="MinAmount">Minimum non-negative monetary amount, if numeric.</param>
/// <param name="MaxAmount">Maximum non-negative monetary amount, if numeric.</param>
/// <param name="Midpoint">Midpoint non-negative monetary amount, if numeric.</param>
/// <param name="Currency">Strongly-typed ISO-4217 currency code, or <see langword="null"/> when absent.</param>
/// <param name="Unit">Billing cadence or unit associated with the amount.</param>
/// <param name="RawText">Original non-blank source text, if present.</param>
public sealed record CanonicalMoney(
    MoneyShape Shape,
    NonNegativeDecimal? MinAmount,
    NonNegativeDecimal? MaxAmount,
    NonNegativeDecimal? Midpoint,
    CurrencyIso? Currency,
    BillingUnit Unit,
    NonEmptyString? RawText);
