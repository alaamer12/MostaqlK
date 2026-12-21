using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;

namespace MostaqlK.UI.Controls;

/// <summary>
/// Circular status/badge dot implemented with <see cref="Border"/> and <see cref="RoundRectangle"/>
/// instead of <see cref="BoxView"/> to avoid Android corner-clipping artifacts at small diameters.
/// Supports dynamic theme/brand fill and optional ring stroke keys.
/// </summary>
public sealed class CircleDot : Border
{
    public static readonly BindableProperty DiameterProperty = BindableProperty.Create(
        nameof(Diameter),
        typeof(double),
        typeof(CircleDot),
        8.0,
        propertyChanged: static (b, _, _) => ((CircleDot)b).ApplyDiameter());

    public double Diameter
    {
        get => (double)GetValue(DiameterProperty);
        set => SetValue(DiameterProperty, value);
    }

    public CircleDot()
    {
        StrokeThickness = 0;
        Padding = 0;
        HorizontalOptions = LayoutOptions.Center;
        VerticalOptions = LayoutOptions.Center;
        InputTransparent = true;
        ApplyDiameter();
    }

    /// <summary>Creates a <see cref="CircleDot"/> bound to dynamic color and optional brush ring keys.</summary>
    public static CircleDot Create(
        double diameter,
        string fillTokenKey,
        string? ringBrushTokenKey = null,
        double ringThickness = 0)
    {
        var dot = new CircleDot
        {
            Diameter = diameter,
        };
        dot.SetFillToken(fillTokenKey);
        if (!string.IsNullOrEmpty(ringBrushTokenKey) && ringThickness > 0)
        {
            dot.SetRingToken(ringBrushTokenKey, ringThickness);
        }

        return dot;
    }

    /// <summary>Binds the fill color dynamically to a <c>ThemeTokens</c>/<c>BrandPalette</c> color key.</summary>
    public void SetFillToken(string fillTokenKey) =>
        SetDynamicResource(BackgroundColorProperty, fillTokenKey);

    /// <summary>Binds the outer ring stroke dynamically to a <c>{Token}Brush</c> resource key.</summary>
    public void SetRingToken(string ringBrushTokenKey, double thickness = 1.5)
    {
        StrokeThickness = thickness;
        SetDynamicResource(StrokeProperty, ringBrushTokenKey);
    }

    private void ApplyDiameter()
    {
        var size = Math.Max(0, Diameter);
        WidthRequest = size;
        HeightRequest = size;
        StrokeShape = new RoundRectangle { CornerRadius = size / 2.0 };
    }
}
