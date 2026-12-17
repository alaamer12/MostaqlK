using Microsoft.Maui.Controls;
using MostaqlK.Infrastructure.Notifications;
using MostaqlK.Platforms.Windows;

namespace MostaqlK;

public partial class App
{
    partial void OnApplyPlatformStyleOverrides() =>
        AppWindowMetrics.ApplyButtonStyleOverrides(Resources);

    partial void OnRegisterPlatformNotifications() =>
        WindowsToastSender.EnsureRegisteredEagerly();

    static partial void GetWindowChromeMetrics(ref double insetX, ref double chromeHeight)
    {
        insetX = AppWindowMetrics.FrameInset;
        chromeHeight = AppWindowMetrics.ChromeHeight;
    }

    partial void OnCenterPlatformWindow(Window window)
    {
        if (window.Handler?.PlatformView is Microsoft.UI.Xaml.Window winUiWindow)
        {
            PlatformServiceRegistration.CenterOnScreen(winUiWindow);
        }
    }
}
