using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using MostaqlK.Background;
using MostaqlK.Services;
using MostaqlK.Types.Primitives;
using UIKit;
using UserNotifications;

namespace MostaqlK;

[Register("AppDelegate")]
public class AppDelegate : MauiUIApplicationDelegate
{
    private OsNotificationCenterDelegate? _notificationDelegate;

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        var result = base.FinishedLaunching(application, launchOptions);

        // UNUserNotificationCenterDelegate is the only delivery path for both foreground
        // presentation choices and notification-tap activation on iOS; keep a strong reference so
        // the native weak delegate property cannot be collected.
        _notificationDelegate = new OsNotificationCenterDelegate();
        UNUserNotificationCenter.Current.Delegate = _notificationDelegate;

        // Register after base.FinishedLaunching so MauiProgram.CreateMauiApp() has pinned
        // ChannelIdentity for the channel-scoped TaskIdentifier. Scheduling itself goes
        // through IMobileBackgroundPollController.EnsureSynced so the feature flag and the
        // user-stopped latch are honored instead of BgAppRefresh scheduling unconditionally.
        BgAppRefresh.Register();
        IPlatformApplication.Current?.Services
            ?.GetService<MostaqlK.Services.Background.IMobileBackgroundPollController>()
            ?.EnsureSynced();

        return result;
    }

#pragma warning disable CA1422 // MauiUIApplicationDelegate still routes backgrounding through UIApplicationDelegate on iOS 26+.
    public override void DidEnterBackground(UIApplication application)
    {
        base.DidEnterBackground(application);
        IPlatformApplication.Current?.Services
            ?.GetService<MostaqlK.Services.Background.IMobileBackgroundPollController>()
            ?.EnsureSynced();
    }
#pragma warning restore CA1422

    /// <summary>
    /// Routes local-notification taps into <see cref="OsNotificationActivation.HandleAsync"/>
    /// and suppresses the OS banner while the app is active (the in-app badge/flyout already
    /// covers that window — same foreground rule the senders apply).
    /// </summary>
    private sealed class OsNotificationCenterDelegate : UNUserNotificationCenterDelegate
    {
        public override void WillPresentNotification(
            UNUserNotificationCenter center,
            UNNotification notification,
            Action<UNNotificationPresentationOptions> completionHandler)
        {
            var lifecycle = IPlatformApplication.Current?.Services?.GetService<AppLifecycleService>();
            var isActive = lifecycle is not null
                ? !lifecycle.IsInBackground.Value
                : MainThread.IsMainThread && UIApplication.SharedApplication.ApplicationState == UIApplicationState.Active;

            var options = isActive
                ? UNNotificationPresentationOptions.None
                : UNNotificationPresentationOptions.Banner
                    | UNNotificationPresentationOptions.List
                    | UNNotificationPresentationOptions.Sound;
            completionHandler(options);
        }

        public override void DidReceiveNotificationResponse(
            UNUserNotificationCenter center,
            UNNotificationResponse response,
            Action completionHandler)
        {
            try
            {
                if (response.IsDefaultAction)
                {
                    using var key = new NSString(OsNotificationActivation.ArgsKey);
                    var args = response.Notification.Request.Content.UserInfo?
                        .ObjectForKey(key)
                        ?.ToString();
                    OsNotificationActivation.HandleAsync(args is null ? null : PlainString.From(args));
                }
            }
            finally
            {
                completionHandler();
            }
        }
    }
}
