using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.UI.Controls;
using MostaqlK.UI.DesignSystem;

namespace MostaqlK.UI.Design;

/// <summary>
/// Dynamic-themed screen state renditions (loading shimmer skeletons, empty, error, offline,
/// centered overlays, and inline hints). Loading skeletons reuse the shared single-ticker
/// <see cref="ShimmerBox"/> rather than static boxes, and all glyphs are verified FA6 Free icons.
/// </summary>
public static class ScreenStates
{
    /// <summary>Full-surface centered state overlay with icon tile, title, optional detail, and action button.</summary>
    public static View FullOverlay(
        FaGlyph icon,
        string title,
        string? detail = null,
        string? actionText = null,
        Action? onAction = null,
        bool isError = false)
    {
        var glyph = new FaIcon
        {
            Icon = icon,
            FontSize = 22,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        glyph.SetDynamicResource(Label.TextColorProperty, isError ? "Danger" : "BrandInk");

        var tile = new Border
        {
            WidthRequest = 56,
            HeightRequest = 56,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            HorizontalOptions = LayoutOptions.Center,
            Content = glyph,
        };
        tile.SetDynamicResource(VisualElement.BackgroundColorProperty, isError ? "DangerSoft" : "BrandSoft");

        var titleLabel = new Label
        {
            Text = title,
            FontFamily = "TajawalBlack",
            FontSize = 16,
            HorizontalTextAlignment = TextAlignment.Center,
        };
        titleLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var inner = new VerticalStackLayout
        {
            Spacing = 10,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children = { tile, titleLabel },
        };

        if (!string.IsNullOrWhiteSpace(detail))
        {
            var detailLabel = new Label
            {
                Text = detail,
                FontFamily = "Tajawal",
                FontSize = 13,
                LineHeight = 1.5,
                HorizontalTextAlignment = TextAlignment.Center,
            };
            detailLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");
            inner.Children.Add(detailLabel);
        }

        if (!string.IsNullOrWhiteSpace(actionText) && onAction is not null)
        {
            inner.Children.Add(BuildActionButton(actionText, onAction, isError));
        }

        var root = new Grid
        {
            Padding = new Thickness(24),
            Children = { inner },
        };
        root.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfacePage");
        return root;
    }

    /// <summary>Compact centered hint block with optional action button.</summary>
    public static View Hint(
        FaGlyph icon,
        string text,
        string? actionText = null,
        Action? onAction = null,
        bool isError = false)
    {
        var glyph = new FaIcon
        {
            Icon = icon,
            FontSize = 15,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        glyph.SetDynamicResource(Label.TextColorProperty, isError ? "Danger" : "BrandInk");

        var tile = new Border
        {
            WidthRequest = 38,
            HeightRequest = 38,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            HorizontalOptions = LayoutOptions.Center,
            Content = glyph,
        };
        tile.SetDynamicResource(VisualElement.BackgroundColorProperty, isError ? "DangerSoft" : "BrandSoft");

        var message = new Label
        {
            Text = text,
            FontFamily = "Tajawal",
            FontSize = 14,
            LineHeight = 1.45,
            HorizontalTextAlignment = TextAlignment.Center,
        };
        message.SetDynamicResource(Label.TextColorProperty, isError ? "Danger" : "TextMuted");

        var inner = new VerticalStackLayout
        {
            Spacing = 10,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children = { tile, message },
        };

        if (!string.IsNullOrWhiteSpace(actionText) && onAction is not null)
        {
            inner.Children.Add(BuildActionButton(actionText, onAction, isError));
        }

        var root = new Grid
        {
            Padding = new Thickness(24),
            Children = { inner },
        };
        root.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfacePage");
        return root;
    }

    /// <summary>Standard empty-state rendition using verified <see cref="FaGlyph.Inbox"/>.</summary>
    public static View Empty(string title, string? detail = null, string? actionText = null, Action? onAction = null) =>
        FullOverlay(FaGlyph.Inbox, title, detail, actionText, onAction, isError: false);

    /// <summary>Standard error-state rendition using verified <see cref="FaGlyph.TriangleExclamation"/>.</summary>
    public static View Error(string title, string? detail = null, string? actionText = "إعادة المحاولة", Action? onAction = null) =>
        FullOverlay(FaGlyph.TriangleExclamation, title, detail, actionText, onAction, isError: true);

    /// <summary>Standard offline-state rendition using verified <see cref="FaGlyph.WifiSlash"/>.</summary>
    public static View Offline(string title = "لا يوجد اتصال بالإنترنت", string? detail = "تحقق من الشبكة وحاول مرة أخرى.", Action? onRetry = null) =>
        FullOverlay(FaGlyph.WifiSlash, title, detail, onRetry is null ? null : "إعادة المحاولة", onRetry, isError: false);

    /// <summary>Single animated shimmer line backed by the shared <see cref="ShimmerBox"/> ticker.</summary>
    public static View Skel(double height = 14, double widthFactor = 1.0)
    {
        var box = new ShimmerBox
        {
            HeightRequest = height,
            VerticalOptions = LayoutOptions.Center,
        };

        if (widthFactor >= 1.0)
        {
            box.HorizontalOptions = LayoutOptions.Fill;
            return box;
        }

        var pct = Math.Clamp(widthFactor, 0.05, 0.98);
        return new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(pct, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1.0 - pct, GridUnitType.Star)),
            },
            Children = { box },
        };
    }

    /// <summary>Card-grouped loading skeleton block with animated <see cref="ShimmerBox"/> rows.</summary>
    public static View SkeletonBlock(int rows = 4)
    {
        double[] widths = [1.0, 0.82, 0.64, 0.91];
        var stack = new VerticalStackLayout
        {
            Spacing = 12,
            Padding = new Thickness(16),
        };

        for (var i = 0; i < Math.Max(1, rows); i++)
        {
            stack.Children.Add(Skel(14, widths[i % widths.Length]));
        }

        return stack;
    }

    private static Border BuildActionButton(string label, Action onAction, bool isError)
    {
        var text = new Label
        {
            Text = label,
            FontFamily = "TajawalBold",
            FontSize = 14,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
        };
        text.SetDynamicResource(Label.TextColorProperty, isError ? "FixedWhite" : "OnBrand");

        var button = new Border
        {
            MinimumHeightRequest = 48,
            Padding = new Thickness(20, 10),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            HorizontalOptions = LayoutOptions.Center,
            Margin = new Thickness(0, 4, 0, 0),
            Content = text,
        };
        button.SetDynamicResource(VisualElement.BackgroundColorProperty, isError ? "Danger" : "Brand");
        button.Behaviors.Add(new PressableEffect());

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => onAction();
        button.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(button, label);
        return button;
    }
}
