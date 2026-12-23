using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Reusable cross-platform pill toggle switch with a smooth animated circular thumb.
/// Uses <see cref="Border"/> + <see cref="RoundRectangle"/> instead of <see cref="BoxView"/>
/// to avoid Android corner-clipping artifacts behind the thumb. Colors bind dynamically to
/// <c>Brand</c>, <c>Hairline</c>, and <c>SwitchThumb</c> unless explicitly overridden.
/// </summary>
public class SmoothToggleSwitch : ContentView
{
    private const string TrackColorAnimName = "SmoothToggleSwitch_TrackColor";

    public static readonly BindableProperty IsOnProperty = BindableProperty.Create(
        nameof(IsOn),
        typeof(bool),
        typeof(SmoothToggleSwitch),
        false,
        BindingMode.TwoWay,
        propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty OnColorProperty = BindableProperty.Create(
        nameof(OnColor),
        typeof(Color),
        typeof(SmoothToggleSwitch),
        Colors.Transparent,
        propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty OffColorProperty = BindableProperty.Create(
        nameof(OffColor),
        typeof(Color),
        typeof(SmoothToggleSwitch),
        Colors.Transparent,
        propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty ThumbColorProperty = BindableProperty.Create(
        nameof(ThumbColor),
        typeof(Color),
        typeof(SmoothToggleSwitch),
        Colors.Transparent,
        propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty TrackWidthProperty = BindableProperty.Create(
        nameof(TrackWidth),
        typeof(double),
        typeof(SmoothToggleSwitch),
        42.0,
        propertyChanged: OnLayoutPropertyChanged);

    public static readonly BindableProperty TrackHeightProperty = BindableProperty.Create(
        nameof(TrackHeight),
        typeof(double),
        typeof(SmoothToggleSwitch),
        24.0,
        propertyChanged: OnLayoutPropertyChanged);

    public static readonly BindableProperty ThumbSizeProperty = BindableProperty.Create(
        nameof(ThumbSize),
        typeof(double),
        typeof(SmoothToggleSwitch),
        18.0,
        propertyChanged: OnLayoutPropertyChanged);

    private readonly Border _track;
    private readonly Border _thumb;
    private readonly bool _hasRendered;

    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    public Color OnColor
    {
        get => (Color)GetValue(OnColorProperty);
        set => SetValue(OnColorProperty, value);
    }

    public Color OffColor
    {
        get => (Color)GetValue(OffColorProperty);
        set => SetValue(OffColorProperty, value);
    }

    public Color ThumbColor
    {
        get => (Color)GetValue(ThumbColorProperty);
        set => SetValue(ThumbColorProperty, value);
    }

    public double TrackWidth
    {
        get => (double)GetValue(TrackWidthProperty);
        set => SetValue(TrackWidthProperty, value);
    }

    public double TrackHeight
    {
        get => (double)GetValue(TrackHeightProperty);
        set => SetValue(TrackHeightProperty, value);
    }

    public double ThumbSize
    {
        get => (double)GetValue(ThumbSizeProperty);
        set => SetValue(ThumbSizeProperty, value);
    }

    public event EventHandler<bool>? Toggled;

    /// <summary>
    /// Flips <see cref="IsOn"/> and raises <see cref="Toggled"/> — the exact path the control's
    /// own tap gesture takes, exposed so a container-level tap target (e.g. a settings row that
    /// should toggle when tapped anywhere, not only on the switch) cannot flip the visual state
    /// while silently skipping the event subscribers rely on.
    /// </summary>
    public void Toggle()
    {
        if (!IsEnabled)
        {
            return;
        }

        IsOn = !IsOn;
        Toggled?.Invoke(this, IsOn);
    }

    public SmoothToggleSwitch()
    {
        _thumb = new Border
        {
            FlowDirection = FlowDirection.LeftToRight,
            StrokeThickness = 0,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true,
        };
        AutomationProperties.SetIsInAccessibleTree(_thumb, false);

        _track = new Border
        {
            FlowDirection = FlowDirection.LeftToRight,
            StrokeThickness = 0,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = _thumb,
        };
        AutomationProperties.SetIsInAccessibleTree(_track, false);

        Content = _track;
        AutomationProperties.SetIsInAccessibleTree(this, true);

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (!IsEnabled)
            {
                return;
            }

            IPlatformApplication.Current?.Services?.GetService<IHapticService>()?.Selection();
            Toggle();
        };
        GestureRecognizers.Add(tap);

        Loaded += (_, _) => ApplyVisualState(animate: false);
        SizeChanged += (_, _) => ApplyVisualState(animate: false);

        ApplyGeometry();
        ApplyVisualState(animate: false);
        _hasRendered = true;
    }

    protected override void OnParentChanged()
    {
        base.OnParentChanged();
        ApplyVisualState(animate: false);
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (string.Equals(propertyName, IsEnabledProperty.PropertyName, StringComparison.Ordinal))
        {
            Opacity = IsEnabled ? 1.0 : 0.45;
        }
        else if (string.Equals(propertyName, FlowDirectionProperty.PropertyName, StringComparison.Ordinal)
            || string.Equals(propertyName, nameof(IVisualElementController.EffectiveFlowDirection), StringComparison.Ordinal))
        {
            ApplyVisualState(animate: false);
        }
    }

    private static void OnVisualPropertyChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var sw = (SmoothToggleSwitch)bindable;
        sw.ApplyVisualState(animate: sw._hasRendered && sw.IsLoaded && oldValue is bool && newValue is bool);
    }

    private static void OnLayoutPropertyChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var sw = (SmoothToggleSwitch)bindable;
        sw.ApplyGeometry();
        sw.ApplyVisualState(animate: false);
    }

    private void ApplyGeometry()
    {
        var padding = Math.Max(0, (TrackHeight - ThumbSize) / 2.0);
        _track.WidthRequest = TrackWidth;
        _track.HeightRequest = TrackHeight;
        _track.StrokeShape = new RoundRectangle { CornerRadius = TrackHeight / 2.0 };
        _track.Padding = new Thickness(padding);

        _thumb.WidthRequest = ThumbSize;
        _thumb.HeightRequest = ThumbSize;
        _thumb.StrokeShape = new RoundRectangle { CornerRadius = ThumbSize / 2.0 };
    }

    private void ApplyThumbColor()
    {
        if (IsSet(ThumbColorProperty))
        {
            _thumb.BackgroundColor = ThumbColor;
        }
        else
        {
            _thumb.SetDynamicResource(BackgroundColorProperty, "SwitchThumb");
        }
    }

    private void ApplyTrackColorDynamic()
    {
        if (IsOn)
        {
            if (IsSet(OnColorProperty))
            {
                _track.BackgroundColor = OnColor;
            }
            else
            {
                _track.SetDynamicResource(BackgroundColorProperty, BrandPalette.BrandKey);
            }
        }
        else
        {
            if (IsSet(OffColorProperty))
            {
                _track.BackgroundColor = OffColor;
            }
            else
            {
                _track.SetDynamicResource(BackgroundColorProperty, "Hairline");
            }
        }
    }

    private Color ResolveTrackTargetColor() => IsOn
        ? (IsSet(OnColorProperty) ? OnColor : BrandPalette.Brand)
        : (IsSet(OffColorProperty) ? OffColor : ThemeTokens.Hairline);

    private void ApplyVisualState(bool animate)
    {
        ApplyThumbColor();
        SemanticProperties.SetHint(this, IsOn ? "مفعّل" : "معطّل");

        var padding = Math.Max(0, (TrackHeight - ThumbSize) / 2.0);
        var travel = Math.Max(0, TrackWidth - ThumbSize - (padding * 2.0));
        // _track/_thumb are pinned LTR so TranslationX always moves physically in [0, travel].
        var targetX = (IsOn ^ IsRtl()) ? travel : 0;

        _thumb.CancelAnimations();
        _track.AbortAnimation(TrackColorAnimName);

        var shouldAnimate = animate && IsLoaded && !MotionPreferences.IsReducedMotionRequested;
        if (!shouldAnimate)
        {
            ApplyTrackColorDynamic();
            _thumb.TranslationX = targetX;
            return;
        }

        var startColor = _track.BackgroundColor;
        var endColor = ResolveTrackTargetColor();
        if (startColor is null || startColor.Equals(Colors.Transparent) || endColor.Equals(Colors.Transparent))
        {
            ApplyTrackColorDynamic();
        }
        else
        {
            var ticker = NonEmptyString.From(PlainString.From(TrackColorAnimName));
            var colorAnim = new Animation(
                progress => TickerGuard.Run(null, ticker, () => _track.BackgroundColor = Lerp(startColor, endColor, (float)progress)),
                0,
                1);
            colorAnim.Commit(
                _track,
                TrackColorAnimName,
                16,
                140,
                Easing.CubicOut,
                finished: (_, _) => TickerGuard.Run(null, ticker, ApplyTrackColorDynamic));
        }

        _ = _thumb.TranslateToAsync(targetX, 0, 140, Easing.CubicOut);
    }

    private static Color Lerp(Color from, Color to, float t) => new(
        from.Red + ((to.Red - from.Red) * t),
        from.Green + ((to.Green - from.Green) * t),
        from.Blue + ((to.Blue - from.Blue) * t),
        from.Alpha + ((to.Alpha - from.Alpha) * t));

    private bool IsRtl() =>
        ((IVisualElementController)this).EffectiveFlowDirection.HasFlag(EffectiveFlowDirection.RightToLeft);
}

