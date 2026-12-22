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
using MostaqlK.Infrastructure.Database.SearchIndex;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Chrome;
using MostaqlK.UI.Controls;
using MostaqlK.Features.Projects.Views;
using MostaqlK.UI.Design;
using MostaqlK.UI.DesignSystem;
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

    private readonly FtsQueryService? _ftsService;
    private readonly SourceRegistry? _registry;
    private readonly GlobalAppStatusService? _globalStatus;
    private readonly IHapticService? _haptics;

    private readonly SearchInputBox _searchBox;
    private readonly Label _metaLabel;
    private readonly CollectionView _resultsList;
    private readonly ContentView _stateOverlay;
    private readonly ObservableCollection<SearchResultItem> _results = [];

    private CancellationTokenSource? _searchCts;
    private long _queryVersion;
    private bool _subscribed;

    public SearchPage()
    {
        var services = IPlatformApplication.Current?.Services;
        _ftsService = services?.GetService<FtsQueryService>();
        _registry = services?.GetService<SourceRegistry>();
        _globalStatus = services?.GetService<GlobalAppStatusService>();
        _haptics = services?.GetService<IHapticService>();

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

        var searchHeader = new VerticalStackLayout
        {
            Padding = new Thickness(14, 12),
            Spacing = 8,
            Children = { _searchBox, _metaLabel },
        };
        searchHeader.SetDynamicResource(BackgroundColorProperty, "SurfaceCard");

        var headerHairline = new BoxView { HeightRequest = 1 };
        headerHairline.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        var headerWrap = new VerticalStackLayout
        {
            Spacing = 0,
            Children = { searchHeader, headerHairline },
        };

        _resultsList = new CollectionView
        {
            ItemsSource = _results,
            SelectionMode = SelectionMode.None,
            ItemSizingStrategy = ItemSizingStrategy.MeasureFirstItem,
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 10 },
            ItemTemplate = new DataTemplate(BuildResultCard),
            Margin = new Thickness(14, 10, 14, 0),
        };
        _resultsList.Scrolled += OnResultsScrolled;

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
        UnfocusSearchInput();
        _searchBox.FlushImmediate();
        var query = (_searchBox.Text ?? string.Empty).Trim();
        _ = RunSearchAsync(query);
    }

    private void OnResultsScrolled(object? sender, ItemsViewScrolledEventArgs e)
    {
        if (Math.Abs(e.VerticalDelta) > 4)
        {
            UnfocusSearchInput();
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

    private void UpdateSourceMeta(int? resultCount = null)
    {
        var sourceId = ResolveActiveSource();
        var sourceName = sourceId is { } id && _registry is not null
            ? _registry.Get(id).DisplayNameAr.Value
            : string.Empty;

        if (resultCount is { } count)
        {
            var countText = count == 0
                ? "لا توجد نتائج"
                : $"{count.ToString(CultureInfo.InvariantCulture)} نتيجة";
            _metaLabel.Text = string.IsNullOrEmpty(sourceName) ? countText : $"{countText} في {sourceName}";
            _metaLabel.IsVisible = true;
            return;
        }

        _metaLabel.Text = string.IsNullOrEmpty(sourceName) ? string.Empty : $"البحث ضمن أرشيف {sourceName}";
        _metaLabel.IsVisible = !string.IsNullOrEmpty(sourceName);
    }

    private void ResetToInitialState(bool clearText)
    {
        CancelPendingSearch();
        Interlocked.Increment(ref _queryVersion);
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
        _stateOverlay.Content = ScreenStates.Hint(
            FaGlyph.MagnifyingGlass,
            "اكتب كلمة مفتاحية أو مهارة للبحث في المشاريع المحفوظة.");
    }

    private void ShowLoadingState()
    {
        _resultsList.IsVisible = false;
        _stateOverlay.IsVisible = true;
        _stateOverlay.Content = ScreenStates.SkeletonBlock(5);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SearchPage_RunSearchAsync")]
    private async Task RunSearchAsync(string query)
    {
        if (query.Length == 0)
        {
            ResetToInitialState(clearText: false);
            return;
        }

        if (_ftsService is null || ResolveActiveSource() is not { } sourceId)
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

        ShowLoadingState();

        try
        {
            var descriptor = _registry?.Get(sourceId);
            var response = await _ftsService.SearchAsync(
                sourceId,
                PlainString.From(query),
                cancellationToken: cts.Token);

            if (cts.IsCancellationRequested || version != Interlocked.Read(ref _queryVersion))
            {
                return;
            }

            if (!response.IsOk.Value)
            {
                _results.Clear();
                _resultsList.IsVisible = false;
                _stateOverlay.IsVisible = true;
                _stateOverlay.Content = ScreenStates.Error(
                    "تعذّر تنفيذ البحث",
                    response.Error.ExternalMessage.Value,
                    "إعادة المحاولة",
                    () => _ = RunSearchAsync(query));
                return;
            }

            var items = response.Value;
            _results.Clear();
            foreach (var project in items)
            {
                var budget = descriptor is not null
                    ? BudgetFormatter.Format(project.Budget?.AsPlain(), descriptor.CurrencySuffix.AsPlain(), descriptor.CurrencyPlacement).Value
                    : project.Budget?.Primitive.Value ?? string.Empty;
                var skills = SkillsFormatter.ParseTags(project.SkillsText, PositiveInt.From(PlainInt.From(4)))
                    .Select(static s => s.Value)
                    .ToArray();

                _results.Add(new SearchResultItem(
                    project.Source,
                    project.ProjectId.Primitive.Value,
                    project.Title.Primitive.Value,
                    project.Description.Value.Trim(),
                    budget,
                    project.PublishTimeText.Value.Trim(),
                    project.ProposalCount.Primitive.Value,
                    project.IsUnread.Value,
                    skills));
            }

            UpdateSourceMeta(_results.Count);
            if (_results.Count == 0)
            {
                _resultsList.IsVisible = false;
                _stateOverlay.IsVisible = true;
                _stateOverlay.Content = ScreenStates.Empty(
                    "لا توجد نتائج مطابقة",
                    $"لم نجد مشاريع تطابق «{query}». جرّب كلمات أقصر أو مختلفة.");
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

            InteractionLogger.Fault(PlainString.From("SearchPage.RunSearchAsync"), ex);
            _results.Clear();
            _resultsList.IsVisible = false;
            _stateOverlay.IsVisible = true;
            _stateOverlay.Content = ScreenStates.Error(
                "حدث خطأ أثناء البحث",
                "تحقق من الأرشيف المحلي وحاول مجددًا.",
                "إعادة المحاولة",
                () => _ = RunSearchAsync(query));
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
            FlowDirection = FlowDirection.LeftToRight,
            VerticalOptions = LayoutOptions.Center,
        };
        budgetLabel.SetDynamicResource(Label.TextColorProperty, "Positive");
        budgetLabel.SetBinding(Label.TextProperty, nameof(SearchResultItem.Budget));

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
    private static async Task OpenProjectAsync(SearchResultItem item)
    {
        try
        {
            var route = $"ProjectDetailsPage?sourceId={Uri.EscapeDataString(item.Source.ToString())}&projectId={item.ProjectId.ToString(CultureInfo.InvariantCulture)}";
            await AppRoutes.NavigateAsync(AppRoutePath.From(PlainString.From(route)));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SearchPage.OpenProjectAsync"), ex);
        }
    }

    private sealed record SearchResultItem(
        SourceId Source,
        long ProjectId,
        string Title,
        string Description,
        string Budget,
        string PublishTimeText,
        int ProposalCount,
        bool IsUnread,
        IReadOnlyList<string> Skills)
    {
        public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

        public bool HasPublishTime => !string.IsNullOrWhiteSpace(PublishTimeText);

        public bool HasSkills => Skills.Count > 0;

        public string ProposalsText => $"{ProposalCount.ToString(CultureInfo.InvariantCulture)} عروض";
    }
}
