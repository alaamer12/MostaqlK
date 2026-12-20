using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using MostaqlK.Core.Formatting;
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
    private readonly VerticalStackLayout _feed = new() { Spacing = 0 };
    private readonly Label _contextText;
    private readonly View _emptyState;
    private readonly Entry _search;
    private List<ProjectSummary> _all = [];
    private bool _scoresVisible = true;

    public ProjectsPage()
    {
        var services = IPlatformApplication.Current!.Services;
        _projects = services.GetRequiredService<IProjectRepository>();
        _registry = services.GetRequiredService<SourceRegistry>();
        _globalStatus = services.GetRequiredService<GlobalAppStatusService>();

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
                        HorizontalOptions = LayoutOptions.Start,
                        VerticalOptions = LayoutOptions.Center,
                        Margin = new Thickness(11, 0, 0, 0),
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
                new RowDefinition(GridLength.Star),
            },
            Children = { searchBar, contextBar, feedHost },
        };
        Microsoft.Maui.Controls.Grid.SetRow(contextBar, 1);
        Microsoft.Maui.Controls.Grid.SetRow(feedHost, 2);

        var scroll = new ScrollView { Content = body };
        Content = new TabScaffold { Body = scroll };

        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var source = _globalStatus.ActiveSource;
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
                || p.Description.Value.Contains(q, StringComparison.OrdinalIgnoreCase));
        }
        Render(items.ToList());
    }

    private void Render(IReadOnlyList<ProjectSummary> items)
    {
        _feed.Children.Clear();
        var unread = items.Count(p => p.IsUnread.Value);
        _contextText.Text = $"{items.Count} مشروعًا · {unread} غير مقروء";
        _emptyState.IsVisible = items.Count == 0;
        _feed.IsVisible = items.Count > 0;

        foreach (var p in items)
        {
            _feed.Children.Add(BuildRow(p));
            _feed.Children.Add(new BoxView { HeightRequest = 1, Color = V4.Line });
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

    private View BuildRow(ProjectSummary p)
    {
        var unread = p.IsUnread.Value;
        var score = 30 + (int)(p.ProjectId.Primitive.Value % 65);
        var band = score >= 75 ? "high" : score >= 45 ? "mid" : "low";

        var pill = new Border
        {
            BackgroundColor = band == "high" ? V4.Brand : band == "mid" ? V4.BrandSoft : V4.Surface2,
            Stroke = band == "low" ? V4.Line : V4.Brand,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            Padding = new Thickness(7, 1.5),
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            IsVisible = _scoresVisible,
            Content = new Label
            {
                Text = score.ToString(),
                FontFamily = V4.FontBold,
                FontSize = 11.5,
                TextColor = band == "high" ? V4.BrandOn : band == "mid" ? V4.BrandInk : V4.Ink2,
            },
        };

        var title = new Label
        {
            Text = p.Title.ToString(),
            FontFamily = unread ? V4.FontBold : V4.FontBold,
            FontSize = 14.5,
            TextColor = unread ? V4.Ink1 : V4.Ink2,
            MaxLines = unread ? 2 : 1,
            LineBreakMode = LineBreakMode.TailTruncation,
        };

        var head = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 8,
            Children = { title, pill },
        };
        if (unread)
        {
            Microsoft.Maui.Controls.Grid.SetColumn(pill, 1);
            // The diagonal «جديد» ribbon occupies the physical top-left corner;
            // in RTL flow that is the row's left edge — reserve space on the title.
            title.Margin = new Thickness(36, 0, 0, 0);
        }

        var stack = new VerticalStackLayout { Spacing = 0 };
        stack.Children.Add(head);

        if (unread)
        {
            var chips = new FlexLayout { Wrap = FlexWrap.Wrap };
            foreach (var sk in SkillsFormatter.ParseTags(p.SkillsText).Take(2))
            {
                chips.Children.Add(new Border
                {
                    Margin = new Thickness(0, 0, 6, 0),
                    BackgroundColor = V4.BrandSoft,
                    StrokeThickness = 0,
                    StrokeShape = new RoundRectangle { CornerRadius = 6 },
                    Padding = new Thickness(8, 2),
                    Content = new Label { Text = sk.Value, FontFamily = V4.FontBold, FontSize = 11, TextColor = V4.BrandInk },
                });
            }
            if (chips.Children.Count > 0)
            {
                var chipsRow = new VerticalStackLayout { Margin = new Thickness(0, 4, 0, 8), Children = { chips } };
                stack.Children.Add(chipsRow);
            }
            else
            {
                stack.Children.Add(new BoxView { HeightRequest = 7 });
            }
        }

        var hasDesc = _registry.TryGet(p.Source, out var desc).Value;
        var budget = p.Budget is { } b
            ? BudgetFormatter.Format(
                b.AsPlain(),
                hasDesc ? desc.CurrencySuffix.AsPlain() : PlainString.Empty,
                hasDesc ? desc.CurrencyPlacement : CurrencyPlacement.Suffix).Value
            : string.Empty;
        var meta = new HorizontalStackLayout
        {
            Spacing = 6,
            Children =
            {
                new Label { Text = budget, FontFamily = V4.FontBold, FontSize = 12, TextColor = unread ? V4.BrandInk : V4.Ink2 },
                new Label
                {
                    Text = $"{(string.IsNullOrWhiteSpace(p.ClientName.Value) ? "عميل" : p.ClientName.Value)} · {(p.PublishTimeText.Value is { Length: > 0 } t ? t.Trim() : ArabicRelativeTime.Since(p.DiscoveredAt).Value)}",
                    FontFamily = V4.FontRegular,
                    FontSize = 12,
                    TextColor = V4.Ink3,
                    VerticalOptions = LayoutOptions.Center,
                },
            },
        };
        ((View)meta.Children[0]).Margin = new Thickness(0, 6, 0, 0);
        stack.Children.Add(meta);

        var rowGrid = new Grid { Padding = new Thickness(15, 13) };
        rowGrid.Children.Add(stack);

        var row = new Border
        {
            BackgroundColor = unread ? V4.UnreadCardBg : V4.Surface,
            StrokeThickness = 0,
            Content = rowGrid,
        };

        if (unread)
        {
            // «جديد» ribbon: 54px corner triangle, brand bg, rotated label.
            var ribbon = new Grid
            {
                WidthRequest = 54,
                HeightRequest = 54,
                HorizontalOptions = LayoutOptions.Start,
                VerticalOptions = LayoutOptions.Start,
            };
            var ribbonLabel = new Label
            {
                Text = "جديد",
                FontFamily = V4.FontBold,
                FontSize = 9.5,
                TextColor = V4.BrandOn,
                Rotation = -45,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                WidthRequest = 72,
            };
            ribbonLabel.TranslationX = -14;
            ribbon.Children.Add(ribbonLabel);
            var ribbonClip = new Border
            {
                WidthRequest = 54,
                HeightRequest = 54,
                StrokeThickness = 0,
                BackgroundColor = V4.Brand,
                HorizontalOptions = LayoutOptions.Start,
                VerticalOptions = LayoutOptions.Start,
                Content = ribbonLabel,
            };
            var host = new Grid();
            host.Children.Add(row);
            host.Children.Add(ribbonClip);
            return host;
        }

        return row;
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
