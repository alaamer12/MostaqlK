using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Chrome;
using MostaqlK.Features.Design;
using MostaqlK.Features.More.Views;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.V4Screens;

/// <summary>
/// <c>projects.html</c> parity: feed search bar + filters ghost button, thin context bar
/// (count · mark-all-read), and a flat continuous feed of project rows — unread rows carry the
/// diagonal «جديد» ribbon and brand-tinted background, read rows are flat ink-2 titles.
/// Data comes from <see cref="IProjectRepository.GetRecentAsync"/> for the active source.
/// </summary>
public sealed class ProjectsPage : ContentPage
{
    private readonly IProjectRepository _projects;
    private readonly SourceRegistry _registry;
    private readonly GlobalAppStatusService _globalStatus;
    private readonly ISettingsRepository _settings;
    private readonly VerticalStackLayout _feed = new() { Spacing = 0 };
    private readonly Label _contextText;
    private readonly View _emptyState;
    private readonly Entry _search;
    private List<ProjectSummary> _all = [];

    public ProjectsPage()
    {
        var services = IPlatformApplication.Current!.Services;
        _projects = services.GetRequiredService<IProjectRepository>();
        _registry = services.GetRequiredService<SourceRegistry>();
        _globalStatus = services.GetRequiredService<GlobalAppStatusService>();
        _settings = services.GetRequiredService<ISettingsRepository>();

        Title = string.Empty;
        BackgroundColor = V4.BgApp;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
#if ANDROID
        ParityChrome.Apply(this);
#endif

        // --- feed-search-bar -------------------------------------------------
        _search = new Entry
        {
            Placeholder = "بحث في مشاريع مستقل...",
            FontFamily = V4.FontRegular,
            FontSize = 13,
            TextColor = V4.Ink1,
            PlaceholderColor = V4.Ink3,
            BackgroundColor = Colors.Transparent,
        };
        _search.TextChanged += (_, _) => ApplyFilter();
        var searchFrame = new Border
        {
            BackgroundColor = V4.Surface2,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            Padding = new Thickness(0),
            HeightRequest = 36,
            Content = new Grid
            {
                Padding = new Thickness(32, 0, 12, 0),
                Children =
                {
                    new FaIcon
                    {
                        Icon = FaGlyph.MagnifyingGlass,
                        FontSize = 12,
                        TextColor = V4.Ink3,
                        // .input-wrap i is pinned to the physical left edge (left: 11px).
                        HorizontalOptions = LayoutOptions.End,
                        VerticalOptions = LayoutOptions.Center,
                        Margin = new Thickness(0, 0, 11, 0),
                    },
                    _search,
                },
            },
        };
        Microsoft.Maui.Controls.Grid.SetColumn(_search, 0);

        var filtersBtn = new Border
        {
            BackgroundColor = V4.Surface,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            Padding = new Thickness(12, 0),
            HeightRequest = 36,
            Content = new HorizontalStackLayout
            {
                Spacing = 6,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    new FaIcon { Icon = FaGlyph.Sliders, FontSize = 11, TextColor = V4.Ink2 },
                    new Label { Text = "الفلاتر", FontFamily = V4.FontBold, FontSize = 12, TextColor = V4.Ink2, VerticalOptions = LayoutOptions.Center },
                },
            },
        };
        var searchBar = new Grid
        {
            BackgroundColor = V4.Surface,
            Padding = new Thickness(14, 10),
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 8,
            Children = { searchFrame, filtersBtn },
        };
        Microsoft.Maui.Controls.Grid.SetColumn(filtersBtn, 1);

        // .feed-search-bar / .context-bar carry a 1px bottom border (.line).
        var searchBarLine = new BoxView { HeightRequest = 1, Color = V4.Line };

        // --- context-bar ----------------------------------------------------
        _contextText = new Label
        {
            FontFamily = V4.FontRegular,
            FontSize = 11.5,
            TextColor = V4.Ink3,
            VerticalOptions = LayoutOptions.Center,
        };
        var markAll = new Label
        {
            Text = "تحديد الكل كمقروء",
            FontFamily = V4.FontBold,
            FontSize = 11.5,
            TextColor = V4.BrandInk,
        };
        var markAllTap = new TapGestureRecognizer();
        markAllTap.Tapped += (_, _) => MarkAllRead();
        markAll.GestureRecognizers.Add(markAllTap);
        var contextBar = new Grid
        {
            BackgroundColor = V4.Surface2,
            Padding = new Thickness(14, 8),
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            Children = { _contextText, markAll },
        };
        Microsoft.Maui.Controls.Grid.SetColumn(markAll, 1);
        var contextBarLine = new BoxView { HeightRequest = 1, Color = V4.Line };

        // --- feed + empty ----------------------------------------------------
        var feedCard = new Border
        {
            BackgroundColor = V4.Surface,
            StrokeThickness = 0,
            Content = _feed,
        };
        _emptyState = BuildEmptyState();
        _emptyState.IsVisible = false;

        var feedHost = new Grid { Children = { feedCard, _emptyState } };
        var body = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
            Children = { searchBar, searchBarLine, contextBar, contextBarLine, feedHost },
        };
        Microsoft.Maui.Controls.Grid.SetRow(searchBarLine, 1);
        Microsoft.Maui.Controls.Grid.SetRow(contextBar, 2);
        Microsoft.Maui.Controls.Grid.SetRow(contextBarLine, 3);
        Microsoft.Maui.Controls.Grid.SetRow(feedHost, 4);

        var scroll = new ScrollView { Content = body };
        Content = new TabScaffold { Body = scroll };

        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var source = _globalStatus.ActiveSource;
            // projects.html: 'بحث في مشاريع ' + s.name + '...'
            if (_registry.TryGet(source, out var descriptor).Value)
            {
                _search.Placeholder = $"بحث في مشاريع {descriptor.DisplayNameAr.Value}...";
            }

            var result = await _projects.GetRecentAsync(source, PositiveInt.From(PlainInt.From(100)));
            if (result.IsOk.Value)
            {
                _all = result.Value.ToList();
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectsPage.Load"), ex);
        }
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var q = _search.Text?.Trim() ?? string.Empty;
        var items = _all.AsEnumerable();
        if (q.Length > 0)
        {
            items = items.Where(p =>
                p.Title.ToString().Contains(q, StringComparison.OrdinalIgnoreCase)
                || p.Description.Value.Contains(q, StringComparison.OrdinalIgnoreCase)
                || p.SkillsText.Value.Contains(q, StringComparison.OrdinalIgnoreCase)
                || p.ClientName.Value.Contains(q, StringComparison.OrdinalIgnoreCase));
        }
        Render(items.ToList());
    }

    private void Render(IReadOnlyList<ProjectSummary> items)
    {
        _feed.Children.Clear();
        var unread = items.Count(p => p.IsUnread.Value);
        // «98 مشروعًا» is the mockup's tracked-total literal (s.tracked), not the seeded row
        // count — the fixture stat key carries it; fall back to the real count off-fixture.
        var source = _globalStatus.ActiveSource;
        var trackedFixture = _settings.Get(source, DesignDataSeeder.V4FixtureStatTracked, -1);
        var tracked = trackedFixture > 0
            ? trackedFixture.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : items.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _contextText.Text = $"{tracked} مشروعًا · {unread} غير مقروء";
        _emptyState.IsVisible = items.Count == 0;
        _feed.IsVisible = items.Count > 0;

        // .section-row:last-child drops its border — separators sit BETWEEN rows only.
        var first = true;
        foreach (var p in items)
        {
            if (!first)
            {
                _feed.Children.Add(new BoxView { HeightRequest = 1, Color = V4.Line });
            }

            _feed.Children.Add(BuildRow(p));
            first = false;
        }
    }

    private void MarkAllRead()
    {
        foreach (var p in _all)
        {
            p.IsUnread = PlainBool.False;
        }
        ApplyFilter();
    }

    /// <summary>
    /// Maps a <see cref="ProjectSummary"/> onto the shared <see cref="V4Kit.ProjectCard"/> port of
    /// <c>.project-card</c>. The mockup prints the seeded budget string verbatim (dir="ltr"),
    /// so no <see cref="BudgetFormatter"/> re-shaping happens here.
    /// </summary>
    private View BuildRow(ProjectSummary p)
    {
        var score = 30 + (int)(p.ProjectId.Primitive.Value % 65);
        var state = p.ProjectStatus is { } ps ? ps.AsPlain().Value : null;
        var model = new V4ProjectModel(
            Title: p.Title.ToString(),
            Desc: p.Description.Value,
            Skills: [.. SkillsFormatter.ParseTags(p.SkillsText).Select(s => s.Value)],
            Budget: p.Budget is { } b ? b.AsPlain().Value : string.Empty,
            Client: string.IsNullOrWhiteSpace(p.ClientName.Value) ? "عميل" : p.ClientName.Value,
            Time: p.PublishTimeText.Value is { Length: > 0 } t ? t.Trim() : ArabicRelativeTime.Since(p.DiscoveredAt).Value,
            Score: score,
            Unread: p.IsUnread.Value,
            Status: p.EnrichmentStatus == EnrichmentStatus.Failed ? "failed" : "enriched",
            State: state is "awarded" or "closed" ? state : null);
        return V4Kit.ProjectCard(model, onTap: () => _ = OpenProjectAsync(p));
    }

    private static async Task OpenProjectAsync(ProjectSummary p)
    {
        try
        {
            _ = AppRoutes.NavigateAsync(ProjectDetailsV4Page.RouteFor(p.Source, p.ProjectId));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectsPage.OpenProject"), ex);
        }
    }

    private View BuildEmptyState()
    {
        return new VerticalStackLayout
        {
            Spacing = 10,
            Padding = new Thickness(24),
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                new FaIcon { Icon = FaGlyph.FolderOpen, FontSize = 34, TextColor = V4.Ink3, HorizontalOptions = LayoutOptions.Center },
                new Label { Text = "لا توجد مشاريع مطابقة", FontFamily = V4.FontBold, FontSize = 15, TextColor = V4.Ink1, HorizontalTextAlignment = TextAlignment.Center },
                new Label { Text = "جرّب تعديل كلمات البحث أو مسح الفلاتر.", FontFamily = V4.FontRegular, FontSize = 12.5, TextColor = V4.Ink3, HorizontalTextAlignment = TextAlignment.Center },
                V4Kit.PrimaryButton("مسح البحث والفلاتر", onTap: () => { _search.Text = string.Empty; ApplyFilter(); }),
            },
        };
    }
}
