using Android.Content;

namespace MostaqlK.Platforms.Android;

/// <summary>
/// Debug-only capture hook for the <c>--seed-design-data</c> Android launch-intent extra.
/// Compiled strictly out in Release builds so production APKs carry zero test/parity seeding
/// surface (<c>--parity-state</c> and <c>MockupSources</c> are intentionally excluded).
/// </summary>
public static class DebugSeedHook
{
#if DEBUG
    private const string SeedExtraKey = "seed-design-data";

    /// <summary>True when the launch intent explicitly requested design-data seeding in Debug.</summary>
    public static bool IsSeedRequested { get; private set; }

    /// <summary>Optional value supplied with <c>seed-design-data</c> on the launch intent.</summary>
    public static string? SeedValue { get; private set; }

    /// <summary>Reads only the <c>seed-design-data</c> extra from <paramref name="intent"/> in Debug builds.</summary>
    public static void Capture(Intent? intent)
    {
        var extras = intent?.Extras;
        if (extras is null || !extras.ContainsKey(SeedExtraKey))
        {
            return;
        }

        IsSeedRequested = true;
        SeedValue = extras.GetString(SeedExtraKey);
    }
#else
    /// <summary>Always false in Release builds.</summary>
    public static bool IsSeedRequested => false;

    /// <summary>Always null in Release builds.</summary>
    public static string? SeedValue => null;

    /// <summary>No-op in Release builds.</summary>
    public static void Capture(Intent? intent) => _ = intent;
#endif
}
