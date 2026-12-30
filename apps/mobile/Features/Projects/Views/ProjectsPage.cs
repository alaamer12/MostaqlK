using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Networking;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Collections;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Home.ViewModels;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Features.Projects.Views.Components;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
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
using MostaqlK.UI.Sheets;
using FeedSettle = MostaqlK.UI.PlatformComponents.ContentSettle.ContentSettle;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.Projects.Views;

/// <summary>
/// Virtualized mobile projects feed hosted inside <see cref="TabScaffold"/>. Uses a bounded
/// <see cref="Grid"/> row containing <see cref="RefreshView"/> + <see cref="CollectionView"/>
/// (never wrapped in a <see cref="ScrollView"/>), wired to the shared
/// <see cref="ProjectFeedViewModel"/>, <see cref="SearchInputBox"/>, and
/// <see cref="IMobileSheetService.ShowProjectFiltersAsync"/>.
/// </summary>
[QueryProperty(nameof(FilterParam), "filter")]
public sealed class ProjectsPage : ContentPage
{
    /// <summary>Deep-link filter handoff (e.g. <c>?filter=unread</c> from a grouped OS notification).</summary>
    public string FilterParam { get; set; } = string.Empty;

    private readonly ProjectFeedViewModel _viewModel;
    private readonly GlobalAppStatusService _globalStatus;
    private readonly SourceFeedStore? _store;
    private readonly IProjectRepository? _projectRepository;
    private readonly MobileChromeViewModel? _chrome;
    private readonly IMobileSheetService? _sheetService;
    private readonly IToastService? _toast;
    private readonly IHapticService? _haptics;
    private readonly IConnectivity _connectivity;
    private readonly SavedProjectsStore _saved;
    private readonly IAuthorityBus? _authorityBus;
    private IDisposable? _authoritySubscription;

    private readonly SearchInputBox _searchBox;
    private readonly Border _filtersDot;
    private readonly Label _contextText;
    private readonly Border _activeFilterChip;
    private readonly Label _activeFilterLabel;
    private readonly RefreshView _refreshView;
    private readonly CollectionView _collectionView;
    private readonly View _loadingView;
    private readonly Grid _emptyHost;
    private readonly Grid _errorHost;
    private readonly Grid _offlineHost;
    private readonly Border _offlineBanner;
    private readonly Border _disabledBanner;
    private readonly Label _disabledLabel;

    private readonly ObservableCollection<ProjectCardViewModel> _filteredItems = [];
    private ObservableCollection<ProjectCardViewModel>? _subscribedProjects;
    private ProjectFilterResult _filters = new(PlainBool.False, null, null, FeedSortMode.Recent);
    private bool _isSubscribed;
    private bool _isNavigating;
    private bool _isRefreshing;
    private bool _isOffline;
    private bool _usingFilteredSource;
    private string? _lastStateRenditionKey;
    private SourceId _lastSeenSource;
    private string _lastSubmittedQuery = string.Empty;
    private SourceId _lastSubmittedSource;
    private bool _isLoadingMore;
    private int _syncQueued;

    public ProjectsPage()
    {
        var services = IPlatformApplication.Current!.Services;
        _viewModel = services.GetRequiredService<ProjectFeedViewModel>();
        _globalStatus = services.GetRequiredService<GlobalAppStatusService>();
        _store = services.GetService<SourceFeedStore>();
        _projectRepository = services.GetService<IProjectRepository>();
        _chrome = services.GetService<MobileChromeViewModel>();
        _sheetService = services.GetService<IMobileSheetService>();
        _toast = services.GetService<IToastService>();
        _haptics = services.GetService<IHapticService>();
        _connectivity = services.GetService<IConnectivity>() ?? Connectivity.Current;
        _saved = services.GetRequiredService<SavedProjectsStore>();
        _authorityBus = services.GetService<IAuthorityBus>();

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        // --- Row 0: Search bar + filter button ---
        _searchBox = new SearchInputBox
        {
            Placeholder = BuildSearchPlaceholder(),
            DebounceMilliseconds = 250,
            EntryAutomationId = "ProjectsSearchInput",
            SearchDescription = "بحث في المشاريع",
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Center,
        };
        _searchBox.DebouncedTextChanged += OnSearchDebounced;
        _searchBox.Completed += OnSearchCompleted;

        var filterIcon = new FaIcon
        {
            Icon = FaGlyph.Sliders,
            FontSize = 15,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        filterIcon.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        _filtersDot = new Border
        {
            WidthRequest = 8,
            HeightRequest = 8,
            StrokeThickness = 1.5,
            StrokeShape = new RoundRectangle { CornerRadius = 4 },
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, 8, 8, 0),
            IsVisible = false,
            InputTransparent = true,
        };
        _filtersDot.SetDynamicResource(VisualElement.BackgroundColorProperty, "Brand");
        _filtersDot.SetDynamicResource(Border.StrokeProperty, "SurfaceElevatedBrush");

        var filterButton = new Border
        {
            WidthRequest = 48,
            HeightRequest = 44,
            MinimumWidthRequest = 48,
            MinimumHeightRequest = 44,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            VerticalOptions = LayoutOptions.Center,
            Content = new Grid { Children = { filterIcon, _filtersDot } },
        };
        filterButton.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        filterButton.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        filterButton.Behaviors.Add(new PressableEffect());
        var filterTap = new TapGestureRecognizer();
        filterTap.Tapped += (_, _) => _ = OpenFiltersSheetAsync();
        filterButton.GestureRecognizers.Add(filterTap);
        SemanticProperties.SetDescription(filterButton, "تصفية المشاريع");

        var searchRow = new Grid
        {
            Padding = new Thickness(12, 10),
            ColumnSpacing = 8,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            Children = { _searchBox, filterButton },
        };
        Grid.SetColumn(_searchBox, 0);
        Grid.SetColumn(filterButton, 1);

        var searchLine = new BoxView { HeightRequest = 1 };
        searchLine.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        var searchContainer = new VerticalStackLayout
        {
            Spacing = 0,
            Children = { searchRow, searchLine },
        };
        searchContainer.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceCard");

        // --- Row 1: Context summary / active filter strip ---
        _contextText = new Label
        {
            FontFamily = "TajawalMedium",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
        };
        _contextText.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        _activeFilterLabel = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
        };
        _activeFilterLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var clearChipIcon = new FaIcon
        {
            Icon = FaGlyph.Xmark,
            FontSize = 10,
            VerticalOptions = LayoutOptions.Center,
        };
        clearChipIcon.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        _activeFilterChip = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(10, 4),
            VerticalOptions = LayoutOptions.Center,
            IsVisible = false,
            Content = new HorizontalStackLayout
            {
                Spacing = 5,
                VerticalOptions = LayoutOptions.Center,
                Children = { _activeFilterLabel, clearChipIcon },
            },
        };
        _activeFilterChip.SetDynamicResource(VisualElement.BackgroundColorProperty, "BrandSoft");
        _activeFilterChip.SetDynamicResource(Border.StrokeProperty, "BrandBrush");
        _activeFilterChip.Behaviors.Add(new PressableEffect());
        var clearFilterTap = new TapGestureRecognizer();
        clearFilterTap.Tapped += (_, _) => ClearLocalFilters();
        _activeFilterChip.GestureRecognizers.Add(clearFilterTap);
        SemanticProperties.SetDescription(_activeFilterChip, "مسح الفلاتر النشطة");

        var markAllLabel = new Label
        {
            Text = "تحديد الكل كمقروء",
            FontFamily = "TajawalExtraBold",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        markAllLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var markAllButton = new Border
        {
            MinimumHeightRequest = 44,
            Padding = new Thickness(8, 0),
            BackgroundColor = Colors.Transparent,
            StrokeThickness = 0,
            VerticalOptions = LayoutOptions.Center,
            Content = markAllLabel,
        };
        markAllButton.Behaviors.Add(new PressableEffect());
        var markAllTap = new TapGestureRecognizer();
        markAllTap.Tapped += (_, _) => OnMarkAllRead();
        markAllButton.GestureRecognizers.Add(markAllTap);
        SemanticProperties.SetDescription(markAllButton, "تحديد الكل كمقروء");

        var contextStart = new HorizontalStackLayout
        {
            Spacing = 8,
            VerticalOptions = LayoutOptions.Center,
            Children = { _contextText, _activeFilterChip },
        };

        var contextRow = new Grid
        {
            Padding = new Thickness(14, 0, 8, 0),
            MinimumHeightRequest = 44,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 8,
            Children = { contextStart, markAllButton },
        };
        Grid.SetColumn(contextStart, 0);
        Grid.SetColumn(markAllButton, 1);

        var contextLine = new BoxView { HeightRequest = 1 };
        contextLine.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        var contextContainer = new VerticalStackLayout
        {
            Spacing = 0,
            Children = { contextRow, contextLine },
        };
        contextContainer.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfacePage");

        // --- Row 2: Bounded CollectionView inside RefreshView (NO outer ScrollView) ---
        _collectionView = new CollectionView
        {
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 0 },
            ItemSizingStrategy = ItemSizingStrategy.MeasureAllItems,
            SelectionMode = SelectionMode.None,
            BackgroundColor = Colors.Transparent,
            VerticalScrollBarVisibility = ScrollBarVisibility.Default,
            ItemTemplate = new DataTemplate(() => new ProjectFeedCardView(
                OnCardOpened,
                OnCardToggleBookmark,
                OnCardMarkRead)),
            ItemsSource = _viewModel.Projects,
        };
        _collectionView.RemainingItemsThreshold = 10;
        _collectionView.RemainingItemsThresholdReached += OnRemainingItemsThresholdReached;

        _refreshView = new RefreshView
        {
            Content = _collectionView,
        };
        _refreshView.SetDynamicResource(RefreshView.RefreshColorProperty, "Brand");
        _refreshView.Refreshing += OnRefreshRequested;

        _offlineBanner = BuildOfflineBanner();
        _loadingView = BuildSkeletonList();
        _emptyHost = new Grid { IsVisible = false };
        _errorHost = new Grid { IsVisible = false };
        _offlineHost = new Grid { IsVisible = false };

        var feedArea = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
            Children = { _offlineBanner, _refreshView, _loadingView, _emptyHost, _errorHost, _offlineHost },
        };
        Grid.SetRow(_offlineBanner, 0);
        Grid.SetRow(_refreshView, 1);
        Grid.SetRow(_loadingView, 1);
        Grid.SetRow(_emptyHost, 1);
        Grid.SetRow(_errorHost, 1);
        Grid.SetRow(_offlineHost, 1);

        // --- Row 3: Optional platform-disabled notice strip ---
        _disabledLabel = new Label
        {
            FontFamily = "TajawalMedium",
            FontSize = 11.5,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        _disabledLabel.SetDynamicResource(Label.TextColorProperty, "Warning");

        _disabledBanner = new Border
        {
            Padding = new Thickness(14, 8),
            StrokeThickness = 0,
            IsVisible = false,
            Content = _disabledLabel,
        };
        _disabledBanner.SetDynamicResource(VisualElement.BackgroundColorProperty, "WarningSoft");
        var disabledTap = new TapGestureRecognizer();
        disabledTap.Tapped += (_, _) => _ = OpenPlatformsManagerAsync();
        _disabledBanner.GestureRecognizers.Add(disabledTap);
        SemanticProperties.SetDescription(_disabledBanner, "المنصة معطّلة — اضغط لفتح إدارة المنصات");

        var body = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto),
            },
            Children = { searchContainer, contextContainer, feedArea, _disabledBanner },
        };
        Grid.SetRow(searchContainer, 0);
        Grid.SetRow(contextContainer, 1);
        Grid.SetRow(feedArea, 2);
        Grid.SetRow(_disabledBanner, 3);

        Content = new TabScaffold { Body = body };
        UpdateConnectivityState();
        SyncStateViews();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // Deep-link handoff from OsNotificationActivation (?filter=unread): applied once,
        // then cleared so later visits do not inherit a stale filter.
        if (string.Equals(FilterParam, "unread", StringComparison.OrdinalIgnoreCase))
        {
            FilterParam = string.Empty;
            _filters = _filters with { UnreadOnly = PlainBool.True };
        }

        // Safety net alongside App's delayed start: any appearing surface may be the first
        // UI moment after onboarding completed.
        (Application.Current as App)?.EnsurePipelineStarted();

        Subscribe();
        _lastSeenSource = _viewModel.CurrentSourceId;
        UpdateConnectivityState();
        _searchBox.Placeholder = BuildSearchPlaceholder();
        SyncProjectsSubscription();
        SyncStateViews();
        _chrome?.SetUnreadProjects(_viewModel.UnreadCount);
        _ = _saved.EnsureHydratedAsync();
        _ = _viewModel.LoadAsync();
    }

    protected override void OnDisappearing()
    {
        Unsubscribe();
        base.OnDisappearing();
    }

    private void Subscribe()
    {
        if (_isSubscribed)
        {
            return;
        }

        _isSubscribed = true;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.BatchApplied -= OnBatchApplied;
        _viewModel.BatchApplied += OnBatchApplied;
        _viewModel.SnapshotApplied -= OnSnapshotApplied;
        _viewModel.SnapshotApplied += OnSnapshotApplied;
        _globalStatus.PropertyChanged -= OnGlobalStatusPropertyChanged;
        _globalStatus.PropertyChanged += OnGlobalStatusPropertyChanged;
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        BrandPalette.PaletteChanged += OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged += OnPaletteOrThemeChanged;
        _connectivity.ConnectivityChanged -= OnConnectivityChanged;
        _connectivity.ConnectivityChanged += OnConnectivityChanged;
        _saved.Changed -= OnSavedChanged;
        _saved.Changed += OnSavedChanged;

        // Platform enablement flips repaint the disabled banner + header status immediately —
        // the user toggling the switcher sheet sees the effect without leaving this page.
        _authoritySubscription ??= _authorityBus?.Subscribe<SourceEnablementChanged>(envelope =>
        {
            if (envelope.Signal.Source == _viewModel.CurrentSourceId)
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    _viewModel.RefreshHeaderStatus();
                    SyncStateViews();
                });
            }
        });

        SyncProjectsSubscription();
    }

    private void Unsubscribe()
    {
        if (!_isSubscribed)
        {
            return;
        }

        _isSubscribed = false;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.BatchApplied -= OnBatchApplied;
        _viewModel.SnapshotApplied -= OnSnapshotApplied;
        _globalStatus.PropertyChanged -= OnGlobalStatusPropertyChanged;
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
        _connectivity.ConnectivityChanged -= OnConnectivityChanged;
        _saved.Changed -= OnSavedChanged;
        _authoritySubscription?.Dispose();
        _authoritySubscription = null;

        if (_subscribedProjects is not null)
        {
            _subscribedProjects.CollectionChanged -= OnProjectsCollectionChanged;
            _subscribedProjects = null;
        }
    }

    private void SyncProjectsSubscription()
    {
        if (ReferenceEquals(_subscribedProjects, _viewModel.Projects))
        {
            return;
        }

        if (_subscribedProjects is not null)
        {
            _subscribedProjects.CollectionChanged -= OnProjectsCollectionChanged;
        }

        _subscribedProjects = _viewModel.Projects;
        _subscribedProjects.CollectionChanged -= OnProjectsCollectionChanged;
        _subscribedProjects.CollectionChanged += OnProjectsCollectionChanged;

        if (!HasActiveLocalFilters)
        {
            _collectionView.ItemsSource = _viewModel.Projects;
            _usingFilteredSource = false;
        }
    }

    private bool HasActiveLocalFilters =>
        _filters.UnreadOnly.Value
        || _filters.MinBudget is not null
        || _filters.MaxBudget is not null
        || _filters.Sort != FeedSortMode.Recent;

    private string BuildSearchPlaceholder()
    {
        var name = _viewModel.ActiveSourceName;
        return string.IsNullOrWhiteSpace(name)
            ? "بحث في المشاريع..."
            : $"بحث في مشاريع {name}...";
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (string.Equals(e.PropertyName, nameof(ProjectFeedViewModel.Projects), StringComparison.Ordinal))
            {
                SyncProjectsSubscription();
            }

            if (e.PropertyName is nameof(ProjectFeedViewModel.ActiveSourceName)
                or nameof(ProjectFeedViewModel.SearchPlaceholder))
            {
                _searchBox.Placeholder = BuildSearchPlaceholder();
            }

            if (e.PropertyName is nameof(ProjectFeedViewModel.UnreadCount))
            {
                _chrome?.SetUnreadProjects(_viewModel.UnreadCount);
            }

            SyncStateViews();
        });
    }

    private void OnSnapshotApplied(object? sender, EventArgs e) => QueueSyncStateViews();

    private void QueueSyncStateViews()
    {
        if (Interlocked.Exchange(ref _syncQueued, 1) != 0)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            Interlocked.Exchange(ref _syncQueued, 0);
            if (_isSubscribed)
            {
                SyncStateViews();
            }
        });
    }

    private void OnBatchApplied(object? sender, EventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            SyncStateViews();
            FeedSettle.RunFor(_collectionView);
        });
    }

    private void OnProjectsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(SyncStateViews);
    }

    private void OnGlobalStatusPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or "" or nameof(GlobalAppStatusService.ActiveSource))
        {
            var active = _globalStatus.ActiveSource;
            if (active != _lastSeenSource)
            {
                // Source morph: client-side filters and the search box are source-scoped state —
                // carrying them across would silently filter the new source's feed by the old
                // source's criteria.
                _lastSeenSource = active;
                _filters = new ProjectFilterResult(PlainBool.False, null, null, FeedSortMode.Recent);
                if (!string.IsNullOrEmpty(_searchBox.Text))
                {
                    _searchBox.Clear();
                }
            }

            MainThread.BeginInvokeOnMainThread(() =>
            {
                _searchBox.Placeholder = BuildSearchPlaceholder();
                SyncStateViews();
                FeedSettle.RunFor(_collectionView);
            });
        }
    }

    private void OnSavedChanged()
    {
        // SavedProjectsStore.Changed fans out to every visible card so bookmark glyphs repaint
        // when the user returns from ProjectDetailsPage or SavedPage.
        MainThread.BeginInvokeOnMainThread(() =>
        {
            foreach (var card in _viewModel.Projects)
            {
                card.NotifyBookmarkChanged();
            }
        });
    }

    private void OnPaletteOrThemeChanged()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _searchBox.Placeholder = BuildSearchPlaceholder();
            _collectionView.BackgroundColor = Colors.Transparent;
        });
    }

    private void OnConnectivityChanged(object? sender, ConnectivityChangedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            UpdateConnectivityState();
            SyncStateViews();
        });
    }

    private void UpdateConnectivityState() =>
        _isOffline = _connectivity.NetworkAccess is NetworkAccess.None or NetworkAccess.Unknown;

    private void OnSearchDebounced(object? sender, TextChangedEventArgs e)
    {
        var query = e.NewTextValue ?? string.Empty;
        _ = RunSearchSafelyAsync(query);
    }

    // DebouncedEntry.OnCompleted already FlushImmediate()s (which raises DebouncedTextChanged
    // → OnSearchDebounced → RunSearchSafelyAsync); calling FlushImmediate again here fired the
    // same query a second time. The dedupe guard below is the belt for any residual double signal.
    private void OnSearchCompleted(object? sender, EventArgs e)
    {
        // Intentional no-op: DebouncedEntry.OnCompleted already flushed the pending debounce,
        // which raised DebouncedTextChanged → OnSearchDebounced → RunSearchSafelyAsync.
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectsPage_RunSearchSafelyAsync")]
    private async Task RunSearchSafelyAsync(string query)
    {
        try
        {
            var normalized = query.Trim();
            var scope = _viewModel.CurrentSourceId;
            if (string.Equals(normalized, _lastSubmittedQuery, StringComparison.Ordinal)
                && scope == _lastSubmittedSource
                && !_viewModel.HasError)
            {
                return;
            }

            _lastSubmittedQuery = normalized;
            _lastSubmittedSource = scope;

            if (normalized.Length == 0)
            {
                await _viewModel.ClearSearchAsync();
            }
            else
            {
                await _viewModel.SearchAsync(normalized);
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectsPage.Search"), ex);
        }
    }

    private void OnRefreshRequested(object? sender, EventArgs e)
    {
        if (_isRefreshing)
        {
            return;
        }

        _ = RefreshFeedAsync();
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectsPage_RefreshFeedAsync")]
    private async Task RefreshFeedAsync()
    {
        _isRefreshing = true;
        try
        {
            UpdateConnectivityState();
            if (_isOffline)
            {
                // Offline with an empty store: show the full offline state instead of firing a
                // refresh that can only fail; offline with rows keeps the last-page banner path.
                if (_viewModel.Projects.Count == 0)
                {
                    return;
                }

                _offlineBanner.IsVisible = true;
                if (_toast is not null)
                {
                    await _toast.ShowAsync("لا يوجد اتصال — تم الاحتفاظ بآخر المشاريع المحفوظة");
                }

                return;
            }

            _haptics?.ImpactMedium();
            await _viewModel.RefreshAsync();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectsPage.Refresh"), ex);
            if (_toast is not null)
            {
                await _toast.ShowAsync("تعذر تحديث المشاريع الآن");
            }
        }
        finally
        {
            _isRefreshing = false;
            _refreshView.IsRefreshing = false;
            SyncStateViews();
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectsPage_OpenPlatformsManagerAsync")]
    private async Task OpenPlatformsManagerAsync()
    {
        if (_sheetService is null)
        {
            return;
        }

        try
        {
            _haptics?.Selection();
            await _sheetService.ShowPlatformsManagerAsync(() => SyncStateViews());
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectsPage.OpenPlatformsManager"), ex);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectsPage_OpenFiltersSheetAsync")]
    private async Task OpenFiltersSheetAsync()
    {
        _haptics?.Selection();
        if (_sheetService is null)
        {
            if (_toast is not null)
            {
                await _toast.ShowAsync("لوحة الفلاتر غير متاحة حالياً");
            }

            return;
        }

        try
        {
            await _sheetService.ShowProjectFiltersAsync(
                _filters,
                OnFiltersAppliedAsync,
                _viewModel.FilterDescriptor,
                _viewModel.FilterStoredQuery,
                _viewModel.ApplyFilterSelection);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectsPage.OpenFilters"), ex);
        }
    }

    private Task OnFiltersAppliedAsync(ProjectFilterResult next)
    {
        _filters = next;
        SyncStateViews();
        return Task.CompletedTask;
    }

    private void ClearLocalFilters()
    {
        _haptics?.Selection();
        _filters = new ProjectFilterResult(PlainBool.False, null, null, FeedSortMode.Recent);
        SyncStateViews();
    }

    private void OnMarkAllRead()
    {
        _haptics?.Selection();
        _viewModel.MarkAllRead();
        _chrome?.SetUnreadProjects(0);
        SyncStateViews();
        if (_toast is not null)
        {
            _ = _toast.ShowAsync("تم تحديد جميع المشاريع كمقروءة");
        }
    }

    private void OnCardOpened(ProjectCardViewModel card)
    {
        if (_isNavigating)
        {
            return;
        }

        _ = NavigateToDetailsAsync(card);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectsPage_NavigateToDetailsAsync")]
    private async Task NavigateToDetailsAsync(ProjectCardViewModel card)
    {
        _isNavigating = true;
        try
        {
            _haptics?.ImpactLight();
            // SelectProjectAsync owns the whole read-marking contract: optimistic store overlay,
            // card flip, whole-store UnreadCount decrement, deferred DB write, then navigation.
            await _viewModel.SelectProjectAsync(card);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectsPage.OpenProject"), ex);
        }
        finally
        {
            _isNavigating = false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectsPage.OnCardToggleBookmark")]
    private async void OnCardToggleBookmark(ProjectCardViewModel card)
    {
        try
        {
            var saved = await _saved.ToggleAsync(
                new SourceProjectId(card.Project.Source, card.Project.ProjectId)).ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                _haptics?.Selection();
                if (_toast is not null)
                {
                    _ = _toast.ShowAsync(saved.Value ? "حُفظ المشروع في المحفوظات" : "أُزيل المشروع من المحفوظات");
                }
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectsPage.ToggleBookmark"), ex);
        }
    }

    private void OnCardMarkRead(ProjectCardViewModel card)
    {
        _haptics?.Selection();
        var identity = new SourceProjectId(card.Project.Source, card.Project.ProjectId);
        var wasUnread = card.IsUnread;

        if (wasUnread)
        {
            _store?.ApplyOptimisticRead(identity.Source, identity.ProjectId);
            card.MarkAsRead();
            _viewModel.UnreadCount = Math.Max(0, _viewModel.UnreadCount - 1);
            _chrome?.SetUnreadProjects(_viewModel.UnreadCount);

            if (_projectRepository is { } repo)
            {
                DeferredPreferences.Enqueue(
                    NonEmptyString.From(PlainString.From($"read:{identity.Source}:{identity.ProjectId.Primitive.Value}")),
                    async () =>
                    {
                        var result = await repo.MarkAsReadAsync(identity);
                        if (!result.IsOk.Value)
                        {
                            InteractionLogger.Mark(
                                PlainString.From("ProjectsPage.MarkAsRead"),
                                PlainString.From("FAULT"),
                                new { code = result.Error.Code, message = result.Error.ExternalMessage.Value });
                        }
                    });
            }

            if (_toast is not null)
            {
                _ = _toast.ShowAsync("تم تحديد المشروع كمقروء");
            }
        }
        else
        {
            _store?.ApplyOptimisticUnread(identity.Source, identity.ProjectId);
            card.MarkAsUnread();
            _viewModel.UnreadCount += 1;
            _chrome?.SetUnreadProjects(_viewModel.UnreadCount);

            if (_projectRepository is { } repo)
            {
                DeferredPreferences.Enqueue(
                    NonEmptyString.From(PlainString.From($"unread:{identity.Source}:{identity.ProjectId.Primitive.Value}")),
                    async () =>
                    {
                        var result = await repo.MarkAsUnreadAsync(identity);
                        if (!result.IsOk.Value)
                        {
                            InteractionLogger.Mark(
                                PlainString.From("ProjectsPage.MarkAsUnread"),
                                PlainString.From("FAULT"),
                                new { code = result.Error.Code, message = result.Error.ExternalMessage.Value });
                        }
                    });
            }

            if (_toast is not null)
            {
                _ = _toast.ShowAsync("تم تحديد المشروع كغير مقروء");
            }
        }

        SyncStateViews();
    }

    private void OnRemainingItemsThresholdReached(object? sender, EventArgs e) => _ = LoadMorePageAsync();

    /// <summary>
    /// Pages older rows in beyond the store's bounded window via
    /// <see cref="IProjectRepository.GetRecentPageAsync"/>. Offset is the live row count — the
    /// dedupe pass below makes a drifting count (rows arriving/left between passes) harmless.
    /// Skipped while searching (the FTS page is its own bounded result set) and offline.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectsPage_LoadMorePageAsync")]
    private async Task LoadMorePageAsync()
    {
        if (_isLoadingMore
            || _projectRepository is null
            || _viewModel.IsSearchActive
            || _viewModel.IsPlatformDisabled
            || _isOffline)
        {
            return;
        }

        _isLoadingMore = true;
        try
        {
            var source = _viewModel.CurrentSourceId;
            var limit = PositiveInt.From(PlainInt.From(100));
            var offset = NonNegativeInt.From(PlainInt.From(_viewModel.Projects.Count));
            var result = await _projectRepository.GetRecentPageAsync(source, limit, offset).ConfigureAwait(false);
            if (!result.IsOk.Value || result.Value.Count == 0)
            {
                return;
            }

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                var existing = new HashSet<SiteProjectId>(_viewModel.Projects.Select(static c => c.Project.ProjectId));
                var added = 0;
                foreach (var summary in result.Value)
                {
                    if (!existing.Add(summary.ProjectId))
                    {
                        continue;
                    }

                    _viewModel.Projects.Add(new ProjectCardViewModel(
                        summary,
                        card => _ = _viewModel.SelectProjectAsync(card)));
                    added++;
                }

                if (added > 0)
                {
                    SyncStateViews();
                }
            });
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectsPage.LoadMore"), ex);
        }
        finally
        {
            _isLoadingMore = false;
        }
    }

    private void SyncStateViews()
    {
        var activeFilters = HasActiveLocalFilters;
        _filtersDot.IsVisible = activeFilters;

        if (activeFilters)
        {
            RebuildFilteredItems();
            if (!_usingFilteredSource)
            {
                _collectionView.ItemsSource = _filteredItems;
                _usingFilteredSource = true;
            }

            var filterCount = CountActiveFilters();
            _activeFilterLabel.Text = filterCount == 1 ? "فلتر نشط" : $"{filterCount} فلاتر";
            _activeFilterChip.IsVisible = true;
        }
        else
        {
            if (_usingFilteredSource)
            {
                _collectionView.ItemsSource = _viewModel.Projects;
                _usingFilteredSource = false;
            }

            _activeFilterChip.IsVisible = false;
        }

        var visibleCount = activeFilters ? _filteredItems.Count : _viewModel.Projects.Count;
        var unreadCount = activeFilters
            ? _filteredItems.Count(static p => p.IsUnread)
            : _viewModel.UnreadCount;
        var trackedCount = activeFilters ? visibleCount : _viewModel.TrackedCount;

        _contextText.Text = _viewModel.IsLoading && _viewModel.Projects.Count == 0
            ? "جارٍ تحديث المشاريع…"
            : $"{trackedCount.ToString(CultureInfo.InvariantCulture)} مشروعًا · {unreadCount.ToString(CultureInfo.InvariantCulture)} غير مقروء";

        _disabledBanner.IsVisible = _viewModel.IsPlatformDisabled;
        if (_viewModel.IsPlatformDisabled)
        {
            _disabledLabel.Text = "الفحص متوقف لأن هذه المنصة معطّلة من الإعدادات";
        }

        var showSkeleton = _viewModel.IsLoading && _viewModel.Projects.Count == 0;
        var showOfflineFull = !showSkeleton && _isOffline && _viewModel.Projects.Count == 0;
        var showError = !showSkeleton && !showOfflineFull && _viewModel.HasError && _viewModel.Projects.Count == 0;
        var showEmpty = !showSkeleton && !showOfflineFull && !showError && visibleCount == 0;
        var showFeed = !showSkeleton && !showOfflineFull && !showError && visibleCount > 0;

        _offlineBanner.IsVisible = _isOffline && !showOfflineFull;
        _loadingView.IsVisible = showSkeleton;
        _errorHost.IsVisible = showError;
        _offlineHost.IsVisible = showOfflineFull;
        _emptyHost.IsVisible = showEmpty;
        _refreshView.IsVisible = showFeed;

        var stateKey = showFeed
            ? "feed"
            : showSkeleton
                ? "loading"
                : showOfflineFull
                    ? "offline"
                    : showError
                        ? $"error:{_viewModel.ErrorMessage}"
                        : $"empty:{ResolveEmptyKind()}";

        if (string.Equals(stateKey, _lastStateRenditionKey, StringComparison.Ordinal))
        {
            return;
        }

        _lastStateRenditionKey = stateKey;

        if (showError)
        {
            _errorHost.Children.Clear();
            _errorHost.Children.Add(ScreenStates.Error(
                "تعذر تحديث المشاريع",
                string.IsNullOrWhiteSpace(_viewModel.ErrorMessage)
                    ? "حدث خطأ أثناء جلب المشاريع."
                    : _viewModel.ErrorMessage,
                "إعادة المحاولة",
                () => _ = RefreshFeedAsync()));
        }
        else if (showOfflineFull)
        {
            _offlineHost.Children.Clear();
            _offlineHost.Children.Add(ScreenStates.Offline(
                onRetry: () => _ = RefreshFeedAsync()));
        }
        else if (showEmpty)
        {
            BuildEmptyContent();
        }
    }

    private void RebuildFilteredItems()
    {
        var matches = new List<ProjectCardViewModel>(_viewModel.Projects.Count);
        foreach (var card in _viewModel.Projects)
        {
            if (_filters.UnreadOnly.Value && !card.IsUnread)
            {
                continue;
            }

            if (_filters.MinBudget is not null || _filters.MaxBudget is not null)
            {
                var range = DecimalRangeParser.TryParseRange(card.Project.Budget?.AsPlain());
                if (range is not { } parsed)
                {
                    continue;
                }

                if (_filters.MinBudget is { } min && parsed.Max < min.Value)
                {
                    continue;
                }

                if (_filters.MaxBudget is { } max && parsed.Min > max.Value)
                {
                    continue;
                }
            }

            matches.Add(card);
        }

        if (_filters.Sort == FeedSortMode.BudgetDesc)
        {
            matches.Sort(static (a, b) => BudgetSortKey(b).CompareTo(BudgetSortKey(a)));
        }
        else if (_filters.Sort == FeedSortMode.ProposalsAsc)
        {
            matches.Sort(static (a, b) => a.ProposalCount.CompareTo(b.ProposalCount));
        }

        // Keyed incremental diff (reactive plan R2.1): the filtered projection re-orders and
        // re-filters IN PLACE on every batch — enrichment completing, read flips, budget parses —
        // so the bound CollectionView emits only Add/Remove/Move deltas and keeps its scroll anchor.
        // Clear()+re-add here was the scroll-jump / container-teardown source the VM's own patch
        // strategy already eliminated for the unfiltered list.
        KeyedCollectionSync.Sync(_filteredItems, matches);
    }

    private static decimal BudgetSortKey(ProjectCardViewModel card) =>
        DecimalRangeParser.TryParseRange(card.Project.Budget?.AsPlain()) is { } range
            ? range.Max
            : decimal.MinValue;

    private int CountActiveFilters()
    {
        var count = 0;
        if (_filters.UnreadOnly.Value)
        {
            count++;
        }

        if (_filters.MinBudget is not null || _filters.MaxBudget is not null)
        {
            count++;
        }

        if (_filters.Sort != FeedSortMode.Recent)
        {
            count++;
        }

        return count;
    }

    private string ResolveEmptyKind()
    {
        if (_viewModel.IsPlatformDisabled && _viewModel.Projects.Count == 0)
        {
            return "disabled";
        }

        if (_viewModel.IsSearchActive)
        {
            return $"search:{_viewModel.EmptyStateTitle}:{_viewModel.EmptyStateSubtitle}";
        }

        if (HasActiveLocalFilters)
        {
            return "filtered";
        }

        return $"default:{_viewModel.EmptyStateTitle}:{_viewModel.EmptyStateSubtitle}";
    }

    private void BuildEmptyContent()
    {
        _emptyHost.Children.Clear();
        if (_viewModel.IsPlatformDisabled && _viewModel.Projects.Count == 0)
        {
            _emptyHost.Children.Add(ScreenStates.Empty(
                "هذه المنصة معطّلة",
                "فعّل المنصة من الإعدادات لاستئناف الفحص وعرض المشاريع."));
        }
        else if (_viewModel.IsSearchActive)
        {
            var title = string.IsNullOrWhiteSpace(_viewModel.EmptyStateTitle)
                ? "لا توجد نتائج مطابقة"
                : _viewModel.EmptyStateTitle;
            var subtitle = string.IsNullOrWhiteSpace(_viewModel.EmptyStateSubtitle)
                ? "جرّب كلمات بحث أخرى أو امسح البحث."
                : _viewModel.EmptyStateSubtitle;

            _emptyHost.Children.Add(ScreenStates.Empty(
                title,
                subtitle,
                "مسح البحث",
                () =>
                {
                    _searchBox.Clear();
                    _ = _viewModel.ClearSearchAsync();
                }));
        }
        else if (HasActiveLocalFilters)
        {
            _emptyHost.Children.Add(ScreenStates.Empty(
                "لا توجد مشاريع مطابقة",
                "جرّب توسيع الفلاتر المحددة لعرض المزيد من النتائج.",
                "إعادة ضبط الفلاتر",
                ClearLocalFilters));
        }
        else
        {
            var title = string.IsNullOrWhiteSpace(_viewModel.EmptyStateTitle)
                ? "لا توجد مشاريع بعد"
                : _viewModel.EmptyStateTitle;
            var subtitle = string.IsNullOrWhiteSpace(_viewModel.EmptyStateSubtitle)
                ? "ستظهر المشاريع الجديدة هنا فور اكتشافها."
                : _viewModel.EmptyStateSubtitle;

            _emptyHost.Children.Add(ScreenStates.Empty(
                title,
                subtitle,
                "تحديث القائمة",
                () => _ = RefreshFeedAsync()));
        }
    }

    private static Border BuildOfflineBanner()
    {
        var icon = new FaIcon
        {
            Icon = FaGlyph.WifiSlash,
            FontSize = 12,
            VerticalOptions = LayoutOptions.Center,
        };
        icon.SetDynamicResource(Label.TextColorProperty, "Warning");

        var text = new Label
        {
            Text = "أنت غير متصل — تعرض آخر المشاريع المحفوظة",
            FontFamily = "TajawalBold",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        text.SetDynamicResource(Label.TextColorProperty, "Warning");

        var banner = new Border
        {
            Padding = new Thickness(14, 8),
            StrokeThickness = 0,
            IsVisible = false,
            Content = new HorizontalStackLayout
            {
                Spacing = 8,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Children = { icon, text },
            },
        };
        banner.SetDynamicResource(VisualElement.BackgroundColorProperty, "WarningSoft");
        return banner;
    }

    private static View BuildSkeletonList()
    {
        var stack = new VerticalStackLayout { Spacing = 0 };
        stack.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfacePage");

        for (var i = 0; i < 6; i++)
        {
            var card = new VerticalStackLayout
            {
                Padding = new Thickness(16, 14),
                Spacing = 10,
                Children =
                {
                    ScreenStates.Skel(15, 0.85),
                    ScreenStates.Skel(12, 0.68),
                    ScreenStates.Skel(10, 0.42),
                },
            };
            card.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceCard");
            stack.Children.Add(card);

            var line = new BoxView { HeightRequest = 1 };
            line.SetDynamicResource(BoxView.ColorProperty, "Hairline");
            stack.Children.Add(line);
        }

        return stack;
    }
}
