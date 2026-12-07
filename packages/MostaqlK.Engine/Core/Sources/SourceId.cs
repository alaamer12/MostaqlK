using MostaqlK.Core.Primitives;

namespace MostaqlK.Core.Sources;

/// <summary>
/// Identifies one monitored website (mostaql, nafezly, …). A string value so it maps
/// directly onto the DB <c>source_id</c> column, the Preferences container name, the
/// secrets key, and the <see cref="SourceRegistry"/> key without enum↔string tables.
/// </summary>
public readonly record struct SourceId
{
    /// <summary>The raw identifier ("mostaql", "nafezly", …). Never null.</summary>
    public string Value { get; }

    private SourceId(string value) => Value = value;

    public static SourceId From(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Source id must be non-empty.", nameof(value));
        }

        return new SourceId(TextNormalization.CanonicalKey(value));
    }

    public static bool TryFrom(string? value, out SourceId id)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            id = default;
            return false;
        }

        id = new SourceId(TextNormalization.CanonicalKey(value));
        return true;
    }

    /// <summary>The first registered source; also the identity legacy pre-source rows belong to.</summary>
    public static SourceId Mostaql { get; } = new("mostaql");

    /// <summary>
    /// The source that rows and deep links predating multi-source storage belong to, so v1 URLs and
    /// pre-source records keep resolving unchanged. It is a compatibility rule about the first shipped
    /// platform, not a product default: nothing new should be written with it, and no shared behaviour
    /// may branch on it.
    /// </summary>
    public static SourceId LegacyDefaultSource { get; } = Mostaql;

    public override string ToString() => Value ?? string.Empty;
}
