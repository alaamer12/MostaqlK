using System.Text.Json;
using System.Text.Json.Serialization;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Closed executable application surface host across the MostaqlK product suite.
/// Distinct from OS target (<c>AppPlatform</c>): both Windows and MacCatalyst run on
/// <see cref="Desktop"/>, while Android and iOS run on <see cref="Mobile"/>.
/// </summary>
[JsonConverter(typeof(AppSurfaceJsonConverter))]
public enum AppSurface
{
    /// <summary>Desktop MAUI client (<c>Windows</c>, <c>MacCatalyst</c>).</summary>
    Desktop,

    /// <summary>Mobile MAUI client (<c>Android</c>, <c>iOS</c>).</summary>
    Mobile,

    /// <summary>Blazor Server operations and analytics workbench (<c>apps/admin</c>).</summary>
    Admin,

    /// <summary>Astro SSR public website and academy (<c>apps/web</c>).</summary>
    Web,
}

/// <summary>Wire conversions and parsing for <see cref="AppSurface"/>.</summary>
public static class AppSurfaceExtensions
{
    /// <summary>Returns the canonical lowercase wire identifier.</summary>
    public static LowercaseString ToWire(this AppSurface surface) => surface switch
    {
        AppSurface.Desktop => LowercaseString.FromNormalized(PlainString.From("desktop")),
        AppSurface.Mobile => LowercaseString.FromNormalized(PlainString.From("mobile")),
        AppSurface.Admin => LowercaseString.FromNormalized(PlainString.From("admin")),
        AppSurface.Web => LowercaseString.FromNormalized(PlainString.From("web")),
        _ => throw new ArgumentOutOfRangeException(nameof(surface), surface, "Unknown AppSurface value."),
    };

    /// <summary>Attempts to parse a wire name into <see cref="AppSurface"/>.</summary>
    public static bool TryParse(PlainString raw, out AppSurface surface) =>
        EnumPrimitives.TryParse(raw, out surface);

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    public static AppSurface ParseOrDefault(PlainString raw, AppSurface fallback = AppSurface.Desktop) =>
        EnumPrimitives.TryParseOrDefault(raw, fallback);
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="AppSurface"/> as its lowercase wire name.</summary>
public sealed class AppSurfaceJsonConverter : CanonicalBrandJsonConverter<AppSurface>
{
    /// <inheritdoc />
    protected override AppSurface ParseFromJson(PlainString raw) =>
        AppSurfaceExtensions.TryParse(raw, out AppSurface parsed)
            ? parsed
            : throw new JsonException($"Invalid AppSurface '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(AppSurface value) => value.ToWire();
}
