using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded canonical dot-delimited lowercase label key (for example <c>"field.budget"</c>,
/// <c>"section.project"</c>, <c>"cap.market_pulse"</c>, <c>"band.lt_100"</c>), built on Tier 1
/// <see cref="LowercaseString"/>.
/// </summary>
[JsonConverter(typeof(LabelKeyJsonConverter))]
public readonly partial record struct LabelKey
{
    [GeneratedRegex(@"^[a-z][a-z0-9_]*(?:\.[a-z0-9_]+)*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("label key"));
    private readonly LowercaseString _primitive;

    private LabelKey(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="LabelKey"/> from <paramref name="input"/>.</summary>
    public static LabelKey From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="LabelKey"/>.</summary>
    public static bool TryFrom(PlainString input, out LabelKey key)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            key = default;
            return false;
        }

        key = new LabelKey(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="LabelKey"/> as a flat JSON string.</summary>
public sealed class LabelKeyJsonConverter : CanonicalBrandJsonConverter<LabelKey>
{
    /// <inheritdoc />
    protected override LabelKey ParseFromJson(PlainString raw) => LabelKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(LabelKey value) => value.AsPlain();
}
