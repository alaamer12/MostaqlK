using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK;

/// <summary>
/// Mobile counterpart of the desktop <c>StartupNavigation</c>: parses launch arguments
/// (<c>--key=value</c>) and resolves which screen the shell should present on load.
/// Design-mockup page names (<c>design/surfaces/mobile/pages/*.html</c>) are the vocabulary:
/// <c>--default-page=projects</c>, <c>--default-page=project-details</c>, etc. Pages that do not
/// exist yet resolve to <see cref="MobileStartupPage.None"/> so the shell stays on its default tab
/// until the screen is built — the parity matrix records them as MISSING, never silently aliased.
/// </summary>
public enum MobileStartupPage
{
    None,
    Projects,
    Home,
    More,
    Search,
    Profile,
    Info,
    Notifications,
    ProjectDetails,
    Saved,
    Onboarding,
    ProfileEdit,
}

public sealed record MobileStartupNavigation(MobileStartupPage DefaultPage, SiteProjectId? ProjectId, SourceId? SourceId)
{
    // boundary: args are flattened launch arguments or the process command line on headless targets.
    public static MobileStartupNavigation FromArguments(IReadOnlyList<PlainString> args)
    {
        var page = MobileStartupPage.None;
        SiteProjectId? projectId = null;
        SourceId? sourceId = null;

        foreach (var plainArg in args)
        {
            var arg = plainArg.Value;
            if (arg.StartsWith("--default-page=", StringComparison.OrdinalIgnoreCase))
            {
                page = arg["--default-page=".Length..].ToLowerInvariant() switch
                {
                    "projects" => MobileStartupPage.Projects,
                    "home" => MobileStartupPage.Home,
                    "more" => MobileStartupPage.More,
                    "search" => MobileStartupPage.Search,
                    "profile" => MobileStartupPage.Profile,
                    "info" => MobileStartupPage.Info,
                    "notifications" => MobileStartupPage.Notifications,
                    "project-details" => MobileStartupPage.ProjectDetails,
                    "saved" => MobileStartupPage.Saved,
                    "onboarding" => MobileStartupPage.Onboarding,
                    "profile-edit" => MobileStartupPage.ProfileEdit,
                    _ => MobileStartupPage.None,
                };
            }
            else if (arg.StartsWith("--project-id=", StringComparison.OrdinalIgnoreCase)
                && long.TryParse(arg["--project-id=".Length..], System.Globalization.CultureInfo.InvariantCulture, out var id)
                && SiteProjectId.TryFrom(PlainLong.From(id), out var parsedProjectId))
            {
                projectId = parsedProjectId;
            }
            else if (arg.StartsWith("--source-id=", StringComparison.OrdinalIgnoreCase)
                && Types.Brands.SourceId.TryFrom(PlainString.From(arg["--source-id=".Length..]), out var parsedSourceId))
            {
                sourceId = parsedSourceId;
            }
        }

        return new MobileStartupNavigation(page, projectId, sourceId);
    }

    /// <summary>
    /// Resolves the startup <see cref="AppTheme"/>. A <c>--theme=light|dark</c> argument wins;
    /// otherwise the persisted dark-mode preference decides if present; if not set, defaults to
    /// matching system (<see cref="AppTheme.Unspecified"/>). Mirrors the desktop contract.
    /// </summary>
    // boundary: args are the flattened launch-intent extras or process command line at the entry edge.
    public static AppTheme ResolveTheme(IReadOnlyList<PlainString> args, PlainBool? storedIsDarkMode = null)
    {
        foreach (var plainArg in args)
        {
            var arg = plainArg.Value;
            if (!arg.StartsWith("--theme=", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            switch (arg["--theme=".Length..].ToLowerInvariant())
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
}
