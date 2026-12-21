using Microsoft.Maui.Controls;
using UIKit;

namespace MostaqlK.UI.Chrome;

/// <summary>
/// iOS safe-area inset helper applying key-window <c>SafeAreaInsets.Top</c> /
/// <c>SafeAreaInsets.Bottom</c> padding so chrome bars clear Dynamic Island and the home indicator.
/// </summary>
public static partial class SafeAreaInsets
{
    public static void ApplyTop(View target)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.Loaded += (_, _) => ApplyWindowSafeArea(target, applyTop: true, applyBottom: false);
        ApplyWindowSafeArea(target, applyTop: true, applyBottom: false);
    }

    public static void ApplyBottom(View target)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.Loaded += (_, _) => ApplyWindowSafeArea(target, applyTop: false, applyBottom: true);
        ApplyWindowSafeArea(target, applyTop: false, applyBottom: true);
    }

    private static void ApplyWindowSafeArea(View target, bool applyTop, bool applyBottom)
    {
        var insets = ResolveKeyWindowInsets();
        if (insets is not { } safe)
        {
            return;
        }

        if (target is Layout layout)
        {
            layout.Padding = new Thickness(
                layout.Padding.Left,
                applyTop ? safe.Top : layout.Padding.Top,
                layout.Padding.Right,
                applyBottom ? safe.Bottom : layout.Padding.Bottom);
        }
        else if (target is ContentView contentView)
        {
            contentView.Padding = new Thickness(
                contentView.Padding.Left,
                applyTop ? safe.Top : contentView.Padding.Top,
                contentView.Padding.Right,
                applyBottom ? safe.Bottom : contentView.Padding.Bottom);
        }
    }

    private static UIEdgeInsets? ResolveKeyWindowInsets()
    {
        var window = UIApplication.SharedApplication.ConnectedScenes
            .OfType<UIWindowScene>()
            .SelectMany(static scene => scene.Windows)
            .FirstOrDefault(static w => w.IsKeyWindow);
        return window?.SafeAreaInsets;
    }
}
