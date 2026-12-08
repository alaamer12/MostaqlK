using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;

namespace MostaqlK.Core.Types.Brands;

/// <summary>
/// Branded uppercase canonical failure/drift code (<c>^[A-Z0-9_-]+$</c>) emitted by
/// field normalization and telemetry pipelines.
/// </summary>
[JsonConverter(typeof(FailureCodeJsonConverter))]
public readonly partial record struct FailureCode
{
    [GeneratedRegex(@"^[A-Z0-9_-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    /// <summary>The normalized uppercase failure code.</summary>
    public string Value { get; }

    private FailureCode(string value) => Value = value;

    /// <summary>Observed value shape differed from expected shape (<c>"DRIFT_SHAPE_CHANGED"</c>).</summary>
    public static FailureCode DriftShapeChanged { get; } = new("DRIFT_SHAPE_CHANGED");

    /// <summary>Value recovered via fallback inference (<c>"DRIFT_EXTRACTION_INFERENCE"</c>).</summary>
    public static FailureCode DriftExtractionInference { get; } = new("DRIFT_EXTRACTION_INFERENCE");

    /// <summary>Budget could not be parsed into a monetary range or qualitative band (<c>"PARSE_UNRECOVERABLE_BUDGET"</c>).</summary>
    public static FailureCode ParseUnrecoverableBudget { get; } = new("PARSE_UNRECOVERABLE_BUDGET");

    /// <summary>Proposal count could not be parsed (<c>"PARSE_UNRECOVERABLE_PROPOSALS"</c>).</summary>
    public static FailureCode ParseUnrecoverableProposalCount { get; } = new("PARSE_UNRECOVERABLE_PROPOSALS");

    /// <summary>Duration could not be parsed into valid positive days or recurring period (<c>"PARSE_UNRECOVERABLE_DURATION"</c>).</summary>
    public static FailureCode ParseUnrecoverableDuration { get; } = new("PARSE_UNRECOVERABLE_DURATION");

    /// <summary>Completion percentage or qualitative band could not be parsed (<c>"PARSE_UNRECOVERABLE_COMPLETION"</c>).</summary>
    public static FailureCode ParseUnrecoverableCompletion { get; } = new("PARSE_UNRECOVERABLE_COMPLETION");

    /// <summary>Conflicting currency markers appeared in a single field (<c>"PARSE_CONTRADICTORY_CURRENCY"</c>).</summary>
    public static FailureCode ParseContradictoryCurrency { get; } = new("PARSE_CONTRADICTORY_CURRENCY");

    /// <summary>Unrecognized currency symbol or ISO code appeared (<c>"PARSE_UNRECOGNIZED_CURRENCY"</c>).</summary>
    public static FailureCode ParseUnrecognizedCurrency { get; } = new("PARSE_UNRECOGNIZED_CURRENCY");

    /// <summary>Currency token was ambiguous across multiple candidate currencies (<c>"PARSE_AMBIGUOUS_CURRENCY_TOKEN"</c>).</summary>
    public static FailureCode ParseAmbiguousCurrencyToken { get; } = new("PARSE_AMBIGUOUS_CURRENCY_TOKEN");

    /// <summary>
    /// Creates a validated <see cref="FailureCode"/> from <paramref name="value"/>.
    /// Trims and uppercases invariantly; throws <see cref="ArgumentException"/> if blank or invalid.
    /// </summary>
    public static FailureCode From(string value)
    {
        if (Presence.IsBlank(value))
        {
            throw new ArgumentException("Failure code must be non-blank.", nameof(value));
        }

        string normalized = TextNormalization.CanonicalKey(value).ToUpperInvariant();
        if (!CodePattern().IsMatch(normalized))
        {
            throw new ArgumentException($"Invalid canonical failure code '{value}'.", nameof(value));
        }

        return new FailureCode(normalized);
    }

    /// <summary>
    /// Attempts to parse and normalize <paramref name="value"/> into a <see cref="FailureCode"/>.
    /// Returns <see langword="false"/> when blank or malformed.
    /// </summary>
    public static bool TryFrom(string? value, out FailureCode code)
    {
        if (Presence.IsBlank(value))
        {
            code = default;
            return false;
        }

        string normalized = TextNormalization.CanonicalKey(value).ToUpperInvariant();
        if (!CodePattern().IsMatch(normalized))
        {
            code = default;
            return false;
        }

        code = new FailureCode(normalized);
        return true;
    }

    /// <summary>Returns the canonical failure code or <see cref="string.Empty"/> for <c>default</c>.</summary>
    public override string ToString() => Value ?? string.Empty;
}

/// <summary>
/// <see cref="JsonConverter{T}"/> serializing <see cref="FailureCode"/> as a flat JSON string.
/// </summary>
public sealed class FailureCodeJsonConverter : CanonicalBrandJsonConverter<FailureCode>
{
    /// <inheritdoc />
    protected override FailureCode ParseFromJson(string raw) => FailureCode.From(raw);

    /// <inheritdoc />
    protected override string ToWireString(FailureCode value) => value.ToString();
}
