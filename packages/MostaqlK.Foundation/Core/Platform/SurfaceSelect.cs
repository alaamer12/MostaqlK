using MostaqlK.Types.Brands;

namespace MostaqlK.Core.Platform;

/// <summary>
/// Selects values or executes callbacks based on the active <see cref="CurrentPlatform.Surface"/>
/// (<see cref="AppSurface"/>) without compile-time preprocessor conditionals.
/// </summary>
public static class SurfaceSelect
{
    /// <summary>
    /// Returns the value corresponding to <see cref="CurrentPlatform.Surface"/> across all four product surfaces.
    /// </summary>
    public static T For<T>(T desktop, T mobile, T admin, T web) => CurrentPlatform.Surface switch
    {
        AppSurface.Desktop => desktop,
        AppSurface.Mobile => mobile,
        AppSurface.Admin => admin,
        AppSurface.PublicWeb => web,
        _ => throw new InvalidOperationException($"Unsupported AppSurface '{CurrentPlatform.Surface}'."),
    };

    /// <summary>
    /// Returns the value corresponding to <see cref="CurrentPlatform.Surface"/> for client hosts
    /// (<see cref="AppSurface.Desktop"/> or <see cref="AppSurface.Mobile"/>), or <see langword="default"/>
    /// on <see cref="AppSurface.Admin"/> and <see cref="AppSurface.PublicWeb"/>.
    /// </summary>
    public static T? ForClient<T>(T? desktop = default, T? mobile = default) => CurrentPlatform.Surface switch
    {
        AppSurface.Desktop => desktop,
        AppSurface.Mobile => mobile,
        AppSurface.Admin => default,
        AppSurface.PublicWeb => default,
        _ => default,
    };

    /// <summary>Invokes <paramref name="action"/> when <see cref="CurrentPlatform.Surface"/> is <see cref="AppSurface.Desktop"/>.</summary>
    public static void WhenDesktop(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (CurrentPlatform.Surface == AppSurface.Desktop)
        {
            action();
        }
    }

    /// <summary>Invokes <paramref name="action"/> when <see cref="CurrentPlatform.Surface"/> is <see cref="AppSurface.Mobile"/>.</summary>
    public static void WhenMobile(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (CurrentPlatform.Surface == AppSurface.Mobile)
        {
            action();
        }
    }

    /// <summary>Invokes <paramref name="action"/> when <see cref="CurrentPlatform.Surface"/> is <see cref="AppSurface.Admin"/>.</summary>
    public static void WhenAdmin(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (CurrentPlatform.Surface == AppSurface.Admin)
        {
            action();
        }
    }

    /// <summary>Invokes <paramref name="action"/> when <see cref="CurrentPlatform.Surface"/> is <see cref="AppSurface.PublicWeb"/>.</summary>
    public static void WhenWeb(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (CurrentPlatform.Surface == AppSurface.PublicWeb)
        {
            action();
        }
    }
}
