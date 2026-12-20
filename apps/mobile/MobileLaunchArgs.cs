#if ANDROID
using Android.Content;

namespace MostaqlK;

/// <summary>
/// Process-entry capture of Android launch-intent extras for the visual-parity harness.
/// <c>adb shell am start -e key value</c> delivers string extras on the launch
/// <see cref="Intent"/>; this holder flattens them into <c>--key=value</c> arguments that
/// <see cref="App"/> and <see cref="MobileStartupNavigation"/> parse exactly like desktop command-line
/// arguments. Populated by <c>MainActivity</c> before the MAUI app is constructed; empty on iOS
/// and on every normal launch (no extras ⇒ identical behavior to before).
/// </summary>
public static class MobileLaunchArgs
{
    /// <summary>The flattened <c>--key=value</c> argument list for this process launch.</summary>
    public static IReadOnlyList<string> Args { get; private set; } = Array.Empty<string>();

    /// <summary>Raised on the main thread when a warm-start intent carries parity extras.</summary>
    public static event Action<IReadOnlyList<string>>? WarmStartRequested;

    /// <summary>
    /// Captures every string extra on <paramref name="intent"/> into <see cref="Args"/>.
    /// Called from <c>MainActivity.OnCreate</c> before <c>base.OnCreate</c> so the values are
    /// visible while the MAUI application object is being constructed.
    /// </summary>
    public static void Capture(Intent? intent)
    {
        var extras = intent?.Extras;
        if (extras is null)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(
                MostaqlK.Types.Primitives.PlainString.From("MobileLaunchArgs.Capture"),
                MostaqlK.Types.Primitives.PlainString.From("no-intent"));
            return;
        }

        var captured = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in extras.KeySet() ?? Enumerable.Empty<string>())
        {
            var value = extras.GetString(key);
            if (!string.IsNullOrEmpty(key) && value is not null)
            {
                captured[key] = value;
            }
        }

        MostaqlK.Services.Diagnostics.InteractionLogger.Mark(
            MostaqlK.Types.Primitives.PlainString.From("MobileLaunchArgs.Capture"),
            MostaqlK.Types.Primitives.PlainString.From("A"),
            new { count = captured.Count, keys = string.Join(",", captured.Keys) });

        if (captured.Count == 0)
        {
            return;
        }

        Args = captured
            .OrderBy(static pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(static pair => $"--{pair.Key}={pair.Value}")
            .ToArray();
    }

    /// <summary>
    /// Warm-start path (<c>OnNewIntent</c>): refreshes <see cref="Args"/> and raises
    /// <see cref="WarmStartRequested"/> so a running shell can navigate to the requested page.
    /// </summary>
    public static void HandleWarmStart(Intent? intent)
    {
        Capture(intent);
        var args = Args;
        if (args.Count == 0)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() => WarmStartRequested?.Invoke(args));
    }
}
#endif
