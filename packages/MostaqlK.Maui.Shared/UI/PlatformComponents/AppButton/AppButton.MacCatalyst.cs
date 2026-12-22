using UIKit;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// MacCatalyst half of <see cref="AppButton"/>: identical UIKit chrome to the iOS partial —
/// MacCatalyst renders the same <see cref="UIButton"/> handler surface, so corner clipping and
/// image-highlight suppression apply unchanged.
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
