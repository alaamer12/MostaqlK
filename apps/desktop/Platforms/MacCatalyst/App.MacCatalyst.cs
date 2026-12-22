using Microsoft.Maui.Controls;

namespace MostaqlK;

/// <summary>
/// MacCatalyst half of <see cref="App"/>: the desktop host's platform hooks are WinUI-specific
/// (window chrome metrics, toast COM registration, native window centering). MacCatalyst uses
/// MAUI's cross-platform <see cref="Window.X"/>/<see cref="Window.Y"/> placement and has no toast
/// activation plumbing yet, so all four hooks are deliberate no-ops until Mac parity work lands.
/// </summary>
public partial class App
{
    partial void OnApplyPlatformStyleOverrides()
    {
        // No-op: AppWindowMetrics.ApplyButtonStyleOverrides targets WinUI resources only.
    }

    partial void OnRegisterPlatformNotifications()
    {
        // No-op: WindowsToastSender is a WinRT COM server; no MacCatalyst equivalent yet.
    }

    static partial void GetWindowChromeMetrics(ref double insetX, ref double chromeHeight)
    {
        // MacCatalyst has no custom frame-inset chrome — standard window decorations only.
        insetX = 0;
        chromeHeight = 0;
    }

    partial void OnCenterPlatformWindow(Window window)
    {
        // No-op: the caller already positions via Window.X/Window.Y, which MAUI maps onto
        // NSWindow frame placement on MacCatalyst.
    }
}
