using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;

namespace MostaqlK.Core.Types.Brands;

/// <summary>
/// Branded snake_case identifier for an Admin dashboard page route segment
/// (<c>^[a-z][a-z0-9_]*$</c>).
/// </summary>
[JsonConverter(typeof(AdminPageKeyJsonConverter))]
public readonly partial record struct AdminPageKey
{
    [GeneratedRegex(@"^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    /// <summary>The normalized snake_case admin page key.</summary>
    public string Value { get; }

    private AdminPageKey(string value) => Value = value;

    /// <summary>Admin overview page (<c>"overview"</c>).</summary>
    public static AdminPageKey Overview { get; } = new("overview");

    /// <summary>Admin lifecycle page (<c>"lifecycle"</c>).</summary>
    public static AdminPageKey Lifecycle { get; } = new("lifecycle");

    /// <summary>Admin economics page (<c>"economics"</c>).</summary>
    public static AdminPageKey Economics { get; } = new("economics");

    /// <summary>Admin skills page (<c>"skills"</c>).</summary>
    public static AdminPageKey Skills { get; } = new("skills");

    /// <summary>Admin clients page (<c>"clients"</c>).</summary>
    public static AdminPageKey Clients { get; } = new("clients");

    /// <summary>Admin freelancers page (<c>"freelancers"</c>).</summary>
    public static AdminPageKey Freelancers { get; } = new("freelancers");

    /// <summary>Admin timing page (<c>"timing"</c>).</summary>
    public static AdminPageKey Timing { get; } = new("timing");

    /// <summary>Admin content page (<c>"content"</c>).</summary>
    public static AdminPageKey Content { get; } = new("content");

    /// <summary>Admin scoring page (<c>"scoring"</c>).</summary>
    public static AdminPageKey Scoring { get; } = new("scoring");

    /// <summary>Admin telemetry page (<c>"telemetry"</c>).</summary>
    public static AdminPageKey Telemetry { get; } = new("telemetry");

    /// <summary>Admin settings page (<c>"settings"</c>).</summary>
    public static AdminPageKey Settings { get; } = new("settings");

    /// <summary>
    /// Creates a validated <see cref="AdminPageKey"/> from <paramref name="value"/>.
    /// Throws <see cref="ArgumentException"/> if blank or not snake_case.
    /// </summary>
    public static AdminPageKey From(string value)
    {
        if (Presence.IsBlank(value))
        {
            throw new ArgumentException("Admin page key must be non-blank.", nameof(value));
        }

        string normalized = TextNormalization.CanonicalKey(value);
        if (!KeyPattern().IsMatch(normalized))
        {
            throw new ArgumentException($"Invalid snake_case admin page key '{value}'.", nameof(value));
        }

        return new AdminPageKey(normalized);
    }

    /// <summary>
    /// Attempts to parse and normalize <paramref name="value"/> into an <see cref="AdminPageKey"/>.
    /// Returns <see langword="false"/> when blank or malformed.
    /// </summary>
    public static bool TryFrom(string? value, out AdminPageKey key)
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

        key = new AdminPageKey(normalized);
        return true;
    }

    /// <summary>Formats the canonical Admin Blazor route <c>"/admin/{Value}"</c>.</summary>
    public string ToRoute() => Presence.IsBlank(Value) ? "/admin" : $"/admin/{Value}";

    /// <summary>Returns the canonical page key or <see cref="string.Empty"/> for <c>default</c>.</summary>
    public override string ToString() => Value ?? string.Empty;
}

/// <summary>
/// <see cref="JsonConverter{T}"/> serializing <see cref="AdminPageKey"/> as a flat JSON string.
/// </summary>
public sealed class AdminPageKeyJsonConverter : CanonicalBrandJsonConverter<AdminPageKey>
{
    /// <inheritdoc />
    protected override AdminPageKey ParseFromJson(string raw) => AdminPageKey.From(raw);

    /// <inheritdoc />
    protected override string ToWireString(AdminPageKey value) => value.ToString();
}
