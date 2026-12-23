using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using MostaqlK.Platforms.Android;
using MostaqlK.Services;
using MostaqlK.Types.Primitives;

namespace MostaqlK;

[Activity(
    Theme = "@style/MostaqlK.MainTheme",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        DebugSeedHook.Capture(Intent);

        // OS-notification activation payloads are NOT parity args: take the extra off the
        // intent BEFORE MobileLaunchArgs.Capture runs, so a cold notification tap can never
        // be flattened into --key=value parity arguments (which would hide system bars and
        // bypass onboarding in Debug, and must stay impossible in Release regardless).
        var notificationArgs = TakeNotificationArgs(Intent);

        // Parity-harness extras must be captured BEFORE base.OnCreate: the MAUI application
        // object (and its App constructor, which reads MobileLaunchArgs) is built inside it.
        // The post-base pass is a fallback for runtimes where Intent materializes late.
        MobileLaunchArgs.Capture(Intent);

        base.OnCreate(savedInstanceState);
        DebugSeedHook.Capture(Intent);
        MobileLaunchArgs.Capture(Intent);

        // Parity harness (Debug only): the mockups render without system bars, so parity
        // launches hide them entirely — the app content then occupies the same 360x735 dp
        // frame the baselines were captured in. Normal launches are untouched.
#if DEBUG
        if (MobileLaunchArgs.Args.Count > 0)
        {
            HideSystemBarsForParity();
        }
#endif

        // Cold start from a notification tap: dispatch the activation args taken above.
        if (notificationArgs is not null)
        {
            OsNotificationActivation.HandleAsync(PlainString.From(notificationArgs));
        }
    }

    // SingleTop relaunch: a notification tap while the activity exists delivers a new intent here.
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Intent = intent;
        DispatchNotificationArgs(intent);
        MobileLaunchArgs.HandleWarmStart(intent);
    }

    private void HideSystemBarsForParity()
    {
        // API 30+: the insets controller is the supported edge-to-edge path.
        if (Window is null || !OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            return;
        }

        // API 30-34 only: SetDecorFitsSystemWindows is obsoleted on API 35+ where edge-to-edge
        // is enforced, so it must not be called there.
        if (!OperatingSystem.IsAndroidVersionAtLeast(35))
        {
            Window.SetDecorFitsSystemWindows(false);
        }

        var controller = Window.InsetsController;
        if (controller is not null)
        {
            controller.Hide(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
            controller.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
        }

        // MAUI/Shell still applies the reported system-window insets as top padding even
        // with the bars hidden; consume every inset so parity content starts at (0,0),
        // matching the mockups' chrome-free 360x735 frame.
        AndroidX.Core.View.ViewCompat.SetOnApplyWindowInsetsListener(
            Window.DecorView, new ConsumeAllWindowInsets());
    }

    private sealed class ConsumeAllWindowInsets : Java.Lang.Object, AndroidX.Core.View.IOnApplyWindowInsetsListener
    {
        public AndroidX.Core.View.WindowInsetsCompat? OnApplyWindowInsets(Android.Views.View? v, AndroidX.Core.View.WindowInsetsCompat? insets)
            => AndroidX.Core.View.WindowInsetsCompat.Consumed;
    }

    private static string? TakeNotificationArgs(Intent? intent)
    {
        var args = intent?.GetStringExtra(OsNotificationActivation.ArgsKey);
        if (string.IsNullOrWhiteSpace(args))
        {
            return null;
        }

        intent?.RemoveExtra(OsNotificationActivation.ArgsKey);
        return args;
    }

    private static void DispatchNotificationArgs(Intent? intent)
    {
        var args = TakeNotificationArgs(intent);
        if (args is null)
        {
            return;
        }

        OsNotificationActivation.HandleAsync(PlainString.From(args));
    }
}
