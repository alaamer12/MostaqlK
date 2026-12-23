using Android.Content;

#if DEBUG
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;

namespace MostaqlK;

/// <summary>
/// Android intent-extra capture for the visual-parity harness. Only the allowlisted parity
/// keys are flattened into <see cref="MobileLaunchArgs.Args"/>; every other extra — including
/// the OS-notification activation payload (<see cref="OsNotificationActivation.ArgsKey"/>) —
/// is ignored, so a cold notification tap can never masquerade as a parity launch.
/// Compiled strictly out in Release builds.
/// </summary>
public static partial class MobileLaunchArgs
{
    private static readonly HashSet<string> ParityExtraKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "default-page",
        "source-id",
        "project-id",
        "theme",
        "skip-onboarding",
        "seed-design-data",
        "parity-hide-bars",
    };

    /// <summary>
    /// Captures the allowlisted parity extras on <paramref name="intent"/> into
    /// <see cref="MobileLaunchArgs.Args"/>. Always republishes (empty when no parity extras are
    /// present) so warm starts cannot replay stale arguments.
    /// </summary>
    public static void Capture(Intent? intent)
    {
        var extras = intent?.Extras;
        if (extras is null)
        {
            Publish(Array.Empty<PlainString>());
            InteractionLogger.Mark(
                PlainString.From("MobileLaunchArgs.Capture"),
                PlainString.From("no-intent"));
            return;
        }

        var captured = new List<PlainString>();
        var seenKeys = new List<string>();
        foreach (var key in extras.KeySet() ?? Enumerable.Empty<string>())
        {
            if (string.IsNullOrEmpty(key) || !ParityExtraKeys.Contains(key))
            {
                continue;
            }

            var value = extras.GetString(key);
            if (value is null)
            {
                continue;
            }

            seenKeys.Add(key);
            captured.Add(PlainString.From($"--{key}={value}"));
        }

        InteractionLogger.Mark(
            PlainString.From("MobileLaunchArgs.Capture"),
            PlainString.From("A"),
            new { count = captured.Count, keys = string.Join(",", seenKeys) });

        Publish(captured);
    }

    /// <summary>
    /// Warm-start path (<c>OnNewIntent</c>): refreshes <see cref="MobileLaunchArgs.Args"/> from
    /// the new intent, then raises <see cref="MobileLaunchArgs.WarmStartRequested"/> on the main
    /// thread so a running shell can navigate to the requested page.
    /// </summary>
    public static void HandleWarmStart(Intent? intent)
    {
        Capture(intent);
        RaiseWarmStart();
    }
}
#else
namespace MostaqlK;

/// <summary>Release stub: parity capture is compiled out; args stay empty forever.</summary>
public static partial class MobileLaunchArgs
{
    /// <summary>No-op in Release builds.</summary>
    public static void Capture(Intent? intent) => _ = intent;

    /// <summary>No-op in Release builds.</summary>
    public static void HandleWarmStart(Intent? intent) => _ = intent;
}
#endif
