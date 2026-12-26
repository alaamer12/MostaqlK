using MostaqlK.Types.Brands;

namespace MostaqlK.Core.Platform;

/// <summary>
/// Translates between the product-surface identity (<see cref="AppSurface"/>,
/// one member per host) and the flag-evaluation surface
/// (<see cref="FeatureSurface"/>, which keeps per-OS mobile granularity).
/// Adding a new host surface is an enum member plus one switch arm here —
/// never an edit inside the rule engine.
/// </summary>
public static class SurfaceMapper
{
    /// <summary>
    /// Maps <paramref name="surface"/> to its flag-evaluation identity.
    /// <see cref="AppSurface.Mobile"/> collapses iOS and Android, so callers on a
    /// mobile host should pass <see cref="CurrentPlatform.Current"/> (or the
    /// concrete <see cref="AppPlatform"/>) as <paramref name="platform"/>;
    /// without it the Android identity is returned as the conservative default.
    /// </summary>
    public static FeatureSurface ToFeatureSurface(AppSurface surface, AppPlatform? platform = null) => surface switch
    {
        AppSurface.Desktop => FeatureSurface.MauiDesktop,
        AppSurface.Mobile => platform == AppPlatform.iOS ? FeatureSurface.MauiIos : FeatureSurface.MauiAndroid,
        AppSurface.Admin => FeatureSurface.AdminWeb,
        AppSurface.Telegram => FeatureSurface.TelegramBot,
        AppSurface.PlatformApi => FeatureSurface.PlatformApi,
        AppSurface.PublicWeb => FeatureSurface.PublicWeb,
        _ => throw new ArgumentOutOfRangeException(nameof(surface), surface, "Unknown AppSurface value."),
    };

    /// <summary>
    /// Maps a flag-evaluation surface back to its product-surface identity.
    /// Per-OS mobile members collapse to <see cref="AppSurface.Mobile"/>.
    /// </summary>
    public static AppSurface ToAppSurface(FeatureSurface surface) => surface switch
    {
        FeatureSurface.MauiDesktop => AppSurface.Desktop,
        FeatureSurface.MauiAndroid or FeatureSurface.MauiIos => AppSurface.Mobile,
        FeatureSurface.AdminWeb => AppSurface.Admin,
        FeatureSurface.TelegramBot => AppSurface.Telegram,
        FeatureSurface.PlatformApi => AppSurface.PlatformApi,
        FeatureSurface.PublicWeb => AppSurface.PublicWeb,
        _ => throw new ArgumentOutOfRangeException(nameof(surface), surface, "Unknown FeatureSurface value."),
    };
}
