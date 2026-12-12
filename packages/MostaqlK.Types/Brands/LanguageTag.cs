using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded lowercase hyphenated BCP-47 language tag (<c>"root"</c>, <c>"ar"</c>,
/// <c>"en"</c>, <c>"cs-cz"</c>), built on Tier 1 <see cref="LowercaseString"/>.
/// </summary>
[JsonConverter(typeof(LanguageTagJsonConverter))]
public readonly partial record struct LanguageTag
{
    [GeneratedRegex(@"^[a-z]{2,8}(?:-[a-z0-9]{1,8})*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex TagPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("language tag"));
    private readonly LowercaseString _primitive;

    private LanguageTag(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    private static LanguageTag Known(PlainString literal) =>
        new(LowercaseString.FromNormalized(literal));

    /// <summary>Universal language-neutral root fallback pack (<c>"root"</c>).</summary>
    public static LanguageTag Root { get; } = Known(PlainString.From("root"));

    /// <summary>Arabic language tag (<c>"ar"</c>).</summary>
    public static LanguageTag Arabic { get; } = Known(PlainString.From("ar"));

    /// <summary>English language tag (<c>"en"</c>).</summary>
    public static LanguageTag English { get; } = Known(PlainString.From("en"));

    /// <summary>Creates a validated <see cref="LanguageTag"/> from <paramref name="input"/>.</summary>
    public static LanguageTag From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, TagPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="LanguageTag"/>.</summary>
    public static bool TryFrom(PlainString input, out LanguageTag tag)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, TagPattern(), out LowercaseString parsed))
        {
            tag = default;
            return false;
        }

        tag = new LanguageTag(parsed);
        return true;
    }

    /// <summary>
    /// Immediate parent tag in the language tree (<c>-subtag</c> stripped toward <see cref="Root"/>),
    /// or <see langword="null"/> for <see cref="Root"/> or uninitialized values.
    /// </summary>
    public LanguageTag? Parent
    {
        get
        {
            if (_primitive == default || _primitive.EqualsOrdinal(Root._primitive))
            {
                return null;
            }

            return _primitive.TrySliceBeforeLast('-', out LowercaseString parent)
                ? new LanguageTag(parent)
                : Root;
        }
    }

    /// <summary>Yields this tag followed by each ancestor up to and including <see cref="Root"/>.</summary>
    public IEnumerable<LanguageTag> FallbackChain()
    {
        if (_primitive == default)
        {
            yield break;
        }

        LanguageTag? current = this;
        while (current is { } node)
        {
            yield return node;
            current = node.Parent;
        }
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="LanguageTag"/> as a flat JSON string.</summary>
public sealed class LanguageTagJsonConverter : CanonicalBrandJsonConverter<LanguageTag>
{
    /// <inheritdoc />
    protected override LanguageTag ParseFromJson(PlainString raw) => LanguageTag.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(LanguageTag value) => value.AsPlain();
}
