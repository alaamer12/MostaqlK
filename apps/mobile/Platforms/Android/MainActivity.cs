using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using MostaqlK.Services;
using MostaqlK.Types.Primitives;

namespace MostaqlK;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // Parity-harness extras must be captured BEFORE base.OnCreate: the MAUI application
        // object (and its App constructor, which reads MobileLaunchArgs) is built inside it.
        // The post-base pass is a fallback for runtimes where Intent materializes late.
        MobileLaunchArgs.Capture(Intent);

        base.OnCreate(savedInstanceState);
        MobileLaunchArgs.Capture(Intent);

        // Cold start from a notification tap: the launch intent carries the activation args.
        DispatchNotificationArgs(Intent);
    }

    // SingleTop relaunch: a notification tap while the activity exists delivers a new intent here.
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Intent = intent;
        DispatchNotificationArgs(intent);
        MobileLaunchArgs.HandleWarmStart(intent);
    }

    private static void DispatchNotificationArgs(Intent? intent)
    {
        var args = intent?.GetStringExtra(OsNotificationActivation.ArgsKey);
        if (string.IsNullOrWhiteSpace(args))
        {
            return;
        }

        intent?.RemoveExtra(OsNotificationActivation.ArgsKey);
        OsNotificationActivation.HandleAsync(PlainString.From(args));
    }
}
