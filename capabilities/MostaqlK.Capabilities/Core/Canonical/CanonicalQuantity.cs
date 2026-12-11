using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Canonical;

/// <summary>
/// Canonical normalized representation of a numeric count, range, or qualitative metric.
/// </summary>
/// <param name="Shape">Canonical structural shape of the quantity.</param>
/// <param name="ExactValue">Exact non-negative numeric value, if applicable.</param>
/// <param name="RangeMin">Lower non-negative bound of a range, if applicable.</param>
/// <param name="RangeMax">Upper non-negative bound of a range, if applicable.</param>
/// <param name="BandLabel">Qualitative band label, if applicable.</param>
/// <param name="RawText">Original non-blank source text, if present.</param>
public sealed record CanonicalQuantity(
    QuantityShape Shape,
    NonNegativeDecimal? ExactValue,
    NonNegativeDecimal? RangeMin,
    NonNegativeDecimal? RangeMax,
    NonEmptyString? BandLabel,
    NonEmptyString? RawText);
