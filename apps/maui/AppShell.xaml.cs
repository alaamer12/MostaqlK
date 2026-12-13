using MostaqlK.Core.Navigation;
using MostaqlK.Core.Platform;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Features.Projects.Views;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK;

public partial class AppShell : Shell
{
    private readonly StartupNavigation _startup;

    public AppShell(StartupNavigation startup)
    {
        MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("AppShell.Ctor"), PlainString.From("A"));
        _startup = startup;
        InitializeComponent();

        // Channel-derived so a canary window is never labeled like a stable install; the XAML
        // Title stays as the design-time default only.
        Title = ChannelIdentity.AppName;

        // Detail-only route (not a ShellContent tab): reached via Shell.Current.GoToAsync
        // from ProjectFeedViewModel.SelectProjectCommand.
        Routing.RegisterRoute(AppRoutes.ProjectDetailsPageName, typeof(ProjectDetailsPage));
        Routing.RegisterRoute(AppRoutes.SettingsShapesPageName, typeof(MostaqlK.Features.Settings.Views.SettingsShapesPage));
        // The rail's contributed entry (and --default-page=profile) both land here; the page reads
        // whichever source is active, so the route itself stays source-neutral.
        Routing.RegisterRoute(AppRoutes.ProfilePageName, typeof(MostaqlK.Features.Profile.Views.ProfilePage));
        Loaded += OnLoaded;
    }

#pragma warning disable S3168, VSTHRD100 // Shell.Loaded is an EventHandler; async void is the required signature here.
    private async void OnLoaded(object? sender, EventArgs e)
#pragma warning restore S3168, VSTHRD100
    {
        Loaded -= OnLoaded;
        MostaqlK.Types.Brands.SourceId detailsSource = _startup.SourceId ?? MostaqlK.Types.Brands.SourceId.LegacyDefaultSource;
        var route = _startup.DefaultPage switch
        {
            StartupPage.Settings => AppRoutes.Settings,
            StartupPage.Shapes => AppRoutes.SettingsShapes,
            StartupPage.About => AppRoutes.About,
            StartupPage.ProjectDetails => _startup.ProjectId is { } pid
                ? AppRoutes.ProjectDetails(detailsSource, pid)
                : AppRoutes.ProjectDetails(),
            // Parity-harness + rail-avatar entry for the v4 profile form.
            StartupPage.Profile => AppRoutes.Profile,
            _ => AppRoutes.Projects
        };
        await this.GoToAsync(route);
    }
}

public enum StartupPage { Projects, ProjectDetails, Settings, About, Shapes, Profile }

public sealed record StartupNavigation(StartupPage DefaultPage, SiteProjectId? ProjectId, SourceId? SourceId = null)
{
    // boundary: args are the raw OS command line (Environment.GetCommandLineArgs) at the process entry edge.
    public static StartupNavigation FromArguments(string[] args)
    {
        var page = StartupPage.Projects;
        SiteProjectId? projectId = null;
        SourceId? sourceId = null;
        foreach (var arg in args)
        {
            if (arg.StartsWith("--default-page=", StringComparison.OrdinalIgnoreCase))
            {
                page = arg[15..].ToLowerInvariant() switch
                {
                    "project-details" => StartupPage.ProjectDetails,
                    "settings" => StartupPage.Settings,
                    "about" => StartupPage.About,
                    // Parity-harness-only entry: tools/v3_parity.py launches the CRAFT gallery
                    // with --default-page=settings-shapes. No UI affordance leads here.
                    "settings-shapes" => StartupPage.Shapes,
                    "profile" => StartupPage.Profile,
                    _ => StartupPage.Projects
                };
            }
            else if (arg.StartsWith("--project-id=", StringComparison.OrdinalIgnoreCase)
                && long.TryParse(arg[13..], System.Globalization.CultureInfo.InvariantCulture, out var id)
                && SiteProjectId.TryFrom(PlainLong.From(id), out var parsedProjectId))
            {
                projectId = parsedProjectId;
            }
            else if (arg.StartsWith("--source-id=", StringComparison.OrdinalIgnoreCase)
                && MostaqlK.Types.Brands.SourceId.TryFrom(PlainString.From(arg[12..]), out var parsedSourceId))
            {
                sourceId = parsedSourceId;
            }
        }
        return new StartupNavigation(page, projectId, sourceId);
    }

    /// <summary>
    /// Resolves the startup <see cref="AppTheme"/>. A `--theme=light` / `--theme=dark` argument wins;
    /// otherwise the persisted dark-mode preference decides if present; if not set, defaults to matching system (<see cref="AppTheme.Unspecified"/>).
    /// </summary>
    // boundary: args are the raw OS command line (Environment.GetCommandLineArgs) at the process entry edge.
    public static AppTheme ResolveTheme(string[] args, PlainBool? storedIsDarkMode = null)
    {
        foreach (var arg in args)
        {
            if (!arg.StartsWith("--theme=", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            switch (arg[8..].ToLowerInvariant())
            {
                case "dark":
                    return AppTheme.Dark;
                case "light":
                    return AppTheme.Light;
            }
        }

        if (storedIsDarkMode is { } isDark)
        {
            return isDark.Value ? AppTheme.Dark : AppTheme.Light;
        }

        return AppTheme.Unspecified;
    }

    // boundary: args are the raw OS command line (Environment.GetCommandLineArgs) at the process entry edge.
    public static AppTheme ResolveExplicitTheme(string[] args)
    {
        return ResolveTheme(args, null);
    }
}
