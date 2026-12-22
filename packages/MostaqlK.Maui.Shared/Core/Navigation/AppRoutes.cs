using Microsoft.Maui.Controls;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Navigation;

/// <summary>
/// Single authoritative ground for all application navigation routes, query parameters,
/// and typed navigation dispatchers.
/// </summary>
public static class AppRoutes
{
    // Route Names (for Shell registration)
    public const string MainWindowPageName = "MainWindowPage";
    public const string MainPageName = "MainPage";
    public const string SettingsPanelName = "SettingsPanel";
    public const string AboutPageName = "AboutPage";
    public const string ProjectDetailsPageName = "ProjectDetailsPage";

    /// <summary>
    /// v4 profile entry form (R2.2 — the second writer of the one profile model). Registered as a
    /// DETAIL route like ProjectDetails, because an <c>ISourcePageContribution</c> navigates a relative
    /// route and absolute <c>//</c> routing to a non-ShellContent route throws.
    /// </summary>
    public const string ProfilePageName = AppRouteNames.ProfilePageName;
    /// <summary>
    /// Dev-only settings-shapes gallery (the CRAFT harness of the settings plugin system).
    /// Registered as a plain route and reachable only through <c>--default-page=settings-shapes</c>
    /// — never from the rail or any user-facing navigation.
    /// </summary>
    public const string SettingsShapesPageName = "SettingsShapesPage";

    // Query Parameter Keys
    public const string ProjectIdQueryParam = "projectId";
    public const string SourceIdQueryParam = "sourceId";

    // Typed Absolute Routes (Top-level Shell destinations)
    public static readonly AppRoutePath MainWindow = AppRoutePath.From(PlainString.From("//" + MainWindowPageName));
    public static readonly AppRoutePath Projects = MainWindow;
    public static readonly AppRoutePath Settings = AppRoutePath.From(PlainString.From("//" + SettingsPanelName));
    public static readonly AppRoutePath About = AppRoutePath.From(PlainString.From("//" + AboutPageName));
    public static readonly AppRoutePath Main = AppRoutePath.From(PlainString.From("//" + MainPageName));
    /// <summary>
    /// Registered via <c>Routing.RegisterRoute</c> (a detail route like ProjectDetails), so it
    /// navigates RELATIVE — absolute <c>//</c> routing to a non-ShellContent route throws.
    /// </summary>
    public static readonly AppRoutePath SettingsShapes = AppRoutePath.From(PlainString.From(SettingsShapesPageName));

    /// <summary>The active source's own profile page — one route, per-source content (R1.1).</summary>
    public static readonly AppRoutePath Profile = AppRoutePath.From(PlainString.From(ProfilePageName));

    // Parameterized Route Builders
    /// <summary>
    /// Details route for one source's project. The site's numeric id is only unique per source,
    /// so the composite is always carried; <c>sourceId</c> is omitted for the default source so
    /// deep links produced by older builds keep resolving.
    /// </summary>
    public static AppRoutePath ProjectDetails(SourceId source, SiteProjectId projectId) =>
        source == SourceId.LegacyDefaultSource
            ? AppRoutePath.From(PlainString.From($"{ProjectDetailsPageName}?{ProjectIdQueryParam}={projectId.Primitive.Value}"))
            : AppRoutePath.From(PlainString.From($"{ProjectDetailsPageName}?{SourceIdQueryParam}={Uri.EscapeDataString(source.ToString())}&{ProjectIdQueryParam}={projectId.Primitive.Value}"));

    public static AppRoutePath ProjectDetails(PlainString? projectId = null) =>
        string.IsNullOrWhiteSpace(projectId?.Value)
            ? AppRoutePath.From(PlainString.From(ProjectDetailsPageName))
            : AppRoutePath.From(PlainString.From($"{ProjectDetailsPageName}?{ProjectIdQueryParam}={projectId.Value.Value}"));

    /// <summary>
    /// Executes typed navigation on the current Shell instance.
    /// Safely switches to the main UI thread if not already running on it.
    /// </summary>
    public static async Task NavigateAsync(AppRoutePath route, PlainBool? animate = null)
    {
        var animateFlag = animate?.Value ?? true;
        if (Shell.Current is null || string.IsNullOrWhiteSpace(route.Primitive.Value))
        {
            return;
        }

        if (MainThread.IsMainThread)
        {
            await Shell.Current.GoToAsync(route.Primitive.Value, animateFlag).ConfigureAwait(false);
        }
        else
        {
            await MainThread.InvokeOnMainThreadAsync(() => Shell.Current.GoToAsync(route.Primitive.Value, animateFlag)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Extension method on Shell for typed route navigation.
    /// </summary>
    public static Task GoToAsync(this Shell shell, AppRoutePath route, PlainBool? animate = null)
    {
        ArgumentNullException.ThrowIfNull(shell);
        return shell.GoToAsync(route.Primitive.Value, animate?.Value ?? true);
    }
}
