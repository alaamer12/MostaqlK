using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.PlatformComponents.SourceRail;

namespace MostaqlK.Features.Sources;

/// <summary>
/// Shared builders for the mobile source-switcher surfaces (the chrome bar's active-source badge
/// and the switcher sheet's rows). Both paint each tile in its OWN source's brand straight from
/// the descriptor's hex set — the same rule <c>SourceSwitchTiles</c> follows — so a third source
/// appears with zero code change and no brand hex lives in this folder.
/// </summary>
internal static class SourceChromeKit
{
    /// <summary>The 44px brand-filled glyph square used by the rail tiles, rebuilt for mobile rows.</summary>
    public static Border BuildGlyphSquare(ISourceDescriptor descriptor, PositiveDouble? size = null)
    {
        var resolvedSize = size?.Value ?? 44;
        View glyphContent = SourceGlyphImage.TryLoad(descriptor) is { } icon
            ? new Image { Source = icon, Aspect = Aspect.AspectFit }
            : new Label
            {
                Text = descriptor.RailGlyph.Value,
                FontFamily = "TajawalBold",
                FontSize = 17,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
            };

        var square = new Border
        {
            WidthRequest = resolvedSize,
            HeightRequest = resolvedSize,
            StrokeThickness = 0,
            BackgroundColor = ResolveOwnBrandFill(descriptor),
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Content = glyphContent,
            VerticalOptions = LayoutOptions.Center,
        };

        if (glyphContent is Label label)
        {
            label.TextColor = ResolveOwnBrandOnText(descriptor);
        }

        return square;
    }

    public static Color ResolveOwnBrandFill(ISourceDescriptor descriptor)
    {
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        var hex = (isDark ? descriptor.Brands.BrandDark : descriptor.Brands.Brand).ToString();
        return Color.TryParse(hex, out var color) ? color : Colors.Transparent;
    }

    public static Color ResolveOwnBrandOnText(ISourceDescriptor descriptor)
    {
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        var hex = (isDark ? descriptor.Brands.OnBrandDark : descriptor.Brands.OnBrand).ToString();
        return Color.TryParse(hex, out var color) ? color : Colors.White;
    }
}
