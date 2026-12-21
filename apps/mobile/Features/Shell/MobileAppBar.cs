using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Sources;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.Chrome;

/// <summary>
/// The mockup's shared top chrome (assets/v4-shell.js headerHTML): avatar → profile,
/// platform pill → source switcher, bell → notifications inbox, theme toggle. Self-contained —
/// resolves <see cref="MobileChromeState"/> lazily through the app provider like
/// <see cref="SourceChromeBar"/> did, and repaints on palette/token changes.
/// </summary>
public sealed class MobileAppBar : ContentView
{
    private readonly MobileChromeState? _state;
    private readonly Border _avatarBorder;
    private readonly Label _avatarText;
    private readonly FaIcon _avatarGlyph;
    private readonly Image _avatarImage;
    private readonly Border _pill;
    private readonly Label _pillName;
    private readonly BoxView _pillLiveDot;
    private readonly Border _notifDot;
    private readonly FaIcon _themeIcon;
    private bool _isOpeningSwitcher;

    public MobileAppBar()
    {
        _state = IPlatformApplication.Current?.Services?.GetService<MobileChromeState>();

        _avatarText = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 13,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            TextColor = BrandPalette.BrandInk,
            IsVisible = false,
        };
        _avatarGlyph = new FaIcon
        {
            Icon = FaGlyph.User,
            FontSize = 15,
            TextColor = ThemeTokens.TextMuted,
            IsVisible = false,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        _avatarImage = new Image
        {
            Source = "v4_me_avatar.png",
            Aspect = Aspect.AspectFit,
            IsVisible = false,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
        };
        // .me-avatar .status-dot — 10px positive dot with a 2px surface ring (14px total).
        var avatarDot = new Grid
        {
            WidthRequest = 14,
            HeightRequest = 14,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, -3, -3),
            Children =
            {
                new BoxView { Color = ThemeTokens.Surface, CornerRadius = 7 },
                new BoxView
                {
                    WidthRequest = 10,
                    HeightRequest = 10,
                    CornerRadius = 5,
                    Color = ThemeTokens.Positive,
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.Center,
                },
            },
        };
        _avatarBorder = new Border
        {
            WidthRequest = 36,
            HeightRequest = 36,
            StrokeShape = new RoundRectangle { CornerRadius = 18 },
            StrokeThickness = 2,
            Padding = 0,
            Content = new Grid
            {
                Children = { _avatarText, _avatarGlyph, _avatarImage, avatarDot },
            },
        };
        var avatarTap = new TapGestureRecognizer();
        avatarTap.Tapped += (_, _) => _ = GoToAsync("//ProfilePage");
        _avatarBorder.GestureRecognizers.Add(avatarTap);
        SemanticProperties.SetDescription(_avatarBorder, "ملفك الشخصي");

        var tile = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 13,
            WidthRequest = 24,
            HeightRequest = 24,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
        };
        tile.SetBinding(Label.TextProperty, new Binding(nameof(MobileChromeState.SourceTile), source: _state));
        tile.SetBinding(Label.BackgroundColorProperty, new Binding(nameof(MobileChromeState.SourceTileBackground), source: _state));
        tile.SetBinding(Label.TextColorProperty, new Binding(nameof(MobileChromeState.SourceTileForeground), source: _state));
        var tileBorder = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 7 },
            StrokeThickness = 0,
            Padding = 0,
            Content = tile,
        };

        _pillName = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 13.5,
            VerticalOptions = LayoutOptions.Center,
            TextColor = ThemeTokens.TextPrimary,
        };
        _pillName.SetBinding(Label.TextProperty, new Binding(nameof(MobileChromeState.SourceName), source: _state));

        _pillLiveDot = new BoxView
        {
            WidthRequest = 7,
            HeightRequest = 7,
            CornerRadius = 3.5,
            VerticalOptions = LayoutOptions.Center,
        };

        var chevron = new FaIcon
        {
            Icon = FaGlyph.ChevronDown,
            FontSize = 10,
            TextColor = ThemeTokens.TextFaint,
            VerticalOptions = LayoutOptions.Center,
        };

        _pill = new Border
        {
            HeightRequest = 36,
            BackgroundColor = Design.V4.Surface2,
            Stroke = Design.V4.Line,
            Padding = new Thickness(11, 4, 10, 4),
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            StrokeThickness = 1,
            VerticalOptions = LayoutOptions.Center,
            Content = new HorizontalStackLayout
            {
                Spacing = 7,
                Children = { tileBorder, _pillName, _pillLiveDot, chevron },
            },
        };
        var pillTap = new TapGestureRecognizer();
        pillTap.Tapped += (_, _) => _ = OpenSwitcherAsync();
        _pill.GestureRecognizers.Add(pillTap);
        SemanticProperties.SetDescription(_pill, "تغيير المنصة");

        var bell = BuildIconButton(FaGlyph.Bell, "التنبيهات", (_, _) => _ = GoToAsync("//NotificationsPage"));
        // .icon-btn .notif-dot — 6.5px brand dot ringed by 1.5px surface, top 8 / inline-end 8.
        _notifDot = new Border
        {
            WidthRequest = 6.5,
            HeightRequest = 6.5,
            BackgroundColor = BrandPalette.Brand,
            Stroke = ThemeTokens.Surface,
            StrokeThickness = 1.5,
            StrokeShape = new RoundRectangle { CornerRadius = 3.25 },
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, 8, 8, 0),
            IsVisible = false,
        };
        var bellHost = new Grid { Children = { bell, _notifDot } };

        _themeIcon = new FaIcon
        {
            Icon = FaGlyph.Moon,
            FontSize = 15,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center,
        };
        var themeButton = BuildIconChrome(_themeIcon, "تبديل الوضع الداكن", (_, _) => OnThemeTapped());

        var iconsGroup = new HorizontalStackLayout
        {
            Spacing = 2,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Center,
            Children = { bellHost, themeButton },
        };
        Grid.SetColumn(iconsGroup, 2);

        var barGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Padding = new Thickness(14, 10, 14, 10),
            Children =
            {
                _avatarBorder,
                _pill,
                iconsGroup,
            },
        };
        Grid.SetColumn(_pill, 1);

        // .app-bar { border-bottom: 1px solid var(--line) } — hairline under the chrome row.
        Content = new VerticalStackLayout
        {
            Spacing = 0,
            Children =
            {
                barGrid,
                new BoxView { HeightRequest = 1, Color = ThemeTokens.Border, HorizontalOptions = LayoutOptions.Fill },
            },
        };

        BackgroundColor = ThemeTokens.Surface;
        MinimumHeightRequest = 58;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private static Border BuildIconChrome(View content, string description, EventHandler<TappedEventArgs> onTap)
    {
        var border = new Border
        {
            WidthRequest = 36,
            HeightRequest = 36,
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            VerticalOptions = LayoutOptions.Center,
            Content = content,
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += onTap;
        border.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(border, description);
        return border;
    }

    private Border BuildIconButton(FaGlyph glyph, string description, EventHandler<TappedEventArgs> onTap)
    {
        var icon = new FaIcon
        {
            Icon = glyph,
            FontSize = 15,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center,
        };
        return BuildIconChrome(icon, description, onTap);
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        BrandPalette.PaletteChanged += OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged += OnPaletteOrThemeChanged;
        Application.Current!.RequestedThemeChanged += OnThemeSystemChanged;
        RefreshChrome();
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
        if (Application.Current is { } app)
        {
            app.RequestedThemeChanged -= OnThemeSystemChanged;
        }
    }

    private void OnThemeSystemChanged(object? sender, AppThemeChangedEventArgs e) => RefreshChrome();
    private void OnPaletteOrThemeChanged() => RefreshChrome();

    private void RefreshChrome()
    {
        if (_state is null)
        {
            return;
        }

        _state.RefreshTheme();
        _state.RefreshPolling();
        _state.RefreshAvatar();

        var isDark = _state.IsDark;
        _themeIcon.Icon = isDark ? FaGlyph.Sun : FaGlyph.Moon;
        _themeIcon.TextColor = ThemeTokens.TextMuted;

        var polling = _state.PollingActive;
        _pillLiveDot.Color = polling ? ThemeTokens.Positive : ThemeTokens.Danger;

        _notifDot.IsVisible = _state.UnreadNotifications > 0;

        // Avatar: photo → brand-soft disc (the mockup's default SVG avatar is a flat
        // illustration we approximate with the brand disc + glyph), initials → letters,
        // none → dashed user glyph.
        _avatarBorder.Stroke = BrandPalette.Brand;
        _avatarBorder.BackgroundColor = BrandPalette.BrandSoft;
        switch (_state.AvatarVariant)
        {
            case "initials":
                _avatarText.Text = _state.AvatarInitials;
                _avatarText.IsVisible = true;
                _avatarGlyph.IsVisible = false;
                _avatarImage.IsVisible = false;
                break;
            case "none":
                _avatarText.IsVisible = false;
                _avatarGlyph.IsVisible = true;
                _avatarGlyph.TextColor = ThemeTokens.TextMuted;
                _avatarImage.IsVisible = false;
                break;
            default:
                _avatarText.IsVisible = false;
                _avatarGlyph.IsVisible = false;
                _avatarImage.IsVisible = true;
                break;
        }

        BackgroundColor = ThemeTokens.Surface;
    }

    private void OnThemeTapped()
    {
        var isDark = Application.Current?.RequestedTheme != AppTheme.Dark;
        SourceMorph.DeferSet(
            IPlatformApplication.Current?.Services?.GetService<ISettingsRepository>(),
            SettingsKeys.IsDarkMode, isDark);
        if (Application.Current is { } app)
        {
            app.UserAppTheme = isDark ? AppTheme.Dark : AppTheme.Light;
        }
    }

    private static async Task GoToAsync(string route)
    {
        try
        {
            if (Shell.Current is { } shell)
            {
                await shell.GoToAsync(route);
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobileAppBar.GoToAsync"), ex);
        }
    }

    private async Task OpenSwitcherAsync()
    {
        if (_isOpeningSwitcher || Shell.Current?.Navigation is not { } nav
            || nav.ModalStack.Any(p => p is SourceSwitcherPage))
        {
            return;
        }

        _isOpeningSwitcher = true;
        try
        {
            await nav.PushModalAsync(new SourceSwitcherPage());
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobileAppBar.OpenSwitcherAsync"), ex);
        }
        finally
        {
            _isOpeningSwitcher = false;
        }
    }
}
