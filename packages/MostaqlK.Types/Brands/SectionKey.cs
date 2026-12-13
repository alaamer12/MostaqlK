using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded snake_case identifier for a detail-page schema section
/// (<c>^[a-z][a-z0-9_]*$</c>), built on Tier 1 <see cref="LowercaseString"/>.
/// </summary>
[JsonConverter(typeof(SectionKeyJsonConverter))]
public readonly partial record struct SectionKey
{
    [GeneratedRegex(@"^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("section key"));
    private readonly LowercaseString _primitive;

    private SectionKey(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    private static SectionKey Known(PlainString literal) =>
        new(LowercaseString.FromNormalized(literal));

    /// <summary>Summary/description section (<c>"summary"</c>).</summary>
    public static SectionKey Summary { get; } = Known(PlainString.From("summary"));

    /// <summary>Project metadata card section (<c>"project"</c>).</summary>
    public static SectionKey Project { get; } = Known(PlainString.From("project"));

    /// <summary>Required skills section (<c>"skills"</c>).</summary>
    public static SectionKey Skills { get; } = Known(PlainString.From("skills"));

    /// <summary>Brief attachments section (<c>"attachments"</c>).</summary>
    public static SectionKey Attachments { get; } = Known(PlainString.From("attachments"));

    /// <summary>Project owner card section (<c>"owner"</c>).</summary>
    public static SectionKey Owner { get; } = Known(PlainString.From("owner"));

    /// <summary>Awarded executor info section (<c>"executor"</c>).</summary>
    public static SectionKey Executor { get; } = Known(PlainString.From("executor"));

    /// <summary>All 6 standard detail sections.</summary>
    public static IReadOnlyList<SectionKey> AllStandardSections { get; } =
    [
        Summary,
        Project,
        Skills,
        Attachments,
        Owner,
        Executor,
    ];

    /// <summary>Creates a validated <see cref="SectionKey"/> from <paramref name="input"/>.</summary>
    public static SectionKey From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="SectionKey"/>.</summary>
    public static bool TryFrom(PlainString input, out SectionKey key)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            key = default;
            return false;
        }

        key = new SectionKey(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="SectionKey"/> as a flat JSON string.</summary>
public sealed class SectionKeyJsonConverter : CanonicalBrandJsonConverter<SectionKey>
{
    /// <inheritdoc />
    protected override SectionKey ParseFromJson(PlainString raw) => SectionKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(SectionKey value) => value.AsPlain();
}
