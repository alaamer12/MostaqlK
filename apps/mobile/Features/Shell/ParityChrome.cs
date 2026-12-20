#if ANDROID
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.Chrome;

/// <summary>
/// Visual-parity harness hook: when the process was launched with parity extras
/// (<see cref="MobileLaunchArgs"/>), pages drop their safe-area insets so content starts at
/// the same (0,0) origin the 360x735 mockup baselines were captured at — the mockups render
/// without a status bar, and parity launches hide the system bars in MainActivity.
/// Normal launches keep the platform safe-area behavior untouched.
/// </summary>
public static class ParityChrome
{
    /// <summary>True when this process carries parity launch extras (Android only).</summary>
    public static bool IsActive => MobileLaunchArgs.Args.Count > 0;

    /// <summary>Removes safe-area edge padding from <paramref name="page"/> in parity mode.</summary>
    public static void Apply(ContentPage page)
    {
        if (IsActive)
        {
            page.SafeAreaEdges = SafeAreaEdges.None;
        }
    }
}
#endif
