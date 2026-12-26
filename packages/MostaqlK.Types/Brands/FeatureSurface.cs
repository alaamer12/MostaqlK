namespace MostaqlK.Types.Brands;

/// <summary>
/// Flag-evaluation surface identities. Finer-grained than <see cref="AppSurface"/>:
/// it keeps per-OS mobile targets (<see cref="MauiIos"/> vs.
/// <see cref="MauiAndroid"/>) so targeting rules can address one store build
/// without the other. <see cref="SurfaceMapper"/> (Foundation) translates
/// between this enum and <see cref="AppSurface"/>; hosts pick the member that
/// matches their binary.
/// </summary>
public enum FeatureSurface
{
    MauiDesktop,
    MauiAndroid,
    AdminWeb,
    MauiIos,
    TelegramBot,
    PublicWeb,
    PlatformApi,
}
