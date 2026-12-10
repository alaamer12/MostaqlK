using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>Canonical extraction provenance path recorded in field lineage.</summary>
public enum ExtractionPath
{
    /// <summary>Extracted from deterministic HTML structural selectors.</summary>
    Structural = 0,

    /// <summary>Extracted from embedded JSON-LD structured metadata.</summary>
    JsonLd = 1,

    /// <summary>Recovered via context-aware inference scoring.</summary>
    Inference = 2,

    /// <summary>Derived during analytics/DB projection mapping.</summary>
    Projection = 3,

    /// <summary>Unrecognized or unspecified extraction path.</summary>
    Unknown = 4,
}

/// <summary>
/// Tier 2 wire-format conversions for <see cref="ExtractionPath"/> backed by
/// <see cref="CanonicalEnum"/> and Tier 1 <see cref="NonEmptyString"/>.
/// </summary>
public static class ExtractionPathExtensions
{
    private static readonly NonEmptyString StructuralWire = NonEmptyString.From(PlainString.From(nameof(ExtractionPath.Structural)));
    private static readonly NonEmptyString JsonLdWire = NonEmptyString.From(PlainString.From(nameof(ExtractionPath.JsonLd)));
    private static readonly NonEmptyString InferenceWire = NonEmptyString.From(PlainString.From(nameof(ExtractionPath.Inference)));
    private static readonly NonEmptyString ProjectionWire = NonEmptyString.From(PlainString.From(nameof(ExtractionPath.Projection)));
    private static readonly NonEmptyString UnknownWire = NonEmptyString.From(PlainString.From(nameof(ExtractionPath.Unknown)));

    /// <summary>Converts <paramref name="path"/> to its canonical wire <see cref="NonEmptyString"/>.</summary>
    public static NonEmptyString ToWire(this ExtractionPath path) => path switch
    {
        ExtractionPath.Structural => StructuralWire,
        ExtractionPath.JsonLd => JsonLdWire,
        ExtractionPath.Inference => InferenceWire,
        ExtractionPath.Projection => ProjectionWire,
        _ => UnknownWire,
    };

    /// <summary>Converts <paramref name="path"/> to <see cref="PlainString"/>.</summary>
    public static PlainString ToWirePlain(this ExtractionPath path) => path.ToWire();

    /// <summary>Parses <paramref name="raw"/> via <see cref="EnumPrimitives.TryParseOrDefault{TEnum}"/>.</summary>
    public static ExtractionPath ParseOrUnknown(PlainString raw) =>
        EnumPrimitives.TryParseOrDefault(raw, ExtractionPath.Unknown, ignoreCase: true);
}
