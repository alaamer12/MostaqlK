using System.Collections.ObjectModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Collections;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Sources;
using MostaqlK.Features.More.Views;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Features.Projects.Views;
using MostaqlK.Features.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Chrome;
using MostaqlK.UI.Controls;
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
/// Bookmarked projects screen resolving <see cref="SavedProjectsStore"/> /
/// <see cref="ISavedProjectRepository"/> summaries. Renders a virtualized
/// <see cref="CollectionView"/> with trailing <see cref="SwipeView"/> removal and
/// <see cref="IToastService"/> Undo support.
/// </summary>
public sealed class SavedPage : ContentPage
{
    private sealed record SavedProjectRow(
        SourceProjectId Id,
        string SourceName,
        string TileGlyph,
        ImageSource? TileIcon,
        Color TileBackground,
        Color TileForeground,
        string Title,
        string Description,
        string Budget,
        bool BudgetNeedsLtr,
        EnrichmentStatus EnrichmentStatus,
        string Client,
        string Time)
    {
        public SourceProjectId Key => Id;
    }

    private readonly ObservableCollection<SavedProjectRow> _items = [];
    private readonly ISavedProjectRepository _savedProjects;
    private readonly IProjectRepository _projectRepository;
    private readonly SavedProjectsStore _saved;
    private readonly SourceRegistry _registry;
    private readonly SourceFeedStore? _feedStore;
    private readonly PipelineStoreBridge? _bridge;
    private readonly IToastService? _toast;
    private readonly IHapticService? _haptics;

    private readonly Label _countLabel;
    private readonly CollectionView _collectionView;
    private readonly RefreshView _refreshView;
    private readonly HorizontalStackLayout _chipsRow;
    private readonly View _clearAllButton;
    private readonly View _skeletonView;
    private readonly View _errorView;

    private bool _hasLoadedOnce;
    private bool _suppressStoreChanged;
    private bool _isNavigating;
    private int _enrichedReloadQueued;
    private SourceId? _activeFilter;

    public SavedPage()
    {
        var services = IPlatformApplication.Current!.Services;
        _savedProjects = services.GetRequiredService<ISavedProjectRepository>();
        _projectRepository = services.GetRequiredService<IProjectRepository>();
        _saved = services.GetRequiredService<SavedProjectsStore>();
        _registry = services.GetRequiredService<SourceRegistry>();
        _feedStore = services.GetService<SourceFeedStore>();
        _bridge = services.GetService<PipelineStoreBridge>();
        _toast = services.GetService<IToastService>();
        _haptics = services.GetService<IHapticService>();

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        _countLabel = new Label
        {
            Text = "0",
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

        var clearAllLabel = new Label
        {
            Text = "مسح الكل",
            FontFamily = "TajawalBold",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        clearAllLabel.SetDynamicResource(Label.TextColorProperty, "Danger");

        _clearAllButton = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(10, 4),
            Content = clearAllLabel,
            IsVisible = false,
        };
        _clearAllButton.SetDynamicResource(BackgroundColorProperty, "SurfaceElevated");
        _clearAllButton.Behaviors.Add(new PressableEffect());
        SemanticProperties.SetDescription(_clearAllButton, "مسح جميع المحفوظات");
        var clearAllTap = new TapGestureRecognizer();
        clearAllTap.Tapped += async (_, _) => await ClearAllAsync();
        _clearAllButton.GestureRecognizers.Add(clearAllTap);

        var bar = new MobileBackBar
        {
            Title = "المحفوظات",
            Trailing = new HorizontalStackLayout
            {
                Spacing = 8,
                Children = { _clearAllButton, countBadge },
            },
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

        _chipsRow = new HorizontalStackLayout
        {
            Spacing = 8,
            Padding = new Thickness(0, 0, 0, 10),
            IsVisible = false,
        };

        _collectionView = new CollectionView
        {
            ItemsSource = _items,
            SelectionMode = SelectionMode.None,
            ItemSizingStrategy = ItemSizingStrategy.MeasureAllItems,
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 8 },
            Header = new VerticalStackLayout
            {
                Spacing = 0,
                Children =
                {
                    new BoxView { HeightRequest = 12, Color = Colors.Transparent },
                    _chipsRow,
                    new BoxView { HeightRequest = 8, Color = Colors.Transparent },
                },
            },
            Footer = new BoxView { HeightRequest = 20, Color = Colors.Transparent },
            Margin = new Thickness(14, 0),
            EmptyView = emptyView,
            ItemTemplate = new DataTemplate(BuildSwipeRow),
        };

        _refreshView = new RefreshView { Content = _collectionView };
        _refreshView.SetDynamicResource(RefreshView.RefreshColorProperty, "Brand");
        _refreshView.Refreshing += async (_, _) =>
        {
            try
            {
                await LoadAsync();
            }
            finally
            {
                _refreshView.IsRefreshing = false;
            }
        };

        var body = new Grid
        {
            Children = { _refreshView, _skeletonView, _errorView },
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
        _saved.Changed -= OnSavedStoreChanged;
        _saved.Changed += OnSavedStoreChanged;
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        BrandPalette.PaletteChanged += OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged += OnPaletteOrThemeChanged;
        if (_bridge is not null)
        {
            _bridge.ProjectEnriched -= OnProjectEnriched;
            _bridge.ProjectEnriched += OnProjectEnriched;
        }

        _ = LoadAsync();
    }

    protected override void OnDisappearing()
    {
        _saved.Changed -= OnSavedStoreChanged;
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
        if (_bridge is not null)
        {
            _bridge.ProjectEnriched -= OnProjectEnriched;
        }

        base.OnDisappearing();
    }

    /// <summary>
    /// Live enrichment for bookmarked rows (reactive plan R4.1): when a worker finishes a project
    /// that is saved — even one outside the top-100 feed slice — the row reloads its budget,
    /// description, and enrichment badge without leaving this page. Bursts coalesce to one reload.
    /// </summary>
    private void OnProjectEnriched(SourceProjectId enrichedId)
    {
        if (!_saved.IsSaved(enrichedId).Value
            || Interlocked.Exchange(ref _enrichedReloadQueued, 1) != 0)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            _enrichedReloadQueued = 0;
            _ = LoadAsync();
        });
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
            await _saved.EnsureHydratedAsync();
            var result = await _savedProjects.GetSavedSummariesAsync(source: null);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                if (!result.IsOk.Value)
                {
                    InteractionLogger.Failure(PlainString.From("SavedPage.Load.Query"), result.Error);
                    _errorView.IsVisible = true;
                    _collectionView.IsVisible = false;
                    return;
                }

                var allRows = new List<SavedProjectRow>(result.Value.Count);
                var sources = new HashSet<SourceId>();
                foreach (var project in result.Value)
                {
                    var row = BuildRowModel(project);
                    allRows.Add(row);
                    sources.Add(row.Id.Source);
                }

                if (_activeFilter is { } active && !sources.Contains(active))
                {
                    _activeFilter = null;
                }

                RebuildFilterChips(sources);

                var desired = _activeFilter is null
                    ? allRows
                    : allRows.Where(r => r.Id.Source == _activeFilter).ToList();
                KeyedCollectionSync.Sync(_items, desired);

                _countLabel.Text = allRows.Count.ToString(CultureInfo.InvariantCulture);
                _clearAllButton.IsVisible = allRows.Count > 0;
                _hasLoadedOnce = true;
                _errorView.IsVisible = false;
                _collectionView.IsVisible = true;
            });
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SavedPage.Load"), ex);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                _errorView.IsVisible = true;
                _collectionView.IsVisible = false;
            });
        }
        finally
        {
            await MainThread.InvokeOnMainThreadAsync(() => _skeletonView.IsVisible = false);
        }
    }

    private void RebuildFilterChips(IReadOnlyCollection<SourceId> sources)
    {
        _chipsRow.Children.Clear();
        _chipsRow.IsVisible = sources.Count >= 2;
        if (!_chipsRow.IsVisible)
        {
            _activeFilter = null;
            return;
        }

        _chipsRow.Children.Add(BuildFilterChip(null, "الكل", _activeFilter is null));
        foreach (var source in sources.OrderBy(s => s.ToString(), StringComparer.Ordinal))
        {
            var label = _registry.TryGet(source, out var descriptor).Value
                ? descriptor.DisplayNameAr.Value
                : source.ToString();
            _chipsRow.Children.Add(BuildFilterChip(source, label, _activeFilter == source));
        }
    }

    private View BuildFilterChip(SourceId? source, string label, bool isSelected)
    {
        var chipLabel = new Label
        {
            Text = label,
            FontFamily = "TajawalBold",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        chipLabel.SetDynamicResource(Label.TextColorProperty, isSelected ? "BrandInk" : "TextMuted");

        var chip = new Border
        {
            StrokeThickness = isSelected ? 0 : 1,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(12, 5),
            Content = chipLabel,
        };
        chip.SetDynamicResource(BackgroundColorProperty, isSelected ? "BrandSoft" : "SurfaceElevated");
        if (!isSelected)
        {
            chip.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        }

        chip.Behaviors.Add(new PressableEffect());
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            _activeFilter = source;
            _haptics?.Selection();
            _ = LoadAsync();
        };
        chip.GestureRecognizers.Add(tap);
        return chip;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SavedPage_ClearAllAsync")]
    private async Task ClearAllAsync()
    {
        var confirmed = await DisplayAlertAsync(
            "مسح المحفوظات",
            "سيتم حذف جميع المشاريع المحفوظة نهائيًا. هل أنت متأكد؟",
            "مسح",
            "إلغاء");
        if (!confirmed)
        {
            return;
        }

        try
        {
            _suppressStoreChanged = true;
            try
            {
                _ = await _saved.ClearAllAsync(_activeFilter);
            }
            finally
            {
                _suppressStoreChanged = false;
            }

            await LoadAsync();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SavedPage.ClearAll"), ex);
        }
    }

    private SavedProjectRow BuildRowModel(ProjectSummary project)
    {
        var hasDescriptor = _registry.TryGet(project.Source, out var descriptor).Value;
        var sourceName = hasDescriptor ? descriptor.DisplayNameAr.Value : project.Source.ToString();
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
        var budgetNeedsLtr = hasDescriptor
            && DetailSchemaRenderer.MoneyNeedsLtr(descriptor.CurrencySuffix).Value;

        var client = string.IsNullOrWhiteSpace(project.ClientName.Value) ? "عميل" : project.ClientName.Value;
        var time = project.PublishTimeText.Value is { Length: > 0 } t
            ? t.Trim()
            : ArabicRelativeTime.Since(project.DiscoveredAt).Value;

        return new SavedProjectRow(
            new SourceProjectId(project.Source, project.ProjectId),
            sourceName,
            glyph,
            tileIcon,
            tileBg,
            tileFg,
            project.Title.ToString(),
            project.Description.Value.Trim(),
            budget,
            budgetNeedsLtr,
            project.EnrichmentStatus,
            client,
            time);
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

        var badgeLabel = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 10,
            VerticalOptions = LayoutOptions.Center,
        };
        var statusChip = new Border
        {
            Padding = new Thickness(7, 2),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            VerticalOptions = LayoutOptions.Center,
            IsVisible = false,
            Content = badgeLabel,
        };

        var head = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 6,
            Children = { titleLabel, statusChip },
        };
        Grid.SetColumn(statusChip, 1);

        var descLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 11.5,
            MaxLines = 2,
            LineBreakMode = LineBreakMode.TailTruncation,
            IsVisible = false,
        };
        descLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondary");

        var budgetLabel = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 11.5,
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
            Children = { head, descLabel, budgetLabel, metaLabel },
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
            RightItems = new SwipeItems([removeSwipeItem]) { Mode = SwipeMode.Reveal },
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
            descLabel.Text = row.Description;
            descLabel.IsVisible = !string.IsNullOrWhiteSpace(row.Description);
            budgetLabel.Text = row.Budget;
            budgetLabel.FlowDirection = row.BudgetNeedsLtr ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
            budgetLabel.IsVisible = !string.IsNullOrWhiteSpace(row.Budget);
            metaLabel.Text = $"{row.Client} · {row.SourceName} · {row.Time}";

            if (row.EnrichmentStatus is EnrichmentStatus.Failed or EnrichmentStatus.Pending)
            {
                badgeLabel.Text = MostaqlK.UI.DesignSystem.Badges.EnrichmentBadgeStyle.GetText(row.EnrichmentStatus).Value;
                badgeLabel.TextColor = MostaqlK.UI.DesignSystem.Badges.EnrichmentBadgeStyle.GetForegroundColor(row.EnrichmentStatus);
                statusChip.BackgroundColor = MostaqlK.UI.DesignSystem.Badges.EnrichmentBadgeStyle.GetBackgroundColor(row.EnrichmentStatus);
                statusChip.IsVisible = true;
            }
            else
            {
                statusChip.IsVisible = false;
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
                _ = await _saved.SetSavedAsync(row.Id, PlainBool.False);
            }
            finally
            {
                _suppressStoreChanged = false;
            }

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                _items.Remove(row);
                _countLabel.Text = _items.Count.ToString(CultureInfo.InvariantCulture);
                _haptics?.ImpactLight();
            });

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
                            _ = await _saved.SetSavedAsync(row.Id, PlainBool.True);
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
        if (_isNavigating)
        {
            return;
        }

        _isNavigating = true;
        try
        {
            _haptics?.Selection();
            var identity = row.Id;
            _feedStore?.ApplyOptimisticRead(identity.Source, identity.ProjectId);
            _ = _projectRepository.MarkAsReadAsync(identity, CancellationToken.None);
            await AppRoutes.NavigateAsync(AppRoutes.ProjectDetails(identity.Source, identity.ProjectId));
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
