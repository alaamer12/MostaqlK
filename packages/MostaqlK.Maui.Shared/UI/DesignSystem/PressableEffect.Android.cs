using Android.Graphics.Drawables;
using Android.Util;
using Android.Views;
using AndroidX.Core.Content;
using AButton = Android.Widget.Button;
using AView = Android.Views.View;

namespace MostaqlK.UI.DesignSystem;

/// <summary>
/// Android half of <see cref="PressableEffect"/>: attaches a native Material
/// <see cref="RippleDrawable"/> (<c>Android.Resource.Attribute.SelectableItemBackground</c>)
/// as the view's <see cref="AView.Foreground"/> (API 23+) with touch-hotspot tracking and
/// clean detach restoration, plus the shared mobile-family haptic tick from
/// <c>_PressableEffect.Mobile.cs</c>.
/// </summary>
/// <remarks>
/// Never calls <c>SetLayerType(LayerType.Hardware, null)</c>. Touch events always pass
/// <c>e.Handled = false</c> so MAUI <see cref="TapGestureRecognizer"/>,
/// <see cref="PointerGestureRecognizer"/>, and parent <see cref="ScrollView"/> interception
/// continue operating normally. Native <see cref="AButton"/> controls already render their own
/// Material ripple background, so their <c>Foreground</c> is left untouched.
/// </remarks>
public partial class PressableEffect
{
    private WeakReference<AView>? _attachedPlatformView;
    private RippleDrawable? _rippleDrawable;
    private Drawable? _originalForeground;
    private bool _originalClickable;
    private bool _rippleAttached;

    partial void HandleMobilePressStarted() => ApplyMobilePressFeedback();

    partial void HandleMobilePressEnded()
    {
        if (_attachedPlatformView is not null && _attachedPlatformView.TryGetTarget(out var view))
        {
            view.Pressed = false;
        }
    }

    partial void OnHandlerAttachedForPlatform()
    {
        DetachAndroidRipple();

        if (_associatedView?.Handler?.PlatformView is not AView platformView)
        {
            return;
        }

        // Native buttons already carry a Material ripple background; avoid double-rippling.
        if (platformView is AButton)
        {
            return;
        }

        if (!OperatingSystem.IsAndroidVersionAtLeast(23) || platformView.Context?.Theme is null)
        {
            return;
        }

        try
        {
            using var typedValue = new TypedValue();
            var rippleAttr = IsBorderless
                ? Android.Resource.Attribute.SelectableItemBackgroundBorderless
                : Android.Resource.Attribute.SelectableItemBackground;
            if (!platformView.Context.Theme.ResolveAttribute(
                    rippleAttr,
                    typedValue,
                    true) || typedValue.ResourceId == 0)
            {
                return;
            }

            var drawable = ContextCompat.GetDrawable(platformView.Context, typedValue.ResourceId)?.Mutate();
            if (drawable is not RippleDrawable ripple)
            {
                return;
            }

            _originalForeground = platformView.Foreground;
            _originalClickable = platformView.Clickable;
            _rippleDrawable = ripple;
            _attachedPlatformView = new WeakReference<AView>(platformView);
            _rippleAttached = true;

            if (!IsBorderless && OperatingSystem.IsAndroidVersionAtLeast(21))
            {
                platformView.ClipToOutline = true;
            }

            platformView.Foreground = ripple;
            platformView.Clickable = true;
            platformView.Touch += OnPlatformTouch;
        }
        catch (Exception ex)
        {
            _ = ex; // Ripple attachment is decorative; never break view creation on OEM quirks.
            DetachAndroidRipple();
        }
    }

    partial void OnHandlerDetachingForPlatform() => DetachAndroidRipple();

    private void OnPlatformTouch(object? sender, AView.TouchEventArgs e)
    {
        if (sender is not AView view || e.Event is not { } motionEvent)
        {
            e.Handled = false;
            return;
        }

        switch (motionEvent.ActionMasked)
        {
            case MotionEventActions.Down:
                _rippleDrawable?.SetHotspot(motionEvent.GetX(), motionEvent.GetY());
                view.Pressed = true;
                break;

            case MotionEventActions.Move:
                _rippleDrawable?.SetHotspot(motionEvent.GetX(), motionEvent.GetY());
                break;

            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                view.Pressed = false;
                break;
        }

        // Never consume the event so TapGestureRecognizer and ScrollView interception keep working.
        e.Handled = false;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "PressableEffect.Android_DetachAndroidRipple")]
    private void DetachAndroidRipple()
    {
        if (!_rippleAttached)
        {
            return;
        }

        _rippleAttached = false;

        try
        {
            if (_attachedPlatformView is not null && _attachedPlatformView.TryGetTarget(out var view))
            {
                view.Touch -= OnPlatformTouch;
                view.Pressed = false;

                if (OperatingSystem.IsAndroidVersionAtLeast(23) && ReferenceEquals(view.Foreground, _rippleDrawable))
                {
                    view.Foreground = _originalForeground;
                }

                view.Clickable = _originalClickable;
            }
        }
        catch (Exception ex)
        {
            _ = ex; // Native view may already be disposed during page teardown.
        }
        finally
        {
            _attachedPlatformView = null;
            _rippleDrawable = null;
            _originalForeground = null;
            _originalClickable = false;
        }
    }
}
