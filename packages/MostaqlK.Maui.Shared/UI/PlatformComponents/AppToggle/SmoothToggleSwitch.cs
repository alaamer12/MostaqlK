using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Reusable cross-platform pill toggle switch with a smooth animated circular thumb.
/// Uses <see cref="Border"/> + <see cref="RoundRectangle"/> instead of <see cref="BoxView"/>
/// to avoid Android corner-clipping artifacts behind the thumb.
/// </summary>
public class SmoothToggleSwitch : ContentView
{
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
        Color.FromArgb("#1A73B8"),
        propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty OffColorProperty = BindableProperty.Create(
        nameof(OffColor),
        typeof(Color),
        typeof(SmoothToggleSwitch),
        Color.FromArgb("#CBD5E1"),
        propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty ThumbColorProperty = BindableProperty.Create(
        nameof(ThumbColor),
        typeof(Color),
        typeof(SmoothToggleSwitch),
        Colors.White,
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
    private bool _hasRendered;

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

    public SmoothToggleSwitch()
    {
        _thumb = new Border
        {
            StrokeThickness = 0,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true,
        };

        _track = new Border
        {
            StrokeThickness = 0,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = _thumb,
        };

        Content = _track;

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (!IsEnabled)
            {
                return;
            }

            IsOn = !IsOn;
            Toggled?.Invoke(this, IsOn);
        };
        GestureRecognizers.Add(tap);

        ApplyGeometry();
        ApplyVisualState(animate: false);
        _hasRendered = true;
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == IsEnabledProperty.PropertyName)
        {
            Opacity = IsEnabled ? 1.0 : 0.45;
        }
        else if (propertyName == FlowDirectionProperty.PropertyName)
        {
            ApplyVisualState(animate: false);
        }
    }

    private static void OnVisualPropertyChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var sw = (SmoothToggleSwitch)bindable;
        sw.ApplyVisualState(animate: sw._hasRendered && oldValue is bool && newValue is bool);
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

    private void ApplyVisualState(bool animate)
    {
        _track.BackgroundColor = IsOn ? OnColor : OffColor;
        _thumb.BackgroundColor = ThumbColor;

        var padding = Math.Max(0, (TrackHeight - ThumbSize) / 2.0);
        var travel = Math.Max(0, TrackWidth - ThumbSize - (padding * 2.0));
        var targetX = IsOn ? (IsRtl() ? -travel : travel) : 0;

        _thumb.CancelAnimations();
        if (!animate)
        {
            _thumb.TranslationX = targetX;
            return;
        }

        _ = _thumb.TranslateToAsync(targetX, 0, 140, Easing.CubicOut);
    }

    private bool IsRtl() =>
        FlowDirection == FlowDirection.RightToLeft
        || (FlowDirection == FlowDirection.MatchParent
            && Parent is VisualElement parent
            && parent.FlowDirection == FlowDirection.RightToLeft);
}

