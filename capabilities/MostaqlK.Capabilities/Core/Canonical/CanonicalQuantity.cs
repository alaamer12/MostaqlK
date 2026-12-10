namespace MostaqlK.Core.Canonical;

/// <summary>
/// Canonical normalized representation of a numeric count, range, or qualitative metric.
/// </summary>
public sealed record CanonicalQuantity(
    QuantityShape Shape,
    decimal? ExactValue,
    decimal? RangeMin,
    decimal? RangeMax,
    string? BandLabel,
    string? RawText);
