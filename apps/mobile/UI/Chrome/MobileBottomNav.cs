using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Features.Home.ViewModels;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Controls;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK.UI.Chrome;

/// <summary>
/// Bottom navigation bar for the three primary tabs (المنزل / المشاريع / المزيد) bound to
/// <see cref="MobileChromeViewModel"/>. Dynamically repaints on BOTH
/// <see cref="ThemeTokens.TokensChanged"/> and <see cref="BrandPalette.PaletteChanged"/> so the
/// active indicator bar, icon, and label follow active-source and dark/light flips immediately.
/// </summary>
public sealed class MobileBottomNav : ContentView
{
    private readonly MobileChromeViewModel? _viewModel;
    private readonly IHapticService? _haptics;
    private readonly List<NavTab> _tabs = [];
    private string _activeRoute = "//MainWindowPage";
    private bool _isNavigating;

    private sealed class NavTab
    {
        public required string Route;
        public required Border Root;
        public required FaIcon Icon;
        public required Label Text;
        public required Border Indicator;
        public CircleDot? LiveDot;
        public Border? BadgePill;
    }

    public MobileBottomNav()
    {
        var services = IPlatformApplication.Current?.Services;
        _viewModel = services?.GetService<MobileChromeViewModel>();
        _haptics = services?.GetService<IHapticService>();

        _tabs.Add(BuildTab("//HomePage", FaGlyph.House, "المنزل", hasLiveDot: true));
        _tabs.Add(BuildTab("//MainWindowPage", FaGlyph.ListCheck, "المشاريع", hasBadge: true));
        _tabs.Add(BuildTab("//MorePage", FaGlyph.Bars, "المزيد"));

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Star },
            },
            HeightRequest = 62,
        };
        grid.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceCard");

        for (var i = 0; i < _tabs.Count; i++)
        {
            Grid.SetColumn(_tabs[i].Root, i);
            grid.Children.Add(_tabs[i].Root);
        }

        var hairline = new BoxView
        {
            HeightRequest = 1,
            VerticalOptions = LayoutOptions.Start,
        };
        hairline.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        SetDynamicResource(BackgroundColorProperty, ThemeTokenKeys.SurfaceCard);
        SafeAreaInsets.ApplyBottom(this);
        Content = new Grid { Children = { grid, hairline } };

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        ThemeTokens.TokensChanged -= RefreshAppearance;
        ThemeTokens.TokensChanged += RefreshAppearance;
        BrandPalette.PaletteChanged -= RefreshAppearance;
        BrandPalette.PaletteChanged += RefreshAppearance;

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
            _viewModel.PropertyChanged += OnViewModelChanged;
        }

        if (Shell.Current is { } shell)
        {
            shell.Navigated -= OnShellNavigated;
            shell.Navigated += OnShellNavigated;
            SyncActiveFromShell(shell.CurrentState?.Location?.OriginalString);
        }

        RefreshAppearance();
        RefreshBadges();
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        ThemeTokens.TokensChanged -= RefreshAppearance;
        BrandPalette.PaletteChanged -= RefreshAppearance;

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        if (Shell.Current is { } shell)
        {
            shell.Navigated -= OnShellNavigated;
        }
    }

    private void OnShellNavigated(object? sender, ShellNavigatedEventArgs e) =>
        SyncActiveFromShell(e.Current?.Location?.OriginalString ?? Shell.Current?.CurrentState?.Location?.OriginalString);

    private void SyncActiveFromShell(string? rawLocation)
    {
        var location = rawLocation ?? string.Empty;
        var match = _tabs.FirstOrDefault(tab =>
            location.EndsWith(tab.Route.TrimStart('/'), StringComparison.OrdinalIgnoreCase));
        SetActiveRoute(match?.Route ?? string.Empty);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or ""
            or nameof(MobileChromeViewModel.UnreadProjectsCount)
            or nameof(MobileChromeViewModel.PollingActive))
        {
            RunOnUi(RefreshBadges);
        }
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

    private NavTab BuildTab(string route, FaGlyph glyph, string label, bool hasLiveDot = false, bool hasBadge = false)
    {
        var indicator = new Border
        {
            WidthRequest = 28,
            HeightRequest = 3,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(0, 0, 4, 4) },
            VerticalOptions = LayoutOptions.Start,
            HorizontalOptions = LayoutOptions.Center,
            IsVisible = false,
            InputTransparent = true,
        };
        indicator.SetDynamicResource(VisualElement.BackgroundColorProperty, "Brand");

        var icon = new FaIcon
        {
            Icon = glyph,
            FontSize = 17,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        icon.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        CircleDot? liveDot = null;
        Border? badgePill = null;
        var iconHost = new Grid
        {
            MinimumWidthRequest = 28,
            MinimumHeightRequest = 22,
            HorizontalOptions = LayoutOptions.Center,
            Children = { icon },
        };

        if (hasLiveDot)
        {
            liveDot = CircleDot.Create(8.5, "Positive", "SurfaceCardBrush", ringThickness: 1.5);
            liveDot.HorizontalOptions = LayoutOptions.End;
            liveDot.VerticalOptions = LayoutOptions.Start;
            liveDot.Margin = new Thickness(0, -1, -3, 0);
            iconHost.Children.Add(liveDot);
        }

        if (hasBadge)
        {
            var badgeText = new Label
            {
                FontFamily = "TajawalExtraBold",
                FontSize = 9.5,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            };
            badgeText.SetDynamicResource(Label.TextColorProperty, "BrandInk");
            badgeText.SetBinding(Label.TextProperty, new Binding(
                nameof(MobileChromeViewModel.UnreadProjectsCount),
                source: _viewModel,
                converter: new UnreadBadgeConverter()));

            badgePill = new Border
            {
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 999 },
                HeightRequest = 16,
                MinimumWidthRequest = 16,
                Padding = new Thickness(4, 0),
                HorizontalOptions = LayoutOptions.End,
                VerticalOptions = LayoutOptions.Start,
                Margin = new Thickness(0, -4, -10, 0),
                Content = badgeText,
                IsVisible = false,
                InputTransparent = true,
            };
            badgePill.SetDynamicResource(VisualElement.BackgroundColorProperty, "BrandSoft");
            badgePill.SetDynamicResource(Border.StrokeProperty, "BrandBrush");
            iconHost.Children.Add(badgePill);
        }

        var text = new Label
        {
            Text = label,
            FontFamily = "TajawalBold",
            FontSize = 11,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        text.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var stack = new VerticalStackLayout
        {
            Spacing = 3,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children = { iconHost, text },
        };

        var root = new Border
        {
            MinimumHeightRequest = 56,
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            Content = new Grid
            {
                Children = { stack, indicator },
            },
        };
        root.Behaviors.Add(new PressableEffect());

        var capturedRoute = route;
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await NavigateAsync(capturedRoute);
        root.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(root, label);

        return new NavTab
        {
            Route = route,
            Root = root,
            Icon = icon,
            Text = text,
            Indicator = indicator,
            LiveDot = liveDot,
            BadgePill = badgePill,
        };
    }

    public void SetActiveRoute(string route)
    {
        _activeRoute = route;
        UpdateActive();
    }

    private void RefreshAppearance()
    {
        RunOnUi(() =>
        {
            foreach (var tab in _tabs)
            {
                tab.Indicator.SetDynamicResource(VisualElement.BackgroundColorProperty, "Brand");
            }

            UpdateActive();
        });
    }

    private void UpdateActive()
    {
        foreach (var tab in _tabs)
        {
            var active = string.Equals(_activeRoute, tab.Route, StringComparison.OrdinalIgnoreCase);
            tab.Indicator.IsVisible = active;
            var colorToken = active ? "BrandInk" : "TextMuted";
            tab.Icon.SetDynamicResource(Label.TextColorProperty, colorToken);
            tab.Text.SetDynamicResource(Label.TextColorProperty, colorToken);
        }

        RefreshBadges();
    }

    private void RefreshBadges()
    {
        if (_viewModel is null)
        {
            return;
        }

        foreach (var tab in _tabs)
        {
            tab.LiveDot?.SetFillToken(_viewModel.PollingActive ? "Positive" : "Danger");
            if (tab.BadgePill is { } pill)
            {
                pill.IsVisible = _viewModel.UnreadProjectsCount > 0;
            }
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MobileBottomNav_NavigateAsync")]
    private async Task NavigateAsync(string route)
    {
        if (_isNavigating || Shell.Current is not { } shell)
        {
            return;
        }

        if (string.Equals(_activeRoute, route, StringComparison.OrdinalIgnoreCase))
        {
            _haptics?.Selection();
            return;
        }

        _isNavigating = true;
        try
        {
            _haptics?.Selection();
            if (_viewModel is not null)
            {
                _viewModel.ActiveTab = MostaqlK.Types.Brands.AppRoutePath.From(PlainString.From(route));
            }

            await shell.GoToAsync(route);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobileBottomNav.NavigateAsync"), ex);
        }
        finally
        {
            _isNavigating = false;
        }
    }
}

/// <summary>Formats the unread project count inside the projects tab badge pill; hides at zero.</summary>
public sealed class UnreadBadgeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var count = value is int i ? i : 0;
        if (count <= 0)
        {
            return string.Empty;
        }

        return count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
