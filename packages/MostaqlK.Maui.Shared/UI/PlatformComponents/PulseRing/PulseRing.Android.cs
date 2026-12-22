using Android.Animation;
using Android.Views;
using Android.Views.Animations;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using AView = Android.Views.View;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Android half of <see cref="PulseRing"/>: native infinite <see cref="ObjectAnimator"/>
/// driving <c>scaleX</c>, <c>scaleY</c>, and <c>alpha</c> keyframes on the RenderThread
/// (zero UI timer), matching the <c>home.html</c> <c>@keyframes power-ring</c> timing.
/// </summary>
public partial class PulseRing
{
    private ObjectAnimator? _animator;
    private AView? _attachedView;
    private EventHandler<AView.LayoutChangeEventArgs>? _layoutChangeHandler;

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "PulseRing_StartAndroid")]
    partial void StartNativePulse()
    {
        StopNativePulse();

        try
        {
            if (Handler?.PlatformView is not AView nativeView)
            {
                return;
            }

            _attachedView = nativeView;

            if (nativeView.Parent is ViewGroup parentGroup)
            {
                parentGroup.SetClipChildren(false);
                parentGroup.SetClipToPadding(false);
            }

            _layoutChangeHandler = (_, _) =>
            {
                if (_attachedView is not AView view || view.Width <= 0 || view.Height <= 0)
                {
                    return;
                }

                view.PivotX = view.Width / 2f;
                view.PivotY = view.Height / 2f;

                if (_animator is null && IsActive && _isLoaded && !MotionPreferences.IsReducedMotionRequested)
                {
                    BeginKeyframeAnimator(view);
                }
            };
            nativeView.LayoutChange += _layoutChangeHandler;

            if (nativeView.Width > 0 && nativeView.Height > 0)
            {
                nativeView.PivotX = nativeView.Width / 2f;
                nativeView.PivotY = nativeView.Height / 2f;
                BeginKeyframeAnimator(nativeView);
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("PulseRing.Android.Start"), ex);
        }
    }

    private void BeginKeyframeAnimator(AView nativeView)
    {
        var maxScale = (float)Math.Max(1.0, MaxScale);
        var startAlpha = (float)Math.Clamp(StartOpacity, 0.0, 1.0);
        var duration = Math.Max(300L, DurationMs);

        var scaleFrames = new[]
        {
            Keyframe.OfFloat(0f, 0.94f),
            Keyframe.OfFloat(0.75f, maxScale),
            Keyframe.OfFloat(1f, maxScale),
        }.OfType<Keyframe>().ToArray();
        var alphaFrames = new[]
        {
            Keyframe.OfFloat(0f, startAlpha),
            Keyframe.OfFloat(0.75f, 0f),
            Keyframe.OfFloat(1f, 0f),
        }.OfType<Keyframe>().ToArray();

        var scaleXHolder = PropertyValuesHolder.OfKeyframe("scaleX", scaleFrames);
        var scaleYHolder = PropertyValuesHolder.OfKeyframe("scaleY", scaleFrames);
        var alphaHolder = PropertyValuesHolder.OfKeyframe("alpha", alphaFrames);
        if (scaleXHolder is null || scaleYHolder is null || alphaHolder is null)
        {
            return;
        }

        var animator = ObjectAnimator.OfPropertyValuesHolder(nativeView, scaleXHolder, scaleYHolder, alphaHolder);
        if (animator is null)
        {
            return;
        }

        animator.SetDuration(duration);
        animator.RepeatCount = ValueAnimator.Infinite;
        animator.SetInterpolator(new PathInterpolator(0.2f, 0.6f, 0.3f, 1f));
        animator.Start();
        _animator = animator;
    }

    partial void StopNativePulse()
    {
        if (_attachedView is { } view)
        {
            if (_layoutChangeHandler is { } handler)
            {
                view.LayoutChange -= handler;
            }

            view.ScaleX = 1f;
            view.ScaleY = 1f;
            view.Alpha = 0f;
            _attachedView = null;
        }

        _layoutChangeHandler = null;

        if (_animator is { } animator)
        {
            _animator = null;
            animator.Cancel();
            animator.Dispose();
        }
    }
}
