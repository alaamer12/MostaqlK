using MostaqlK.Types.Primitives;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Android lookup for <see cref="MotionPreferences"/>: the OS "Remove animations" accessibility
/// setting zeroes the global animator duration scale, so a scale of 0 means reduced motion.
/// Read through <c>Settings.Global.GetFloat</c> with a default — the key may not exist until the
/// user has toggled the setting once, and the overload without a default throws
/// <c>SettingNotFoundException</c>. Works on every supported API level (minSdk 21);
/// <c>ValueAnimator.AreAnimatorsEnabled</c> was rejected because it requires API 26.
/// </summary>
public static partial class MotionPreferences
{
    static partial void ResolveReducedMotion(ref bool isReduced)
    {
        try
        {
            var scale = Android.Provider.Settings.Global.GetFloat(
                Android.App.Application.Context.ContentResolver,
                Android.Provider.Settings.Global.AnimatorDurationScale,
                1f);
            isReduced = scale == 0f;
        }
        catch (Exception ex)
        {
            // Headless/pre-context or permission edge cases must never break the animation path.
            MostaqlK.Services.Diagnostics.InteractionLogger.Fault(PlainString.From("MotionPreferences.ResolveReducedMotion"), ex);
            isReduced = false;
        }
    }
}
