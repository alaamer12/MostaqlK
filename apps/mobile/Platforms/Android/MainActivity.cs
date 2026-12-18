using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Services;
using MostaqlK.Types.Primitives;

namespace MostaqlK;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // POST_NOTIFICATIONS is a runtime permission on API 33+; without the grant the sender
        // still works but every post is silently dropped, so ask once at first launch.
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu
            && CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            RequestPermissions(new[] { global::Android.Manifest.Permission.PostNotifications }, 0);
        }

        // Cold start from a notification tap: the launch intent carries the activation args.
        DispatchNotificationArgs(Intent);
    }

    // SingleTop relaunch: a notification tap while the activity exists delivers a new intent here.
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        DispatchNotificationArgs(intent);
    }

    private static void DispatchNotificationArgs(Intent? intent)
    {
        var args = intent?.GetStringExtra(OsNotificationActivation.ArgsKey);
        if (string.IsNullOrWhiteSpace(args))
        {
            return;
        }

        OsNotificationActivation.HandleAsync(PlainString.From(args));
    }

    // AppLifecycleService.IsInBackground is what AndroidNotificationSender gates on; on Windows
    // the tray/window lifecycle sets it, on Android the activity pause/resume cycle is the
    // equivalent signal (same "user cannot see the app" semantics).
    protected override void OnPause()
    {
        base.OnPause();
        var lifecycle = ResolveAppLifecycle();
        MostaqlK.Services.Diagnostics.InteractionLogger.Mark(
            MostaqlK.Types.Primitives.PlainString.From("AndroidLifecycle.OnPause"),
            MostaqlK.Types.Primitives.PlainString.From("A"),
            new { Resolved = lifecycle is not null });
        if (lifecycle is not null)
        {
            lifecycle.IsInBackground = PlainBool.True;
        }
    }

    protected override void OnResume()
    {
        base.OnResume();
        ResolveAppLifecycle()?.IsInBackground = PlainBool.False;
    }

    private static AppLifecycleService? ResolveAppLifecycle() =>
        Microsoft.Maui.Controls.Application.Current?.Handler?.MauiContext?.Services
            ?.GetService<AppLifecycleService>();
}
