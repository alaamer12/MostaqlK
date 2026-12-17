using Microsoft.Maui.Controls.Shapes;

namespace MostaqlK.UI.PlatformComponents.Portrait;

/// <summary>
/// The completeness ring as one reusable unit (v4 plan §5's «completeness ring»): the swept arc, the
/// track it completes, and the «X.X/10» badge the mockup hangs on the stage's corner
/// (<c>profile.html</c> :399-408, <c>.pct</c> :89).
/// <para>
/// It takes a ratio and a string and nothing else — the canon, the measurement and the wording are the
/// page's and the module's, so this control cannot acquire a source's opinions. The centre is unpainted
/// and the whole control is input-transparent, which is what lets a host lay a face or an avatar button
/// underneath it and still receive the taps.
/// </para>
/// <para>
/// The namespace is <c>Portrait</c>, not the folder's name, because a type and its own namespace
/// cannot share one identifier: the stage that composes this ring would have resolved
/// <c>CompletenessRing</c> to the namespace and failed to compile. RailAvatar set the precedent for
/// a control living in a family namespace rather than its folder's.
/// </para>
/// </summary>
public sealed class CompletenessRing : ContentView
{
    private readonly CompletenessRingDrawable _drawable = new();
    private readonly GraphicsView _canvas = new();
    private readonly Border _badge = new();
    private readonly Label _badgeText = new();

    public CompletenessRing()
    {
        _canvas.Drawable = _drawable;

        // The arc's sweep is physical geometry, not text: under RTL the platform mirrors the canvas, and
        // a ring drawn from 12 o'clock clockwise would run counter-clockwise while the number beside it
        // still rose. Same escape hatch the radar documents for the same reason.
        _canvas.FlowDirection = FlowDirection.LeftToRight;
        _canvas.InputTransparent = true;

        _badgeText.FontFamily = "TajawalBold";
        _badgeText.FontSize = 11;
        _badgeText.HorizontalTextAlignment = TextAlignment.Center;
        _badgeText.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        _badge.StrokeThickness = 1;
        _badge.Padding = new Thickness(8, 2);
        _badge.HorizontalOptions = LayoutOptions.End;
        _badge.VerticalOptions = LayoutOptions.End;
        _badge.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceRaised");
        _badge.SetDynamicResource(Border.StrokeProperty, "Border");
        _badge.StrokeShape = new RoundRectangle { CornerRadius = 999 };
        _badge.Content = _badgeText;
        _badge.IsVisible = false;

        Content = new Grid
        {
            Children = { _canvas, _badge },
        };

        AutomationProperties.SetName(this, "اكتمال الملف مقابل المرجع");

        // Sized here as well as on change: a host that leaves Diameter at its default never gets a
        // propertyChanged, and an unscaled GraphicsView paints nothing at all — which is how a ring can
        // be present, correct, and invisible.
        ApplySize();
    }

    /// <summary>Ring diameter in device-independent pixels; the mockup's avatar stage is 168.</summary>
    public double Diameter
    {
        get => (double)GetValue(DiameterProperty);
        set => SetValue(DiameterProperty, value);
    }

    public static readonly BindableProperty DiameterProperty = BindableProperty.Create(
        nameof(Diameter), typeof(double), typeof(CompletenessRing), 168d,
        propertyChanged: (bindable, _, _) => ((CompletenessRing)bindable).ApplySize());

    /// <summary>Filled share of the reference file, 0..1 — straight from the engine's ratio.</summary>
    public double Ratio
    {
        get => (double)GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    public static readonly BindableProperty RatioProperty = BindableProperty.Create(
        nameof(Ratio), typeof(double), typeof(CompletenessRing), 0d,
        propertyChanged: (bindable, _, newValue) => ((CompletenessRing)bindable).ApplyRatio((double)newValue));

    /// <summary>The figure as text, e.g. «7.5/10». Null or blank hides the badge entirely.</summary>
    public string? BadgeText
    {
        get => (string?)GetValue(BadgeTextProperty);
        set => SetValue(BadgeTextProperty, value);
    }

    public static readonly BindableProperty BadgeTextProperty = BindableProperty.Create(
        nameof(BadgeText), typeof(string), typeof(CompletenessRing), null,
        propertyChanged: (bindable, _, newValue) => ((CompletenessRing)bindable).ApplyBadge(newValue as string));

    private void ApplySize()
    {
        WidthRequest = Diameter;
        HeightRequest = Diameter;
        _canvas.Invalidate();
    }

    private void ApplyRatio(double ratio)
    {
        _drawable.Ratio = ratio;
        _canvas.Invalidate();
    }

    private void ApplyBadge(string? text)
    {
        _badgeText.Text = text ?? string.Empty;
        _badge.IsVisible = !string.IsNullOrWhiteSpace(text);
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();

        if (Handler is null)
        {
            if (Application.Current is { } detachedApp)
            {
                detachedApp.RequestedThemeChanged -= OnThemeChanged;
            }

            MostaqlK.UI.DesignSystem.BrandTokens.BrandPalette.PaletteChanged -= OnPaletteChanged;
            return;
        }

        // Colours are read at draw time from the live palette, so a theme flip or a source morph has to
        // nudge one repaint. Subscribed for the handler's lifetime, never in the constructor:
        // Application and BrandPalette are app-lifetime publishers and would root every ring built.
        if (Application.Current is { } app)
        {
            app.RequestedThemeChanged -= OnThemeChanged;
            app.RequestedThemeChanged += OnThemeChanged;
        }

        MostaqlK.UI.DesignSystem.BrandTokens.BrandPalette.PaletteChanged -= OnPaletteChanged;
        MostaqlK.UI.DesignSystem.BrandTokens.BrandPalette.PaletteChanged += OnPaletteChanged;

        _canvas.Invalidate();
    }

    private void OnPaletteChanged() => _canvas.Invalidate();

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => _canvas.Invalidate();
}
