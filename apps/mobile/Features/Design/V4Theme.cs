using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK.Features.Design;

/// <summary>
/// Exact port of the mobile mockups' token layer (<c>design/surfaces/mobile/assets/v4.css</c>).
/// The app's <see cref="ThemeTokens"/> palette is close but not identical (dark surface/bg-app,
/// warn hue), so parity surfaces resolve colors through this class instead. Brand ramp delegates
/// to <see cref="BrandPalette"/>, which is already source- and theme-aware.
/// </summary>
public static class V4
{
    public const string FontRegular = "Tajawal";
    public const string FontMedium = "TajawalMedium";
    public const string FontBold = "TajawalBold";
    public const string FontExtraBold = "TajawalExtraBold";
    // The mockups request Tajawal 400/500/700/800 only — CSS weight-900 sites fall back to
    // the heaviest loaded face (800) in Chromium, so "FontBlack" resolves to ExtraBold too.
    public const string FontBlack = "TajawalExtraBold";

    public static bool IsDark => Application.Current?.RequestedTheme == AppTheme.Dark;

    // --bg-app / --surface / --surface-2
    public static Color BgApp => IsDark ? Color.FromArgb("#0F172A") : Color.FromArgb("#F1F5F9");
    public static Color Surface => IsDark ? Color.FromArgb("#1E293B") : Color.FromArgb("#FFFFFF");
    public static Color Surface2 => IsDark ? Color.FromArgb("#172032") : Color.FromArgb("#F8FAFC");

    // --ink-1 / --ink-2 / --ink-3
    public static Color Ink1 => ThemeTokens.TextPrimary;
    public static Color Ink2 => IsDark ? Color.FromArgb("#CBD5E1") : Color.FromArgb("#475569");
    public static Color Ink3 => ThemeTokens.TextMuted;

    // --line
    public static Color Line => ThemeTokens.Border;

    // State accents — identical to the mockup in both themes.
    public static Color Positive => ThemeTokens.Positive;
    public static Color Danger => ThemeTokens.Danger;
    public static Color Warn => IsDark ? Color.FromArgb("#FBBF24") : Color.FromArgb("#D97706");

    // Brand ramp (source-aware).
    public static Color Brand => BrandPalette.Brand;
    public static Color BrandInk => BrandPalette.BrandInk;
    public static Color BrandSoft => BrandPalette.BrandSoft;
    public static Color BrandOn => BrandPalette.OnBrand;

    /// <summary>Alpha-blended surface tint used for unread cards / pressed chips.</summary>
    public static Color UnreadCardBg => Mix(Brand, Surface, IsDark ? 0.10 : 0.06);
    public static Color UnreadCardBgActive => Mix(Brand, Surface, 0.10);

    /// <summary>color-mix(in srgb, a p%, b) — same math the CSS color-mix produces.</summary>
    public static Color Mix(Color a, Color b, double p)
    {
        static double Ch(double x, double y, double p) => x * p + y * (1 - p);
        return new Color(
            (float)Ch(a.Red, b.Red, p),
            (float)Ch(a.Green, b.Green, p),
            (float)Ch(a.Blue, b.Blue, p),
            (float)Ch(a.Alpha, b.Alpha, p));
    }

    public static Color Soft(Color baseColor, double alpha) =>
        new(baseColor.Red, baseColor.Green, baseColor.Blue, (float)alpha);
}
