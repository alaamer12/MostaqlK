using MostaqlK.Core.Primitives;

namespace MostaqlK.Core.Types.Brands;

/// <summary>
/// Canonical extraction provenance path recorded in field lineage.
/// </summary>
public enum ExtractionPath
{
    /// <summary>Extracted from deterministic HTML structural selectors.</summary>
    Structural = 0,

    /// <summary>Extracted from embedded JSON-LD structured metadata.</summary>
    JsonLd = 1,

    /// <summary>Recovered via context-aware <c>FieldInferenceEngine</c> scoring.</summary>
    Inference = 2,

    /// <summary>Derived during analytics/DB projection mapping.</summary>
    Projection = 3,

    /// <summary>Unrecognized or unspecified extraction path.</summary>
    Unknown = 4,
}

/// <summary>
/// Canonical wire-format conversions for <see cref="ExtractionPath"/> backed by
/// <see cref="CanonicalEnum"/>.
/// </summary>
public static class ExtractionPathExtensions
{
    /// <summary>
    /// Converts <paramref name="path"/> to its canonical wire string
    /// (<c>"Structural"</c>, <c>"JsonLd"</c>, <c>"Inference"</c>, <c>"Projection"</c>, or <c>"Unknown"</c>).
    /// </summary>
    public static string ToWireString(this ExtractionPath path) => path switch
    {
        ExtractionPath.Structural => nameof(ExtractionPath.Structural),
        ExtractionPath.JsonLd => nameof(ExtractionPath.JsonLd),
        ExtractionPath.Inference => nameof(ExtractionPath.Inference),
        ExtractionPath.Projection => nameof(ExtractionPath.Projection),
        _ => nameof(ExtractionPath.Unknown),
    };

    /// <summary>
    /// Parses <paramref name="raw"/> via <see cref="CanonicalEnum.TryParseOrDefault{TEnum}"/>,
    /// returning <see cref="ExtractionPath.Unknown"/> for blank, unrecognized, or undefined numeric values.
    /// </summary>
    public static ExtractionPath ParseOrUnknown(string? raw) =>
        CanonicalEnum.TryParseOrDefault(raw, ExtractionPath.Unknown, ignoreCase: true);
}
