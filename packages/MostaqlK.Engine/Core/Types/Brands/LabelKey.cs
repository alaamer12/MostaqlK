using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;

namespace MostaqlK.Core.Types.Brands;

/// <summary>
/// Branded canonical dot-delimited lowercase label key (for example <c>"field.budget"</c>,
/// <c>"section.project"</c>, <c>"cap.market_pulse"</c>, <c>"band.lt_100"</c>).
/// </summary>
[JsonConverter(typeof(LabelKeyJsonConverter))]
public readonly partial record struct LabelKey
{
    [GeneratedRegex(@"^[a-z][a-z0-9_]*(?:\.[a-z0-9_]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    /// <summary>The canonical dot-delimited lowercase label key.</summary>
    public string Value { get; }

    private LabelKey(string value) => Value = value;

    /// <summary>
    /// Creates a validated <see cref="LabelKey"/> from <paramref name="value"/>.
    /// Throws <see cref="ArgumentException"/> when blank or malformed.
    /// </summary>
    public static LabelKey From(string value)
    {
        if (Presence.IsBlank(value))
        {
            throw new ArgumentException("Label key must be non-blank.", nameof(value));
        }

        string normalized = TextNormalization.CanonicalKey(value);
        if (!KeyPattern().IsMatch(normalized))
        {
            throw new ArgumentException($"Invalid canonical label key '{value}'.", nameof(value));
        }

        return new LabelKey(normalized);
    }

    /// <summary>
    /// Attempts to parse and normalize <paramref name="value"/> into a <see cref="LabelKey"/>.
    /// Returns <see langword="false"/> when blank or malformed.
    /// </summary>
    public static bool TryFrom(string? value, out LabelKey key)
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

        key = new LabelKey(normalized);
        return true;
    }

    /// <summary>Returns the canonical label key or <see cref="string.Empty"/> for <c>default</c>.</summary>
    public override string ToString() => Value ?? string.Empty;
}

/// <summary>
/// <see cref="JsonConverter{T}"/> serializing <see cref="LabelKey"/> as a flat JSON string.
/// </summary>
public sealed class LabelKeyJsonConverter : CanonicalBrandJsonConverter<LabelKey>
{
    /// <inheritdoc />
    protected override LabelKey ParseFromJson(string raw) => LabelKey.From(raw);

    /// <inheritdoc />
    protected override string ToWireString(LabelKey value) => value.ToString();
}
