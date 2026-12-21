using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using MostaqlK.Features.Chrome;

namespace MostaqlK.Features.Design;

/// <summary>
/// Ports of the playfile state kit (<c>states.css</c>): <c>.pf-st-full</c> centered overlays,
/// <c>.pf-st-hint</c> banners and <c>.pf-skel</c> shimmer blocks. Every metric below is a direct
/// CSS translation; icons use the shared FontAwesome glyphs.
/// </summary>
public static class V4States
{
    /// <summary><c>.pf-st-full</c> — full-surface overlay: 56px brand-soft illustration tile,
    /// 16px/700 title, 13px/1.5 ink-3 detail, optional <c>.pf-st-action</c> brand button.</summary>
    public static View FullOverlay(FaGlyph icon, string title, string? detail = null, string? actionText = null, Action? onAction = null)
    {
        var illus = new Border
        {
            WidthRequest = 56,
            HeightRequest = 56,
            BackgroundColor = V4.BrandSoft,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            HorizontalOptions = LayoutOptions.Center,
            Content = new FaIcon { Icon = icon, FontSize = 21, TextColor = V4.BrandInk },
        };

        var inner = new VerticalStackLayout
        {
            Spacing = 10,
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                illus,
                new Label
                {
                    Text = title,
                    FontFamily = V4.FontBlack,
                    FontSize = 16,
                    TextColor = V4.Ink1,
                    HorizontalTextAlignment = TextAlignment.Center,
                },
            },
        };
        if (detail is { Length: > 0 })
        {
            inner.Children.Add(new Label
            {
                Text = detail,
                FontFamily = V4.FontRegular,
                FontSize = 13,
                TextColor = V4.Ink3,
                LineHeight = 1.5,
                HorizontalTextAlignment = TextAlignment.Center,
            });
        }
        if (actionText is { Length: > 0 })
        {
            var btn = new Border
            {
                BackgroundColor = V4.Brand,
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                Padding = new Thickness(16, 8),
                Content = new Label
                {
                    Text = actionText,
                    FontFamily = V4.FontBold,
                    FontSize = 13,
                    TextColor = V4.BrandOn,
                },
                HorizontalOptions = LayoutOptions.Center,
            };
            if (onAction is not null)
            {
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) => onAction();
                btn.GestureRecognizers.Add(tap);
            }
            inner.Children.Add(btn);
        }

        return new Grid
        {
            BackgroundColor = V4.BgApp,
            Padding = new Thickness(24),
            Children = { inner },
        };
    }

    /// <summary><c>.pf-st-hint</c> — centered hint block: 34px brand-soft icon tile, 14px ink-3
    /// text and an optional <c>.pf-st-action</c> link button.</summary>
    public static View Hint(FaGlyph icon, string text, string? actionText = null, Action? onAction = null, bool bad = false)
    {
        var inner = new VerticalStackLayout
        {
            Spacing = 0,
            Padding = new Thickness(0),
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                new Border
                {
                    WidthRequest = 34,
                    HeightRequest = 34,
                    BackgroundColor = bad ? V4.Soft(V4.Danger, 0.12) : V4.BrandSoft,
                    StrokeThickness = 0,
                    StrokeShape = new RoundRectangle { CornerRadius = 10 },
                    HorizontalOptions = LayoutOptions.Center,
                    Content = new FaIcon
                    {
                        Icon = icon,
                        FontSize = 14,
                        TextColor = bad ? V4.Danger : V4.BrandInk,
                    },
                },
            },
        };
        inner.Children.Add(new Label
        {
            Text = text,
            FontFamily = V4.FontRegular,
            FontSize = 14,
            LineHeight = 1.45,
            TextColor = bad ? V4.Danger : V4.Ink3,
            HorizontalTextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0),
        });
        if (actionText is { Length: > 0 } && onAction is not null)
        {
            var btn = new Border
            {
                BackgroundColor = V4.Brand,
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                Padding = new Thickness(16, 8),
                Content = new Label
                {
                    Text = actionText,
                    FontFamily = V4.FontExtraBold,
                    FontSize = 13,
                    TextColor = V4.BrandOn,
                },
                HorizontalOptions = LayoutOptions.Center,
                Margin = new Thickness(0, 10, 0, 0),
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => onAction();
            btn.GestureRecognizers.Add(tap);
            inner.Children.Add(btn);
        }
        // .pf-st-active > .pf-st-hint — the hint surface owns the viewport like pf-st-full.
        return new Grid
        {
            BackgroundColor = V4.BgApp,
            Padding = new Thickness(24),
            Children = { inner },
        };
    }

    /// <summary><c>.pf-skel</c> — a shimmer bar; the static BrandSoft/Surface2 alternation
    /// approximates the gradient since captures freeze mid-animation.</summary>
    public static View Skel(int height = 12, double widthFactor = 1.0)
    {
        var bar = new Border
        {
            HeightRequest = height,
            BackgroundColor = V4.Surface2,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            VerticalOptions = LayoutOptions.Center,
        };
        if (widthFactor >= 1.0)
        {
            bar.HorizontalOptions = LayoutOptions.Fill;
            return bar;
        }
        var pct = Math.Clamp(widthFactor, 0.05, 0.98);
        return new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(pct, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1 - pct, GridUnitType.Star)),
            },
            Children = { bar },
        };
    }

    /// <summary><c>.pf-st-shim</c> block set — width pattern 100/82/64/91% like the CSS
    /// <c>:nth-child</c> rules.</summary>
    public static View SkeletonBlock()
    {
        var grid = new VerticalStackLayout { Spacing = 12, Padding = new Thickness(16) };
        double[] widths = [1.0, 0.82, 0.64, 0.91];
        foreach (var w in widths)
        {
            grid.Children.Add(Skel(14, w));
        }
        return grid;
    }
}
