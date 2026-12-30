using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Features.Projects.Views;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.SearchIndex;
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
using MostaqlK.UI.Feedback;
using MostaqlK.UI.PlatformComponents;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.Search.Views;

/// <summary>
/// Full-text project search screen powered by <see cref="FtsQueryService"/> and a virtualized
/// <see cref="CollectionView"/> inside a bounded <see cref="Grid"/> (never nested in a
/// <see cref="ScrollView"/>). Uses <see cref="SearchInputBox"/> with 250ms debounce and instant
/// IME Search, cancelling stale queries on every new keystroke or disappearance.
/// </summary>
public sealed class SearchPage : ContentPage
{
    private const int SearchDebounceMs = 250;
    private const int SearchPageSize = 50;
    private const int MaxRecentSearches = 8;

    private readonly FtsQueryService? _ftsService;
    private readonly SourceRegistry? _registry;
    private readonly GlobalAppStatusService? _globalStatus;
    private readonly IHapticService? _haptics;
    private readonly IToastService? _toast;
    private readonly IProjectRepository? _projectRepository;
    private readonly SourceFeedStore? _feedStore;
    private readonly PipelineStoreBridge? _pipelineBridge;
    private readonly ISettingsRepository? _settings;
    private readonly PlatformEnablement? _enablement;

    private readonly SearchInputBox _searchBox;
    private readonly Label _metaLabel;
    private readonly CollectionView _resultsList;
    private readonly ContentView _stateOverlay;
    private readonly ObservableCollection<SearchResultItem> _results = [];
    private readonly HorizontalStackLayout _scopeBar;
    private readonly Button _loadMoreButton;

    private CancellationTokenSource? _searchCts;
    private long _queryVersion;
    private bool _subscribed;

    // Cross-source scope: null = every enabled source ("الكل"); a SourceId scopes to that platform.
    private SourceId? _scope;
    private string _currentQuery = string.Empty;
    private bool _hasMore;
    private bool _isLoadingMore;
    private bool _hasError;
    private string _lastSubmittedQuery = string.Empty;
    private SourceId? _lastSubmittedSource;
    private readonly List<string> _recentSearches = [];

    public SearchPage()
    {
        var services = IPlatformApplication.Current?.Services;
        _ftsService = services?.GetService<FtsQueryService>();
        _registry = services?.GetService<SourceRegistry>();
        _globalStatus = services?.GetService<GlobalAppStatusService>();
        _haptics = services?.GetService<IHapticService>();
        _toast = services?.GetService<IToastService>();
        _projectRepository = services?.GetService<IProjectRepository>();
        _feedStore = services?.GetService<SourceFeedStore>();
        _pipelineBridge = services?.GetService<PipelineStoreBridge>();
        _settings = services?.GetService<ISettingsRepository>();
        _enablement = services?.GetService<PlatformEnablement>();
        LoadRecentSearches();

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        var bar = new MobileBackBar { Title = "البحث" };

        _searchBox = new SearchInputBox
        {
            Placeholder = "ابحث في العنوان أو الوصف أو المهارات...",
            DebounceMilliseconds = SearchDebounceMs,
            SearchDescription = "بحث في المشاريع",
            EntryAutomationId = "SearchPage_QueryInput",
            ClearCommand = new Command(() => ResetToInitialState(clearText: false)),
        };

        _metaLabel = new Label
        {
            FontFamily = "TajawalMedium",
            FontSize = 12,
            IsVisible = false,
        };
        _metaLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        // Scope chips: "الكل" searches every enabled source; each chip scopes to one platform.
        _scopeBar = new HorizontalStackLayout { Spacing = 6 };
        RebuildScopeChips();

        var searchHeader = new VerticalStackLayout
        {
            Padding = new Thickness(14, 12),
            Spacing = 8,
            Children = { _searchBox, _metaLabel, _scopeBar },
        };
        searchHeader.SetDynamicResource(BackgroundColorProperty, "SurfaceCard");

        var headerHairline = new BoxView { HeightRequest = 1 };
        headerHairline.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        var headerWrap = new VerticalStackLayout
        {
            Spacing = 0,
            Children = { searchHeader, headerHairline },
        };

        // MeasureAllItems: result cards have variable height (description + skill chips) —
        // MeasureFirstItem would clip every card after the first.
        _resultsList = new CollectionView
        {
            ItemsSource = _results,
            SelectionMode = SelectionMode.None,
            ItemSizingStrategy = ItemSizingStrategy.MeasureAllItems,
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 10 },
            ItemTemplate = new DataTemplate(BuildResultCard),
            Margin = new Thickness(14, 10, 14, 0),
        };
        _resultsList.Scrolled += OnResultsScrolled;

        _loadMoreButton = new Button
        {
            Text = "تحميل المزيد من النتائج",
            IsVisible = false,
        };
        _loadMoreButton.SetDynamicResource(Button.TextColorProperty, "BrandInk");
        _loadMoreButton.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevated");
        _loadMoreButton.Clicked += (_, _) => _ = LoadMoreAsync();
        _resultsList.Footer = _loadMoreButton;

        _stateOverlay = new ContentView();

        var resultsHost = new Grid
        {
            Children = { _resultsList, _stateOverlay },
        };

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
            Children = { bar, headerWrap, resultsHost },
        };
        Grid.SetRow(bar, 0);
        Grid.SetRow(headerWrap, 1);
        Grid.SetRow(resultsHost, 2);
        Content = root;

        ShowInitialHint();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Subscribe();
        RebuildScopeChips();
        UpdateSourceMeta();
    }

    protected override void OnDisappearing()
    {
        CancelPendingSearch();
        Unsubscribe();
        base.OnDisappearing();
    }

    private void Subscribe()
    {
        if (_subscribed)
        {
            return;
        }

        _subscribed = true;
        _searchBox.DebouncedTextChanged += OnDebouncedTextChanged;
        _searchBox.Completed += OnSearchCompleted;
        if (_globalStatus is not null)
        {
            _globalStatus.PropertyChanged += OnGlobalStatusChanged;
        }

        if (_feedStore is not null)
        {
            _feedStore.SnapshotUpdated += OnFeedSnapshotUpdated;
        }

        if (_pipelineBridge is not null)
        {
            _pipelineBridge.ProjectEnriched += OnProjectEnriched;
        }
    }

    private void Unsubscribe()
    {
        if (!_subscribed)
        {
            return;
        }

        _subscribed = false;
        _searchBox.DebouncedTextChanged -= OnDebouncedTextChanged;
        _searchBox.Completed -= OnSearchCompleted;
        if (_globalStatus is not null)
        {
            _globalStatus.PropertyChanged -= OnGlobalStatusChanged;
        }

        if (_feedStore is not null)
        {
            _feedStore.SnapshotUpdated -= OnFeedSnapshotUpdated;
        }

        if (_pipelineBridge is not null)
        {
            _pipelineBridge.ProjectEnriched -= OnProjectEnriched;
        }
    }

    /// <summary>
    /// Feed snapshots carry the freshest <see cref="ProjectSummary"/> rows (read flips applied
    /// in place, enrichment batches coalesced). Re-sync every displayed result so the unread dot
    /// and card fields track store state without a re-query.
    /// </summary>
    private void OnFeedSnapshotUpdated(FeedSnapshot snapshot)
    {
        MainThread.BeginInvokeOnMainThread(SyncDisplayedResultsFromSnapshots);
    }

    /// <summary>
    /// Enrichment completes off the feed slice for rows older than the top-100 page, so the
    /// snapshot lookup can miss — fall back to the details repository for those rows.
    /// </summary>
    private void OnProjectEnriched(SourceProjectId projectId)
    {
        MainThread.BeginInvokeOnMainThread(() => RefreshDisplayedResult(projectId));
    }

    private void SyncDisplayedResultsFromSnapshots()
    {
        if (_feedStore is null)
        {
            return;
        }

        for (var i = 0; i < _results.Count; i++)
        {
            var item = _results[i];
            var summary = FindSnapshotSummary(item.Source, item.ProjectId);
            if (summary is not null)
            {
                ApplySummaryToItem(item, summary);
            }
        }
    }

    private void RefreshDisplayedResult(SourceProjectId projectId)
    {
        var item = FindResultItem(projectId.Source, projectId.ProjectId);
        if (item is null)
        {
            return;
        }

        var summary = _feedStore is null ? null : FindSnapshotSummary(projectId.Source, projectId.ProjectId);
        if (summary is not null)
        {
            ApplySummaryToItem(item, summary);
            return;
        }

        _ = LoadResultItemFromDetailsAsync(projectId);
    }

    private SearchResultItem? FindResultItem(SourceId source, SiteProjectId projectId)
    {
        foreach (var item in _results)
        {
            if (item.Source == source && item.ProjectId == projectId)
            {
                return item;
            }
        }

        return null;
    }

    private ProjectSummary? FindSnapshotSummary(SourceId source, SiteProjectId projectId)
    {
        if (_feedStore is null)
        {
            return null;
        }

        foreach (var snapshot in new[] { _feedStore.Peek(source), _feedStore.PeekSearch(source) })
        {
            if (snapshot is null)
            {
                continue;
            }

            foreach (var feedItem in snapshot.Items)
            {
                if (feedItem.Summary is { } summary
                    && summary.Source == source
                    && summary.ProjectId == projectId)
                {
                    return summary;
                }
            }
        }

        return null;
    }

    /// <summary>Re-formats one summary into the row's bound fields; setters raise PropertyChanged only on real deltas.</summary>
    private void ApplySummaryToItem(SearchResultItem item, ProjectSummary project)
    {
        var formatted = FormatForItem(project);
        item.Update(
            project.Title.Primitive.Value,
            project.Description.Value.Trim(),
            formatted.Budget,
            BudgetNeedsLtr(project.Source),
            project.PublishTimeText.Value.Trim(),
            project.ProposalCountText.Value.Trim(),
            formatted.Skills,
            project.IsUnread.Value,
            project.EnrichmentStatus);
    }

    /// <summary>
    /// Last-resort refresh for enriched rows outside every feed slice: reads the details row and
    /// patches the displayed item (read state is preserved — details carry no unread flag).
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SearchPage_LoadResultItemFromDetailsAsync")]
    private async Task LoadResultItemFromDetailsAsync(SourceProjectId projectId)
    {
        if (_projectRepository is null)
        {
            return;
        }

        try
        {
            var result = await _projectRepository
                .GetDetailsAsync(projectId, CancellationToken.None)
                .ConfigureAwait(false);
            if (!result.IsOk.Value || result.Value is not { } details)
            {
                return;
            }

            var skills = details.Skills
                .Take(4)
                .Select(static s => s.Name.ToString())
                .ToArray();
            var budget = FormatBudget(projectId.Source, details.Budget);

            MainThread.BeginInvokeOnMainThread(() =>
            {
                var item = FindResultItem(projectId.Source, projectId.ProjectId);
                if (item is null)
                {
                    return;
                }

                item.Update(
                    details.Title.Primitive.Value,
                    details.Description.Value.Trim(),
                    budget,
                    BudgetNeedsLtr(projectId.Source),
                    details.PublishTimeText.Value.Trim(),
                    details.ProposalCountText.Value.Trim(),
                    skills,
                    item.IsUnread,
                    details.EnrichmentStatus);
            });
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SearchPage.LoadResultItemFromDetails"), ex);
        }
    }

    private void OnGlobalStatusChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or "" or nameof(GlobalAppStatusService.ActiveSource))
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                UpdateSourceMeta();
                var current = (_searchBox.Text ?? string.Empty).Trim();
                if (current.Length > 0)
                {
                    _ = RunSearchAsync(current);
                }
            });
        }
    }

    private void OnDebouncedTextChanged(object? sender, TextChangedEventArgs e)
    {
        var query = (e.NewTextValue ?? string.Empty).Trim();
        _ = RunSearchAsync(query);
    }

    private void OnSearchCompleted(object? sender, EventArgs e)
    {
        // DebouncedEntry.Completed already flushed the pending debounce into
        // OnDebouncedTextChanged → RunSearchAsync before this handler runs — do NOT flush and
        // search a second time here (that was the 3×-execution bug).
        UnfocusSearchInput();
    }

    private void OnResultsScrolled(object? sender, ItemsViewScrolledEventArgs e)
    {
        if (Math.Abs(e.VerticalDelta) > 4)
        {
            UnfocusSearchInput();
        }

        // Auto load-more when the user nears the end of the loaded page.
        if (_hasMore && e.LastVisibleItemIndex >= _results.Count - 5)
        {
            _ = LoadMoreAsync();
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SearchPage_UnfocusSearchInput")]
    private void UnfocusSearchInput()
    {
        try
        {
            foreach (var input in _searchBox.GetVisualTreeDescendants().OfType<InputView>())
            {
                if (input.IsFocused)
                {
                    input.Unfocus();
                }
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SearchPage.Unfocus"), ex);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SearchPage_CancelPendingSearch")]
    private void CancelPendingSearch()
    {
        if (_searchCts is { } existing)
        {
            _searchCts = null;
            try
            {
                existing.Cancel();
                existing.Dispose();
            }
            catch (ObjectDisposedException ex)
            {
                InteractionLogger.Fault(PlainString.From("SearchPage.CancelPendingSearch.Disposed"), ex);
            }
        }
    }

    private SourceId? ResolveActiveSource() =>
        _globalStatus?.ActiveSource ?? _registry?.All.FirstOrDefault()?.Id;

    /// <summary>Canonical Arabic pluralization for result counts (1 / 2 / 3–10 / 11+).</summary>
    private static string ResultCountLabel(int count) => count switch
    {
        0 => "لا توجد نتائج",
        1 => "نتيجة واحدة",
        2 => "نتيجتان",
        >= 3 and <= 10 => $"{count.ToString(CultureInfo.InvariantCulture)} نتائج",
        _ => $"{count.ToString(CultureInfo.InvariantCulture)} نتيجة",
    };

    private string ScopeCaption()
    {
        if (_scope is not { } scope)
        {
            return "كل المنصات";
        }

        if (_registry is not null && _registry.TryGet(scope, out var descriptor).Value)
        {
            return descriptor.DisplayNameAr.Value;
        }

        return scope.ToString();
    }

    private void UpdateSourceMeta(int? resultCount = null)
    {
        if (resultCount is { } count)
        {
            _metaLabel.Text = $"{ResultCountLabel(count)} في {ScopeCaption()}";
            _metaLabel.IsVisible = true;
            return;
        }

        _metaLabel.Text = $"البحث في {ScopeCaption()}";
        _metaLabel.IsVisible = true;
    }

    private void ResetToInitialState(bool clearText)
    {
        CancelPendingSearch();
        Interlocked.Increment(ref _queryVersion);
        _hasError = false;
        _hasMore = false;
        _currentQuery = string.Empty;
        SyncLoadMoreButton();
        if (clearText)
        {
            _searchBox.Text = string.Empty;
        }

        _results.Clear();
        UpdateSourceMeta();
        ShowInitialHint();
    }

    private void ShowInitialHint()
    {
        _resultsList.IsVisible = false;
        _stateOverlay.IsVisible = true;
        _stateOverlay.Content = BuildInitialHintView();
    }

    /// <summary>Empty-state hint + tappable recent-search pills + clear-history action.</summary>
    private View BuildInitialHintView()
    {
        var stack = new VerticalStackLayout { Spacing = 12, Padding = new Thickness(16) };
        stack.Children.Add(ScreenStates.Hint(
            FaGlyph.MagnifyingGlass,
            "اكتب كلمة مفتاحية أو مهارة للبحث في المشاريع المحفوظة."));

        if (_recentSearches.Count > 0)
        {
            var recentLabel = new Label
            {
                Text = "عمليات بحث سابقة",
                FontFamily = "TajawalExtraBold",
                FontSize = 12,
                HorizontalTextAlignment = TextAlignment.Center,
            };
            recentLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");
            stack.Children.Add(recentLabel);

            var pills = new FlexLayout { Wrap = FlexWrap.Wrap, JustifyContent = FlexJustify.Center };
            foreach (var term in _recentSearches)
            {
                pills.Children.Add(BuildRecentPill(term));
            }

            stack.Children.Add(pills);

            var clearLabel = new Label
            {
                Text = "مسح سجل البحث",
                FontFamily = "TajawalBold",
                FontSize = 12,
                HorizontalTextAlignment = TextAlignment.Center,
            };
            clearLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");
            var clearTap = new TapGestureRecognizer();
            clearTap.Tapped += (_, _) =>
            {
                _recentSearches.Clear();
                SaveRecentSearches();
                ShowInitialHint();
            };
            clearLabel.GestureRecognizers.Add(clearTap);
            stack.Children.Add(clearLabel);
        }

        return stack;
    }

    private Border BuildRecentPill(string term)
    {
        var label = new Label
        {
            Text = term,
            FontFamily = "TajawalBold",
            FontSize = 12,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation,
        };
        label.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var pill = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(12, 6),
            Margin = new Thickness(4, 0, 4, 6),
            Content = label,
        };
        pill.SetDynamicResource(VisualElement.BackgroundColorProperty, "BrandSoft");
        pill.SetDynamicResource(Border.StrokeProperty, "BrandBrush");

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => _searchBox.Text = term;
        pill.GestureRecognizers.Add(tap);
        return pill;
    }

    // ---- scope chips ----

    private void RebuildScopeChips()
    {
        _scopeBar.Children.Clear();

        // "الكل" chip: cross-source FTS (source: null).
        _scopeBar.Children.Add(BuildScopeChip("الكل", isAll: true));

        if (_registry is null)
        {
            return;
        }

        foreach (var descriptor in _registry.All)
        {
            if (_enablement is not null && !_enablement.IsEnabled(descriptor.Id).Value)
            {
                continue;
            }

            _scopeBar.Children.Add(BuildScopeChip(descriptor.DisplayNameAr.Value, descriptor.Id));
        }

        // If the current scope's source got disabled, fall back to "الكل".
        if (_scope is { } scoped && (_enablement is null || !_enablement.IsEnabled(scoped).Value))
        {
            SelectScope(null);
        }
    }

    private Border BuildScopeChip(string text, SourceId? source = null, bool isAll = false)
    {
        var isSelected = isAll ? _scope is null : _scope == source;
        var label = new Label
        {
            Text = text,
            FontFamily = isSelected ? "TajawalExtraBold" : "TajawalBold",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        label.SetDynamicResource(Label.TextColorProperty, isSelected ? "OnBrand" : "TextSecondaryStrong");

        var chip = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(12, 5),
            Content = label,
        };
        if (isSelected)
        {
            chip.SetDynamicResource(VisualElement.BackgroundColorProperty, "Brand");
            chip.SetDynamicResource(Border.StrokeProperty, "BrandBrush");
        }
        else
        {
            chip.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
            chip.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        }

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => SelectScope(isAll ? null : source);
        chip.GestureRecognizers.Add(tap);
        return chip;
    }

    private void SelectScope(SourceId? scope)
    {
        if (_scope == scope)
        {
            return;
        }

        _scope = scope;
        RebuildScopeChips();
        UpdateSourceMeta();

        var current = (_searchBox.Text ?? string.Empty).Trim();
        if (current.Length > 0)
        {
            _ = RunSearchAsync(current);
        }
        else
        {
            ResetToInitialState(clearText: false);
        }
    }

    // ---- recent searches persistence (global setting, last 8) ----

    private void LoadRecentSearches()
    {
        _recentSearches.Clear();
        if (_settings?.GetGlobal<string>(SettingsKeys.RecentSearchQueries, string.Empty) is { Length: > 0 } raw)
        {
            foreach (var term in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (term.Length > 0 && !_recentSearches.Contains(term, StringComparer.Ordinal))
                {
                    _recentSearches.Add(term);
                }
            }
        }
    }

    private void RecordRecentSearch(string query)
    {
        _recentSearches.RemoveAll(t => string.Equals(t, query, StringComparison.Ordinal));
        _recentSearches.Insert(0, query);
        if (_recentSearches.Count > MaxRecentSearches)
        {
            _recentSearches.RemoveRange(MaxRecentSearches, _recentSearches.Count - MaxRecentSearches);
        }

        SaveRecentSearches();
    }

    private void SaveRecentSearches() =>
        _settings?.SetGlobal(SettingsKeys.RecentSearchQueries, string.Join('\n', _recentSearches));

    private void ShowLoadingState()
    {
        _resultsList.IsVisible = false;
        _stateOverlay.IsVisible = true;
        _stateOverlay.Content = ScreenStates.SkeletonBlock(5);
    }

    private void SyncLoadMoreButton()
    {
        _loadMoreButton.IsVisible = _hasMore && _results.Count > 0 && !_isLoadingMore;
        _loadMoreButton.IsEnabled = !_isLoadingMore;
    }

    /// <summary>Pre-formats the budget (descriptor-aware) and top-4 skill chips for one summary row.</summary>
    private (string Budget, string[] Skills) FormatForItem(ProjectSummary project)
    {
        var budget = FormatBudget(project.Source, project.Budget);
        var skills = SkillsFormatter.ParseTags(project.SkillsText, PositiveInt.From(PlainInt.From(4)))
            .Select(static s => s.Value)
            .ToArray();
        return (budget, skills);
    }

    private string FormatBudget(SourceId source, BudgetText? budget)
    {
        if (_registry is not null && _registry.TryGet(source, out var descriptor).Value)
        {
            return BudgetFormatter.Format(budget?.AsPlain(), descriptor.CurrencySuffix.AsPlain(), descriptor.CurrencyPlacement).Value;
        }

        return budget?.Primitive.Value ?? string.Empty;
    }

    private bool BudgetNeedsLtr(SourceId source) =>
        _registry is not null
        && _registry.TryGet(source, out var descriptor).Value
        && DetailSchemaRenderer.MoneyNeedsLtr(descriptor.CurrencySuffix).Value;

    /// <summary>Maps one FTS <see cref="ProjectSummary"/> row into a card item (budget/skills/proposals pre-formatted).</summary>
    private SearchResultItem ToResultItem(ProjectSummary project)
    {
        var formatted = FormatForItem(project);
        return new SearchResultItem(
            project.Source,
            project.ProjectId,
            project.Title.Primitive.Value,
            project.Description.Value.Trim(),
            formatted.Budget,
            BudgetNeedsLtr(project.Source),
            project.PublishTimeText.Value.Trim(),
            project.ProposalCountText.Value.Trim(),
            project.IsUnread.Value,
            project.EnrichmentStatus,
            formatted.Skills);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SearchPage_RunSearchAsync")]
    private async Task RunSearchAsync(string query)
    {
        var normalized = query.Trim();
        if (normalized.Length == 0)
        {
            ResetToInitialState(clearText: false);
            return;
        }

        // Dedup: the IME-Search path can re-enter with the identical query+scope — skip when the
        // same search already produced results (and no error is showing that a retry should fix).
        var scopeKey = _scope;
        if (!_hasError
            && _results.Count > 0
            && string.Equals(_lastSubmittedQuery, normalized, StringComparison.Ordinal)
            && _lastSubmittedSource == scopeKey)
        {
            return;
        }

        if (_ftsService is null)
        {
            _results.Clear();
            _resultsList.IsVisible = false;
            _stateOverlay.IsVisible = true;
            _stateOverlay.Content = ScreenStates.Empty(
                "خدمة البحث غير متاحة",
                "لم يتم تهيئة فهرس البحث بعد.");
            return;
        }

        CancelPendingSearch();
        var cts = new CancellationTokenSource();
        _searchCts = cts;
        var version = Interlocked.Increment(ref _queryVersion);
        _lastSubmittedQuery = normalized;
        _lastSubmittedSource = scopeKey;
        _hasError = false;
        _currentQuery = normalized;
        _hasMore = false;
        SyncLoadMoreButton();

        ShowLoadingState();

        try
        {
            var page = await _ftsService.SearchAsync(
                _scope,
                PlainString.From(normalized),
                PositiveInt.From(PlainInt.From(SearchPageSize)),
                cancellationToken: cts.Token);

            if (cts.IsCancellationRequested || version != Interlocked.Read(ref _queryVersion))
            {
                return;
            }

            if (!page.IsOk.Value)
            {
                _hasError = true;
                _results.Clear();
                _resultsList.IsVisible = false;
                _stateOverlay.IsVisible = true;
                _stateOverlay.Content = ScreenStates.Error(
                    "تعذّر تنفيذ البحث",
                    page.Error.ExternalMessage.Value,
                    "إعادة المحاولة",
                    () => _ = RunSearchAsync(normalized));
                return;
            }

            var result = page.Value;
            _hasMore = result.HasMore.Value;
            _results.Clear();
            foreach (var project in result.Items)
            {
                _results.Add(ToResultItem(project));
            }

            RecordRecentSearch(normalized);
            UpdateSourceMeta(result.Total.Value);
            SyncLoadMoreButton();
            if (_results.Count == 0)
            {
                _resultsList.IsVisible = false;
                _stateOverlay.IsVisible = true;
                _stateOverlay.Content = ScreenStates.Empty(
                    "لا توجد نتائج مطابقة",
                    $"لم نجد مشاريع تطابق «{normalized}». جرّب كلمات أقصر أو مختلفة.");
            }
            else
            {
                _stateOverlay.IsVisible = false;
                _resultsList.IsVisible = true;
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer keystroke or page exit.
        }
        catch (Exception ex)
        {
            if (version != Interlocked.Read(ref _queryVersion))
            {
                return;
            }

            _hasError = true;
            InteractionLogger.Fault(PlainString.From("SearchPage.RunSearchAsync"), ex);
            _results.Clear();
            _resultsList.IsVisible = false;
            _stateOverlay.IsVisible = true;
            _stateOverlay.Content = ScreenStates.Error(
                "حدث خطأ أثناء البحث",
                "تحقق من الأرشيف المحلي وحاول مجددًا.",
                "إعادة المحاولة",
                () => _ = RunSearchAsync(normalized));
        }
        finally
        {
            if (ReferenceEquals(_searchCts, cts))
            {
                _searchCts = null;
            }

            cts.Dispose();
        }
    }

    /// <summary>
    /// Appends the next FTS page (<see cref="SearchPageSize"/> rows at offset = loaded count).
    /// Offset-based pagination is drift-safe here because the FTS index is append-mostly and
    /// duplicates are dropped by the (source, project) key guard below.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SearchPage_LoadMoreAsync")]
    private async Task LoadMoreAsync()
    {
        if (_isLoadingMore || !_hasMore || _currentQuery.Length == 0 || _ftsService is null)
        {
            return;
        }

        _isLoadingMore = true;
        SyncLoadMoreButton();
        try
        {
            var page = await _ftsService.SearchAsync(
                _scope,
                PlainString.From(_currentQuery),
                PositiveInt.From(PlainInt.From(SearchPageSize)),
                NonNegativeInt.From(PlainInt.From(_results.Count)),
                CancellationToken.None);

            if (!page.IsOk.Value)
            {
                if (_toast is not null)
                {
                    await _toast.ShowAsync("تعذر تحميل المزيد من النتائج", ct: CancellationToken.None);
                }

                return;
            }

            _hasMore = page.Value.HasMore.Value;
            var seen = _results.Select(r => (r.Source, r.ProjectId)).ToHashSet();
            foreach (var project in page.Value.Items)
            {
                if (!seen.Add((project.Source, project.ProjectId)))
                {
                    continue;
                }

                _results.Add(ToResultItem(project));
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SearchPage.LoadMore"), ex);
        }
        finally
        {
            _isLoadingMore = false;
            SyncLoadMoreButton();
        }
    }

    private View BuildResultCard()
    {
        var unreadDot = CircleDot.Create(8, "Brand");
        unreadDot.SetBinding(IsVisibleProperty, nameof(SearchResultItem.IsUnread));

        var titleLabel = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 14.5,
            LineHeight = 1.4,
            MaxLines = 2,
            LineBreakMode = LineBreakMode.TailTruncation,
        };
        titleLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
        titleLabel.SetBinding(Label.TextProperty, nameof(SearchResultItem.Title));

        var titleRow = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            Children = { unreadDot, titleLabel },
        };
        Grid.SetColumn(titleLabel, 1);

        var descriptionLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 12.5,
            LineHeight = 1.5,
            MaxLines = 2,
            LineBreakMode = LineBreakMode.TailTruncation,
        };
        descriptionLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondary");
        descriptionLabel.SetBinding(Label.TextProperty, nameof(SearchResultItem.Description));
        descriptionLabel.SetBinding(IsVisibleProperty, nameof(SearchResultItem.HasDescription));

        var budgetIcon = new FaIcon { Icon = FaGlyph.MoneyBill, FontSize = 11, VerticalOptions = LayoutOptions.Center };
        budgetIcon.SetDynamicResource(Label.TextColorProperty, "Positive");
        var budgetLabel = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 12,
            VerticalOptions = LayoutOptions.Center,
        };
        budgetLabel.SetDynamicResource(Label.TextColorProperty, "Positive");
        budgetLabel.SetBinding(Label.TextProperty, nameof(SearchResultItem.Budget));
        budgetLabel.SetBinding(FlowDirectionProperty, nameof(SearchResultItem.BudgetFlowDirection));

        var proposalsIcon = new FaIcon { Icon = FaGlyph.Users, FontSize = 11, VerticalOptions = LayoutOptions.Center };
        proposalsIcon.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        var proposalsLabel = new Label
        {
            FontFamily = "TajawalMedium",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        proposalsLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        proposalsLabel.SetBinding(Label.TextProperty, nameof(SearchResultItem.ProposalsText));

        var timeIcon = new FaIcon { Icon = FaGlyph.Clock, FontSize = 11, VerticalOptions = LayoutOptions.Center };
        timeIcon.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        var timeLabel = new Label
        {
            FontFamily = "TajawalMedium",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        timeLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        timeLabel.SetBinding(Label.TextProperty, nameof(SearchResultItem.PublishTimeText));

        var timeGroup = new HorizontalStackLayout
        {
            Spacing = 4,
            Children = { timeIcon, timeLabel },
        };
        timeGroup.SetBinding(IsVisibleProperty, nameof(SearchResultItem.HasPublishTime));

        var metaRow = new HorizontalStackLayout
        {
            Spacing = 12,
            Children =
            {
                new HorizontalStackLayout { Spacing = 4, Children = { budgetIcon, budgetLabel } },
                new HorizontalStackLayout { Spacing = 4, Children = { proposalsIcon, proposalsLabel } },
                timeGroup,
            },
        };

        var skillsHost = new FlexLayout { Wrap = FlexWrap.Wrap };
        skillsHost.SetBinding(BindableLayout.ItemsSourceProperty, nameof(SearchResultItem.Skills));
        skillsHost.SetBinding(IsVisibleProperty, nameof(SearchResultItem.HasSkills));
        BindableLayout.SetItemTemplate(skillsHost, new DataTemplate(() =>
        {
            var chipLabel = new Label
            {
                FontFamily = "TajawalBold",
                FontSize = 11,
            };
            chipLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");
            chipLabel.SetBinding(Label.TextProperty, ".");

            var chip = new Border
            {
                Margin = new Thickness(0, 0, 6, 4),
                Padding = new Thickness(8, 3),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 6 },
                Content = chipLabel,
            };
            chip.SetDynamicResource(BackgroundColorProperty, "BrandSoft");
            return chip;
        }));

        var row = new PressableRow
        {
            IsCard = true,
            Padding = new Thickness(14, 12),
            Content = new VerticalStackLayout
            {
                Spacing = 8,
                Children = { titleRow, descriptionLabel, metaRow, skillsHost },
            },
        };
        row.Tapped += async (sender, _) =>
        {
            if (sender is BindableObject { BindingContext: SearchResultItem item })
            {
                _haptics?.ImpactLight();
                await OpenProjectAsync(item);
            }
        };
        return row;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SearchPage_OpenProjectAsync")]
    private async Task OpenProjectAsync(SearchResultItem item)
    {
        try
        {
            // Optimistic read flip + deferred DB write — same path the feed/details pages use,
            // so search-opened projects stop counting as unread everywhere at once.
            _feedStore?.ApplyOptimisticRead(item.Source, item.ProjectId);
            if (_projectRepository is not null)
            {
                _ = _projectRepository.MarkAsReadAsync(new SourceProjectId(item.Source, item.ProjectId), CancellationToken.None);
            }

            item.IsUnread = false;
            await AppRoutes.NavigateAsync(AppRoutes.ProjectDetails(item.Source, item.ProjectId));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SearchPage.OpenProjectAsync"), ex);
        }
    }

    /// <summary>
    /// Result card row: every bound field is settable so feed/enrichment events can patch the row
    /// in place — each setter raises <see cref="PropertyChanged"/> only when the value changed.
    /// </summary>
    private sealed class SearchResultItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public SearchResultItem(
            SourceId source,
            SiteProjectId projectId,
            string title,
            string description,
            string budget,
            bool budgetNeedsLtr,
            string publishTimeText,
            string proposalsText,
            bool isUnread,
            EnrichmentStatus enrichmentStatus,
            IReadOnlyList<string> skills)
        {
            Source = source;
            ProjectId = projectId;
            _title = title;
            _description = description;
            _budget = budget;
            _budgetNeedsLtr = budgetNeedsLtr;
            _publishTimeText = publishTimeText;
            _proposalsText = proposalsText;
            _skills = skills;
            _isUnread = isUnread;
            _enrichmentStatus = enrichmentStatus;
        }

        public SourceId Source { get; }

        public SiteProjectId ProjectId { get; }

        private string _title;
        private string _description;
        private string _budget;
        private bool _budgetNeedsLtr;
        private string _publishTimeText;
        private string _proposalsText;
        private IReadOnlyList<string> _skills;
        private bool _isUnread;
        private EnrichmentStatus _enrichmentStatus;

        public string Title
        {
            get => _title;
            private set => Set(ref _title, value, nameof(Title));
        }

        public string Description
        {
            get => _description;
            private set => Set(ref _description, value, nameof(Description));
        }

        public string Budget
        {
            get => _budget;
            private set => Set(ref _budget, value, nameof(Budget));
        }

        public FlowDirection BudgetFlowDirection =>
            _budgetNeedsLtr ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;

        public string PublishTimeText
        {
            get => _publishTimeText;
            private set => Set(ref _publishTimeText, value, nameof(PublishTimeText));
        }

        /// <summary>Pre-formatted canonical Arabic plural ("3 عروض") from the stored summary text.</summary>
        public string ProposalsText
        {
            get => _proposalsText;
            private set => Set(ref _proposalsText, value, nameof(ProposalsText));
        }

        public IReadOnlyList<string> Skills
        {
            get => _skills;
            private set => Set(ref _skills, value, nameof(Skills));
        }

        public bool IsUnread
        {
            get => _isUnread;
            set => Set(ref _isUnread, value, nameof(IsUnread));
        }

        public EnrichmentStatus EnrichmentStatus
        {
            get => _enrichmentStatus;
            private set => Set(ref _enrichmentStatus, value, nameof(EnrichmentStatus));
        }

        /// <summary>
        /// Patches every bound field from a refreshed summary/details row. Only real deltas raise
        /// <see cref="PropertyChanged"/>, so a no-change enrichment pass repaints nothing.
        /// </summary>
        public void Update(
            string title,
            string description,
            string budget,
            bool budgetNeedsLtr,
            string publishTimeText,
            string proposalsText,
            IReadOnlyList<string> skills,
            bool isUnread,
            EnrichmentStatus enrichmentStatus)
        {
            Title = title;
            Description = description;
            Budget = budget;
            if (_budgetNeedsLtr != budgetNeedsLtr)
            {
                _budgetNeedsLtr = budgetNeedsLtr;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BudgetFlowDirection)));
            }
            PublishTimeText = publishTimeText;
            ProposalsText = proposalsText;
            Skills = skills;
            IsUnread = isUnread;
            EnrichmentStatus = enrichmentStatus;
        }

        private void Set<T>(ref T field, T value, string propertyName)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
            {
                return;
            }

            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            if (propertyName is nameof(Description) or nameof(PublishTimeText) or nameof(Skills))
            {
                NotifyHasFlags();
            }
        }

        private void NotifyHasFlags()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasDescription)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasPublishTime)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasSkills)));
        }

        public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

        public bool HasPublishTime => !string.IsNullOrWhiteSpace(PublishTimeText);

        public bool HasSkills => Skills.Count > 0;
    }
}
