using AndroidX.Core.View;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.PlatformConfiguration;
using Plugin.Maui.BottomSheet.PlatformConfiguration.AndroidSpecific;
using PluginBottomSheet = Plugin.Maui.BottomSheet.BottomSheet;

namespace MostaqlK.UI.Sheets;

/// <summary>
/// Android edge-to-edge bottom sheet inset and max-height wiring.
/// Applies <c>WindowInsetsCompat.Type.SystemBars() | WindowInsetsCompat.Type.Ime()</c> bottom
/// padding non-destructively to the sheet's inner footer/content container without clearing
/// system inset listeners or zeroing platform insets.
/// </summary>
public static partial class SheetInsets
{
    public static void ApplyMaxHeight(PluginBottomSheet sheet, double fraction)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var clamped = Math.Clamp(fraction, 0.2, 0.95);
        var metrics = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Resources?.DisplayMetrics
            ?? Android.App.Application.Context?.Resources?.DisplayMetrics;
        if (metrics is not null)
        {
            sheet.On<Microsoft.Maui.Controls.PlatformConfiguration.Android>().SetMaxHeight((int)(metrics.HeightPixels * clamped));
        }
    }

    public static void ApplyBottomInsetPadding(PluginBottomSheet sheet, View innerContainer)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(innerContainer);

        var basePadding = innerContainer is IPaddingElement padded ? padded.Padding : default;

        void AttachListener()
        {
            if (innerContainer.Handler?.PlatformView is not Android.Views.View platformView)
            {
                return;
            }

            ViewCompat.SetOnApplyWindowInsetsListener(platformView, new InsetListener(innerContainer, basePadding));
            ViewCompat.RequestApplyInsets(platformView);
        }

        innerContainer.HandlerChanged += (_, _) => AttachListener();
        sheet.Opened += (_, _) => AttachListener();
        AttachListener();
    }

    private sealed class InsetListener(View container, Thickness basePadding)
        : Java.Lang.Object, IOnApplyWindowInsetsListener
    {
        public WindowInsetsCompat? OnApplyWindowInsets(Android.Views.View? v, WindowInsetsCompat? insets)
        {
            if (v is null || insets is null)
            {
                return insets;
            }

            var mask = WindowInsetsCompat.Type.SystemBars() | WindowInsetsCompat.Type.Ime();
            var bottomPx = insets.GetInsets(mask)?.Bottom ?? 0;
            var density = v.Context?.Resources?.DisplayMetrics?.Density ?? 1f;
            var bottomDp = density > 0 ? bottomPx / density : bottomPx;

            var target = new Thickness(
                basePadding.Left,
                basePadding.Top,
                basePadding.Right,
                basePadding.Bottom + bottomDp);

            if (container is Layout layout && layout.Padding != target)
            {
                container.Dispatcher.Dispatch(() => layout.Padding = target);
            }
            else if (container is Border border && border.Padding != target)
            {
                container.Dispatcher.Dispatch(() => border.Padding = target);
            }

            // Always return insets untouched so sibling/ancestor consumers stay consistent.
            return insets;
        }
    }
}
