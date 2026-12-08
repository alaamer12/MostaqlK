using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;

namespace MostaqlK.Core.Types.Brands;

/// <summary>
/// Branded snake_case identifier for a detail-page schema section
/// (<c>^[a-z][a-z0-9_]*$</c>).
/// </summary>
[JsonConverter(typeof(SectionKeyJsonConverter))]
public readonly partial record struct SectionKey
{
    [GeneratedRegex(@"^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    /// <summary>The normalized snake_case section identifier.</summary>
    public string Value { get; }

    private SectionKey(string value) => Value = value;

    /// <summary>Summary/description section (<c>"summary"</c>).</summary>
    public static SectionKey Summary { get; } = new("summary");

    /// <summary>Project metadata card section (<c>"project"</c>).</summary>
    public static SectionKey Project { get; } = new("project");

    /// <summary>Required skills section (<c>"skills"</c>).</summary>
    public static SectionKey Skills { get; } = new("skills");

    /// <summary>Brief attachments section (<c>"attachments"</c>).</summary>
    public static SectionKey Attachments { get; } = new("attachments");

    /// <summary>Project owner card section (<c>"owner"</c>).</summary>
    public static SectionKey Owner { get; } = new("owner");

    /// <summary>Awarded executor info section (<c>"executor"</c>).</summary>
    public static SectionKey Executor { get; } = new("executor");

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

    /// <summary>
    /// Creates a validated <see cref="SectionKey"/> from <paramref name="value"/>.
    /// Throws <see cref="ArgumentException"/> if blank or not snake_case.
    /// </summary>
    public static SectionKey From(string value)
    {
        if (Presence.IsBlank(value))
        {
            throw new ArgumentException("Section key must be non-blank.", nameof(value));
        }

        string normalized = TextNormalization.CanonicalKey(value);
        if (!KeyPattern().IsMatch(normalized))
        {
            throw new ArgumentException($"Invalid snake_case section key '{value}'.", nameof(value));
        }

        return new SectionKey(normalized);
    }

    /// <summary>
    /// Attempts to parse and normalize <paramref name="value"/> into a <see cref="SectionKey"/>.
    /// Returns <see langword="false"/> when blank or malformed.
    /// </summary>
    public static bool TryFrom(string? value, out SectionKey key)
    {
        if (Presence.IsBlank(value))
        {
            key = default;
            return false;
        }

        string normalized = TextNormalization.CanonicalKey(value);
        if (!KeyPattern().IsMatch(normalized))
        {
            key = default;
            return false;
        }

        key = new SectionKey(normalized);
        return true;
    }

    /// <summary>Returns the canonical section key or <see cref="string.Empty"/> for <c>default</c>.</summary>
    public override string ToString() => Value ?? string.Empty;
}

/// <summary>
/// <see cref="JsonConverter{T}"/> serializing <see cref="SectionKey"/> as a flat JSON string.
/// </summary>
public sealed class SectionKeyJsonConverter : CanonicalBrandJsonConverter<SectionKey>
{
    /// <inheritdoc />
    protected override SectionKey ParseFromJson(string raw) => SectionKey.From(raw);

    /// <inheritdoc />
    protected override string ToWireString(SectionKey value) => value.ToString();
}
