using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Sources;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;
using MostaqlK.UI.PlatformComponents;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.Sources;

/// <summary>
/// The mobile source-switcher sheet: a modal page listing every registered source as a
/// full-width card (own-brand glyph, Arabic name, domain, active check). A tap runs the
/// canonical <see cref="SourceMorph.ApplyOptimistic"/> triple — persist deferred, status
/// projection + brand palette swapped synchronously — then pops the sheet. The feed re-reads
/// through <c>GlobalAppStatusService</c> exactly like the desktop rail path; the morph reveal
/// itself is instant off Windows by design (<c>SourceMorphTransition</c> has no mobile partial).
/// </summary>
public sealed class SourceSwitcherPage : ContentPage
{
    private readonly SourceRegistry? _registry;
    private readonly IBrandTokenProvider? _provider;
    private readonly ISettingsRepository? _settings;
    private readonly GlobalAppStatusService? _status;
    private bool _isClosing;

    /// <summary>Initializes a new instance of <see cref="SourceSwitcherPage"/>.</summary>
    public SourceSwitcherPage()
    {
        var services = IPlatformApplication.Current?.Services;
        _registry = services?.GetService<SourceRegistry>();
        _provider = services?.GetService<IBrandTokenProvider>();
        _settings = services?.GetService<ISettingsRepository>();
        _status = services?.GetService<GlobalAppStatusService>();

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        BackgroundColor = ThemeTokens.Background;
        Shell.SetNavBarIsVisible(this, false);

        Content = BuildContent();
    }

    private View BuildContent()
    {
        var closeButton = new Border
        {
            WidthRequest = 36,
            HeightRequest = 36,
            StrokeThickness = 0,
            BackgroundColor = ThemeTokens.SurfaceRaised,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Content = new AppIcon
            {
                Icon = AppIconGlyph.Close,
                FontSize = 14,
                TextColor = ThemeTokens.TextPrimary,
            },
            VerticalOptions = LayoutOptions.Center,
        };
        var closeTap = new TapGestureRecognizer();
        closeTap.Tapped += (_, _) => _ = CloseAsync();
        closeButton.GestureRecognizers.Add(closeTap);
        SemanticProperties.SetDescription(closeButton, "إغلاق");

        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Padding = new Thickness(16, 12, 16, 8),
            Children =
            {
                new Label
                {
                    Text = "تبديل المصدر",
                    FontFamily = "TajawalBold",
                    FontSize = 18,
                    TextColor = ThemeTokens.TextStrong,
                    VerticalOptions = LayoutOptions.Center,
                },
                closeButton,
            },
        };
        Grid.SetColumn(closeButton, 1);

        var rows = new VerticalStackLayout { Spacing = 10, Padding = new Thickness(16, 8, 16, 24) };
        if (_registry is not null)
        {
            foreach (var descriptor in _registry.All)
            {
                rows.Children.Add(BuildSourceRow(descriptor));
            }
        }

        var scroll = new ScrollView { Content = rows };
        Grid.SetRow(scroll, 1);
        return new Grid
        {
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Star },
            },
            Children =
            {
                header,
                scroll,
            },
        };
    }

    private View BuildSourceRow(ISourceDescriptor descriptor)
    {
        var isActive = _provider?.CurrentSource == descriptor.Id;

        var nameLabel = new Label
        {
            Text = descriptor.DisplayNameAr.Value,
            FontFamily = "TajawalMedium",
            FontSize = 15,
            TextColor = ThemeTokens.TextPrimary,
        };
        var domainLabel = new Label
        {
            Text = descriptor.Domain.ToString(),
            FontSize = 12,
            TextColor = ThemeTokens.TextFaint,
            FlowDirection = FlowDirection.LeftToRight,
            HorizontalOptions = LayoutOptions.Start,
        };

        View? activeBadge = null;
        if (isActive)
        {
            activeBadge = new AppIcon
            {
                Icon = AppIconGlyph.CircleCheck,
                FontSize = 18,
                TextColor = BrandPalette.Brand,
                HeightRequest = 22,
                WidthRequest = 22,
                VerticalOptions = LayoutOptions.Center,
            };
        }

        var nameDomain = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { nameLabel, domainLabel },
        };
        Grid.SetColumn(nameDomain, 1);

        var rowGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            ColumnSpacing = 12,
            Padding = new Thickness(12, 10),
            Children =
            {
                SourceChromeKit.BuildGlyphSquare(descriptor),
                nameDomain,
            },
        };
        if (activeBadge is not null)
        {
            Grid.SetColumn(activeBadge, 2);
            rowGrid.Children.Add(activeBadge);
        }

        var card = new Border
        {
            BackgroundColor = ThemeTokens.SurfaceRaised,
            Stroke = ThemeTokens.GetBrush(PlainString.From("Border")),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Content = rowGrid,
        };

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => _ = SwitchToAsync(descriptor.Id);
        card.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(card, $"الانتقال إلى {descriptor.DisplayNameAr.Value}");

        return card;
    }

    private async Task CloseAsync()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        try
        {
            if (Navigation.ModalStack.Contains(this))
            {
                await Navigation.PopModalAsync();
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SourceSwitcherPage.CloseAsync"), ex);
        }
        finally
        {
            _isClosing = false;
        }
    }

    private async Task SwitchToAsync(SourceId source)
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        try
        {
            // Same-source tap just closes the sheet; otherwise the canonical optimistic morph —
            // identical to the desktop rail tile path (deferred persistence, instant projection).
            if (_provider?.CurrentSource != source)
            {
                SourceMorph.ApplyOptimistic(_settings, _status, _provider, source);
            }

            if (Navigation.ModalStack.Contains(this))
            {
                await Navigation.PopModalAsync();
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SourceSwitcherPage.SwitchToAsync"), ex);
        }
        finally
        {
            _isClosing = false;
        }
    }
}
