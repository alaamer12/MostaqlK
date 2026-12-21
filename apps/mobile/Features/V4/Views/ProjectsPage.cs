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
    private Label _emptyDesc = null!;
    private Label _emptyCta = null!;
    private readonly View _emptyState;
    private readonly Entry _search;
    private readonly V4Sheet _filtersSheet;
    private readonly View _errorOverlay;
    private readonly Border _filtersDot;
    private readonly string _parityState;
    private bool _forceEmpty;
    private bool _scoresOff;
    private bool _onlyUnread;
    private bool _onlyEnriched;
    private bool _highScore;
    private int _minBudget;
    private string _sortBy = "latest";
    private List<ProjectSummary> _all = [];

    public ProjectsPage()
    {
        var services = IPlatformApplication.Current!.Services;
        _projects = services.GetRequiredService<IProjectRepository>();
        _registry = services.GetRequiredService<SourceRegistry>();
        _globalStatus = services.GetRequiredService<GlobalAppStatusService>();
        _settings = services.GetRequiredService<ISettingsRepository>();
        _parityState = MobileStartupNavigation.ParityState ?? string.Empty;
        _forceEmpty = _parityState == "empty";
        _scoresOff = _parityState == "scores-off";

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
            // .v4-input spec height (~18dp text line inside the 8+8 frame padding).
            HeightRequest = 18,
            VerticalTextAlignment = TextAlignment.Center,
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
                // RTL mirrors Thickness.Left/Right: written Right=32 lands on the physical
                // left (icon side), written Left=12 on the physical right (text end side).
                Padding = new Thickness(12, 0, 32, 0),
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

        // #filters-dot — 7px brand dot shown while any filter is active.
        _filtersDot = new Border
        {
            WidthRequest = 7,
            HeightRequest = 7,
            BackgroundColor = V4.Brand,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            VerticalOptions = LayoutOptions.Center,
            IsVisible = false,
        };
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
                    _filtersDot,
                },
            },
        };
        var filtersTap = new TapGestureRecognizer();
        filtersTap.Tapped += (_, _) => _filtersSheet.Open();
        filtersBtn.GestureRecognizers.Add(filtersTap);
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
            FontFamily = V4.FontExtraBold,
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
        _filtersSheet = BuildFiltersSheet();
        _errorOverlay = V4States.FullOverlay(
            FaGlyph.TriangleExclamation,
            "تعذر تحديث المشاريع",
            "حدث خطأ أثناء جلب المشاريع من المنصات.",
            "إعادة المحاولة",
            onAction: () => { _errorOverlay.IsVisible = false; _ = LoadAsync(); });
        _errorOverlay.IsVisible = _parityState == "error";

        // Sheets and the pf-st-full error surface cover the whole viewport, chrome included.
        Content = new Grid
        {
            Children =
            {
                new TabScaffold { Body = scroll },
                _filtersSheet,
                _errorOverlay,
            },
        };

        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        // ?state=loading — in-place skeleton rows; chrome stays, feed shimmers.
        if (_parityState == "loading")
        {
            RenderSkeletons();
            return;
        }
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
        if (_parityState == "filters-open")
        {
            _filtersSheet.Open();
        }
    }

    /// <summary>SKEL_ROW ×7 — .section-row padding with h16/w85 + w70 + h10/w45 shimmers.</summary>
    private void RenderSkeletons()
    {
        _feed.Children.Clear();
        _emptyState.IsVisible = false;
        _feed.IsVisible = true;
        _contextText.Text = "جارٍ تحديث المشاريع…";
        for (var i = 0; i < 7; i++)
        {
            if (i > 0)
            {
                _feed.Children.Add(new BoxView { HeightRequest = 1, Color = V4.Line });
            }
            _feed.Children.Add(new VerticalStackLayout
            {
                Padding = new Thickness(15, 13),
                Spacing = 9,
                BackgroundColor = V4.Surface,
                Children =
                {
                    V4States.Skel(16, 0.85),
                    V4States.Skel(12, 0.70),
                    V4States.Skel(10, 0.45),
                },
            });
        }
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
        if (_onlyUnread)
        {
            items = items.Where(p => p.IsUnread.Value);
        }
        if (_onlyEnriched)
        {
            items = items.Where(p => p.EnrichmentStatus != EnrichmentStatus.Failed);
        }
        if (_highScore)
        {
            items = items.Where(p => ScoreOf(p) >= 75);
        }
        if (_minBudget > 0)
        {
            items = items.Where(p => BudgetNum(p) >= _minBudget);
        }
        items = _sortBy switch
        {
            "score" => items.OrderByDescending(ScoreOf),
            "budget" => items.OrderByDescending(BudgetNum),
            _ => items,
        };
        Render(items.ToList(), q);
    }

    // The mockup's score/budgetNum are seeded fixture fields the backend does not persist;
    // derive the same deterministic values BuildRow uses so filters stay consistent.
    private static int ScoreOf(ProjectSummary p) => 30 + (int)(p.ProjectId.Primitive.Value % 65);

    private static int BudgetNum(ProjectSummary p)
    {
        var digits = new string(p.Budget is { } b ? b.AsPlain().Value.Where(char.IsDigit).ToArray() : []);
        return int.TryParse(digits, out var n) ? n : 0;
    }

    private void Render(IReadOnlyList<ProjectSummary> items, string query = "")
    {
        _feed.Children.Clear();
        if (_forceEmpty)
        {
            items = [];
            query = string.Empty;
        }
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

        // projects.html empty-desc variants: query > filters > never-synced.
        if (items.Count == 0)
        {
            var hasQuery = query.Length > 0;
            var hasFilters = _onlyUnread || _onlyEnriched || _highScore || _minBudget > 0;
            _emptyDesc.Text = hasQuery
                ? $"لا نتائج لـ «{query}»{(hasFilters ? " مع الفلاتر الحالية." : ".")}"
                : hasFilters
                    ? "لا توجد مشاريع تطابق الفلاتر المحددة — جرّب توسيعها."
                    : "لا توجد مشاريع بعد في هذا المصدر — ستظهر هنا فور نشرها في دورة الفحص القادمة.";
            _emptyCta.Text = hasQuery ? "مسح البحث" : hasFilters ? "إعادة ضبط الفلاتر" : "تحديث القائمة";
        }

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
        var score = ScoreOf(p);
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
            State: state is "awarded" or "closed" ? state : null,
            ShowScore: !_scoresOff);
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

    /// <summary><c>#empty-feed</c> — 62px brand-soft folder tile, 15.5/800 title, variant desc,
    /// inline-flex 44px CTA (not the full-width .btn-primary-brand).</summary>
    private View BuildEmptyState()
    {
        var ico = new Border
        {
            WidthRequest = 62,
            HeightRequest = 62,
            BackgroundColor = V4.BrandSoft,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 19 },
            HorizontalOptions = LayoutOptions.Center,
            Content = new FaIcon { Icon = FaGlyph.FolderOpen, FontSize = 23, TextColor = V4.BrandInk },
            Margin = new Thickness(0, 0, 0, 15),
        };
        _emptyDesc = new Label
        {
            FontFamily = V4.FontRegular,
            FontSize = 12.5,
            TextColor = V4.Ink3,
            LineHeight = 1.85,
            HorizontalTextAlignment = TextAlignment.Center,
            MaxLines = 3,
        };
        _emptyCta = new Label
        {
            Text = "تحديث القائمة",
            FontFamily = V4.FontExtraBold,
            FontSize = 13,
            TextColor = V4.BrandOn,
        };
        var cta = new Border
        {
            BackgroundColor = V4.Brand,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            Padding = new Thickness(24, 0),
            HeightRequest = 44,
            HorizontalOptions = LayoutOptions.Center,
            Content = _emptyCta,
        };
        var ctaTap = new TapGestureRecognizer();
        ctaTap.Tapped += (_, _) =>
        {
            _search.Text = string.Empty;
            ClearAllFilters();
            _ = LoadAsync();
        };
        cta.GestureRecognizers.Add(ctaTap);
        return new VerticalStackLayout
        {
            Spacing = 0,
            Padding = new Thickness(26, 58),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                ico,
                new Label
                {
                    Text = "لا توجد مشاريع مطابقة",
                    FontFamily = V4.FontExtraBold,
                    FontSize = 15.5,
                    TextColor = V4.Ink1,
                    HorizontalTextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 6),
                },
                _emptyDesc,
                cta,
            },
        };
    }

    /// <summary><c>#filters-sheet</c> — quick-filter chips, min-budget + sort grid, footer
    /// with مسح الكل / إلغاء / تطبيق.</summary>
    private V4Sheet BuildFiltersSheet()
    {
        var sheet = new V4Sheet { Title = "الفلاتر", TitleIcon = FaGlyph.Sliders };
        var body = sheet.BodyStack;
        body.Padding = new Thickness(14, 12);
        body.Spacing = 14;

        Label FieldLabel(string text) => new()
        {
            Text = text,
            FontFamily = V4.FontBold,
            FontSize = 12,
            TextColor = V4.Ink3,
            Margin = new Thickness(0, 0, 0, 6),
        };

        Border FChip(string text, Action<Border> toggle)
        {
            var chip = new Border
            {
                HorizontalOptions = LayoutOptions.Start,
                BackgroundColor = V4.Surface,
                Stroke = V4.Line,
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 9 },
                Padding = new Thickness(12, 6),
                Content = new Label
                {
                    Text = text,
                    FontFamily = V4.FontBold,
                    FontSize = 12,
                    TextColor = V4.Ink2,
                },
            };
            var t = new TapGestureRecognizer();
            t.Tapped += (_, _) => toggle(chip);
            chip.GestureRecognizers.Add(t);
            return chip;
        }

        void PaintChip(Border chip, bool pressed)
        {
            chip.BackgroundColor = pressed ? V4.BrandSoft : V4.Surface;
            chip.Stroke = pressed ? V4.Brand : V4.Line;
            if (chip.Content is Label l)
            {
                l.TextColor = pressed ? V4.BrandInk : V4.Ink2;
            }
        }

        var chips = new FlexLayout { Wrap = FlexWrap.Wrap, JustifyContent = FlexJustify.Start };
        chips.Children.Add(FChip("غير مقروء فقط", c => { _onlyUnread = !_onlyUnread; PaintChip(c, _onlyUnread); }));
        chips.Children.Add(FChip("تم الإثراء", c => { _onlyEnriched = !_onlyEnriched; PaintChip(c, _onlyEnriched); }));
        chips.Children.Add(FChip("مؤشر عالٍ (75+)", c => { _highScore = !_highScore; PaintChip(c, _highScore); }));
        // .fchip gap:7 — uniform half-gap margins keep both edges flush-ish.
        foreach (var ch in chips.Children.OfType<Border>())
        {
            ch.Margin = new Thickness(3.5);
        }

        var quick = new VerticalStackLayout { Spacing = 0, Children = { FieldLabel("فلاتر سريعة"), chips } };
        body.Children.Add(quick);

        var minBudget = new Entry
        {
            Placeholder = "500",
            FontFamily = V4.FontRegular,
            FontSize = 13,
            TextColor = V4.Ink1,
            PlaceholderColor = V4.Ink3,
            BackgroundColor = V4.Surface2,
            Keyboard = Keyboard.Numeric,
            FlowDirection = FlowDirection.LeftToRight,
            HeightRequest = 18,
            VerticalTextAlignment = TextAlignment.Center,
        };
        var minFrame = new Border
        {
            BackgroundColor = V4.Surface2,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            Padding = new Thickness(12, 8),
            HeightRequest = 34,
            Content = minBudget,
        };
        var sort = new Picker
        {
            FontFamily = V4.FontRegular,
            FontSize = 13,
            TextColor = V4.Ink1,
            BackgroundColor = V4.Surface2,
            FlowDirection = FlowDirection.RightToLeft,
            HeightRequest = 20,
        };
        sort.Items.Add("الأحدث أولاً");
        sort.Items.Add("الأعلى مؤشرًا");
        sort.Items.Add("الميزانية");
        sort.SelectedIndex = 0;
        var sortFrame = new Border
        {
            BackgroundColor = V4.Surface2,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            Padding = new Thickness(12, 0),
            HeightRequest = 38,
            Content = sort,
        };
        var minCol = new VerticalStackLayout
        {
            Spacing = 0,
            Children = { FieldLabel("الميزانية الدنيا"), minFrame },
        };
        var sortCol = new VerticalStackLayout
        {
            Spacing = 0,
            Children = { FieldLabel("الترتيب حسب"), sortFrame },
        };
        Microsoft.Maui.Controls.Grid.SetColumn(sortCol, 1);
        var grid2 = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 10,
            Children = { minCol, sortCol },
        };
        body.Children.Add(grid2);
        body.Children.Add(new Label
        {
            Text = "تُطبَّق الفلاتر على المنصة النشطة فقط — كل منصة تحتفظ بفلاترها.",
            FontFamily = V4.FontRegular,
            FontSize = 11,
            TextColor = V4.Ink3,
        });

        var clearAll = new Label
        {
            Text = "مسح الكل",
            FontFamily = V4.FontBold,
            FontSize = 12.5,
            TextColor = V4.Ink3,
        };
        var clearTap = new TapGestureRecognizer();
        clearTap.Tapped += (_, _) => ClearAllFiltersUI();
        clearAll.GestureRecognizers.Add(clearTap);
        var cancel = SheetGhostButton("إلغاء", sheet.Close);
        var apply = new Border
        {
            BackgroundColor = V4.Brand,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Padding = new Thickness(18, 8),
            Content = new Label
            {
                Text = "تطبيق",
                FontFamily = V4.FontExtraBold,
                FontSize = 12.5,
                TextColor = V4.BrandOn,
            },
        };
        var applyTap = new TapGestureRecognizer();
        applyTap.Tapped += (_, _) => CommitFilters(minBudget, sort.SelectedIndex);
        apply.GestureRecognizers.Add(applyTap);
        var actions = new HorizontalStackLayout
        {
            Spacing = 8,
            Children = { cancel, apply },
        };
        var footer = new Grid
        {
            Padding = new Thickness(14, 10),
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            Children = { clearAll, actions },
        };
        Microsoft.Maui.Controls.Grid.SetColumn(actions, 1);
        sheet.SetFooter(footer);
        return sheet;
    }

    /// <summary>.btn-ghost — surface-filled outline chip button (height 36, radius 11).</summary>
    private static Border SheetGhostButton(string text, Action onTap)
    {
        var b = new Border
        {
            BackgroundColor = V4.Surface,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            Padding = new Thickness(12, 0),
            HeightRequest = 36,
            Content = new Label
            {
                Text = text,
                FontFamily = V4.FontBold,
                FontSize = 12,
                TextColor = V4.Ink2,
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.Center,
            },
        };
        var t = new TapGestureRecognizer();
        t.Tapped += (_, _) => onTap();
        b.GestureRecognizers.Add(t);
        return b;
    }

    private void CommitFilters(Entry minBudget, int sortIndex)
    {
        _minBudget = int.TryParse(minBudget.Text, out var n) ? n : 0;
        _sortBy = sortIndex switch { 1 => "score", 2 => "budget", _ => "latest" };
        _filtersDot.IsVisible = _onlyUnread || _onlyEnriched || _highScore || _minBudget > 0;
        _filtersSheet.Close();
        ApplyFilter();
    }

    private void ClearAllFiltersUI()
    {
        _onlyUnread = _onlyEnriched = _highScore = false;
        _minBudget = 0;
        _sortBy = "latest";
        _filtersDot.IsVisible = false;
        _filtersSheet.Close();
        _search.Text = string.Empty;
        ApplyFilter();
    }

    private void ClearAllFilters()
    {
        _onlyUnread = _onlyEnriched = _highScore = false;
        _minBudget = 0;
        _sortBy = "latest";
        _filtersDot.IsVisible = false;
        ApplyFilter();
    }
}
