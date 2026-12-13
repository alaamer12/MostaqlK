using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded uppercase failure/drift code (<c>^[A-Z0-9_-]+$</c>), built on Tier 1
/// <see cref="UppercaseString"/>.
/// </summary>
[JsonConverter(typeof(FailureCodeJsonConverter))]
public readonly partial record struct FailureCode
{
    [GeneratedRegex(@"^[A-Z0-9_-]+$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex CodePattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("failure code"));
    private readonly UppercaseString _primitive;

    private FailureCode(UppercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="UppercaseString"/> primitive.</summary>
    public UppercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    private static FailureCode Known(PlainString literal) =>
        new(UppercaseString.FromNormalized(literal));

    /// <summary>Observed value shape differed from expected shape.</summary>
    public static FailureCode DriftShapeChanged { get; } = Known(PlainString.From("DRIFT_SHAPE_CHANGED"));

    /// <summary>Value recovered via fallback inference.</summary>
    public static FailureCode DriftExtractionInference { get; } = Known(PlainString.From("DRIFT_EXTRACTION_INFERENCE"));

    /// <summary>Budget could not be parsed into a monetary range or qualitative band.</summary>
    public static FailureCode ParseUnrecoverableBudget { get; } = Known(PlainString.From("PARSE_UNRECOVERABLE_BUDGET"));

    /// <summary>Proposal count could not be parsed.</summary>
    public static FailureCode ParseUnrecoverableProposalCount { get; } = Known(PlainString.From("PARSE_UNRECOVERABLE_PROPOSALS"));

    /// <summary>Duration could not be parsed into valid positive days or recurring period.</summary>
    public static FailureCode ParseUnrecoverableDuration { get; } = Known(PlainString.From("PARSE_UNRECOVERABLE_DURATION"));

    /// <summary>Completion percentage or qualitative band could not be parsed.</summary>
    public static FailureCode ParseUnrecoverableCompletion { get; } = Known(PlainString.From("PARSE_UNRECOVERABLE_COMPLETION"));

    /// <summary>Conflicting currency markers appeared in a single field.</summary>
    public static FailureCode ParseContradictoryCurrency { get; } = Known(PlainString.From("PARSE_CONTRADICTORY_CURRENCY"));

    /// <summary>Unrecognized currency symbol or ISO code appeared.</summary>
    public static FailureCode ParseUnrecognizedCurrency { get; } = Known(PlainString.From("PARSE_UNRECOGNIZED_CURRENCY"));

    /// <summary>Currency token was ambiguous across multiple candidate currencies.</summary>
    public static FailureCode ParseAmbiguousCurrencyToken { get; } = Known(PlainString.From("PARSE_AMBIGUOUS_CURRENCY_TOKEN"));

    /// <summary>Creates a validated <see cref="FailureCode"/> from <paramref name="input"/>.</summary>
    public static FailureCode From(PlainString input) =>
        new(BrandCreationHelper.ParseUppercasePattern(input, CodePattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="FailureCode"/>.</summary>
    public static bool TryFrom(PlainString input, out FailureCode code)
    {
        if (!BrandCreationHelper.TryParseUppercasePattern(input, CodePattern(), out UppercaseString parsed))
        {
            code = default;
            return false;
        }

        code = new FailureCode(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FailureCode"/> as a flat JSON string.</summary>
public sealed class FailureCodeJsonConverter : CanonicalBrandJsonConverter<FailureCode>
{
    /// <inheritdoc />
    protected override FailureCode ParseFromJson(PlainString raw) => FailureCode.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(FailureCode value) => value.AsPlain();
}
