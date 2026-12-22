using AndroidX.Core.View;
using Microsoft.Maui.Controls;
using AView = Android.Views.View;

namespace MostaqlK.UI.Chrome;

/// <summary>
/// Android safe-area inset helper applying non-destructive <c>StatusBars()</c> top padding
/// and <c>NavigationBars()</c> bottom padding so chrome bars never overlap system bars.
/// </summary>
public static partial class SafeAreaInsets
{
    public static void ApplyTop(View target)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.HandlerChanged += (_, _) => AttachListener(target, applyTop: true, applyBottom: false);
        AttachListener(target, applyTop: true, applyBottom: false);
    }

    public static void ApplyBottom(View target)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.HandlerChanged += (_, _) => AttachListener(target, applyTop: false, applyBottom: true);
        AttachListener(target, applyTop: false, applyBottom: true);
    }

    private static void AttachListener(View target, bool applyTop, bool applyBottom)
    {
        if (target.Handler?.PlatformView is not AView platformView)
        {
            return;
        }

        ViewCompat.SetOnApplyWindowInsetsListener(
            platformView,
            new ChromeInsetListener(target, applyTop, applyBottom));
        ViewCompat.RequestApplyInsets(platformView);
    }

    private sealed class ChromeInsetListener(View target, bool applyTop, bool applyBottom)
        : Java.Lang.Object, IOnApplyWindowInsetsListener
    {
        public WindowInsetsCompat? OnApplyWindowInsets(AView? v, WindowInsetsCompat? insets)
        {
            if (v is not null && insets is not null)
            {
                var density = v.Resources?.DisplayMetrics?.Density ?? 1f;
                var topDp = applyTop
                    ? insets.GetInsets(WindowInsetsCompat.Type.StatusBars())?.Top / density ?? 0
                    : 0d;
                var bottomDp = applyBottom
                    ? insets.GetInsets(WindowInsetsCompat.Type.NavigationBars())?.Bottom / density ?? 0
                    : 0d;

                if (target is Layout layout)
                {
                    layout.Padding = new Thickness(
                        layout.Padding.Left,
                        applyTop ? topDp : layout.Padding.Top,
                        layout.Padding.Right,
                        applyBottom ? bottomDp : layout.Padding.Bottom);
                }
                else if (target is ContentView contentView)
                {
                    contentView.Padding = new Thickness(
                        contentView.Padding.Left,
                        applyTop ? topDp : contentView.Padding.Top,
                        contentView.Padding.Right,
                        applyBottom ? bottomDp : contentView.Padding.Bottom);
                }
            }

            return insets;
        }
    }
}
