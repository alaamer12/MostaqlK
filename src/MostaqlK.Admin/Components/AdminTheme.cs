using MudBlazor;

namespace MostaqlK.Admin.Components;

public static class AdminTheme
{
    public static readonly MudTheme Theme = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = "#1C6B7C",
            PrimaryDarken = "#155766",
            Background = "#EAF1F3",
            Surface = "#F6FAFB",
            DrawerBackground = "#15333E",
            DrawerText = "#DFECEF",
            DrawerIcon = "#8FAFB8",
            TextPrimary = "#16323B",
            TextSecondary = "#46636C",
            LinesDefault = "rgba(21, 52, 62, 0.08)"
        },
        LayoutProperties = new LayoutProperties
        {
            DrawerWidthLeft = "280px",
            DrawerMiniWidthLeft = "76px",
            AppbarHeight = "68px",
            DefaultBorderRadius = "12px"
        },
        Typography = new Typography
        {
            Default = new DefaultTypography
            {
                FontFamily = ["Plus Jakarta Sans", "IBM Plex Sans Arabic", "Segoe UI", "sans-serif"],
                FontSize = "15px"
            }
        }
    };
}
