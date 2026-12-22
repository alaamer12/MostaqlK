using System.Windows.Input;
using MostaqlK.UI.PlatformComponents;

namespace MostaqlK.UI.DesignSystem;

/// <summary>
/// A shared behavior that adds standard pressing and (on platforms with a pointer/mouse)
/// hovering effects to any View:
/// 1. Scaling (0.98) and Opacity (0.8) change on press/touch-down — this part is genuinely
///    cross-platform (<see cref="PointerGestureRecognizer.PointerPressed"/>/<c>PointerReleased</c>
///    fire for touch input too) and gives touch platforms their native "press" feedback.
/// 2. Hover background highlight and pointer cursor — a desktop/mouse-only concept with no touch
///    equivalent (there is no "hover" without a pointer that can move without touching). This half
///    is implemented per-platform: see <c>PressableEffect.Windows.cs</c> (hover highlight,
///    cross-hover coordination, cursor) and <c>PressableEffect.Android.cs</c> (explicitly
///    a no-op — touch's "native feel" is the shared press/scale feedback above, not a stand-in
///    hover). This mirrors the "native feel per platform, not one platform's design with parts
///    stripped out" rule in cross-platform-ui-conventions.md.
/// Honours <see cref="MotionPreferences"/> for scaling animations.
/// </summary>
public partial class PressableEffect : Behavior<View>
{
    public static readonly BindableProperty HoverColorProperty =
        BindableProperty.Create(nameof(HoverColor), typeof(Color), typeof(PressableEffect), null);

    public Color? HoverColor
    {
        get => (Color?)GetValue(HoverColorProperty);
        set => SetValue(HoverColorProperty, value);
    }

    public static readonly BindableProperty ApplyHoverHighlightProperty =
        BindableProperty.Create(nameof(ApplyHoverHighlight), typeof(bool), typeof(PressableEffect), true);

    /// <summary>Only meaningful on platforms with a hover concept (Windows); ignored on touch platforms.</summary>
    public bool ApplyHoverHighlight
    {
        get => (bool)GetValue(ApplyHoverHighlightProperty);
        set => SetValue(ApplyHoverHighlightProperty, value);
    }

    public static readonly BindableProperty PressedScaleProperty =
        BindableProperty.Create(nameof(PressedScale), typeof(double), typeof(PressableEffect), 0.98);

    public double PressedScale
    {
        get => (double)GetValue(PressedScaleProperty);
        set => SetValue(PressedScaleProperty, value);
    }

    public static readonly BindableProperty PressedOpacityProperty =
        BindableProperty.Create(nameof(PressedOpacity), typeof(double), typeof(PressableEffect), 0.8);

    public double PressedOpacity
    {
        get => (double)GetValue(PressedOpacityProperty);
        set => SetValue(PressedOpacityProperty, value);
    }

    public static readonly BindableProperty IsBorderlessProperty =
        BindableProperty.Create(nameof(IsBorderless), typeof(bool), typeof(PressableEffect), false);

    /// <summary>When <c>true</c>, Android resolves <c>SelectableItemBackgroundBorderless</c> for circular icon-only ripples.</summary>
    public bool IsBorderless
    {
        get => (bool)GetValue(IsBorderlessProperty);
        set => SetValue(IsBorderlessProperty, value);
    }

    private View? _associatedView;
    private PointerGestureRecognizer? _pointerRecognizer;
    private TapGestureRecognizer? _tapRecognizer;

    protected override void OnAttachedTo(View bindable)
    {
        base.OnAttachedTo(bindable);
        _associatedView = bindable;

        _pointerRecognizer = new PointerGestureRecognizer();
        _pointerRecognizer.PointerEntered += OnPointerEntered;
        _pointerRecognizer.PointerExited += OnPointerExited;
        _pointerRecognizer.PointerPressed += OnPointerPressed;
        _pointerRecognizer.PointerReleased += OnPointerReleased;

        bindable.GestureRecognizers.Add(_pointerRecognizer);

        _tapRecognizer = new TapGestureRecognizer();
        _tapRecognizer.Tapped += OnTapReset;
        bindable.GestureRecognizers.Add(_tapRecognizer);

        bindable.HandlerChanged += OnHandlerChanged;
        if (bindable.Handler != null)
        {
            OnHandlerAttachedForPlatform();
        }
    }

    protected override void OnDetachingFrom(View bindable)
    {
        base.OnDetachingFrom(bindable);
#pragma warning disable S3251 // No-op on platforms without detach cleanup (see declaration pragma).
        OnHandlerDetachingForPlatform();
#pragma warning restore S3251

        if (_pointerRecognizer != null)
        {
            _pointerRecognizer.PointerEntered -= OnPointerEntered;
            _pointerRecognizer.PointerExited -= OnPointerExited;
            _pointerRecognizer.PointerPressed -= OnPointerPressed;
            _pointerRecognizer.PointerReleased -= OnPointerReleased;
            bindable.GestureRecognizers.Remove(_pointerRecognizer);
            _pointerRecognizer = null;
        }
        if (_tapRecognizer != null)
        {
            _tapRecognizer.Tapped -= OnTapReset;
            bindable.GestureRecognizers.Remove(_tapRecognizer);
            _tapRecognizer = null;
        }
        bindable.HandlerChanged -= OnHandlerChanged;
        _associatedView = null;
    }

    private void OnTapReset(object? sender, TappedEventArgs e) => ResetPressEffect();

    private void OnHandlerChanged(object? sender, EventArgs e)
    {
#pragma warning disable S3251 // No-op on platforms without detach cleanup (see declaration pragma).
        OnHandlerDetachingForPlatform();
#pragma warning restore S3251
        if (_associatedView?.Handler != null)
        {
            OnHandlerAttachedForPlatform();
        }
    }

    /// <summary>Platform-neutral seam for the hover half of this behavior (Windows: highlight +
    /// cursor + cross-hover coordination; Android: native RippleDrawable; iOS: no-op).</summary>
    partial void OnHandlerAttachedForPlatform();
#pragma warning disable S3251 // Deliberate no-op on platforms without detach cleanup.
    partial void OnHandlerDetachingForPlatform();
#pragma warning restore S3251
#pragma warning disable S3251 // Deliberate no-op on platforms without hover/pointer-cursor support.
    partial void HandlePointerEntered();
    partial void HandlePointerExited();
    partial void ApplyPlatformCursor();
#pragma warning restore S3251

    /// <summary>Platform-neutral seam for touch-down feedback shared by the mobile OS family
    /// (Android + iOS export the same <c>_PressableEffect.Mobile.cs</c> haptic tick; Windows has
    /// no implementation since haptics on every mouse click would feel wrong for a desktop app).</summary>
#pragma warning disable S3251 // Deliberate no-op on platforms without haptics; the mobile partial supplies the real implementation.
    partial void HandleMobilePressStarted();
    partial void HandleMobilePressEnded();
    partial void ApplyPlatformPressAnimation(ref bool handled);
    partial void ResetPlatformPressAnimation(ref bool handled);
#pragma warning restore S3251

    private void OnPointerEntered(object? sender, PointerEventArgs e)
    {
        if (_associatedView == null) return;
#pragma warning disable S3251 // Same deliberate no-op partial as the declaration above.
        HandlePointerEntered();
#pragma warning restore S3251
    }

    private void OnPointerExited(object? sender, PointerEventArgs e)
    {
        if (_associatedView == null) return;
#pragma warning disable S3251 // Same deliberate no-op partial as the declaration above.
        HandlePointerExited();
#pragma warning restore S3251
        ResetPressEffect();
    }

    private void OnPointerPressed(object? sender, PointerEventArgs e)
    {
        if (_associatedView == null) return;

#pragma warning disable S3251 // Same deliberate no-op partial as the declaration above.
        HandleMobilePressStarted();

        bool handledByPlatform = false;
        ApplyPlatformPressAnimation(ref handledByPlatform);
#pragma warning restore S3251

        if (handledByPlatform)
        {
            return;
        }

#pragma warning disable VSTHRD110, MA0134 // Pointer feedback animations are deliberately fire-and-forget; they are replaced, never awaited.
        uint duration = !MotionPreferences.IsReducedMotionRequested ? 80u : 0u;
        _ = _associatedView.ScaleToAsync(PressedScale, duration, Easing.CubicOut);
        _ = _associatedView.FadeToAsync(PressedOpacity, duration, Easing.CubicOut);
#pragma warning restore VSTHRD110, MA0134
    }

    private void OnPointerReleased(object? sender, PointerEventArgs e)
    {
        ResetPressEffect();
    }

    private void ResetPressEffect()
    {
        if (_associatedView == null) return;

#pragma warning disable S3251 // Deliberate no-op on platforms without dedicated press reset hooks.
        HandleMobilePressEnded();

        bool handledByPlatform = false;
        ResetPlatformPressAnimation(ref handledByPlatform);
#pragma warning restore S3251

        if (handledByPlatform)
        {
            return;
        }

#pragma warning disable VSTHRD110, MA0134 // Reset animations are deliberately fire-and-forget for the same reason.
        uint duration = !MotionPreferences.IsReducedMotionRequested ? 150u : 0u;
        _ = _associatedView.ScaleToAsync(1.0, duration, Easing.CubicIn);
        _ = _associatedView.FadeToAsync(1.0, duration, Easing.CubicIn);
#pragma warning restore VSTHRD110, MA0134
    }
}
