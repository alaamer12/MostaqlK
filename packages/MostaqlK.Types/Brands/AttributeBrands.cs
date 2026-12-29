using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded snake_case identifier for a source-declared attribute key
/// (<c>^[a-z][a-z0-9_]*$</c>), built on Tier 1 <see cref="LowercaseString"/>.
/// Parallel to <see cref="FieldKey"/> but scoped to the v15
/// <c>source_attribute_definitions</c>/<c>project_attributes</c>/
/// <c>owner_attributes</c> catalog — attribute keys are per-source free-form
/// stable identifiers, not the closed canonical field set.
/// </summary>
[JsonConverter(typeof(AttributeKeyJsonConverter))]
public readonly partial record struct AttributeKey
{
    [GeneratedRegex(@"^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("attribute key"));
    private readonly LowercaseString _primitive;

    private AttributeKey(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="AttributeKey"/> from <paramref name="input"/>.</summary>
    public static AttributeKey From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="AttributeKey"/>.</summary>
    public static bool TryFrom(PlainString input, out AttributeKey key)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            key = default;
            return false;
        }

        key = new AttributeKey(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="AttributeKey"/> as a flat JSON string.</summary>
public sealed class AttributeKeyJsonConverter : CanonicalBrandJsonConverter<AttributeKey>
{
    /// <inheritdoc />
    protected override AttributeKey ParseFromJson(PlainString raw) => AttributeKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(AttributeKey value) => value.AsPlain();
}

/// <summary>
/// Closed section taxonomy for source-declared attributes (ADR-0022). Stored as
/// the lowercase wire name in <c>source_attribute_definitions.section</c> and
/// carried on every attribute value row so readers can group without re-deriving.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<AttributeSectionKind>))]
public enum AttributeSectionKind
{
    /// <summary>Fields shown on the source's listing/search cards.</summary>
    Listing = 1,

    /// <summary>Budget/pricing facts (amounts, currency, payment terms).</summary>
    Budget = 2,

    /// <summary>Client/owner-side facts (spend, hires, verification badges).</summary>
    Client = 3,

    /// <summary>Skill, category, or requirement rows.</summary>
    Requirements = 4,

    /// <summary>Page metadata (OG/Twitter tags, canonical links).</summary>
    Meta = 5,

    /// <summary>Miscellaneous detail-page facts not covered above.</summary>
    Detail = 6,

    /// <summary>Fallback bucket for uncategorized scraped facts.</summary>
    Other = 7,
}

/// <summary>Wire and storage conversions for <see cref="AttributeSectionKind"/>.</summary>
public static class AttributeSectionKindExtensions
{
    /// <summary>Returns the canonical lowercase wire/storage identifier.</summary>
    public static LowercaseString ToWire(this AttributeSectionKind kind) => kind switch
    {
        AttributeSectionKind.Listing => LowercaseString.FromNormalized(PlainString.From("listing")),
        AttributeSectionKind.Budget => LowercaseString.FromNormalized(PlainString.From("budget")),
        AttributeSectionKind.Client => LowercaseString.FromNormalized(PlainString.From("client")),
        AttributeSectionKind.Requirements => LowercaseString.FromNormalized(PlainString.From("requirements")),
        AttributeSectionKind.Meta => LowercaseString.FromNormalized(PlainString.From("meta")),
        AttributeSectionKind.Detail => LowercaseString.FromNormalized(PlainString.From("detail")),
        AttributeSectionKind.Other => LowercaseString.FromNormalized(PlainString.From("other")),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown AttributeSectionKind value."),
    };

    /// <summary>Parses a wire/storage name into a defined <see cref="AttributeSectionKind"/>.</summary>
    public static bool TryParseWire(PlainString wire, out AttributeSectionKind kind)
    {
        kind = wire.Value switch
        {
            "listing" => AttributeSectionKind.Listing,
            "budget" => AttributeSectionKind.Budget,
            "client" => AttributeSectionKind.Client,
            "requirements" => AttributeSectionKind.Requirements,
            "meta" => AttributeSectionKind.Meta,
            "detail" => AttributeSectionKind.Detail,
            "other" => AttributeSectionKind.Other,
            _ => default,
        };
        return Enum.IsDefined(kind);
    }
}

/// <summary>
/// Closed value-kind taxonomy for source-declared attributes (ADR-0022).
/// Determines how <c>normalized_value</c> is produced and how UIs may render it.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<AttributeValueKind>))]
public enum AttributeValueKind
{
    /// <summary>Free-form display text (verbatim or lightly normalized).</summary>
    Text = 1,

    /// <summary>Monetary amount; normalized to a decimal string in source currency.</summary>
    Money = 2,

    /// <summary>Integral count (proposals, hires, invites).</summary>
    Count = 3,

    /// <summary>Decimal quantity (rating, percentage).</summary>
    Decimal = 4,

    /// <summary>ISO-8601 or source-native date/timestamp.</summary>
    Date = 5,

    /// <summary>Boolean flag (verified, featured, urgent).</summary>
    Boolean = 6,

    /// <summary>Opaque identifier or URL reference.</summary>
    Reference = 7,
}

/// <summary>Wire and storage conversions for <see cref="AttributeValueKind"/>.</summary>
public static class AttributeValueKindExtensions
{
    /// <summary>Returns the canonical lowercase wire/storage identifier.</summary>
    public static LowercaseString ToWire(this AttributeValueKind kind) => kind switch
    {
        AttributeValueKind.Text => LowercaseString.FromNormalized(PlainString.From("text")),
        AttributeValueKind.Money => LowercaseString.FromNormalized(PlainString.From("money")),
        AttributeValueKind.Count => LowercaseString.FromNormalized(PlainString.From("count")),
        AttributeValueKind.Decimal => LowercaseString.FromNormalized(PlainString.From("decimal")),
        AttributeValueKind.Date => LowercaseString.FromNormalized(PlainString.From("date")),
        AttributeValueKind.Boolean => LowercaseString.FromNormalized(PlainString.From("boolean")),
        AttributeValueKind.Reference => LowercaseString.FromNormalized(PlainString.From("reference")),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown AttributeValueKind value."),
    };

    /// <summary>Parses a wire/storage name into a defined <see cref="AttributeValueKind"/>.</summary>
    public static bool TryParseWire(PlainString wire, out AttributeValueKind kind)
    {
        kind = wire.Value switch
        {
            "text" => AttributeValueKind.Text,
            "money" => AttributeValueKind.Money,
            "count" => AttributeValueKind.Count,
            "decimal" => AttributeValueKind.Decimal,
            "date" => AttributeValueKind.Date,
            "boolean" => AttributeValueKind.Boolean,
            "reference" => AttributeValueKind.Reference,
            _ => default,
        };
        return Enum.IsDefined(kind);
    }
}
