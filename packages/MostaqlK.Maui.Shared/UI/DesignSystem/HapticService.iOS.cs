using Microsoft.Maui.ApplicationModel;
using UIKit;

namespace MostaqlK.UI.DesignSystem;

/// <summary>
/// iOS implementation of <see cref="HapticService"/> backed by native UIKit feedback generators
/// (<see cref="UISelectionFeedbackGenerator"/>, <see cref="UIImpactFeedbackGenerator"/>, and
/// <see cref="UINotificationFeedbackGenerator"/>), marshaled onto the main thread.
/// </summary>
public sealed partial class HapticService
{
    partial void PerformSelection() => RunOnMain(() =>
    {
        using var generator = new UISelectionFeedbackGenerator();
        generator.Prepare();
        generator.SelectionChanged();
    });

    partial void PerformImpactLight() => RunImpact(UIImpactFeedbackStyle.Light);

    partial void PerformImpactMedium() => RunImpact(UIImpactFeedbackStyle.Medium);

    partial void PerformNotifySuccess() => RunNotification(UINotificationFeedbackType.Success);

    partial void PerformNotifyWarning() => RunNotification(UINotificationFeedbackType.Warning);

    private static void RunImpact(UIImpactFeedbackStyle style) => RunOnMain(() =>
    {
        if (OperatingSystem.IsIOSVersionAtLeast(17, 5))
        {
            // iOS 17.5+ obsoleted the style ctor: generators are vended per-view instead.
            var view = ForegroundView();
            if (view is null)
            {
                return;
            }

            using var generator = UIImpactFeedbackGenerator.GetFeedbackGenerator(style, view);
            generator.Prepare();
            generator.ImpactOccurred();
            return;
        }

        using var legacyGenerator = new UIImpactFeedbackGenerator(style);
        legacyGenerator.Prepare();
        legacyGenerator.ImpactOccurred();
    });

    private static UIView? ForegroundView()
    {
        var windows = UIApplication.SharedApplication.ConnectedScenes
            .OfType<UIWindowScene>()
            .SelectMany(static scene => scene.Windows);
        var window = windows.FirstOrDefault(static w => w.IsKeyWindow) ?? windows.FirstOrDefault();
        return window?.RootViewController?.View;
    }

    private static void RunNotification(UINotificationFeedbackType type) => RunOnMain(() =>
    {
        using var generator = new UINotificationFeedbackGenerator();
        generator.Prepare();
        generator.NotificationOccurred(type);
    });

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "HapticService.iOS_RunOnMain")]
    private static void RunOnMain(Action action)
    {
        try
        {
            if (MainThread.IsMainThread)
            {
                action();
            }
            else
            {
                MainThread.BeginInvokeOnMainThread(action);
            }
        }
        catch (Exception ex)
        {
            _ = ex; // Haptics are best-effort; simulators/disabled OS settings may reject them.
        }
    }
}
