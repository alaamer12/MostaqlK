using System.Collections.ObjectModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Sources;
using MostaqlK.Features.More.Views;
using MostaqlK.Features.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Chrome;
using MostaqlK.UI.Controls;
using MostaqlK.Features.Projects.Views;
using MostaqlK.UI.Design;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;
using MostaqlK.UI.Feedback;
using MostaqlK.UI.PlatformComponents;
using MostaqlK.UI.PlatformComponents.SourceRail;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.More.Views;

/// <summary>
/// Bookmarked projects screen resolving <see cref="SavedStore"/> keys through
/// <see cref="IProjectRepository"/> and <see cref="SourceRegistry"/>. Renders a virtualized
/// <see cref="CollectionView"/> with trailing <see cref="SwipeView"/> removal and
/// <see cref="IToastService"/> Undo support.
/// </summary>
public sealed class SavedPage : ContentPage
{
    private sealed record SavedProjectRow(
        SourceId Source,
        SiteProjectId ProjectId,
        string SourceKey,
        string ProjectIdKey,
        string SourceName,
        string TileGlyph,
        ImageSource? TileIcon,
        Color TileBackground,
        Color TileForeground,
        string Title,
        string Budget,
        string Client,
        string Time,
        int Score,
        bool IsClosed);

    private readonly ObservableCollection<SavedProjectRow> _items = [];
    private readonly IProjectRepository _projects;
    private readonly SourceRegistry _registry;
    private readonly IToastService? _toast;
    private readonly IHapticService? _haptics;

    private readonly Label _countLabel;
    private readonly CollectionView _collectionView;
    private readonly View _skeletonView;
    private readonly View _errorView;

    private bool _hasLoadedOnce;
    private bool _suppressStoreChanged;
    private bool _isNavigating;

    public SavedPage()
    {
        var services = IPlatformApplication.Current!.Services;
        _projects = services.GetRequiredService<IProjectRepository>();
        _registry = services.GetRequiredService<SourceRegistry>();
        _toast = services.GetService<IToastService>();
        _haptics = services.GetService<IHapticService>();

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        _countLabel = new Label
        {
            Text = SavedStore.Count().ToString(CultureInfo.InvariantCulture),
            FontFamily = "TajawalExtraBold",
            FontSize = 11,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalOptions = LayoutOptions.Center,
            MinimumWidthRequest = 24,
        };
        _countLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var countBadge = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(9, 3),
            Content = _countLabel,
        };
        countBadge.SetDynamicResource(BackgroundColorProperty, "SurfaceElevated");
        countBadge.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");

        var bar = new MobileBackBar
        {
            Title = "المحفوظات",
            Trailing = countBadge,
        };

        var emptyView = ScreenStates.Empty(
            "لا توجد مشاريع محفوظة",
            "اضغط أيقونة الحفظ في أي مشروع للاحتفاظ به هنا ومراجعته لاحقًا.",
            "تصفح المشاريع",
            () => _ = NavigateToProjectsAsync());

        _skeletonView = BuildSkeletonOverlay();
        _skeletonView.IsVisible = false;

        _errorView = ScreenStates.Error(
            "تعذر تحميل المحفوظات",
            "حدث خطأ أثناء قراءة المشاريع المحفوظة.",
            "إعادة المحاولة",
            () => _ = LoadAsync());
        _errorView.IsVisible = false;

        _collectionView = new CollectionView
        {
            ItemsSource = _items,
            SelectionMode = SelectionMode.None,
            ItemSizingStrategy = ItemSizingStrategy.MeasureAllItems,
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 8 },
            Header = new BoxView { HeightRequest = 12, Color = Colors.Transparent },
            Footer = new BoxView { HeightRequest = 20, Color = Colors.Transparent },
            Margin = new Thickness(14, 0),
            EmptyView = emptyView,
            ItemTemplate = new DataTemplate(BuildSwipeRow),
        };

        var body = new Grid
        {
            Children = { _collectionView, _skeletonView, _errorView },
        };

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
            Children = { bar, body },
        };
        Grid.SetRow(body, 1);

        Content = root;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        SavedStore.Changed -= OnSavedStoreChanged;
        SavedStore.Changed += OnSavedStoreChanged;
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        BrandPalette.PaletteChanged += OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged += OnPaletteOrThemeChanged;

        _ = LoadAsync();
    }

    protected override void OnDisappearing()
    {
        SavedStore.Changed -= OnSavedStoreChanged;
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
        base.OnDisappearing();
    }

    private void OnSavedStoreChanged()
    {
        if (_suppressStoreChanged)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() => _ = LoadAsync());
    }

    private void OnPaletteOrThemeChanged() =>
        MainThread.BeginInvokeOnMainThread(() => _ = LoadAsync());

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SavedPage_LoadAsync")]
    private async Task LoadAsync()
    {
        if (!_hasLoadedOnce)
        {
            _skeletonView.IsVisible = true;
            _errorView.IsVisible = false;
            _collectionView.IsVisible = false;
        }

        try
        {
            var keys = SavedStore.Ids();
            var rows = new List<SavedProjectRow>(keys.Count);
            var cacheBySource = new Dictionary<SourceId, IReadOnlyList<ProjectSummary>>();

            foreach (var key in keys)
            {
                var sep = key.IndexOf(':', StringComparison.Ordinal);
                if (sep <= 0)
                {
                    continue;
                }

                var sourceText = key[..sep];
                var idText = key[(sep + 1)..];
                if (!SourceId.TryFrom(PlainString.From(sourceText), out var source)
                    || !long.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rawId)
                    || !SiteProjectId.TryFrom(PlainLong.From(rawId), out var projectId))
                {
                    continue;
                }

                if (!cacheBySource.TryGetValue(source, out var sourceProjects))
                {
                    var result = await _projects.GetRecentAsync(source, PositiveInt.From(PlainInt.From(100)));
                    sourceProjects = result.IsOk.Value ? result.Value : [];
                    cacheBySource[source] = sourceProjects;
                }

                var match = sourceProjects.FirstOrDefault(p => p.ProjectId == projectId);
                if (match is null)
                {
                    continue;
                }

                rows.Add(BuildRowModel(match, sourceText, idText));
            }

            _items.Clear();
            foreach (var row in rows)
            {
                _items.Add(row);
            }

            _countLabel.Text = _items.Count.ToString(CultureInfo.InvariantCulture);
            _hasLoadedOnce = true;
            _errorView.IsVisible = false;
            _collectionView.IsVisible = true;
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SavedPage.Load"), ex);
            _errorView.IsVisible = true;
            _collectionView.IsVisible = false;
        }
        finally
        {
            _skeletonView.IsVisible = false;
        }
    }

    private SavedProjectRow BuildRowModel(ProjectSummary project, string sourceKey, string projectIdKey)
    {
        var hasDescriptor = _registry.TryGet(project.Source, out var descriptor).Value;
        var sourceName = hasDescriptor ? descriptor.DisplayNameAr.Value : sourceKey;
        var glyph = hasDescriptor ? descriptor.RailGlyph.Value : "؟";
        var tileIcon = hasDescriptor ? SourceGlyphImage.TryLoad(descriptor) : null;
        var tileBg = hasDescriptor ? SourceChromeKit.ResolveOwnBrandFill(descriptor) : BrandPalette.Brand;
        var tileFg = hasDescriptor ? SourceChromeKit.ResolveOwnBrandOnText(descriptor) : BrandPalette.OnBrand;

        var budget = project.Budget is { } b
            ? BudgetFormatter.Format(
                b.AsPlain(),
                hasDescriptor ? descriptor.CurrencySuffix.AsPlain() : PlainString.Empty,
                hasDescriptor ? descriptor.CurrencyPlacement : CurrencyPlacement.Suffix).Value
            : string.Empty;

        var score = 30 + (int)(project.ProjectId.Primitive.Value % 65);
        var state = project.ProjectStatus is { } ps ? ps.AsPlain().Value : null;
        var client = string.IsNullOrWhiteSpace(project.ClientName.Value) ? "عميل" : project.ClientName.Value;
        var time = project.PublishTimeText.Value is { Length: > 0 } t
            ? t.Trim()
            : ArabicRelativeTime.Since(project.DiscoveredAt).Value;

        return new SavedProjectRow(
            project.Source,
            project.ProjectId,
            sourceKey,
            projectIdKey,
            sourceName,
            glyph,
            tileIcon,
            tileBg,
            tileFg,
            project.Title.ToString(),
            budget,
            client,
            time,
            score,
            IsClosed: state is "awarded" or "closed");
    }

    private View BuildSwipeRow()
    {
        var tile = new MarkBadge
        {
            WidthRequest = 40,
            HeightRequest = 40,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            GlyphFontFamily = "TajawalExtraBold",
            GlyphFontSize = 15,
            VerticalOptions = LayoutOptions.Center,
        };

        var titleLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 13.5,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalOptions = LayoutOptions.Center,
        };
        titleLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var scoreLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 11.5,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        var scorePill = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            Padding = new Thickness(7, 2),
            MinimumWidthRequest = 30,
            VerticalOptions = LayoutOptions.Center,
            Content = scoreLabel,
        };

        var head = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 8,
            Children = { titleLabel, scorePill },
        };
        Grid.SetColumn(scorePill, 1);

        var budgetLabel = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 11.5,
            FlowDirection = FlowDirection.LeftToRight,
            HorizontalOptions = LayoutOptions.Start,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation,
        };
        budgetLabel.SetDynamicResource(Label.TextColorProperty, "Positive");

        var metaLabel = new Label
        {
            FontFamily = "TajawalMedium",
            FontSize = 11,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation,
        };
        metaLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var mainStack = new VerticalStackLayout
        {
            Spacing = 3,
            VerticalOptions = LayoutOptions.Center,
            Children = { head, budgetLabel, metaLabel },
        };

        var unsaveIcon = new FaIcon
        {
            Icon = FaGlyph.BookmarkCheck,
            FontSize = 15,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        unsaveIcon.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var unsaveButton = new Border
        {
            WidthRequest = 44,
            HeightRequest = 44,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            VerticalOptions = LayoutOptions.Center,
            Content = unsaveIcon,
        };
        unsaveButton.SetDynamicResource(BackgroundColorProperty, "BrandSoft");
        unsaveButton.Behaviors.Add(new PressableEffect());
        SemanticProperties.SetDescription(unsaveButton, "إزالة من المحفوظات");

        var rowGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 11,
            Children = { tile, mainStack, unsaveButton },
        };
        Grid.SetColumn(mainStack, 1);
        Grid.SetColumn(unsaveButton, 2);

        var card = new PressableRow
        {
            IsCard = true,
            MinimumHeightRequest = 64,
            Padding = new Thickness(12, 11),
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            Content = rowGrid,
        };

        var removeSwipeItem = new SwipeItem
        {
            Text = "إزالة",
        };
        removeSwipeItem.SetDynamicResource(SwipeItem.BackgroundColorProperty, "Danger");

        var swipeView = new SwipeView
        {
            LeftItems = new SwipeItems([removeSwipeItem]) { Mode = SwipeMode.Reveal },
            Content = card,
        };

        var unsaveTap = new TapGestureRecognizer();
        unsaveTap.Tapped += async (_, _) =>
        {
            if (swipeView.BindingContext is SavedProjectRow row)
            {
                await RemoveWithUndoAsync(row);
            }
        };
        unsaveButton.GestureRecognizers.Add(unsaveTap);

        removeSwipeItem.Invoked += async (_, _) =>
        {
            if (swipeView.BindingContext is SavedProjectRow row)
            {
                await RemoveWithUndoAsync(row);
            }
        };

        card.Tapped += async (_, _) =>
        {
            if (swipeView.BindingContext is SavedProjectRow row)
            {
                await OpenProjectAsync(row);
            }
        };

        swipeView.BindingContextChanged += (_, _) =>
        {
            if (swipeView.BindingContext is not SavedProjectRow row)
            {
                return;
            }

            tile.BackgroundColor = row.TileBackground;
            tile.Glyph = row.TileGlyph;
            tile.GlyphColor = row.TileForeground;
            tile.Logo = row.TileIcon;
            titleLabel.Text = row.Title;
            budgetLabel.Text = row.Budget;
            metaLabel.Text = $"{row.Client} · {row.SourceName} · {row.Time}";

            scoreLabel.Text = row.Score.ToString(CultureInfo.InvariantCulture);
            scorePill.Opacity = row.IsClosed ? 0.45 : 1.0;
            if (row.Score >= 75)
            {
                scorePill.SetDynamicResource(BackgroundColorProperty, "Brand");
                scorePill.SetDynamicResource(Border.StrokeProperty, "BrandBrush");
                scoreLabel.SetDynamicResource(Label.TextColorProperty, "OnBrand");
            }
            else if (row.Score >= 45)
            {
                scorePill.SetDynamicResource(BackgroundColorProperty, "BrandSoft");
                scorePill.SetDynamicResource(Border.StrokeProperty, "BrandBrush");
                scoreLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");
            }
            else
            {
                scorePill.SetDynamicResource(BackgroundColorProperty, "SurfaceElevated");
                scorePill.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
                scoreLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryStrong");
            }

            SemanticProperties.SetDescription(card, row.Title);
        };

        return swipeView;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SavedPage_RemoveWithUndoAsync")]
    private async Task RemoveWithUndoAsync(SavedProjectRow row)
    {
        try
        {
            _suppressStoreChanged = true;
            try
            {
                SavedStore.Remove(row.SourceKey, row.ProjectIdKey);
            }
            finally
            {
                _suppressStoreChanged = false;
            }

            _items.Remove(row);
            _countLabel.Text = _items.Count.ToString(CultureInfo.InvariantCulture);
            _haptics?.ImpactLight();

            if (_toast is not null)
            {
                await _toast.ShowAsync(
                    "تمت إزالة المشروع من المحفوظات",
                    "تراجع",
                    async () =>
                    {
                        _suppressStoreChanged = true;
                        try
                        {
                            SavedStore.Add(row.SourceKey, row.ProjectIdKey);
                        }
                        finally
                        {
                            _suppressStoreChanged = false;
                        }

                        await LoadAsync();
                    });
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SavedPage.RemoveWithUndo"), ex);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SavedPage_OpenProjectAsync")]
    private async Task OpenProjectAsync(SavedProjectRow row)
    {
        if (_isNavigating || Shell.Current is not { } shell)
        {
            return;
        }

        _isNavigating = true;
        try
        {
            _haptics?.Selection();
            var route = $"ProjectDetailsPage?sourceId={Uri.EscapeDataString(row.Source.ToString())}&projectId={row.ProjectId.Primitive.Value.ToString(CultureInfo.InvariantCulture)}";
            await shell.GoToAsync(route);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SavedPage.OpenProject"), ex);
        }
        finally
        {
            _isNavigating = false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SavedPage_NavigateToProjectsAsync")]
    private async Task NavigateToProjectsAsync()
    {
        if (_isNavigating || Shell.Current is not { } shell)
        {
            return;
        }

        _isNavigating = true;
        try
        {
            _haptics?.Selection();
            await shell.GoToAsync("//MainWindowPage");
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SavedPage.NavigateToProjects"), ex);
        }
        finally
        {
            _isNavigating = false;
        }
    }

    private static View BuildSkeletonOverlay()
    {
        var stack = new VerticalStackLayout
        {
            Padding = new Thickness(14, 12, 14, 20),
            Spacing = 10,
        };
        stack.SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        for (var i = 0; i < 4; i++)
        {
            var card = new Border
            {
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 14 },
                Padding = new Thickness(13, 12),
                Content = new VerticalStackLayout
                {
                    Spacing = 8,
                    Children =
                    {
                        ScreenStates.Skel(14, 0.8),
                        ScreenStates.Skel(11, 0.5),
                        ScreenStates.Skel(11, 0.65),
                    },
                },
            };
            card.SetDynamicResource(BackgroundColorProperty, "SurfaceCard");
            card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
            stack.Children.Add(card);
        }

        return stack;
    }
}
