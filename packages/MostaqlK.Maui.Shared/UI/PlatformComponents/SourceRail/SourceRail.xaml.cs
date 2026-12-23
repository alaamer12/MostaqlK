using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Sources;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;

namespace MostaqlK.UI.PlatformComponents.SourceRail;

/// <summary>
/// The v3 shell rail (contract §3): a 64px icon-only vertical strip that replaces the 256px
/// labelled <c>AppSidebar</c> on desktop. Top→bottom, exactly like the approved mockups
/// (<c>design/surfaces/desktop/pages/projects.html</c> "icon-rail"): brand mark ·
/// separator · source tiles (<see cref="SourceSwitchTiles"/> in its icon-only form — tap =
/// <see cref="SourceMorph.Apply"/>, instant, no reveal animation) · separator · section buttons
/// (المشاريع · البحث المتقدم · الإعدادات · حول التطبيق) · the ACTIVE source's contributed pages
/// (<see cref="SourceContributionRegistry.PagesFor"/> — growth without branches) · spacer ·
/// notification bell (unread pill) · theme toggle.
/// </summary>
/// <remarks>
/// Rules honored: every brand pixel routes through the B1 DynamicResource keys
/// (<c>Brand/BrandInk/BrandSoft/OnBrand/BrandLink</c>) — zero inline brand hex; no `source == id`
/// branch anywhere; the rail rides the shared <see cref="RailWidths"/> token; AutomationIds keep
/// the <c>Sidebar_*</c> names the UI tests already assert; theme toggle persists through the same
/// <see cref="SettingsKeys.IsDarkMode"/> path the sidebar row used. Event-lifetime rule: the
/// app-lifetime publishers (<c>RequestedThemeChanged</c>, <see cref="BrandPalette.PaletteChanged"/>)
/// are subscribed on Loaded and released on Unloaded, because a fresh rail is built per realized
/// host page. Zero animations (<c>docs/contract/animation_safety.md</c>; reveal is a later wave).
/// </remarks>
public partial class SourceRail : ContentView
{
    // Mockup `.rail-btn { color: var(--ink-3) }` neutral inactive ink (state chrome, never brand):
    // projects.html tokens — light #64748b, dark #94a3b8.

    // Mockup `.rail-btn:hover { background: var(--surface-2); color: var(--ink-1) }` — the hover
    // box is the 44px rounded button surface itself (NOT the full 64px cell, which is what the
    // old PressableEffect highlight painted: a square-cornered full-width band).

    public static readonly BindableProperty ActivePageProperty = BindableProperty.Create(
        nameof(ActivePage), typeof(RailPage), typeof(SourceRail), RailPage.None,
        propertyChanged: OnActivePageChanged);

    public static readonly BindableProperty UnreadCountProperty = BindableProperty.Create(
        nameof(UnreadCount), typeof(int), typeof(SourceRail), 0,
        propertyChanged: OnUnreadCountChanged);

    /// <summary>Which section button carries the active (brand-soft + indicator bar) treatment.</summary>
    public RailPage ActivePage
    {
        get => (RailPage)GetValue(ActivePageProperty);
        set => SetValue(ActivePageProperty, value);
    }

    /// <summary>Live unread-notification count; &gt;0 paints the pill on the bell.</summary>
    public int UnreadCount
    {
        get => (int)GetValue(UnreadCountProperty);
        set => SetValue(UnreadCountProperty, value);
    }

    public event EventHandler? ProjectsClicked;
    public event EventHandler? AdvancedSearchClicked;
    public event EventHandler? SettingsClicked;
    public event EventHandler? AboutClicked;
    public event EventHandler? NotificationsClicked;

    /// <summary>
    /// Raised after a source tile tap has switched the app's active projection (the global triple
    /// already ran inside <see cref="SourceSwitchTiles"/> via the canonical
    /// <see cref="MostaqlK.Services.SourceMorph.Apply"/>); a host that owns a source-scoped surface
    /// (the projects feed) uses this to re-point its own data.
    /// </summary>
    public event EventHandler<SourceId>? SourceChanged;

    public SourceRail()
    {
        InitializeComponent();

        LoadBrandMark();
        Avatar.AvatarClicked += OnAvatarClicked;

        // Hover tooltips + accessibility names, straight from the mockup `.tip` strings — the
        // icon-only rail must stay as scannable as the labelled sidebar it replaces (contract §11.11).
        AttachLabels(ProjectsHit, "المشاريع");
        AttachLabels(AdvancedSearchHit, "البحث المتقدم");
        AttachLabels(SettingsHit, "الإعدادات");
        AttachLabels(AboutHit, "حول التطبيق");
        AttachLabels(NotificationsHit, "التنبيهات");
        AttachLabels(ThemeHit, "الوضع الداكن");

        // Mockup hover: `.rail-btn:hover { background: var(--surface-2); color: var(--ink-1) }` on
        // the 44×44 radius-12 button surface (active rows keep their brand treatment — CSS gives
        // .active the later rule). The hit Button fills the cell, so it is the reliable enter/exit
        // source; the Border is the visual that changes.
        AttachRailHover(ProjectsHit, ProjectsButton, ProjectsIcon, () => ActivePage == RailPage.Projects);
        AttachRailHover(AdvancedSearchHit, AdvancedSearchButton, AdvancedSearchIcon, () => ActivePage == RailPage.AdvancedSearch);
        AttachRailHover(SettingsHit, SettingsButton, SettingsIcon, () => ActivePage == RailPage.Settings);
        AttachRailHover(AboutHit, AboutButton, AboutIcon, () => ActivePage == RailPage.About);
        AttachRailHover(NotificationsHit, NotificationsButton, NotificationsIcon, () => false);
        AttachRailHover(ThemeHit, ThemeButton, ThemeIcon, () => false);

        ApplyActiveState();
        UpdateUnreadBadge();

        Loaded += OnRailLoaded;
        Unloaded += OnRailUnloaded;
    }

    private static void AttachLabels(View target, string labelAr)
    {
        ToolTipProperties.SetText(target, labelAr);
        SemanticProperties.SetDescription(target, labelAr);
    }

    /// <summary>
    /// Paints the user's own identity into the rail head cell (v4 D22/D23): the photo this source has,
    /// else initials from the stored username, else the dot. Resolved from the container per call
    /// rather than captured at construction, because the rail is built before the pipeline and outlives
    /// every source switch — the same live-resolution rule the feed follows after a morph.
    /// </summary>
    public void RefreshAvatar()
    {
        var services = IPlatformApplication.Current?.Services;
        var profiles = services?.GetService<MostaqlK.Infrastructure.Database.IUserProfileRepository>();
        var avatars = services?.GetService<MostaqlK.Services.IProfileAvatarStore>();
        var status = services?.GetService<MostaqlK.Services.GlobalAppStatusService>();
        if (profiles is null || avatars is null || status is null)
        {
            return;
        }

        var source = status.ActiveSource;
        Avatar.PhotoPath = avatars.TryGetPhotoPath(source)?.Primitive.Value;
        _ = RefreshInitialsAsync(profiles, source);
    }

    private async Task RefreshInitialsAsync(
        MostaqlK.Infrastructure.Database.IUserProfileRepository profiles, SourceId source)
    {
        try
        {
            var read = await profiles.GetAsync(source).ConfigureAwait(false);
            var username = read.IsOk.Value ? read.Value?.Username?.Value : null;
            // The rail is 64px wide and the cell 40: two letters, taken from the name's first words,
            // is all the mockup's own avatar stage ever shows.
            Avatar.Initials = InitialsOf(username);
        }
        catch (Exception ex)
        {
            // An avatar is decoration; it must never become a crash path or a stuck spinner.
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("SourceRail.AvatarRead"), PlainString.From("E"), new { error = ex.Message });
        }
    }

    private static string? InitialsOf(string? username)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return null;
        }

        var words = username.Split(new[] { ' ', '-', '_', '.' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return username.Length <= 2 ? username : username[..2];
        }

        return words.Length == 1
            ? words[0].Length <= 2 ? words[0] : words[0][..2]
            : new string(new[] { words[0][0], words[1][0] });
    }

    /// <summary>
    /// The head cell opens this source's own profile page. It navigates here rather than raising an
    /// event for four host layouts to forward, because the rail already resolves contributed page
    /// routes itself (the contribution cells below) and the target is the same for every host.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SourceRail.OnAvatarClicked")]
    private async void OnAvatarClicked(object? sender, EventArgs e)
    {
        try
        {
            await MostaqlK.Core.Navigation.AppRoutes.NavigateAsync(MostaqlK.Core.Navigation.AppRoutes.Profile).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SourceRail.Avatar.NavigateFault"), ex);
        }
    }

    /// <summary>
    /// Paints the app's circular logo into the rail's top brand mark. <c>logo.png</c> is deployed as
    /// a raw file under <c>Resources/Images/</c> (it is deliberately excluded from the MauiImage
    /// resizetizer so the toast sender can reference it by path), so — like the toasts and the
    /// <c>AppIcon</c> rasters — it is loaded by absolute path with a file-existence guard rather
    /// than by resource name (which silently fails on this unpackaged Windows build).
    /// </summary>
    private void LoadBrandMark()
    {
        var logoPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Resources", "Images", "logo.png");
        if (File.Exists(logoPath))
        {
            BrandMarkImage.Source = ImageSource.FromFile(logoPath);
        }
    }

    /// <summary>Wire the mockup's 44px hover box onto one rail cell (see the constructor call).</summary>
    private void AttachRailHover(View hit, Border row, TintableIcon icon, Func<bool> isActive)
    {
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) =>
        {
            if (isActive())
            {
                return;
            }

            row.BackgroundColor = MostaqlK.UI.DesignSystem.Tokens.ThemeTokens.SurfaceHover;
            icon.TintColor = MostaqlK.UI.DesignSystem.Tokens.ThemeTokens.TextPrimary;
        };
        pointer.PointerExited += (_, _) =>
        {
            if (isActive())
            {
                return;
            }

            RestoreInactiveRow(row, icon);
        };
        hit.GestureRecognizers.Add(pointer);
    }

    private static void RestoreInactiveRow(Border row, TintableIcon icon)
    {
        row.BackgroundColor = Colors.Transparent;
        icon.TintColor = MostaqlK.UI.DesignSystem.Tokens.ThemeTokens.TextMuted;
    }

    private void OnTilesSourceChanged(object? sender, SourceId source)
    {
        // A profile is per source (R1.1), so the head cell must repaint with the new identity — never
        // carry the other site's photo or initials across the switch.
        RefreshAvatar();
        RebuildContributions();
        SourceChanged?.Invoke(this, source);
    }

    /// <summary>
    /// Re-renders the ACTIVE source's contributed rail pages, in registry order, after the standard
    /// sections. Presence/absence is pure data: <c>PagesFor</c> returns the active source's
    /// contributions (empty for a source that ships none), so a new/dev-fake source grows the rail
    /// with zero shared-code change and this never branches on a source id (contract §10).
    /// </summary>
    private void RebuildContributions()
    {
        ContributionNavHost.Children.Clear();

        var registry = IPlatformApplication.Current?.Services.GetService<SourceContributionRegistry>();
        var provider = IPlatformApplication.Current?.Services.GetService<IBrandTokenProvider>();
        if (registry is null || provider is null)
        {
            ContributionNavHost.IsVisible = false;
            return;
        }

        var items = SourceRailContributionProjection.Project(registry.PagesFor(provider.CurrentSource));
        foreach (var item in items)
        {
            ContributionNavHost.Children.Add(BuildContributionCell(item));
        }

        ContributionNavHost.IsVisible = items.Count > 0;
    }

    private View BuildContributionCell(SourceRailContributionItem item)
    {
        // Same rail-btn anatomy as the static sections: full-rail-width cell, 44px visual,
        // transparent Button overlay carrying the AutomationId + click (Border + tap never
        // surfaces one to Windows UI Automation — dotnet/maui#4715).
        var glyph = new Label
        {
            Text = item.Glyph.Value,
            FontFamily = "TajawalBold",
            FontSize = 17,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            WidthRequest = RailWidths.TileSize,
            HeightRequest = RailWidths.TileSize,
        };
        glyph.SetDynamicResource(Label.TextColorProperty, BrandPalette.BrandLinkKey);

        var border = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            WidthRequest = RailWidths.TileSize,
            HeightRequest = RailWidths.TileSize,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };

        var hit = new Button
        {
            BackgroundColor = Colors.Transparent,
            BorderWidth = 0,
            Text = string.Empty,
            Padding = 0,
            Margin = 0,
            FontFamily = "TajawalMedium",
        };
        hit.AutomationId = $"Sidebar_Contribution_{item.Route.Value}";
        ToolTipProperties.SetText(hit, item.TitleAr.Value);
        SemanticProperties.SetDescription(hit, item.TitleAr.Value);
        hit.Clicked += async (_, _) => await AppRoutes.NavigateAsync(MostaqlK.Types.Brands.AppRoutePath.From(item.Route)).ConfigureAwait(false);

        var cell = new Grid
        {
            WidthRequest = RailWidths.Width,
            HeightRequest = RailWidths.TileSize,
            HorizontalOptions = LayoutOptions.Center,
        };
        // The glyph itself centers in the 44px button; the border is the hover/press surface.
        cell.Children.Add(border);
        cell.Children.Add(glyph);
        cell.Children.Add(hit);
        return cell;
    }

    private void OnRailLoaded(object? sender, EventArgs e)
    {
        // Bound to the on-screen lifetime on purpose: Application is an app-lifetime publisher, so a
        // constructor subscription would root every rail this process ever builds — a new one per
        // realized host page. Re-applying here also catches a theme flip while the rail was off screen.
        if (Application.Current is { } app)
        {
            app.RequestedThemeChanged -= OnRequestedThemeChanged;
            app.RequestedThemeChanged += OnRequestedThemeChanged;
        }

        RefreshAvatar();

        // The active-row ink reads the live brand palette, so a source morph must re-apply the row
        // states too — same on-screen lifetime as the theme subscription above.
        BrandPalette.PaletteChanged -= OnPaletteChanged;
        BrandPalette.PaletteChanged += OnPaletteChanged;

        ApplyActiveState();

        // A switch from another page's rail (while this one was off-screen) may have changed the
        // active source; re-project the contributed rows so the rail matches the live identity.
        RebuildContributions();
    }

    private void OnRailUnloaded(object? sender, EventArgs e)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeChanged -= OnRequestedThemeChanged;
        }

        BrandPalette.PaletteChanged -= OnPaletteChanged;
    }

    private void OnRequestedThemeChanged(object? sender, AppThemeChangedEventArgs e)
    {
        ApplyActiveState();
    }

    private void OnPaletteChanged()
    {
        ApplyActiveState();
    }

    private static void OnActivePageChanged(BindableObject bindable, object oldValue, object newValue)
    {
        ((SourceRail)bindable).ApplyActiveState();
    }

    private static void OnUnreadCountChanged(BindableObject bindable, object oldValue, object newValue)
    {
        ((SourceRail)bindable).UpdateUnreadBadge();
    }

    private void UpdateUnreadBadge()
    {
        var count = UnreadCount;
        UnreadBadge.IsVisible = count > 0;
        UnreadBadgeLabel.Text = count > 9 ? "9+" : count.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private void ApplyActiveState()
    {
        SetRowState(ProjectsButton, ProjectsIcon, ProjectsActiveBar, ActivePage == RailPage.Projects);
        SetRowState(AdvancedSearchButton, AdvancedSearchIcon, AdvancedSearchActiveBar, ActivePage == RailPage.AdvancedSearch);
        SetRowState(SettingsButton, SettingsIcon, SettingsActiveBar, ActivePage == RailPage.Settings);
        SetRowState(AboutButton, AboutIcon, AboutActiveBar, ActivePage == RailPage.About);

        // Mockup swaps the theme toggle moon↔sun (fa-regular fa-moon ↔ fa-sun); the bell carries
        // no active state, so both just re-project the inactive ink on every theme/palette pass.
        ThemeIcon.Icon = Application.Current?.RequestedTheme == AppTheme.Dark
            ? AppIconGlyph.Sun
            : AppIconGlyph.Moon;
        RestoreInactiveRow(NotificationsButton, NotificationsIcon);
        RestoreInactiveRow(ThemeButton, ThemeIcon);
    }

    /// <summary>
    /// Mockup `.rail-btn.active { background: var(--brand-soft); color: var(--brand-ink) }` + the
    /// 3px inline-start bar. The wash, the bar and the icon ink all read the live brand palette —
    /// the nav icons are <see cref="TintableIcon"/> vectors now, so the active ink follows the
    /// active source's brand-ink in both themes (the old raster AppIcon could only ever show the
    /// baked mostaql-blue "_active" PNG) — re-applied on theme flip and
    /// <see cref="BrandPalette.PaletteChanged"/>.
    /// </summary>
    private static void SetRowState(Border row, TintableIcon icon, BoxView bar, bool isActive)
    {
        bar.IsVisible = isActive;

        if (isActive)
        {
            row.RemoveDynamicResource(BackgroundColorProperty);
            row.SetDynamicResource(BackgroundColorProperty, BrandPalette.BrandSoftKey);
            icon.TintColor = BrandPalette.BrandInk;
        }
        else
        {
            row.RemoveDynamicResource(BackgroundColorProperty);
            RestoreInactiveRow(row, icon);
        }
    }

    // --------------------------------------------------------------------------- section clicks

    [TraceInteraction("Sidebar_ProjectsButton")]
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Rethrown, Label = "Sidebar_ProjectsButton")]
    private void OnProjectsClicked(object? sender, EventArgs e)
    {
        using var _ = TraceScope.Begin(PlainString.From("Sidebar_ProjectsButton"));
        try
        {
            ProjectsClicked?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _.MarkFaulted(ex);
            throw;
        }
    }

    [TraceInteraction("Sidebar_AdvancedSearchButton")]
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Rethrown, Label = "Sidebar_AdvancedSearchButton")]
    private void OnAdvancedSearchClicked(object? sender, EventArgs e)
    {
        using var _ = TraceScope.Begin(PlainString.From("Sidebar_AdvancedSearchButton"));
        try
        {
            AdvancedSearchClicked?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _.MarkFaulted(ex);
            throw;
        }
    }

    [TraceInteraction("Sidebar_SettingsButton")]
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Rethrown, Label = "Sidebar_SettingsButton")]
    private void OnSettingsClicked(object? sender, EventArgs e)
    {
        using var _ = TraceScope.Begin(PlainString.From("Sidebar_SettingsButton"));
        try
        {
            SettingsClicked?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _.MarkFaulted(ex);
            throw;
        }
    }

    [TraceInteraction("Sidebar_AboutButton")]
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Rethrown, Label = "Sidebar_AboutButton")]
    private void OnAboutClicked(object? sender, EventArgs e)
    {
        using var _ = TraceScope.Begin(PlainString.From("Sidebar_AboutButton"));
        try
        {
            AboutClicked?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _.MarkFaulted(ex);
            throw;
        }
    }

    [TraceInteraction("Sidebar_NotificationsButton")]
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Rethrown, Label = "Sidebar_NotificationsButton")]
    private void OnNotificationsClicked(object? sender, EventArgs e)
    {
        using var _ = TraceScope.Begin(PlainString.From("Sidebar_NotificationsButton"));
        try
        {
            NotificationsClicked?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _.MarkFaulted(ex);
            throw;
        }
    }

    [TraceInteraction("Sidebar_DarkModeToggle")]
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Rethrown, Label = "Sidebar_DarkModeToggle")]
    private void OnThemeClicked(object? sender, EventArgs e)
    {
        // Behavior-identical relocation of the AppSidebar dark-mode row: the same global (not
        // per-source) key SettingsViewModel writes, then the same UserAppTheme funnel every theme
        // setter in the app — including BrandPalette's repaint — already rides. The change itself
        // stays a single atomic mutation; SourceMorphTransition is a presentation wrapper around it
        // (contract §4.2), instant under reduced motion / off Windows, so behavior never changes.
        using var _ = TraceScope.Begin(PlainString.From("Sidebar_DarkModeToggle"));
        try
        {
            static void ApplyTheme()
            {
                var isDark = Application.Current?.RequestedTheme != AppTheme.Dark;

                // Click-path dev30: the theme write joins the rail's deferred-persistence queue
                // (ordered last-wins, flushed on window close) so the click frame never pays the
                // synchronous preferences.dat write. The repaint below stays synchronous — it IS
                // the optimistic paint the reveal animates over.
                MostaqlK.Services.SourceMorph.DeferSet(
                    IPlatformApplication.Current?.Services.GetService<ISettingsRepository>(),
                    SettingsKeys.IsDarkMode,
                    isDark);

                if (Application.Current is { } app)
                {
                    app.UserAppTheme = isDark ? AppTheme.Dark : AppTheme.Light;
                }
            }

            SourceMorphTransition.Run(ThemeHit, targetRegion: null, ApplyTheme, SourceMorphTransition.ThemeMorphDurationMs);
        }
        catch (Exception ex)
        {
            _.MarkFaulted(ex);
            throw;
        }
    }
}

/// <summary>
/// The rail's own section vocabulary. Kept independent of the legacy <c>SidebarPage</c> enum so the
/// superseded sidebar can evolve or retire without dragging the rail's contract with it.
/// </summary>
public enum RailPage
{
    None,
    Projects,
    AdvancedSearch,
    Settings,
    About,
}
