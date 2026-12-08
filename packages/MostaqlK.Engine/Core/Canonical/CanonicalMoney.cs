using MostaqlK.Core.Types.Brands;

namespace MostaqlK.Core.Canonical;

/// <summary>
/// Canonical normalized representation of a project budget or monetary amount.
/// </summary>
public sealed record CanonicalMoney(
    MoneyShape Shape,
    decimal? MinAmount,
    decimal? MaxAmount,
    decimal? Midpoint,
    string? CurrencyIso,
    BillingUnit Unit,
    string? RawText)
{
    /// <summary>
    /// Initializes a <see cref="CanonicalMoney"/> with a strongly-typed <see cref="Types.Brands.CurrencyIso"/>.
    /// </summary>
    public CanonicalMoney(
        MoneyShape shape,
        decimal? minAmount,
        decimal? maxAmount,
        decimal? midpoint,
        CurrencyIso currency,
        BillingUnit unit,
        string? rawText)
        : this(shape, minAmount, maxAmount, midpoint, currency.Value, unit, rawText)
    {
    }

    /// <summary>
    /// Strongly-typed <see cref="Types.Brands.CurrencyIso"/> representation of <see cref="CurrencyIso"/>,
    /// or <see langword="null"/> when absent or non-canonical.
    /// </summary>
    public CurrencyIso? Currency =>
        Types.Brands.CurrencyIso.TryFrom(CurrencyIso, out CurrencyIso parsed) ? parsed : null;
}
