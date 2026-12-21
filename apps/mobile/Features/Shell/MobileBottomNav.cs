using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.Tokens;
using Shell = Microsoft.Maui.Controls.Shell;
using MostaqlK.UI.DesignSystem.BrandTokens;

namespace MostaqlK.Features.Chrome;

/// <summary>
/// The mockup's bottom tab bar (assets/v4-shell.js navHTML + .bottom-nav/.nav-tab CSS):
/// three equal tabs — المنزل / المشاريع / المزيد — icon + 11px label, brand-ink active state
/// with the 28×3 brand indicator bar, a live dot on home and an unread badge on projects.
/// Shell's own TabBar is hidden; these buttons drive // routes directly.
/// </summary>
public sealed class MobileBottomNav : ContentView
{
    private readonly MobileChromeState? _state;
    private readonly List<NavTab> _tabs = [];
    private string _activeRoute = "//MainWindowPage";

    private sealed class NavTab
    {
        public required string Route;
        public required FaGlyph Glyph;
        public required string Label;
        public required Border Root;
        public required FaIcon Icon;
        public required Label Text;
        public required BoxView Indicator;
        public BoxView? BadgeDot;
        public Border? BadgePill;
    }

    public MobileBottomNav()
    {
        _state = IPlatformApplication.Current?.Services?.GetService<MobileChromeState>();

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
            HeightRequest = 60,
            BackgroundColor = ThemeTokens.Surface,
        };
        for (var i = 0; i < _tabs.Count; i++)
        {
            Grid.SetColumn(_tabs[i].Root, i);
            grid.Children.Add(_tabs[i].Root);
        }

        // 1px top hairline, mockup --line.
        var hairline = new BoxView
        {
            HeightRequest = 1,
            VerticalOptions = LayoutOptions.Start,
            Color = ThemeTokens.Border,
        };
        Content = new Grid { Children = { grid, hairline } };

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        ThemeTokens.TokensChanged += RefreshColors;
        if (_state is not null)
        {
            _state.PropertyChanged += OnStateChanged;
        }

        if (Shell.Current is { } shell)
        {
            shell.Navigated += OnShellNavigated;
        }

        RefreshColors();
        RefreshBadges();
        UpdateActive();
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        ThemeTokens.TokensChanged -= RefreshColors;
        if (_state is not null)
        {
            _state.PropertyChanged -= OnStateChanged;
        }

        if (Shell.Current is { } shell)
        {
            shell.Navigated -= OnShellNavigated;
        }
    }

    private void OnShellNavigated(object? sender, ShellNavigatedEventArgs e)
    {
        var location = Shell.Current?.CurrentState?.Location?.OriginalString ?? string.Empty;
        // Absolute // routes report their registered route name; pushed pages match none,
        // which correctly renders every tab inactive (the mockup's search/detail behavior).
        foreach (var tab in _tabs)
        {
            var name = tab.Route.TrimStart('/');
            if (location.EndsWith(name, StringComparison.OrdinalIgnoreCase))
            {
                SetActiveRoute(tab.Route);
                return;
            }
        }

        SetActiveRoute(string.Empty);
    }

    private void OnStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MobileChromeState.UnreadProjects)
            or nameof(MobileChromeState.PollingActive))
        {
            RefreshBadges();
        }
    }

    private NavTab BuildTab(string route, FaGlyph glyph, string label, bool hasLiveDot = false, bool hasBadge = false)
    {
        var indicator = new BoxView
        {
            WidthRequest = 28,
            HeightRequest = 3,
            CornerRadius = 0,
            VerticalOptions = LayoutOptions.Start,
            HorizontalOptions = LayoutOptions.Center,
            IsVisible = false,
        };
        // Rounded bottom corners only — approximate with a small bottom margin trick:
        // MAUI BoxView can't do partial radius, keep square (3px bar, minor).

        var icon = new FaIcon
        {
            Icon = glyph,
            FontSize = 17,
            HorizontalOptions = LayoutOptions.Center,
        };

        BoxView? liveDot = null;
        Border? badgePill = null;
        var iconHost = new Grid { Children = { icon } };
        if (hasLiveDot)
        {
            liveDot = new BoxView
            {
                WidthRequest = 7,
                HeightRequest = 7,
                CornerRadius = 3.5,
                HorizontalOptions = LayoutOptions.End,
                VerticalOptions = LayoutOptions.Start,
                Margin = new Thickness(0, -2, -5, 0),
            };
            iconHost.Children.Add(liveDot);
        }
        if (hasBadge)
        {
            var badgeText = new Label
            {
                FontFamily = "TajawalExtraBold",
                FontSize = 9,
                Padding = new Thickness(4, 0),
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            };
            badgeText.SetBinding(Label.TextProperty, new Binding(
                nameof(MobileChromeState.UnreadProjects), source: _state,
                converter: new UnreadBadgeConverter()));
            badgePill = new Border
            {
                BackgroundColor = BrandPalette.BrandSoft,
                StrokeShape = new RoundRectangle { CornerRadius = 999 },
                HeightRequest = 16,
                MinimumWidthRequest = 16,
                Padding = new Thickness(4, 0),
                HorizontalOptions = LayoutOptions.End,
                VerticalOptions = LayoutOptions.Start,
                Margin = new Thickness(0, -5, -10, 0),
                Content = badgeText,
                IsVisible = false,
            };
            iconHost.Children.Add(badgePill);
        }

        var text = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 11,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        text.Text = label;

        var stack = new VerticalStackLayout
        {
            Spacing = 3,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children = { iconHost, text },
        };

        var root = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            Padding = new Thickness(0, 6, 0, 0),
            Content = new Grid
            {
                RowDefinitions =
                {
                    new RowDefinition { Height = GridLength.Auto },
                    new RowDefinition { Height = GridLength.Star },
                },
                Children = { indicator, stack },
            },
        };
        Grid.SetRow(stack, 1);

        var tap = new TapGestureRecognizer();
        var capturedRoute = route;
        tap.Tapped += async (_, _) => await NavigateAsync(capturedRoute);
        root.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(root, label);

        return new NavTab
        {
            Route = route,
            Glyph = glyph,
            Label = label,
            Root = root,
            Icon = icon,
            Text = text,
            Indicator = indicator,
            BadgeDot = liveDot,
            BadgePill = badgePill,
        };
    }

    public void SetActiveRoute(string route)
    {
        _activeRoute = route;
        UpdateActive();
    }

    private void UpdateActive()
    {
        foreach (var tab in _tabs)
        {
            var active = string.Equals(_activeRoute, tab.Route, StringComparison.OrdinalIgnoreCase);
            tab.Indicator.IsVisible = active;
            tab.Icon.TextColor = active ? BrandPalette.BrandInk : ThemeTokens.TextMuted;
            tab.Text.TextColor = active ? BrandPalette.BrandInk : ThemeTokens.TextMuted;
        }
        RefreshBadges();
    }

    private void RefreshBadges()
    {
        if (_state is null)
        {
            return;
        }

        foreach (var tab in _tabs)
        {
            if (tab.BadgeDot is { } dot)
            {
                dot.Color = _state.PollingActive ? ThemeTokens.Positive : ThemeTokens.Danger;
            }

            if (tab.BadgePill is { } pill)
            {
                pill.IsVisible = _state.UnreadProjects > 0;
            }
        }
    }

    private void RefreshColors()
    {
        foreach (var tab in _tabs)
        {
            tab.Indicator.Color = BrandPalette.Brand;
        }
        UpdateActive();
    }

    private static async Task NavigateAsync(string route)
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
            InteractionLogger.Fault(PlainString.From("MobileBottomNav.Navigate"), ex);
        }
    }
}

/// <summary>Shows the unread count inside the projects-tab badge pill; hides at zero.</summary>
public sealed class UnreadBadgeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
    {
        var count = value is int i ? i : 0;
        return count > 0 ? count.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) =>
        throw new NotSupportedException();
}
