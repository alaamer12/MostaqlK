using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Sources;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;
using MostaqlK.UI.PlatformComponents;
using MostaqlK.UI.Sheets;

namespace MostaqlK.Features.Sources;

/// <summary>
/// The mobile shell-chrome strip shown above the Feed, Profile, and Settings tabs: the
/// active-source badge (glyph + Arabic name, tap opens the switcher sheet) on the inline-start
/// side and the quick Dark/Light toggle on the inline-end side — the mobile counterpart of the
/// desktop <c>SourceRail</c>'s source tiles + theme button.
/// <para>
/// Self-contained like <c>SourceSwitchTiles</c>: services resolve lazily through
/// <see cref="IPlatformApplication.Current"/>'s provider (the pages host it with no ViewModel),
/// and repaints ride <see cref="BrandPalette.PaletteChanged"/> +
/// <see cref="ThemeTokens.TokensChanged"/> on the on-screen lifetime. A source switch is the
/// canonical <see cref="SourceMorph.ApplyOptimistic"/> triple — pure projection, never the
/// pipeline — so the feed re-reads through <c>GlobalAppStatusService</c> exactly like desktop.
/// </para>
/// </summary>
public sealed class SourceChromeBar : ContentView
{
    private readonly SourceRegistry? _registry;
    private readonly IBrandTokenProvider? _provider;
    private readonly ISettingsRepository? _settings;

    private readonly Border _sourceBadge;
    private readonly Grid _sourceBadgeGlyphHost;
    private readonly Label _sourceNameLabel;
    private readonly AppIcon _themeIcon;
    private bool _isOpeningSwitcher;

    /// <summary>Initializes a new instance of <see cref="SourceChromeBar"/>.</summary>
    public SourceChromeBar()
    {
        var services = IPlatformApplication.Current?.Services;
        _registry = services?.GetService<SourceRegistry>();
        _provider = services?.GetService<IBrandTokenProvider>();
        _settings = services?.GetService<ISettingsRepository>();

        _sourceBadgeGlyphHost = new Grid();
        _sourceNameLabel = new Label
        {
            FontFamily = "TajawalMedium",
            FontSize = 14,
            VerticalTextAlignment = TextAlignment.Center,
        };

        _sourceBadge = new Border
        {
            HeightRequest = 36,
            Padding = new Thickness(6, 4),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 18 },
            VerticalOptions = LayoutOptions.Center,
            Content = new HorizontalStackLayout
            {
                Spacing = 8,
                Children = { _sourceBadgeGlyphHost, _sourceNameLabel },
            },
        };
        var sourceBadgeTap = new TapGestureRecognizer();
        sourceBadgeTap.Tapped += (_, _) => _ = OpenSwitcherAsync();
        _sourceBadge.GestureRecognizers.Add(sourceBadgeTap);

        _themeIcon = new AppIcon
        {
            Icon = AppIconGlyph.Moon,
            FontSize = 16,
            HeightRequest = 20,
            WidthRequest = 20,
        };
        var themeButton = new Border
        {
            WidthRequest = 40,
            HeightRequest = 40,
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            VerticalOptions = LayoutOptions.Center,
            Content = _themeIcon,
        };
        var themeTap = new TapGestureRecognizer();
        themeTap.Tapped += (_, _) => OnThemeTapped();
        themeButton.GestureRecognizers.Add(themeTap);
        SemanticProperties.SetDescription(themeButton, "تبديل الوضع الليلي/النهاري");

        Content = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Children =
            {
                _sourceBadge,
                themeButton,
            },
        };
        Grid.SetColumn(themeButton, 1);

        Padding = new Thickness(12, 6, 12, 6);

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        RefreshChrome();
    }

    /// <summary>
    /// Wraps a tab page's content in a column grid with this bar pinned above it — the single
    /// mount every mobile tab shares, so the chrome never drifts per screen.
    /// </summary>
    public static Grid Wrap(View content)
    {
        var grid = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Star },
            },
        };
        var bar = new SourceChromeBar();
        Grid.SetRow(content, 1);
        grid.Children.Add(bar);
        grid.Children.Add(content);
        return grid;
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        BrandPalette.PaletteChanged += OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged += OnPaletteOrThemeChanged;
        RefreshChrome();
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
    }

    private void OnPaletteOrThemeChanged() => RefreshChrome();

    private void RefreshChrome()
    {
        RefreshSourceBadge();
        ApplyThemeChrome();
    }

    private void RefreshSourceBadge()
    {
        ISourceDescriptor? descriptor = null;
        if (_provider?.CurrentSource is { } active
            && _registry is not null
            && _registry.TryGet(active, out var found).Value)
        {
            descriptor = found;
        }

        _sourceBadgeGlyphHost.Children.Clear();
        _sourceNameLabel.Text = descriptor?.DisplayNameAr.Value ?? string.Empty;

        if (descriptor is null)
        {
            _sourceBadge.IsVisible = false;
            return;
        }

        _sourceBadge.IsVisible = true;
        _sourceBadgeGlyphHost.Children.Add(SourceChromeKit.BuildGlyphSquare(
            descriptor,
            MostaqlK.Types.Primitives.PositiveDouble.From(MostaqlK.Types.Primitives.PlainDouble.From(28))));

        // The badge names the ACTIVE source, so its ink follows the live brand text key — the
        // same choice the rail makes for its active tile name.
        _sourceNameLabel.TextColor = BrandPalette.BrandInk;
    }

    private void ApplyThemeChrome()
    {
        // Same token sources the rail chrome uses: surface/border chrome from ThemeTokens, the
        // glyph tint from the neutral text key. Moon stands for the toggle in both themes —
        // the sun raster does not exist yet (same documented compromise as SourceRail).
        _sourceBadge.BackgroundColor = ThemeTokens.SurfaceRaised;
        _sourceBadge.Stroke = ThemeTokens.GetBrush(PlainString.From("Border"));
        _themeIcon.TextColor = ThemeTokens.TextPrimary;
    }

[MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SourceChromeBar.OpenSwitcherAsync")]
    private async Task OpenSwitcherAsync()
    {
        if (_isOpeningSwitcher)
        {
            return;
        }

        var sheets = IPlatformApplication.Current?.Services?.GetService<IMobileSheetService>();
        if (sheets is null)
        {
            return;
        }

        _isOpeningSwitcher = true;
        try
        {
            await sheets.ShowSourceSwitcherAsync(_provider?.CurrentSource, selectedId =>
            {
                if (_registry is not null && _provider is not null && _settings is not null
                    && IPlatformApplication.Current?.Services?.GetService<GlobalAppStatusService>() is { } status)
                {
                    SourceMorphTransition.Run(
                        _sourceBadge,
                        null,
                        () => SourceMorph.ApplyOptimistic(_settings, status, _provider, selectedId),
                        SourceMorphTransition.SourceMorphDurationMs);
                }

                return Task.CompletedTask;
            });
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SourceChromeBar.OpenSwitcherAsync"), ex);
        }
        finally
        {
            _isOpeningSwitcher = false;
        }
    }

    /// <summary>
    /// Quick Dark/Light toggle — behavior-identical relocation of the rail's theme button and the
    /// Settings dark-mode row: the same global <see cref="SettingsKeys.IsDarkMode"/> write (deferred
    /// off the tap frame via <see cref="SourceMorph.DeferSet"/>) then the same
    /// <see cref="Application.UserAppTheme"/> funnel every theme setter rides, so
    /// <c>BrandPalette</c>/<c>ThemeTokens</c> repaint and this bar refreshes through the events.
    /// </summary>
    private void OnThemeTapped()
    {
        var isDark = Application.Current?.RequestedTheme != AppTheme.Dark;
        SourceMorphTransition.Run(
            _themeIcon,
            null,
            () =>
            {
                SourceMorph.DeferSet(_settings, SettingsKeys.IsDarkMode, isDark);

                if (Application.Current is { } app)
                {
                    app.UserAppTheme = isDark ? AppTheme.Dark : AppTheme.Light;
                }
            },
            SourceMorphTransition.ThemeMorphDurationMs);
    }
}
