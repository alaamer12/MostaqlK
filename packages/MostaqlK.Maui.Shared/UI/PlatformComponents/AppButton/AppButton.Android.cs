using Android.Views;
using AButton = Android.Widget.Button;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Android tweaks for <see cref="AppButton"/>: preserves the native Material ripple,
/// suppresses all-caps transformation, disables clipped elevation shadows on flat design-system
/// buttons, and removes extra font padding so Arabic/Tajawal labels center cleanly.
/// </summary>
public partial class AppButton
{
    partial void ApplyPlatformButtonMapping()
    {
        if (Handler?.PlatformView is not AButton nativeButton)
        {
            return;
        }

        nativeButton.SetAllCaps(false);
        nativeButton.SetIncludeFontPadding(false);

        // Keep Material ripple intact while disabling default shadow clipping on flat buttons.
        nativeButton.StateListAnimator = null;
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
        {
            nativeButton.Elevation = 0f;
            nativeButton.TranslationZ = 0f;
        }

        if (nativeButton.Parent is ViewGroup parent)
        {
            parent.SetClipToPadding(false);
        }
    }

    partial void OnVariantAppliedForPlatform(AppButtonVariant variant)
    {
        if (Handler?.PlatformView is AButton nativeButton)
        {
            nativeButton.SetAllCaps(false);
            nativeButton.SetIncludeFontPadding(false);
        }
    }
}
