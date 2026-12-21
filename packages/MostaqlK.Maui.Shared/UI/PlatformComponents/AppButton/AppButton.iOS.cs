using UIKit;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// iOS tweaks for <see cref="AppButton"/>: keeps crisp corner clipping on bordered/filled
/// buttons and suppresses UIKit image-highlight darkening so <see cref="DesignSystem.PressableEffect"/>'s
/// spring scale/opacity and haptic tick serve as the single unified press feedback.
/// </summary>
public partial class AppButton
{
    partial void ApplyPlatformButtonMapping()
    {
        ApplyIosButtonChrome(Variant);
    }

    partial void OnVariantAppliedForPlatform(AppButtonVariant variant)
    {
        ApplyIosButtonChrome(variant);
    }

    private void ApplyIosButtonChrome(AppButtonVariant variant)
    {
        if (Handler?.PlatformView is not UIButton uiButton)
        {
            return;
        }

        uiButton.ClipsToBounds = variant is AppButtonVariant.Primary
            or AppButtonVariant.Secondary
            or AppButtonVariant.Danger;
        uiButton.Layer.CornerRadius = (nfloat)CornerRadius;
    }
}
