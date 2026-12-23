using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Home.ViewModels;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Controls;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;
using MostaqlK.UI.PlatformComponents;
using MostaqlK.UI.Sheets;

namespace MostaqlK.UI.Chrome;

/// <summary>
/// Shared mobile top chrome bound to <see cref="MobileChromeViewModel"/>:
/// avatar (pushes <c>ProfilePage</c>) with unclipped outer online <see cref="CircleDot"/>,
/// center-constrained source switcher pill (opens <see cref="IMobileSheetService.ShowSourceSwitcherAsync"/>),
/// notifications bell (pushes <c>NotificationsPage</c>), and theme toggle.
/// </summary>
public sealed class MobileAppBar : ContentView
{
    private readonly MobileChromeViewModel? _viewModel;
    private readonly IMobileSheetService? _sheetService;
    private readonly IHapticService? _haptics;
    private readonly ISettingsRepository? _settings;
    private readonly GlobalAppStatusService? _globalStatus;
    private readonly IBrandTokenProvider? _brandProvider;

    private readonly Border _avatarBorder;
    private readonly Label _avatarText;
    private readonly FaIcon _avatarGlyph;
    private readonly Image _avatarImage;
    private readonly Border _pill;
    private readonly Border _themeButton;
    private readonly CircleDot _pillLiveDot;
    private readonly CircleDot _notifDot;
    private readonly CircleDot _avatarOnlineDot;
    private readonly FaIcon _themeIcon;

    private bool _isNavigating;
    private bool _isOpeningSwitcher;

    public MobileAppBar()
    {
        var services = IPlatformApplication.Current?.Services;
        _viewModel = services?.GetService<MobileChromeViewModel>();
        _sheetService = services?.GetService<IMobileSheetService>();
        _haptics = services?.GetService<IHapticService>();
        _settings = services?.GetService<ISettingsRepository>();
        _globalStatus = services?.GetService<GlobalAppStatusService>();
        _brandProvider = services?.GetService<IBrandTokenProvider>();

        SetDynamicResource(BackgroundColorProperty, ThemeTokenKeys.SurfaceCard);
        MinimumHeightRequest = 58;
        SafeAreaInsets.ApplyTop(this);

        // Avatar content inside the clipped circle.
        _avatarText = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 13,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            IsVisible = false,
        };
        _avatarText.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        _avatarGlyph = new FaIcon
        {
            Icon = FaGlyph.User,
            FontSize = 15,
            IsVisible = false,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        _avatarGlyph.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        _avatarImage = new Image
        {
            Aspect = Aspect.AspectFill,
            IsVisible = false,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
        };

        _avatarBorder = new Border
        {
            WidthRequest = 36,
            HeightRequest = 36,
            StrokeShape = new RoundRectangle { CornerRadius = 18 },
            StrokeThickness = 2,
            Padding = 0,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = new Grid
            {
                Children = { _avatarText, _avatarGlyph, _avatarImage },
            },
        };
        _avatarBorder.SetDynamicResource(VisualElement.BackgroundColorProperty, "BrandSoft");
        _avatarBorder.SetDynamicResource(Border.StrokeProperty, "BrandBrush");

        // Online dot placed OUTSIDE _avatarBorder as a sibling inside the wrapper Grid so the
        // circular clip on _avatarBorder never clips the status indicator.
        var avatarOnlineDot = CircleDot.Create(12, "Positive", "SurfaceCardBrush", ringThickness: 2);
        avatarOnlineDot.HorizontalOptions = LayoutOptions.End;
        avatarOnlineDot.VerticalOptions = LayoutOptions.End;
        avatarOnlineDot.Margin = new Thickness(0, 0, 2, 2);
        avatarOnlineDot.IsVisible = false;

        var avatarHit = new Grid
        {
            WidthRequest = 44,
            HeightRequest = 44,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center,
            Children = { _avatarBorder, avatarOnlineDot },
        };
        avatarHit.Behaviors.Add(new PressableEffect());
        var avatarTap = new TapGestureRecognizer();
        avatarTap.Tapped += (_, _) => _ = PushRouteAsync("ProfilePage");
        avatarHit.GestureRecognizers.Add(avatarTap);
        SemanticProperties.SetDescription(avatarHit, "ملفك الشخصي");

        // Center-constrained source pill.
        var tile = new MarkBadge
        {
            WidthRequest = 24,
            HeightRequest = 24,
            StrokeShape = new RoundRectangle { CornerRadius = 7 },
            GlyphFontFamily = "TajawalExtraBold",
            GlyphFontSize = 13,
            VerticalOptions = LayoutOptions.Center,
        };
        tile.SetBinding(MarkBadge.LogoProperty, new Binding(nameof(MobileChromeViewModel.SourceTileIcon), source: _viewModel));
        tile.SetBinding(MarkBadge.GlyphProperty, new Binding(nameof(MobileChromeViewModel.SourceTile), source: _viewModel));
        tile.SetBinding(MarkBadge.GlyphColorProperty, new Binding(nameof(MobileChromeViewModel.SourceTileForeground), source: _viewModel));
        tile.SetBinding(VisualElement.BackgroundColorProperty, new Binding(nameof(MobileChromeViewModel.SourceTileBackground), source: _viewModel));

        var tileBorder = tile;

        var pillName = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 13.5,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
        };
        pillName.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
        pillName.SetBinding(Label.TextProperty, new Binding(nameof(MobileChromeViewModel.SourceName), source: _viewModel));

        _pillLiveDot = CircleDot.Create(7, "Positive");
        _pillLiveDot.VerticalOptions = LayoutOptions.Center;

        var chevron = new FaIcon
        {
            Icon = FaGlyph.ChevronDown,
            FontSize = 10,
            VerticalOptions = LayoutOptions.Center,
        };
        chevron.SetDynamicResource(Label.TextColorProperty, "TextFaint");

        _pill = new Border
        {
            MinimumHeightRequest = 44,
            HeightRequest = 44,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Padding = new Thickness(11, 4, 10, 4),
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            StrokeThickness = 1,
            Content = new HorizontalStackLayout
            {
                Spacing = 7,
                VerticalOptions = LayoutOptions.Center,
                Children = { tileBorder, pillName, _pillLiveDot, chevron },
            },
        };
        _pill.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        _pill.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        _pill.Behaviors.Add(new PressableEffect());
        var pillTap = new TapGestureRecognizer();
        pillTap.Tapped += (_, _) => _ = OpenSwitcherAsync();
        _pill.GestureRecognizers.Add(pillTap);
        SemanticProperties.SetDescription(_pill, "تغيير المنصة");

        // Bell button (>= 44x44).
        var bellIcon = new FaIcon
        {
            Icon = FaGlyph.Bell,
            FontSize = 16,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        bellIcon.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var bellButton = BuildIconChrome(bellIcon, "التنبيهات", (_, _) => _ = PushRouteAsync("NotificationsPage"));
        _notifDot = CircleDot.Create(8.5, "Brand", "SurfaceCardBrush", ringThickness: 1.5);
        _notifDot.HorizontalOptions = LayoutOptions.End;
        _notifDot.VerticalOptions = LayoutOptions.Start;
        _notifDot.Margin = new Thickness(0, 9, 9, 0);
        _notifDot.IsVisible = false;

        var bellHost = new Grid
        {
            WidthRequest = 44,
            HeightRequest = 44,
            Children = { bellButton, _notifDot },
        };

        // Theme toggle button (>= 44x44).
        _themeIcon = new FaIcon
        {
            Icon = FaGlyph.Moon,
            FontSize = 16,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        _themeIcon.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
        _themeButton = BuildIconChrome(_themeIcon, "تبديل الوضع الداكن", (_, _) => OnThemeTapped());

        var iconsGroup = new HorizontalStackLayout
        {
            Spacing = 2,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Center,
            Children = { bellHost, _themeButton },
        };

        var barGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            ColumnSpacing = 8,
            Padding = new Thickness(12, 7, 10, 7),
            Children = { avatarHit, _pill, iconsGroup },
        };
        Grid.SetColumn(avatarHit, 0);
        Grid.SetColumn(_pill, 1);
        Grid.SetColumn(iconsGroup, 2);
        _avatarOnlineDot = avatarOnlineDot;

        var hairline = new BoxView { HeightRequest = 1, HorizontalOptions = LayoutOptions.Fill };
        hairline.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        Content = new VerticalStackLayout
        {
            Spacing = 0,
            Children = { barGrid, hairline },
        };

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private Border BuildIconChrome(View content, string description, EventHandler<TappedEventArgs> onTap)
    {
        var border = new Border
        {
            WidthRequest = 44,
            HeightRequest = 44,
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            VerticalOptions = LayoutOptions.Center,
            Content = content,
        };
        border.Behaviors.Add(new PressableEffect { IsBorderless = true });
        var tap = new TapGestureRecognizer();
        tap.Tapped += (s, e) =>
        {
            _haptics?.Selection();
            onTap(s, e);
        };
        border.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(border, description);
        return border;
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        BrandPalette.PaletteChanged += OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged += OnPaletteOrThemeChanged;

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        RefreshChrome();
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }
    }

    private void OnPaletteOrThemeChanged()
    {
        RunOnUi(() =>
        {
            if (_viewModel is null)
            {
                return;
            }

            var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
            _themeIcon.Icon = isDark ? FaGlyph.Sun : FaGlyph.Moon;
            if (_viewModel.IsDarkTheme != isDark)
            {
                _viewModel.IsDarkTheme = isDark;
            }
        });
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        RunOnUi(() =>
        {
            if (_viewModel is null || e.PropertyName is null)
            {
                return;
            }

            if (string.Equals(e.PropertyName, nameof(MobileChromeViewModel.IsDarkTheme), StringComparison.Ordinal))
            {
                _themeIcon.Icon = _viewModel.IsDarkTheme ? FaGlyph.Sun : FaGlyph.Moon;
            }
            else if (string.Equals(e.PropertyName, nameof(MobileChromeViewModel.PollingActive), StringComparison.Ordinal))
            {
                _pillLiveDot.SetFillToken(_viewModel.PollingActive ? "Positive" : "Danger");
                _avatarOnlineDot.IsVisible = _viewModel.PollingActive;
            }
            else if (string.Equals(e.PropertyName, nameof(MobileChromeViewModel.UnreadNotificationsCount), StringComparison.Ordinal))
            {
                _notifDot.IsVisible = _viewModel.UnreadNotificationsCount > 0;
            }
            else if (e.PropertyName is nameof(MobileChromeViewModel.AvatarVariant)
                or nameof(MobileChromeViewModel.AvatarInitials)
                or nameof(MobileChromeViewModel.AvatarPhotoPath))
            {
                ApplyAvatarVisual();
            }
        });
    }

    private void RefreshChrome()
    {
        RunOnUi(() =>
        {
            if (_viewModel is null)
            {
                return;
            }

            _viewModel.RefreshTheme();
            _viewModel.RefreshPolling();
            _viewModel.RefreshAvatar();

            _themeIcon.Icon = _viewModel.IsDarkTheme ? FaGlyph.Sun : FaGlyph.Moon;
            _pillLiveDot.SetFillToken(_viewModel.PollingActive ? "Positive" : "Danger");
            _avatarOnlineDot.IsVisible = _viewModel.PollingActive;
            _notifDot.IsVisible = _viewModel.UnreadNotificationsCount > 0;
            ApplyAvatarVisual();
        });
    }

    private static void RunOnUi(Action action)
    {
        if (MainThread.IsMainThread)
        {
            action();
        }
        else
        {
            MainThread.BeginInvokeOnMainThread(action);
        }
    }

    private void ApplyAvatarVisual()
    {
        if (_viewModel is null)
        {
            return;
        }

        switch (_viewModel.AvatarVariant)
        {
            case MobileAvatarVariant.Initials:
                _avatarText.Text = _viewModel.AvatarInitials;
                _avatarText.IsVisible = true;
                _avatarGlyph.IsVisible = false;
                _avatarImage.IsVisible = false;
                break;
            case MobileAvatarVariant.None:
                _avatarText.IsVisible = false;
                _avatarGlyph.IsVisible = true;
                _avatarImage.IsVisible = false;
                break;
            case MobileAvatarVariant.Photo
                when !string.IsNullOrWhiteSpace(_viewModel.AvatarPhotoPath)
                && File.Exists(_viewModel.AvatarPhotoPath):
                _avatarImage.Source = ImageSource.FromFile(_viewModel.AvatarPhotoPath);
                _avatarText.IsVisible = false;
                _avatarGlyph.IsVisible = false;
                _avatarImage.IsVisible = true;
                break;
            default:
                _avatarText.IsVisible = false;
                _avatarGlyph.IsVisible = true;
                _avatarImage.IsVisible = false;
                _avatarImage.Source = null;
                break;
        }
    }

    private void OnThemeTapped()
    {
        var isDark = Application.Current?.RequestedTheme != AppTheme.Dark;
        SourceMorphTransition.Run(
            _themeButton,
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
        _ = Task.Run(() => SourceMorph.FlushDeferredPersistence(TimeSpan.FromSeconds(2)));
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MobileAppBar_PushRouteAsync")]
    private async Task PushRouteAsync(string route)
    {
        if (_isNavigating || Shell.Current is not { } shell)
        {
            return;
        }

        _isNavigating = true;
        try
        {
            _haptics?.Selection();
            await shell.GoToAsync(route);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobileAppBar.PushRouteAsync"), ex);
        }
        finally
        {
            _isNavigating = false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MobileAppBar_OpenSwitcherAsync")]
    private async Task OpenSwitcherAsync()
    {
        if (_isOpeningSwitcher || _sheetService is null)
        {
            return;
        }

        _isOpeningSwitcher = true;
        try
        {
            _haptics?.Selection();
            await _sheetService.ShowSourceSwitcherAsync(
                _viewModel?.ActiveSource,
                source =>
                {
                    if (_brandProvider?.CurrentSource != source)
                    {
                        SourceMorphTransition.Run(
                            _pill,
                            null,
                            () => SourceMorph.ApplyOptimistic(_settings, _globalStatus, _brandProvider, source),
                            SourceMorphTransition.SourceMorphDurationMs);
                    }

                    return Task.CompletedTask;
                });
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
