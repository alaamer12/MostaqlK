using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;

namespace MostaqlK.Core.Types.Brands;

/// <summary>
/// Branded lowercase hyphenated BCP-47 language tag (for example <c>"root"</c>, <c>"ar"</c>,
/// <c>"en"</c>, <c>"cs-cz"</c>) supporting hierarchical fallback chains.
/// </summary>
[JsonConverter(typeof(LanguageTagJsonConverter))]
public readonly partial record struct LanguageTag
{
    [GeneratedRegex(@"^[a-z]{2,8}(?:-[a-z0-9]{1,8})*$", RegexOptions.CultureInvariant)]
    private static partial Regex TagPattern();

    /// <summary>The canonical lowercase BCP-47 tag string.</summary>
    public string Value { get; }

    private LanguageTag(string value) => Value = value;

    /// <summary>Universal language-neutral root fallback pack (<c>"root"</c>).</summary>
    public static LanguageTag Root { get; } = new("root");

    /// <summary>Arabic language tag (<c>"ar"</c>).</summary>
    public static LanguageTag Arabic { get; } = new("ar");

    /// <summary>English language tag (<c>"en"</c>).</summary>
    public static LanguageTag English { get; } = new("en");

    /// <summary>
    /// Creates a validated <see cref="LanguageTag"/> from <paramref name="value"/>.
    /// Throws <see cref="ArgumentException"/> if blank or not a valid lowercase hyphenated tag.
    /// </summary>
    public static LanguageTag From(string value)
    {
        if (Presence.IsBlank(value))
        {
            throw new ArgumentException("Language tag must be non-blank.", nameof(value));
        }

        string normalized = TextNormalization.CanonicalKey(value);
        if (!TagPattern().IsMatch(normalized))
        {
            throw new ArgumentException($"Invalid BCP-47 language tag '{value}'.", nameof(value));
        }

        return new LanguageTag(normalized);
    }

    /// <summary>
    /// Attempts to parse and normalize <paramref name="value"/> into a <see cref="LanguageTag"/>.
    /// Returns <see langword="false"/> when blank or malformed.
    /// </summary>
    public static bool TryFrom(string? value, out LanguageTag tag)
    {
        if (Presence.IsBlank(value))
        {
            tag = default;
            return false;
        }

        string normalized = TextNormalization.CanonicalKey(value);
        if (!TagPattern().IsMatch(normalized))
        {
            tag = default;
            return false;
        }

        tag = new LanguageTag(normalized);
        return true;
    }

    /// <summary>
    /// The immediate parent tag in the language tree: strips the trailing <c>-subtag</c>,
    /// maps top-level tags other than <see cref="Root"/> to <see cref="Root"/>, and returns
    /// <see langword="null"/> for <see cref="Root"/> (or <c>default</c>).
    /// </summary>
    public LanguageTag? Parent
    {
        get
        {
            if (Presence.IsBlank(Value) || string.Equals(Value, Root.Value, StringComparison.Ordinal))
            {
                return null;
            }

            int lastHyphen = Value.LastIndexOf('-');
            return lastHyphen > 0 ? new LanguageTag(Value[..lastHyphen]) : Root;
        }
    }

    /// <summary>
    /// Yields this tag followed by each ancestor up to and including <see cref="Root"/>.
    /// </summary>
    public IEnumerable<LanguageTag> FallbackChain()
    {
        if (Presence.IsBlank(Value))
        {
            yield break;
        }

        LanguageTag? current = this;
        while (current is { } tag)
        {
            yield return tag;
            current = tag.Parent;
        }
    }

    /// <summary>Returns the canonical tag string or <see cref="string.Empty"/> for <c>default</c>.</summary>
    public override string ToString() => Value ?? string.Empty;
}

/// <summary>
/// <see cref="JsonConverter{T}"/> serializing <see cref="LanguageTag"/> as a flat JSON string.
/// </summary>
public sealed class LanguageTagJsonConverter : CanonicalBrandJsonConverter<LanguageTag>
{
    /// <inheritdoc />
    protected override LanguageTag ParseFromJson(string raw) => LanguageTag.From(raw);

    /// <inheritdoc />
    protected override string ToWireString(LanguageTag value) => value.ToString();
}
