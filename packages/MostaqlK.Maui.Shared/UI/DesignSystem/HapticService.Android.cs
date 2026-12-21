using Android.Views;
using Microsoft.Maui.Devices;
using AView = Android.Views.View;

namespace MostaqlK.UI.DesignSystem;

/// <summary>
/// Android implementation of <see cref="HapticService"/> backed by native
/// <see cref="FeedbackConstants"/> on the active window's decor view (honoring OS haptic
/// preferences), with a best-effort fallback to <see cref="HapticFeedback.Default"/> when no
/// active decor view is available.
/// </summary>
public sealed partial class HapticService
{
    partial void PerformSelection() =>
        Trigger(FeedbackConstants.ClockTick, HapticFeedbackType.Click);

    partial void PerformImpactLight() =>
        Trigger(FeedbackConstants.VirtualKey, HapticFeedbackType.Click);

    partial void PerformImpactMedium() =>
        Trigger(
            OperatingSystem.IsAndroidVersionAtLeast(23)
                ? FeedbackConstants.ContextClick
                : FeedbackConstants.LongPress,
            HapticFeedbackType.LongPress);

    partial void PerformNotifySuccess() =>
        Trigger(
            OperatingSystem.IsAndroidVersionAtLeast(30)
                ? FeedbackConstants.Confirm
                : FeedbackConstants.VirtualKey,
            HapticFeedbackType.Click);

    partial void PerformNotifyWarning() =>
        Trigger(
            OperatingSystem.IsAndroidVersionAtLeast(30)
                ? FeedbackConstants.Reject
                : FeedbackConstants.LongPress,
            HapticFeedbackType.LongPress);

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "HapticService.Android_Trigger")]
    private static void Trigger(FeedbackConstants constant, HapticFeedbackType fallbackType)
    {
        try
        {
            AView? decorView = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Window?.DecorView;
            if (decorView is not null && decorView.PerformHapticFeedback(constant))
            {
                return;
            }

            HapticFeedback.Default.Perform(fallbackType);
        }
        catch (Exception ex)
        {
            _ = ex; // Haptics are best-effort; devices/OS settings may disable them entirely.
        }
    }
}
