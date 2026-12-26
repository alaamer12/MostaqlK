using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using AColor = Android.Graphics.Color;
using APaint = Android.Graphics.Paint;
using APath = Android.Graphics.Path;
using AView = Android.Views.View;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Android half of <see cref="SourceMorphTransition"/>: mounts a single hardware-accelerated
/// <see cref="MorphOverlayView"/> over the top-level window <c>DecorView</c> so MAUI Shell
/// layout/RTL containers never clip or offset the transition.
/// <list type="bullet">
///   <item>
///     <description>
///     <b>Theme toggle (<see cref="ThemeMorphDurationMs"/>):</b> shrinks the frozen OLD theme
///     snapshot into a circle at the exact physical button origin with no platform brand ring.
///     </description>
///   </item>
///   <item>
///     <description>
///     <b>Source morph (<see cref="SourceMorphDurationMs"/>):</b> punches an expanding circular
///     hole out of the OLD snapshot to reveal the live NEW platform underneath while drawing the
///     NEW platform's glowing wavefront ring along the edge (460 ms).
///     </description>
///   </item>
/// </list>
/// Reduced motion collapses to instant swap in <see cref="Run"/>.
/// </summary>
public static partial class SourceMorphTransition
{
    private const uint AndroidSourceMorphDurationMs = 460;
    private const float RevealStartFactor = 0.02f;
    private const int MaxSnapshotPixels = 4096 * 4096;

    private static ActiveAndroidReveal? _activeReveal;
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

        if (targetRegion.Handler?.PlatformView is not AView targetView
            || !targetView.IsAttachedToWindow
            || targetView.Context is null
            || targetView.Width < 2
            || targetView.Height < 2)
        {
            return;
        }

        var hostGroup = (targetView.Context as Android.App.Activity)?.Window?.DecorView as ViewGroup
            ?? targetView.RootView as ViewGroup
            ?? targetView.Parent as ViewGroup;
        if (hostGroup is null)
        {
            return;
        }

        long pixelCount = (long)targetView.Width * targetView.Height;
        if (pixelCount > MaxSnapshotPixels)
        {
            return;
        }

        bool isThemeToggle = durationMs == ThemeMorphDurationMs;
        uint effectiveDuration = durationMs == SourceMorphDurationMs ? AndroidSourceMorphDurationMs : durationMs;

        try
        {
            var snapshot = Bitmap.CreateBitmap(targetView.Width, targetView.Height, Bitmap.Config.Argb8888!);
            using (var canvas = new Canvas(snapshot))
            {
                targetView.Draw(canvas);
            }

            var (cx, cy) = ResolveOriginCenter(origin, targetView);
            float spreadX = Math.Max(cx, targetView.Width - cx);
            float spreadY = Math.Max(cy, targetView.Height - cy);
            float maxRadius = MathF.Sqrt((spreadX * spreadX) + (spreadY * spreadY));
            if (maxRadius < 2f)
            {
                snapshot.Recycle();
                snapshot.Dispose();
                return;
            }

            float startRadius = Math.Max(1f, maxRadius * RevealStartFactor);
            int[] targetLoc = new int[2];
            targetView.GetLocationInWindow(targetLoc);

            float density = targetView.Resources?.DisplayMetrics?.Density ?? 1f;
            var overlayView = new MorphOverlayView(
                targetView.Context,
                snapshot,
                cx,
                cy,
                startRadius,
                maxRadius,
                density,
                isThemeToggle);

            if (hostGroup is FrameLayout)
            {
                hostGroup.AddView(
                    overlayView,
                    new FrameLayout.LayoutParams(targetView.Width, targetView.Height, GravityFlags.Left | GravityFlags.Top)
                    {
                        LeftMargin = targetLoc[0],
                        TopMargin = targetLoc[1],
                    });
            }
            else
            {
                overlayView.LayoutParameters = new ViewGroup.LayoutParams(targetView.Width, targetView.Height);
                overlayView.SetX(targetLoc[0]);
                overlayView.SetY(targetLoc[1]);
                hostGroup.AddView(overlayView);
            }

            handled = true;
            _running = true;
            int generation = ++_revealGeneration;

            applyStateChange();

            // Read the brand color AFTER applyStateChange so the ring uses the NEW platform's color.
            if (!isThemeToggle)
            {
                overlayView.SetBrandRingColor(ToAndroidColor(BrandPalette.Brand));
            }

            var animator = ValueAnimator.OfFloat(0f, 1f);
            if (animator is null)
            {
                RemoveOverlay(hostGroup, overlayView, snapshot);
                CompleteReveal();
                return;
            }

            animator.SetDuration(effectiveDuration);
            animator.SetInterpolator(new AccelerateDecelerateInterpolator());

            var state = new ActiveAndroidReveal(
                generation,
                hostGroup,
                overlayView,
                snapshot,
                animator);
            _activeReveal = state;

            animator.Update += (_, e) =>
            {
                if (!state.Finished && state.Generation == _revealGeneration && e.Animation?.AnimatedValue is not null)
                {
                    overlayView.SetProgress((float)e.Animation.AnimatedValue);
                }
            };
            animator.AddListener(new RevealEndListener(state));
            animator.Start();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("Morph.Android.Reveal"), ex);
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

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SourceMorphTransition.Android_FinishReveal")]
    private static void FinishReveal(ActiveAndroidReveal state)
    {
        if (state.Finished)
        {
            return;
        }

        state.Finished = true;

        try
        {
            state.Animator.RemoveAllUpdateListeners();
            state.Animator.RemoveAllListeners();
            state.Animator.Cancel();
            state.Animator.Dispose();
        }
        catch (Exception ex)
        {
            _ = ex; // Animator may already be released on window detach.
        }

        RemoveOverlay(state.HostGroup, state.OverlayView, state.Snapshot);

        if (ReferenceEquals(_activeReveal, state))
        {
            _activeReveal = null;
        }

        CompleteReveal();
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SourceMorphTransition.Android_RemoveOverlay")]
    private static void RemoveOverlay(ViewGroup hostGroup, MorphOverlayView overlayView, Bitmap snapshot)
    {
        try
        {
            hostGroup.RemoveView(overlayView);
            overlayView.Dispose();
        }
        catch (Exception ex)
        {
            _ = ex;
        }
        finally
        {
            try
            {
                if (!snapshot.IsRecycled)
                {
                    snapshot.Recycle();
                }

                snapshot.Dispose();
            }
            catch (Exception ex)
            {
                _ = ex;
            }
        }
    }

    private static (float Cx, float Cy) ResolveOriginCenter(VisualElement? origin, AView targetView)
    {
        float cx = targetView.Width / 2f;
        float cy = targetView.Height / 2f;

        if (origin?.Handler?.PlatformView is not AView originView || !originView.IsAttachedToWindow)
        {
            return (cx, cy);
        }

        int[] originLoc = new int[2];
        int[] targetLoc = new int[2];
        originView.GetLocationInWindow(originLoc);
        targetView.GetLocationInWindow(targetLoc);

        if (originLoc[0] == 0 && originLoc[1] == 0 && targetLoc[0] == 0 && targetLoc[1] == 0)
        {
            originView.GetLocationOnScreen(originLoc);
            targetView.GetLocationOnScreen(targetLoc);
        }

        float relX = (originLoc[0] - targetLoc[0]) + (originView.Width / 2f);
        float relY = (originLoc[1] - targetLoc[1]) + (originView.Height / 2f);
        return (Math.Clamp(relX, 0f, targetView.Width), Math.Clamp(relY, 0f, targetView.Height));
    }

    private static AColor ToAndroidColor(Microsoft.Maui.Graphics.Color color) => new(
        (byte)Math.Clamp((int)MathF.Round(color.Red * 255f), 0, 255),
        (byte)Math.Clamp((int)MathF.Round(color.Green * 255f), 0, 255),
        (byte)Math.Clamp((int)MathF.Round(color.Blue * 255f), 0, 255),
        (byte)Math.Clamp((int)MathF.Round(color.Alpha * 255f), 0, 255));

    private sealed class MorphOverlayView : AView
    {
        private readonly Bitmap _snapshot;
        private readonly float _cx;
        private readonly float _cy;
        private readonly float _startRadius;
        private readonly float _maxRadius;
        private readonly float _density;
        private readonly bool _isThemeToggle;
        private readonly APath _clipPath = new();
        private APaint? _ringPaint;
        private APaint? _glowPaint;
        private float _progress;

        public MorphOverlayView(
            Context context,
            Bitmap snapshot,
            float cx,
            float cy,
            float startRadius,
            float maxRadius,
            float density,
            bool isThemeToggle)
            : base(context)
        {
            _snapshot = snapshot;
            _cx = cx;
            _cy = cy;
            _startRadius = startRadius;
            _maxRadius = maxRadius;
            _density = density;
            _isThemeToggle = isThemeToggle;

            Clickable = false;
            Focusable = false;
            ImportantForAccessibility = ImportantForAccessibility.No;
        }

        public void SetBrandRingColor(AColor color)
        {
            _ringPaint = new APaint(PaintFlags.AntiAlias)
            {
                Color = color,
                StrokeWidth = 3f * _density,
            };
            _ringPaint.SetStyle(APaint.Style.Stroke);

            _glowPaint = new APaint(PaintFlags.AntiAlias)
            {
                Color = color,
                StrokeWidth = 10f * _density,
            };
            _glowPaint.SetStyle(APaint.Style.Stroke);
        }

        public void SetProgress(float progress)
        {
            _progress = Math.Clamp(progress, 0f, 1f);
            Invalidate();
        }

        protected override void OnDraw(Canvas canvas)
        {
            if (_snapshot.IsRecycled)
            {
                return;
            }

            if (_isThemeToggle)
            {
                float themeRadius = _startRadius + ((_maxRadius - _startRadius) * _progress);
                canvas.Save();
                _clipPath.Reset();
                _clipPath.AddCircle(_cx, _cy, themeRadius, APath.Direction.Cw!);
                if (OperatingSystem.IsAndroidVersionAtLeast(26))
                {
                    canvas.ClipOutPath(_clipPath);
                }

                canvas.DrawBitmap(_snapshot, 0f, 0f, null);
                canvas.Restore();
                return;
            }

            float expandRadius = _startRadius + ((_maxRadius - _startRadius) * _progress);
            canvas.Save();
            _clipPath.Reset();
            _clipPath.AddCircle(_cx, _cy, expandRadius, APath.Direction.Cw!);
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                canvas.ClipOutPath(_clipPath);
            }

            canvas.DrawBitmap(_snapshot, 0f, 0f, null);
            canvas.Restore();

            float ringAlpha = _progress <= 0.75f
                ? 1f
                : Math.Clamp(1f - ((_progress - 0.75f) / 0.25f), 0f, 1f);
            if (ringAlpha > 0.01f && _ringPaint is not null && _glowPaint is not null)
            {
                _glowPaint.Alpha = (int)(ringAlpha * 115f);
                _ringPaint.Alpha = (int)(ringAlpha * 255f);
                canvas.DrawCircle(_cx, _cy, expandRadius, _glowPaint);
                canvas.DrawCircle(_cx, _cy, expandRadius, _ringPaint);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _clipPath.Dispose();
                _ringPaint?.Dispose();
                _ringPaint = null;
                _glowPaint?.Dispose();
                _glowPaint = null;
            }

            base.Dispose(disposing);
        }
    }

    private sealed class ActiveAndroidReveal(
        int generation,
        ViewGroup hostGroup,
        MorphOverlayView overlayView,
        Bitmap snapshot,
        ValueAnimator animator)
    {
        public int Generation { get; } = generation;
        public ViewGroup HostGroup { get; } = hostGroup;
        public MorphOverlayView OverlayView { get; } = overlayView;
        public Bitmap Snapshot { get; } = snapshot;
        public ValueAnimator Animator { get; } = animator;
        public bool Finished { get; set; }
    }

    private sealed class RevealEndListener(ActiveAndroidReveal state) : AnimatorListenerAdapter
    {
        public override void OnAnimationEnd(Animator? animation)
        {
            if (state.Generation == _revealGeneration)
            {
                FinishReveal(state);
            }
        }

        public override void OnAnimationCancel(Animator? animation)
        {
            if (state.Generation == _revealGeneration)
            {
                FinishReveal(state);
            }
        }
    }
}
