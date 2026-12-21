using Microsoft.Maui.Controls;
using PluginBottomSheet = Plugin.Maui.BottomSheet.BottomSheet;

namespace MostaqlK.UI.Sheets;

/// <summary>
/// iOS bottom sheet sizing and safe-area companion.
/// Native <c>UISheetPresentationController</c> manages detents and grabber/keyboard geometry;
/// <see cref="ApplyBottomInsetPadding"/> adds only the window's bottom safe-area inset to the
/// inner container so pinned footers clear the home indicator cleanly.
/// </summary>
public static partial class SheetInsets
{
    public static void ApplyMaxHeight(PluginBottomSheet sheet, double fraction)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        // iOS UISheetPresentationController owns detent sizing natively.
        _ = fraction;
    }

    public static void ApplyBottomInsetPadding(PluginBottomSheet sheet, View innerContainer)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(innerContainer);

        if (innerContainer is not IPaddingElement padded)
        {
            return;
        }

        var basePadding = padded.Padding;

        void ApplySafeArea()
        {
            var bottomInset = ResolveWindowBottomSafeArea();
            var target = new Thickness(
                basePadding.Left,
                basePadding.Top,
                basePadding.Right,
                basePadding.Bottom + bottomInset);

            if (innerContainer is Layout layout && layout.Padding != target)
            {
                layout.Padding = target;
            }
            else if (innerContainer is Border border && border.Padding != target)
            {
                border.Padding = target;
            }
        }

        sheet.Opened += (_, _) => ApplySafeArea();
        innerContainer.Loaded += (_, _) => ApplySafeArea();
        ApplySafeArea();
    }

    private static double ResolveWindowBottomSafeArea()
    {
        var window = UIKit.UIApplication.SharedApplication.ConnectedScenes
            .OfType<UIKit.UIWindowScene>()
            .SelectMany(static scene => scene.Windows)
            .FirstOrDefault(static w => w.IsKeyWindow);
        return window?.SafeAreaInsets.Bottom ?? 0;
    }
}
