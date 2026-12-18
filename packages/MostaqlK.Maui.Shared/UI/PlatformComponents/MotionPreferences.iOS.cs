using MostaqlK.Types.Primitives;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// iOS lookup for <see cref="MotionPreferences"/>: reads the system "Reduce Motion" accessibility
/// setting via <c>UIAccessibility.IsReduceMotionEnabled</c> (iOS 8+; app targets iOS 15+).
/// </summary>
public static partial class MotionPreferences
{
    static partial void ResolveReducedMotion(ref bool isReduced)
    {
        try
        {
            isReduced = UIKit.UIAccessibility.IsReduceMotionEnabled;
        }
        catch (Exception ex)
        {
            // Defensive: the getter is a plain OS call, but a fault must never break animation.
            MostaqlK.Services.Diagnostics.InteractionLogger.Fault(PlainString.From("MotionPreferences.ResolveReducedMotion"), ex);
            isReduced = false;
        }
    }
}
