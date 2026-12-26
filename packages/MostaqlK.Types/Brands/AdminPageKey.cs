using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded snake_case identifier for an Admin dashboard page route segment
/// (<c>^[a-z][a-z0-9_]*$</c>), built on Tier 1 <see cref="LowercaseString"/>.
/// </summary>
[JsonConverter(typeof(AdminPageKeyJsonConverter))]
public readonly partial record struct AdminPageKey
{
    [GeneratedRegex(@"^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("admin page key"));
    private readonly LowercaseString _primitive;

    private AdminPageKey(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    private static AdminPageKey Known(PlainString literal) =>
        new(LowercaseString.FromNormalized(literal));

    /// <summary>Admin overview page (<c>"overview"</c>).</summary>
    public static AdminPageKey Overview { get; } = Known(PlainString.From("overview"));

    /// <summary>Admin lifecycle page (<c>"lifecycle"</c>).</summary>
    public static AdminPageKey Lifecycle { get; } = Known(PlainString.From("lifecycle"));

    /// <summary>Admin economics page (<c>"economics"</c>).</summary>
    public static AdminPageKey Economics { get; } = Known(PlainString.From("economics"));

    /// <summary>Admin skills page (<c>"skills"</c>).</summary>
    public static AdminPageKey Skills { get; } = Known(PlainString.From("skills"));

    /// <summary>Admin clients page (<c>"clients"</c>).</summary>
    public static AdminPageKey Clients { get; } = Known(PlainString.From("clients"));

    /// <summary>Admin freelancers page (<c>"freelancers"</c>).</summary>
    public static AdminPageKey Freelancers { get; } = Known(PlainString.From("freelancers"));

    /// <summary>Admin timing page (<c>"timing"</c>).</summary>
    public static AdminPageKey Timing { get; } = Known(PlainString.From("timing"));

    /// <summary>Admin content page (<c>"content"</c>).</summary>
    public static AdminPageKey Content { get; } = Known(PlainString.From("content"));

    /// <summary>Admin scoring page (<c>"scoring"</c>).</summary>
    public static AdminPageKey Scoring { get; } = Known(PlainString.From("scoring"));

    /// <summary>Admin telemetry page (<c>"telemetry"</c>).</summary>
    public static AdminPageKey Telemetry { get; } = Known(PlainString.From("telemetry"));

    /// <summary>Admin settings page (<c>"settings"</c>).</summary>
    public static AdminPageKey Settings { get; } = Known(PlainString.From("settings"));

    /// <summary>Admin capability-parity page (<c>"parity"</c>).</summary>
    public static AdminPageKey Parity { get; } = Known(PlainString.From("parity"));

    /// <summary>Admin access/entitlement management page (<c>"access"</c>).</summary>
    public static AdminPageKey Access { get; } = Known(PlainString.From("access"));

    /// <summary>Creates a validated <see cref="AdminPageKey"/> from <paramref name="input"/>.</summary>
    public static AdminPageKey From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into an <see cref="AdminPageKey"/>.</summary>
    public static bool TryFrom(PlainString input, out AdminPageKey key)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            key = default;
            return false;
        }

        key = new AdminPageKey(parsed);
        return true;
    }

    /// <summary>Formats the canonical Admin Blazor route as <see cref="NonEmptyString"/> (<c>"/admin/{slug}"</c>).</summary>
    public NonEmptyString ToRoute() =>
        NonEmptyString.From(PlainString.From(
            _primitive == default ? "/admin" : $"/admin/{_primitive}"));

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="AdminPageKey"/> as a flat JSON string.</summary>
public sealed class AdminPageKeyJsonConverter : CanonicalBrandJsonConverter<AdminPageKey>
{
    /// <inheritdoc />
    protected override AdminPageKey ParseFromJson(PlainString raw) => AdminPageKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(AdminPageKey value) => value.AsPlain();
}
