using Foundation;
using UserNotifications;
using MostaqlK.Services;
using MostaqlK.Types.Primitives;
using UIKit;

namespace MostaqlK;

[Register("AppDelegate")]
public class AppDelegate : MauiUIApplicationDelegate
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    public override bool FinishedLaunching(UIApplication application, NSDictionary launchOptions)
    {
        // UNUserNotificationCenterDelegate is the only delivery path for both foreground
        // presentation choices and notification-tap activation on iOS.
        UNUserNotificationCenter.Current.Delegate = new OsNotificationCenterDelegate();
        return base.FinishedLaunching(application, launchOptions);
    }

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
            var options = UIApplication.SharedApplication.ApplicationState == UIApplicationState.Active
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
                    var args = response.Notification.Request.Content.UserInfo?
                        .ValueForKey(new NSString(OsNotificationActivation.ArgsKey))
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
