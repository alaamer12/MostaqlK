using Microsoft.Maui.Controls;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Brand mark tile: renders <see cref="Logo"/> inside the badge when an image source is
/// supplied, and falls back to the single <see cref="Glyph"/> letter (brand-colored text on the
/// caller-painted fill) when it is not. One component serves every brand surface — the app-bar
/// source pill, source switcher rows, project/source badges, and the app's own logo tile — so a
/// new source or asset appears everywhere with zero per-site code.
/// </summary>
public sealed class MarkBadge : Border
{
    private readonly Grid _logoHost;
    private readonly Image _logo;
    private readonly Label _glyph;

    public static readonly BindableProperty LogoProperty = BindableProperty.Create(
        nameof(Logo), typeof(ImageSource), typeof(MarkBadge), null,
        propertyChanged: static (bindable, _, _) => ((MarkBadge)bindable).RefreshContent());

    public static readonly BindableProperty GlyphProperty = BindableProperty.Create(
        nameof(Glyph), typeof(string), typeof(MarkBadge), string.Empty,
        propertyChanged: static (bindable, _, _) => ((MarkBadge)bindable).RefreshContent());

    public static readonly BindableProperty GlyphColorProperty = BindableProperty.Create(
        nameof(GlyphColor), typeof(Color), typeof(MarkBadge), Colors.White);

    public static readonly BindableProperty GlyphFontFamilyProperty = BindableProperty.Create(
        nameof(GlyphFontFamily), typeof(string), typeof(MarkBadge), "TajawalExtraBold");

    public static readonly BindableProperty GlyphFontSizeProperty = BindableProperty.Create(
        nameof(GlyphFontSize), typeof(double), typeof(MarkBadge), 15d);

    public static readonly BindableProperty LogoPaddingProperty = BindableProperty.Create(
        nameof(LogoPadding), typeof(Thickness), typeof(MarkBadge), new Thickness(0));

    /// <summary>
    /// Optional dynamic-resource key applied to the fallback glyph's text color
    /// (e.g. <c>"OnBrand"</c>) so the letter repaints on theme/source morphs. When set it wins
    /// over <see cref="GlyphColor"/>.
    /// </summary>
    public static readonly BindableProperty GlyphColorResourceKeyProperty = BindableProperty.Create(
        nameof(GlyphColorResourceKey), typeof(string), typeof(MarkBadge), null);

    /// <summary>The raster/vector mark painted when present; <c>null</c> shows <see cref="Glyph"/>.</summary>
    public ImageSource? Logo
    {
        get => (ImageSource?)GetValue(LogoProperty);
        set => SetValue(LogoProperty, value);
    }

    /// <summary>Single-letter fallback painted in <see cref="GlyphColor"/> when <see cref="Logo"/> is null.</summary>
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public Color GlyphColor
    {
        get => (Color)GetValue(GlyphColorProperty);
        set => SetValue(GlyphColorProperty, value);
    }

    public string GlyphFontFamily
    {
        get => (string)GetValue(GlyphFontFamilyProperty);
        set => SetValue(GlyphFontFamilyProperty, value);
    }

    public double GlyphFontSize
    {
        get => (double)GetValue(GlyphFontSizeProperty);
        set => SetValue(GlyphFontSizeProperty, value);
    }

    /// <summary>Inner padding applied to the logo only — letter glyphs stay optically centered.</summary>
    public Thickness LogoPadding
    {
        get => (Thickness)GetValue(LogoPaddingProperty);
        set => SetValue(LogoPaddingProperty, value);
    }

    public string? GlyphColorResourceKey
    {
        get => (string?)GetValue(GlyphColorResourceKeyProperty);
        set => SetValue(GlyphColorResourceKeyProperty, value);
    }

    public MarkBadge()
    {
        StrokeThickness = 0;
        Padding = 0;
        VerticalOptions = LayoutOptions.Center;

        _logo = new Image
        {
            Aspect = Aspect.AspectFit,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
        };
        _logoHost = new Grid { Padding = LogoPadding, Children = { _logo } };
        _glyph = new Label
        {
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
        };

        Content = new Grid { Children = { _logoHost, _glyph } };
        RefreshContent();
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        switch (propertyName)
        {
            case nameof(GlyphColor):
                RefreshGlyphColor();
                break;
            case nameof(GlyphFontFamily):
                _glyph.FontFamily = GlyphFontFamily;
                break;
            case nameof(GlyphFontSize):
                _glyph.FontSize = GlyphFontSize;
                break;
            case nameof(LogoPadding):
                _logoHost.Padding = LogoPadding;
                break;
            case nameof(GlyphColorResourceKey):
                RefreshGlyphColor();
                break;
        }
    }

    private void RefreshGlyphColor()
    {
        if (GlyphColorResourceKey is { Length: > 0 } key)
        {
            _glyph.SetDynamicResource(Label.TextColorProperty, key);
        }
        else
        {
            _glyph.TextColor = GlyphColor;
        }
    }

    private void RefreshContent()
    {
        var hasLogo = Logo is not null;
        _logo.IsVisible = hasLogo;
        _glyph.IsVisible = !hasLogo;
        _glyph.Text = Glyph;
        _glyph.FontFamily = GlyphFontFamily;
        _glyph.FontSize = GlyphFontSize;
        RefreshGlyphColor();
        _logoHost.Padding = LogoPadding;
        _logoHost.IsVisible = hasLogo;
        if (Logo is { } logo)
        {
            _logo.Source = logo;
        }
    }
}
