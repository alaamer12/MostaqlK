using MostaqlK.Core.Navigation;
using MostaqlK.Core.Platform;
using MostaqlK.Features.Projects.Views;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK;

/// <summary>
/// Mobile Shell host providing RTL tab navigation across Projects, Profile, Settings, and About,
/// plus registered detail/welcome routes.
/// </summary>
public partial class AppShell : Shell
{
    private readonly bool _showWelcomeOnLoad;

    public AppShell() : this(showWelcomeOnLoad: false)
    {
    }

    public AppShell(bool showWelcomeOnLoad)
    {
        _showWelcomeOnLoad = showWelcomeOnLoad;
        InteractionLogger.Mark(PlainString.From("MobileAppShell.Ctor"), PlainString.From("A"));
        InitializeComponent();

        Title = ChannelIdentity.AppName;
        ApplyShellPalette();
        BrandPalette.PaletteChanged += OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged += OnPaletteOrThemeChanged;

        Routing.RegisterRoute(AppRoutes.ProjectDetailsPageName, typeof(ProjectDetailsPage));
        Routing.RegisterRoute(WelcomePage.RouteName, typeof(WelcomePage));

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnPaletteOrThemeChanged() => ApplyShellPalette();

    private void ApplyShellPalette()
    {
        SetTabBarBackgroundColor(this, ThemeTokens.Surface);
        SetTabBarForegroundColor(this, BrandPalette.Brand);
        SetTabBarTitleColor(this, BrandPalette.Brand);
        SetTabBarUnselectedColor(this, ThemeTokens.TextMuted);
    }

#pragma warning disable S3168, VSTHRD100 // Shell.Loaded is an EventHandler; async void is the required signature here.
    private async void OnLoaded(object? sender, EventArgs e)
#pragma warning restore S3168, VSTHRD100
    {
        Loaded -= OnLoaded;
        if (_showWelcomeOnLoad)
        {
            await GoToAsync(WelcomePage.RouteName);
        }
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        Unloaded -= OnUnloaded;
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
    }
}
