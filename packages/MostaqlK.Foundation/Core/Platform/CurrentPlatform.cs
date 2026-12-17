using System;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Platform;

/// <summary>
/// The set of platforms MostaqlK can run on. Intentionally small and closed — new members are
/// only added when a real <c>Platforms/&lt;Name&gt;/</c> folder is introduced for that target.
/// </summary>
public enum AppPlatform
{
    Windows,
    Android,
    iOS,
    MacCatalyst,
    Headless,
}

/// <summary>
/// Canonical process platform identity. The shared Engine is platform-neutral, so each host
/// initializes this once at startup; uninitialized non-MAUI hosts remain headless.
/// </summary>
public static class CurrentPlatform
{
    private static readonly Lock Gate = new();
    private static AppPlatform? _current;

    /// <summary>The platform selected by the current process host.</summary>
    public static AppPlatform Current
    {
        get
        {
            lock (Gate)
            {
                return _current ?? AppPlatform.Headless;
            }
        }
    }

    /// <summary>The executable host surface derived from <see cref="Current"/>.</summary>
    public static AppSurface Surface => Current switch
    {
        AppPlatform.Windows or AppPlatform.MacCatalyst => AppSurface.Desktop,
        AppPlatform.Android or AppPlatform.iOS => AppSurface.Mobile,
        AppPlatform.Headless => AppSurface.Admin,
        _ => AppSurface.Admin,
    };

    /// <summary>True when running on the Windows desktop target.</summary>
    public static PlainBool IsWindows => PlainBool.From(Current == AppPlatform.Windows);

    /// <summary>True when running on a desktop target (Windows or MacCatalyst).</summary>
    public static PlainBool IsDesktop => PlainBool.From(Current is AppPlatform.Windows or AppPlatform.MacCatalyst);

    /// <summary>True when running on a touch/mobile target (Android or iOS).</summary>
    public static PlainBool IsMobile => PlainBool.From(Current is AppPlatform.Android or AppPlatform.iOS);

    /// <summary>True when running without a MAUI platform host, including the Linux Admin and headless tests.</summary>
    public static PlainBool IsHeadless => PlainBool.From(Current == AppPlatform.Headless);

    public static void Initialize(AppPlatform platform)
    {
        if (!Enum.IsDefined(platform))
        {
            throw new ArgumentOutOfRangeException(nameof(platform));
        }

        lock (Gate)
        {
            var existing = _current;
            if (existing is not null && existing != platform)
            {
                throw new InvalidOperationException($"The host platform is already initialized as {existing}.");
            }

            _current = platform;
        }
    }

    internal static AppPlatform? SwapForTests(AppPlatform? platform)
    {
        lock (Gate)
        {
            var previous = _current;
            _current = platform;
            return previous;
        }
    }
}
