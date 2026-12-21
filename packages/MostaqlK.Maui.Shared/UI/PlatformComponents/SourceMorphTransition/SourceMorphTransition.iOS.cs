using CoreAnimation;
using CoreGraphics;
using Foundation;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using UIKit;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// iOS half of <see cref="SourceMorphTransition"/>:
/// <list type="bullet">
///   <item>
///     <description>
///     <b>Theme toggle (<see cref="ThemeMorphDurationMs"/>):</b> snapshots the OLD theme above the
///     target view, runs the caller's atomic mutation once, and shrinks the old surface into the
///     tap origin via a <see cref="CAShapeLayer"/> circular mask with no brand wavefront ring.
///     </description>
///   </item>
///   <item>
///     <description>
///     <b>Source morph (<see cref="SourceMorphDurationMs"/>):</b> snapshots the OLD frame beneath
///     the target view, runs the mutation once, and reveals the live view through an expanding
///     <see cref="CAShapeLayer"/> circular mask with a trailing brand wavefront ring (460 ms).
///     </description>
///   </item>
/// </list>
/// Reduced motion collapses to instant swap in <see cref="Run"/>.
/// </summary>
public static partial class SourceMorphTransition
{
    private const uint IosSourceMorphDurationMs = 460;
    private const nfloat RevealStartFactor = 0.02f;

    private static ActiveIosReveal? _activeReveal;
    private static int _revealGeneration;

    static partial void PerformReveal(
        VisualElement? origin,
        VisualElement targetRegion,
        Action applyStateChange,
        uint durationMs,
        ref bool handled)
    {
        if (MotionPreferences.IsReducedMotionRequested)
        {
            return;
        }

        if (targetRegion.Handler?.PlatformView is not UIView targetView
            || targetView.Superview is not UIView superview
            || targetView.Bounds.Width < 2
            || targetView.Bounds.Height < 2)
        {
            return;
        }

        bool isThemeToggle = durationMs == ThemeMorphDurationMs;
        uint effectiveDurationMs = durationMs == SourceMorphDurationMs ? IosSourceMorphDurationMs : durationMs;
        double durationSeconds = effectiveDurationMs / 1000.0;

        try
        {
            var bounds = targetView.Bounds;
            var renderer = new UIGraphicsImageRenderer(bounds.Size);
            var snapshotImage = renderer.CreateImage(_ => targetView.DrawViewHierarchy(bounds, afterScreenUpdates: false));

            var snapshotView = new UIImageView(snapshotImage)
            {
                Frame = targetView.Frame,
                UserInteractionEnabled = false,
                ContentMode = UIViewContentMode.ScaleToFill,
            };

            if (isThemeToggle)
            {
                superview.InsertSubviewAbove(snapshotView, targetView);
            }
            else
            {
                superview.InsertSubviewBelow(snapshotView, targetView);
            }

            var center = ResolveOriginCenter(origin, targetView);
            nfloat spreadX = (nfloat)Math.Max(center.X, bounds.Width - center.X);
            nfloat spreadY = (nfloat)Math.Max(center.Y, bounds.Height - center.Y);
            nfloat maxRadius = (nfloat)Math.Sqrt((spreadX * spreadX) + (spreadY * spreadY));
            nfloat startRadius = (nfloat)Math.Max(1.0, maxRadius * RevealStartFactor);

            using var startPath = UIBezierPath.FromArc(center, startRadius, 0f, (nfloat)(Math.PI * 2), true);
            using var endPath = UIBezierPath.FromArc(center, maxRadius, 0f, (nfloat)(Math.PI * 2), true);

            var maskLayer = new CAShapeLayer
            {
                Frame = bounds,
                Path = isThemeToggle ? startPath.CGPath : endPath.CGPath,
            };

            CAShapeLayer? ringLayer = null;
            if (!isThemeToggle)
            {
                ringLayer = new CAShapeLayer
                {
                    Frame = targetView.Frame,
                    FillColor = UIColor.Clear.CGColor,
                    StrokeColor = ToCGColor(BrandPalette.Brand),
                    LineWidth = 3f,
                    Path = endPath.CGPath,
                    Opacity = 0f,
                };
                superview.Layer.AddSublayer(ringLayer);
            }

            handled = true;
            _running = true;
            int generation = ++_revealGeneration;

            var maskedView = isThemeToggle ? (UIView)snapshotView : targetView;
            var state = new ActiveIosReveal(generation, maskedView, snapshotView, maskLayer, ringLayer);
            _activeReveal = state;

            maskedView.Layer.Mask = maskLayer;
            applyStateChange();

            var timing = CAMediaTimingFunction.FromControlPoints(0.42f, 0f, 0.58f, 1f);

            CATransaction.Begin();
            CATransaction.AnimationDuration = durationSeconds;
            CATransaction.AnimationTimingFunction = timing;
            CATransaction.CompletionBlock = () =>
            {
                if (state.Generation == _revealGeneration)
                {
                    FinishReveal(state);
                }
            };

            var maskAnim = CABasicAnimation.FromKeyPath("path");
            maskAnim.SetFrom(isThemeToggle ? endPath.CGPath : startPath.CGPath);
            maskAnim.SetTo(isThemeToggle ? startPath.CGPath : endPath.CGPath);
            maskAnim.Duration = durationSeconds;
            maskAnim.TimingFunction = timing;
            maskLayer.AddAnimation(maskAnim, "mostaqlk.morph.mask");

            if (ringLayer is not null)
            {
                var ringPathAnim = CABasicAnimation.FromKeyPath("path");
                ringPathAnim.SetFrom(startPath.CGPath);
                ringPathAnim.SetTo(endPath.CGPath);
                ringPathAnim.Duration = durationSeconds;
                ringPathAnim.TimingFunction = timing;
                ringLayer.AddAnimation(ringPathAnim, "mostaqlk.morph.ringPath");

                var ringFadeAnim = CAKeyFrameAnimation.FromKeyPath("opacity");
                ringFadeAnim.Values = [NSNumber.FromFloat(1f), NSNumber.FromFloat(1f), NSNumber.FromFloat(0f)];
                ringFadeAnim.KeyTimes = [NSNumber.FromDouble(0), NSNumber.FromDouble(0.75), NSNumber.FromDouble(1)];
                ringFadeAnim.Duration = durationSeconds;
                ringFadeAnim.TimingFunction = timing;
                ringLayer.AddAnimation(ringFadeAnim, "mostaqlk.morph.ringFade");
            }

            CATransaction.Commit();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("Morph.iOS.Reveal"), ex);
            if (!handled)
            {
                return;
            }

            FastFinishCore();
        }
    }

    static partial void FastFinishCore()
    {
        var active = _activeReveal;
        _activeReveal = null;
        _revealGeneration++;

        if (active is null)
        {
            CompleteReveal();
            return;
        }

        FinishReveal(active);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SourceMorphTransition.iOS_FinishReveal")]
    private static void FinishReveal(ActiveIosReveal state)
    {
        if (state.Finished)
        {
            return;
        }

        state.Finished = true;

        try
        {
            state.MaskLayer.RemoveAllAnimations();
            state.RingLayer?.RemoveAllAnimations();

            if (ReferenceEquals(state.MaskedView.Layer.Mask, state.MaskLayer))
            {
                state.MaskedView.Layer.Mask = null;
            }

            state.RingLayer?.RemoveFromSuperLayer();
            state.SnapshotView.RemoveFromSuperview();

            state.RingLayer?.Dispose();
            state.MaskLayer.Dispose();
            state.SnapshotView.Dispose();
        }
        catch (Exception ex)
        {
            _ = ex;
        }
        finally
        {
            if (ReferenceEquals(_activeReveal, state))
            {
                _activeReveal = null;
            }

            CompleteReveal();
        }
    }

    private static CGPoint ResolveOriginCenter(VisualElement? origin, UIView targetView)
    {
        var bounds = targetView.Bounds;
        if (origin?.Handler?.PlatformView is not UIView originView || originView.Superview is null)
        {
            return new CGPoint(bounds.GetMidX(), bounds.GetMidY());
        }

        var point = originView.ConvertPointToView(
            new CGPoint(originView.Bounds.GetMidX(), originView.Bounds.GetMidY()),
            targetView);
        return new CGPoint(
            Math.Clamp(point.X, 0, bounds.Width),
            Math.Clamp(point.Y, 0, bounds.Height));
    }

    private static CGColor ToCGColor(Color color) =>
        new((nfloat)color.Red, (nfloat)color.Green, (nfloat)color.Blue, (nfloat)color.Alpha);

    private sealed class ActiveIosReveal(
        int generation,
        UIView maskedView,
        UIImageView snapshotView,
        CAShapeLayer maskLayer,
        CAShapeLayer? ringLayer)
    {
        public int Generation { get; } = generation;
        public UIView MaskedView { get; } = maskedView;
        public UIImageView SnapshotView { get; } = snapshotView;
        public CAShapeLayer MaskLayer { get; } = maskLayer;
        public CAShapeLayer? RingLayer { get; } = ringLayer;
        public bool Finished { get; set; }
    }
}
