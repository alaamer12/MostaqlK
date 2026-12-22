using CoreAnimation;
using Foundation;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using UIKit;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// MacCatalyst half of <see cref="PulseRing"/>: identical CoreAnimation driver to the iOS
/// partial — MacCatalyst exposes the same <see cref="CALayer"/> render-server surface, so the
/// pulse runs off the UI thread exactly as on iOS.
/// </summary>
public partial class PulseRing
{
    private const string PulseAnimKey = "PulseRingNative";

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "PulseRing_StartMacCatalyst")]
    partial void StartNativePulse()
    {
        StopNativePulse();

        try
        {
            if (Handler?.PlatformView is not UIView nativeView)
            {
                return;
            }

            var durationSec = Math.Max(0.3, DurationMs / 1000.0);
            var maxScale = Math.Max(1.0, MaxScale);
            var startOpacity = Math.Clamp(StartOpacity, 0.0, 1.0);

            var scaleAnim = CAKeyFrameAnimation.FromKeyPath("transform.scale");
            scaleAnim.Values = [NSNumber.FromDouble(0.94), NSNumber.FromDouble(maxScale), NSNumber.FromDouble(maxScale)];
            scaleAnim.KeyTimes = [NSNumber.FromDouble(0.0), NSNumber.FromDouble(0.75), NSNumber.FromDouble(1.0)];

            var opacityAnim = CAKeyFrameAnimation.FromKeyPath("opacity");
            opacityAnim.Values = [NSNumber.FromDouble(startOpacity), NSNumber.FromDouble(0.0), NSNumber.FromDouble(0.0)];
            opacityAnim.KeyTimes = [NSNumber.FromDouble(0.0), NSNumber.FromDouble(0.75), NSNumber.FromDouble(1.0)];

            var group = new CAAnimationGroup
            {
                Animations = [scaleAnim, opacityAnim],
                Duration = durationSec,
                RepeatCount = float.PositiveInfinity,
                TimingFunction = CAMediaTimingFunction.FromControlPoints(0.2f, 0.6f, 0.3f, 1.0f),
                RemovedOnCompletion = false,
            };
            nativeView.Layer.AddAnimation(group, PulseAnimKey);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("PulseRing.MacCatalyst.Start"), ex);
        }
    }

    partial void StopNativePulse()
    {
        if (Handler?.PlatformView is UIView nativeView)
        {
            nativeView.Layer.RemoveAnimation(PulseAnimKey);
        }
    }
}
