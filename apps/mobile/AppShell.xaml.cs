using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Info.Views;
using MostaqlK.Features.More.Views;
using MostaqlK.Features.Notifications.Views;
using MostaqlK.Features.Onboarding.Views;
using MostaqlK.Features.Profile.Views;
using MostaqlK.Features.Projects.Views;
using MostaqlK.Features.Search.Views;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK;

/// <summary>
/// Mobile Shell host providing RTL tab navigation across Projects, Profile, Settings, and About,
/// plus registered detail/welcome routes. An optional <see cref="MobileStartupNavigation"/> (the
/// visual-parity launch arguments) steers the initial destination after the shell loads.
/// </summary>
public partial class AppShell : Shell
{
    private readonly bool _showWelcomeOnLoad;
    private readonly MobileStartupNavigation? _startupNavigation;

    public AppShell() : this(showWelcomeOnLoad: false)
    {
    }

    public AppShell(bool showWelcomeOnLoad, MobileStartupNavigation? startupNavigation = null)
    {
        _showWelcomeOnLoad = showWelcomeOnLoad;
        _startupNavigation = startupNavigation;
        InteractionLogger.Mark(PlainString.From("MobileAppShell.Ctor"), PlainString.From("A"));
        InitializeComponent();

        Title = ChannelIdentity.AppName;
        ApplyShellPalette();
        BrandPalette.PaletteChanged += OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged += OnPaletteOrThemeChanged;

        Routing.RegisterRoute(AppRoutes.ProjectDetailsPageName, typeof(ProjectDetailsPage));
        Routing.RegisterRoute("OnboardingPage", typeof(OnboardingPage));
        Routing.RegisterRoute("SearchPage", typeof(SearchPage));
        Routing.RegisterRoute("NotificationsPage", typeof(NotificationsPage));
        Routing.RegisterRoute("SavedPage", typeof(SavedPage));
        Routing.RegisterRoute("InfoPage", typeof(InfoPage));
        Routing.RegisterRoute("ProfileEditPage", typeof(ProfileEditPage));
        Routing.RegisterRoute("ProfilePage", typeof(ProfilePage));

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
            await GoToAsync("OnboardingPage");
            return;
        }

        if (_startupNavigation is { DefaultPage: not MobileStartupPage.None } navigation)
        {
            await NavigateToStartupPageAsync(navigation);
        }
    }

    /// <summary>
    /// Navigates to the screen a parity launch requested. Pages without a registered route yet
    /// (the parity matrix's MISSING set) resolve to <c>null</c> and leave the shell on its
    /// default tab — never an exception, never a wrong-screen alias. A <c>project-details</c>
    /// launch without <c>--project-id</c> falls back to the newest stored project of the
    /// requested source (matching the desktop page's own missing-id behavior).
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "AppShell.xaml_NavigateToStartupPageAsync")]
    public async Task NavigateToStartupPageAsync(MobileStartupNavigation navigation)
    {
        if (navigation.DefaultPage == MobileStartupPage.ProjectDetails && navigation.ProjectId is null)
        {
            navigation = await ResolveNewestProjectNavigationAsync(navigation);
        }

        var route = ResolveRoute(navigation);
        if (route is not { } appRoute)
        {
            return;
        }

        try
        {
            await this.GoToAsync(appRoute);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobileAppShell.StartupNavigation"), ex);
        }
    }

    private static AppRoutePath? ResolveRoute(MobileStartupNavigation navigation) => navigation.DefaultPage switch
    {
        // Tab destinations use absolute // routes; pushed screens use their registered routes.
        MobileStartupPage.Home => AppRoutePath.From(PlainString.From("//HomePage")),
        MobileStartupPage.Projects => AppRoutePath.From(PlainString.From("//MainWindowPage")),
        MobileStartupPage.More => AppRoutePath.From(PlainString.From("//MorePage")),
        MobileStartupPage.Search => AppRoutePath.From(PlainString.From("SearchPage")),
        MobileStartupPage.Notifications => AppRoutePath.From(PlainString.From("NotificationsPage")),
        MobileStartupPage.Saved => AppRoutePath.From(PlainString.From("SavedPage")),
        MobileStartupPage.Info => AppRoutePath.From(PlainString.From("InfoPage")),
        MobileStartupPage.ProfileEdit => AppRoutePath.From(PlainString.From("ProfileEditPage")),
        MobileStartupPage.Profile => AppRoutePath.From(PlainString.From("ProfilePage")),
        MobileStartupPage.Onboarding => AppRoutePath.From(PlainString.From("OnboardingPage")),
        MobileStartupPage.ProjectDetails => AppRoutePath.From(PlainString.From(
            navigation.ProjectId is { } pid
                ? $"ProjectDetailsPage?sourceId={Uri.EscapeDataString((navigation.SourceId ?? SourceId.LegacyDefaultSource).ToString())}&projectId={pid.Primitive.Value}"
                : "ProjectDetailsPage")),
        // Every design page now has a registered route; anything else stays MISSING in the
        // parity matrix until built (no silent aliasing).
        _ => null,
    };

    /// <summary>
    /// Resolves a <c>project-details</c> startup navigation that carries no <c>--project-id</c>
    /// to the newest stored project of the requested (or active-default) source, mirroring the
    /// desktop details page's own missing-id fallback.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "AppShell.ResolveNewestProjectNavigationAsync")]
    private static async Task<MobileStartupNavigation> ResolveNewestProjectNavigationAsync(MobileStartupNavigation navigation)
    {
        try
        {
            var repository = IPlatformApplication.Current?.Services?.GetService<IProjectRepository>();
            if (repository is null)
            {
                return navigation;
            }

            var source = navigation.SourceId ?? SourceId.LegacyDefaultSource;
            var newest = await repository.GetNewestProjectIdAsync(source);
            if (newest.IsOk.Value && newest.Value is SourceProjectId newestId)
            {
                return navigation with { ProjectId = newestId.ProjectId, SourceId = newestId.Source };
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("AppShell.StartupNavigation.NewestProject"), ex);
        }

        return navigation;
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        Unloaded -= OnUnloaded;
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
    }
}
