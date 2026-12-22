using CoreGraphics;
using MostaqlK.UI.PlatformComponents;
using UIKit;

namespace MostaqlK.UI.DesignSystem;

/// <summary>
/// iOS half of <see cref="PressableEffect"/>: provides a native UIKit spring press animation
/// (scale <c>0.97</c>, opacity <c>0.78</c> by default) paired with the shared mobile-family
/// light haptic tick from <c>_PressableEffect.Mobile.cs</c>. Honors
/// <see cref="MotionPreferences.IsReducedMotionRequested"/> (instant alpha only, no spring scale)
/// and restores cleanly on release, cancellation, or handler detachment.
/// </summary>
public partial class PressableEffect
{
    private const double DefaultSharedPressedScale = 0.98;
    private const double DefaultSharedPressedOpacity = 0.8;
    private const double IosPressedScale = 0.97;
    private const double IosPressedOpacity = 0.78;
    private const double PressSpringDuration = 0.18;
    private const double ReleaseSpringDuration = 0.28;
    private const float PressSpringDamping = 0.72f;
    private const float ReleaseSpringDamping = 0.68f;

    private nfloat _restAlpha = 1f;
    private bool _hasCapturedRestAlpha;

    partial void HandleMobilePressStarted() => ApplyMobilePressFeedback();

    partial void OnHandlerAttachedForPlatform()
    {
        // No-op: iOS has no hover/pointer-cursor affordance to arm on handler attach.
    }

    partial void ApplyPlatformPressAnimation(ref bool handled)
    {
        if (_associatedView?.Handler?.PlatformView is not UIView uiView)
        {
            return;
        }

        handled = true;

        if (!_hasCapturedRestAlpha)
        {
            _restAlpha = uiView.Alpha;
            _hasCapturedRestAlpha = true;
        }

        var targetScale = (nfloat)(Math.Abs(PressedScale - DefaultSharedPressedScale) < 0.001
            ? IosPressedScale
            : PressedScale);
        var targetAlpha = (nfloat)(Math.Abs(PressedOpacity - DefaultSharedPressedOpacity) < 0.001
            ? IosPressedOpacity
            : PressedOpacity);

        if (MotionPreferences.IsReducedMotionRequested)
        {
            uiView.Transform = CGAffineTransform.MakeIdentity();
            uiView.Alpha = targetAlpha;
            return;
        }

        uiView.Layer.RemoveAllAnimations();
        UIView.AnimateNotify(
            PressSpringDuration,
            0d,
            PressSpringDamping,
            0.4f,
            UIViewAnimationOptions.BeginFromCurrentState | UIViewAnimationOptions.AllowUserInteraction,
            () =>
            {
                uiView.Transform = CGAffineTransform.MakeScale(targetScale, targetScale);
                uiView.Alpha = targetAlpha;
            },
            null);
    }

    partial void ResetPlatformPressAnimation(ref bool handled)
    {
        if (_associatedView?.Handler?.PlatformView is not UIView uiView)
        {
            return;
        }

        handled = true;
        var restAlpha = _hasCapturedRestAlpha ? _restAlpha : 1f;

        if (MotionPreferences.IsReducedMotionRequested)
        {
            uiView.Transform = CGAffineTransform.MakeIdentity();
            uiView.Alpha = restAlpha;
            _hasCapturedRestAlpha = false;
            return;
        }

        UIView.AnimateNotify(
            ReleaseSpringDuration,
            0d,
            ReleaseSpringDamping,
            0.2f,
            UIViewAnimationOptions.BeginFromCurrentState | UIViewAnimationOptions.AllowUserInteraction,
            () =>
            {
                uiView.Transform = CGAffineTransform.MakeIdentity();
                uiView.Alpha = restAlpha;
            },
            _ => _hasCapturedRestAlpha = false);
    }

    partial void OnHandlerDetachingForPlatform()
    {
        if (_associatedView?.Handler?.PlatformView is UIView uiView)
        {
            uiView.Layer.RemoveAllAnimations();
            uiView.Transform = CGAffineTransform.MakeIdentity();
            if (_hasCapturedRestAlpha)
            {
                uiView.Alpha = _restAlpha;
            }
        }

        _hasCapturedRestAlpha = false;
    }
}
