using System.Text.Json;
using System.Text.Json.Serialization;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Closed executable application surface host across the MostaqlK product suite.
/// Distinct from OS target (<c>AppPlatform</c>): both Windows and MacCatalyst run on
/// <see cref="Desktop"/>, while Android and iOS run on <see cref="Mobile"/>.
/// The public website keeps its historical <c>web</c> wire id under
/// <see cref="PublicWeb"/>; <see cref="PlatformApi"/> is the admin-hosted API
/// surface evaluated for consumer flag snapshots.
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

    /// <summary>Headless Telegram bot host (<c>apps/telegram</c>).</summary>
    Telegram,

    /// <summary>Admin-hosted Platform API v1 surface (<c>/api/v1</c> flag evaluation context).</summary>
    PlatformApi,

    /// <summary>Astro SSR public website and academy (<c>apps/web</c>); wire id stays <c>web</c>.</summary>
    PublicWeb,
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
        AppSurface.Telegram => LowercaseString.FromNormalized(PlainString.From("telegram")),
        AppSurface.PlatformApi => LowercaseString.FromNormalized(PlainString.From("platform_api")),
        AppSurface.PublicWeb => LowercaseString.FromNormalized(PlainString.From("web")),
        _ => throw new ArgumentOutOfRangeException(nameof(surface), surface, "Unknown AppSurface value."),
    };

    /// <summary>
    /// Attempts to parse a wire name or enum member name into <see cref="AppSurface"/>.
    /// Wire ids are matched exactly (<c>web</c> → <see cref="PublicWeb"/>);
    /// member names parse case-insensitively as a fallback.
    /// </summary>
    public static bool TryParse(PlainString raw, out AppSurface surface)
    {
        var key = raw.Value.Trim();
        var wire = key.ToLowerInvariant() switch
        {
            "desktop" => AppSurface.Desktop,
            "mobile" => AppSurface.Mobile,
            "admin" => AppSurface.Admin,
            "telegram" => AppSurface.Telegram,
            "platform_api" => AppSurface.PlatformApi,
            "web" => AppSurface.PublicWeb,
            _ => (AppSurface)(-1),
        };

        if (wire != (AppSurface)(-1))
        {
            surface = wire;
            return true;
        }

        return EnumPrimitives.TryParse(raw, out surface);
    }

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    public static AppSurface ParseOrDefault(PlainString raw, AppSurface fallback = AppSurface.Desktop) =>
        TryParse(raw, out AppSurface parsed) ? parsed : fallback;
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
