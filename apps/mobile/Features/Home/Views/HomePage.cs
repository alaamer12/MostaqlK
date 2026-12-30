using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Home.ViewModels;
using MostaqlK.Features.Pipeline.ViewModels;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Features.Projects.Views;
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
using MostaqlK.UI.DesignSystem.Badges;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;
using MostaqlK.UI.Feedback;
using MostaqlK.UI.PlatformComponents;
using MostaqlK.UI.Sheets;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.Home.Views;

/// <summary>
/// Mobile home dashboard (<c>HomePage</c>): hero polling power control with a
/// <see cref="TickerGuard"/>-driven pulse ring, live pipeline radar summary strip opening
/// <see cref="IMobileSheetService.ShowPipelineRadarAsync"/>, 2x2 overview counters (with
/// <see cref="ChromeValueLabel"/> on today's count), and live latest-project preview cards fed
/// by <see cref="SourceFeedStore"/> inside <see cref="TabScaffold"/>.
/// </summary>
public sealed class HomePage : ContentPage
{
    private const double PulseCycleMs = 2400.0;
    private const double PulseMaxScale = 1.16;
    private const double PulseMaxOpacity = 0.55;
    private const int LatestPreviewLimit = 2;
    private const int MaxSkillChipsPerCard = 3;

    private readonly GlobalAppStatusService _globalStatus;
    private readonly ISettingsRepository _settings;
    private readonly ActivePipeline _activePipeline;
    private readonly IProjectRepository _projects;
    private readonly SourceRegistry _registry;
    private readonly SourceFeedStore? _feedStore;
    private readonly PipelineDashboardViewModel? _pipelineVm;
    private readonly MobileChromeViewModel? _chrome;
    private readonly IMobileSheetService? _sheetService;
    private readonly IToastService? _toastService;
    private readonly IHapticService? _haptics;
    private readonly MobilePollingController? _pollingController;
    private readonly IAuthorityBus? _authorityBus;
    private readonly List<IDisposable> _authoritySubscriptions = new();

    private readonly Border _powerButton;
    private readonly PulseRing _powerPulse;
    private readonly FaIcon _powerIcon;
    private readonly Label _powerLabel;
    private readonly CircleDot _powerStatusDot;
    private readonly Label _powerStatusText;
    private readonly Label _cadenceLabel;

    private readonly PressableRow _pipelineStrip;
    private readonly HorizontalStackLayout _workerDotsHost;
    private readonly Label _pipelineText;

    private readonly ChromeValueLabel _todayValue;
    private readonly Label _unreadValue;
    private readonly Label _trackedValue;
    private readonly Label _rateValue;

    private readonly Label _latestSourceLabel;
    private readonly VerticalStackLayout _latestList;
    private readonly RefreshView _refreshView;

    private CancellationTokenSource? _loadCts;
    private IDispatcherTimer? _relativeTimeTimer;
    private bool _relativeTimeSubscribed;
    private bool _isAppearing;
    private bool _isSubscribed;
    private bool _isNavigating;
    private bool _isOpeningRadar;
    private bool _hasConfirmedProjects;
    private SourceId _activeSource;
    private int _trackedCount;
    private int _unreadCount;
    private int _todayCount;
    private int _discovered24hCount;
    private bool _hasStoreCounts;
    [Flags]
    private enum UiDirtyFlags
    {
        None = 0,
        Power = 1 << 0,
        Pipeline = 1 << 1,
        Stats = 1 << 2,
        Source = 1 << 3,
        Feed = 1 << 4,
    }

    private int _uiDirtyFlags;
    private int _uiRefreshQueued;
    private FeedSnapshot? _pendingSnapshot;

    public HomePage()
    {
        var services = IPlatformApplication.Current!.Services;
        _globalStatus = services.GetRequiredService<GlobalAppStatusService>();
        _settings = services.GetRequiredService<ISettingsRepository>();
        _activePipeline = services.GetRequiredService<ActivePipeline>();
        _projects = services.GetRequiredService<IProjectRepository>();
        _registry = services.GetRequiredService<SourceRegistry>();
        _feedStore = services.GetService<SourceFeedStore>();
        _pipelineVm = services.GetService<PipelineDashboardViewModel>();
        _chrome = services.GetService<MobileChromeViewModel>();
        _sheetService = services.GetService<IMobileSheetService>();
        _toastService = services.GetService<IToastService>();
        _haptics = services.GetService<IHapticService>();
        _pollingController = services.GetService<MobilePollingController>();
        _authorityBus = services.GetService<IAuthorityBus>();
        _activeSource = _globalStatus.ActiveSource;

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");
        Shell.SetNavBarIsVisible(this, false);

        // ---- Hero power control + pulse ring ----
        (_powerButton, _powerIcon, _powerLabel, _powerPulse) = BuildPowerControl();

        var powerHost = new Grid
        {
            WidthRequest = 134,
            HeightRequest = 134,
            IsClippedToBounds = false,
            HorizontalOptions = LayoutOptions.Center,
            Children = { _powerPulse, _powerButton },
        };

        _powerStatusDot = CircleDot.Create(7, "Positive");
        _powerStatusText = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 14,
            VerticalOptions = LayoutOptions.Center,
        };
        _powerStatusText.SetDynamicResource(Label.TextColorProperty, "Positive");

        var powerStatusLine = new HorizontalStackLayout
        {
            Spacing = 7,
            HorizontalOptions = LayoutOptions.Center,
            Margin = new Thickness(0, 12, 0, 0),
            Children = { _powerStatusDot, _powerStatusText },
        };

        _cadenceLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 12,
            HorizontalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
        };
        _cadenceLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var hero = new VerticalStackLayout
        {
            Padding = new Thickness(16, 20, 16, 16),
            Spacing = 0,
            HorizontalOptions = LayoutOptions.Fill,
            Children = { powerHost, powerStatusLine, _cadenceLabel },
        };

        // ---- Live pipeline radar summary strip ----
        (_pipelineStrip, _workerDotsHost, _pipelineText) = BuildPipelineStrip();

        var topDivider = new BoxView { HeightRequest = 1, HorizontalOptions = LayoutOptions.Fill };
        topDivider.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        var powerCard = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 18 },
            Padding = 0,
            Content = new VerticalStackLayout
            {
                Spacing = 0,
                Children = { hero, topDivider, _pipelineStrip },
            },
        };
        powerCard.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceCard");
        powerCard.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");

        // ---- 2x2 overview stats grid ----
        _todayValue = new ChromeValueLabel
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 24,
            LineHeight = 0.96,
            Text = "0",
        };
        _todayValue.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var todayCard = BuildStatCard("أُضيفت اليوم", _todayValue);

        _unreadValue = CreateStatValueLabel("BrandInk");
        var unreadCard = BuildStatCard("غير مقروء", _unreadValue);

        _trackedValue = CreateStatValueLabel("TextPrimary");
        var trackedCard = BuildStatCard("متتبَّع حاليًا", _trackedValue);

        _rateValue = CreateStatValueLabel("TextPrimary");
        _rateValue.FlowDirection = FlowDirection.LeftToRight;
        _rateValue.HorizontalTextAlignment = TextAlignment.Start;
        var rateCard = BuildStatCard("معدل الاكتشاف", _rateValue);

        var statsGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Star },
            },
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Auto },
            },
            ColumnSpacing = 10,
            RowSpacing = 10,
        };
        Grid.SetRow(todayCard, 0);
        Grid.SetColumn(todayCard, 0);
        Grid.SetRow(unreadCard, 0);
        Grid.SetColumn(unreadCard, 1);
        Grid.SetRow(trackedCard, 1);
        Grid.SetColumn(trackedCard, 0);
        Grid.SetRow(rateCard, 1);
        Grid.SetColumn(rateCard, 1);
        statsGrid.Children.Add(todayCard);
        statsGrid.Children.Add(unreadCard);
        statsGrid.Children.Add(trackedCard);
        statsGrid.Children.Add(rateCard);

        // ---- Latest projects section ----
        _latestSourceLabel = new Label
        {
            FontFamily = "TajawalMedium",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        _latestSourceLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        _latestList = new VerticalStackLayout { Spacing = 10 };

        var viewAllButton = new AppActionButton
        {
            Text = "عرض كل المشاريع",
            Variant = AppButtonVariant.Secondary,
            HorizontalOptions = LayoutOptions.Fill,
        };
        viewAllButton.Clicked += OnViewAllClicked;
        SemanticProperties.SetDescription(viewAllButton, "عرض كل المشاريع");

        var body = new VerticalStackLayout
        {
            Padding = new Thickness(14, 14, 14, 24),
            Spacing = 14,
            Children =
            {
                powerCard,
                BuildSectionHeading("نظرة عامة"),
                statsGrid,
                BuildLatestHeading(),
                _latestList,
                viewAllButton,
            },
        };

        var scroll = new ScrollView { Content = body };
        _refreshView = new RefreshView { Content = scroll };
        _refreshView.SetDynamicResource(RefreshView.RefreshColorProperty, "Brand");
        _refreshView.Refreshing += OnPullToRefresh;

        Content = new TabScaffold { Body = _refreshView };

        RefreshPower();
        RefreshPipelineStrip();
        RefreshStats();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _isAppearing = true;

        // Safety net alongside App's delayed start: HomePage is the first surface after
        // onboarding, so it may be the earliest UI moment pipelines can legally start.
        (Application.Current as App)?.EnsurePipelineStarted();

        SubscribeEvents();
        _pipelineVm?.Start();

        var source = _globalStatus.ActiveSource;
        if (_activeSource != source)
        {
            _activeSource = source;
            _hasConfirmedProjects = false;
            _hasStoreCounts = false;
            _trackedCount = 0;
            _unreadCount = 0;
            _todayCount = 0;
            _discovered24hCount = 0;
        }

        RefreshColors();
        RefreshPower();
        RefreshPipelineStrip();
        RefreshStats();
        PaintFromPeek(source);
        UpdatePulseTimerState();
        StartRelativeTimeTimer();
        // A Fresh peek already carries live data — only a cold/stale/missing slot needs a remote pass.
        var needsRemote = _feedStore?.Peek(source) is not { Query: null, Freshness: SnapshotFreshness.Fresh };
        _ = LoadLatestProjectsAsync(refreshRemote: needsRemote);
    }

    /// <summary>
    /// 15-second ticker keeping <c>ArabicRelativeTime.Since(lastScanAt)</c> fresh while Home is
    /// visible — routed through <see cref="TickerGuard"/> so a broken frame loop parks itself.
    /// </summary>
    private void StartRelativeTimeTimer()
    {
        _relativeTimeTimer ??= Dispatcher.CreateTimer();
        _relativeTimeTimer.Interval = TimeSpan.FromSeconds(15);
        if (!_relativeTimeSubscribed)
        {
            // Subscribe once: OnAppearing re-enters here, and a second += would stack duplicate
            // ticks. The page is a Shell tab (alive for the session), so no detach is needed —
            // OnDisappearing stops the timer instead.
            _relativeTimeSubscribed = true;
            _relativeTimeTimer.Tick += (_, _) => TickerGuard.Run(
                _relativeTimeTimer,
                NonEmptyString.From(PlainString.From("HomePage.RelativeTime")),
                RefreshPower);
        }

        _relativeTimeTimer.Start();
    }

    protected override void OnDisappearing()
    {
        _isAppearing = false;
        StopPulseTimer();
        if (_relativeTimeTimer is { } timer)
        {
            timer.Stop();
        }

        _pipelineVm?.Stop();
        UnsubscribeEvents();
        CancelPendingLoad();
        base.OnDisappearing();
    }

    private (Border Button, FaIcon Icon, Label Label, PulseRing Pulse) BuildPowerControl()
    {
        var icon = new FaIcon
        {
            Icon = FaGlyph.Pause,
            FontSize = 34,
            HorizontalOptions = LayoutOptions.Center,
        };
        icon.SetDynamicResource(Label.TextColorProperty, "FixedWhite");

        var label = new Label
        {
            Text = "إيقاف",
            FontFamily = "TajawalExtraBold",
            FontSize = 13.5,
            HorizontalOptions = LayoutOptions.Center,
        };
        label.SetDynamicResource(Label.TextColorProperty, "FixedWhite");

        var button = new Border
        {
            WidthRequest = 122,
            HeightRequest = 122,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 61 },
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = new VerticalStackLayout
            {
                Spacing = 4,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Children = { icon, label },
            },
        };
        button.SetDynamicResource(VisualElement.BackgroundColorProperty, "Positive");
        button.Behaviors.Add(new PressableEffect
        {
            PressedScale = 0.94,
            PressedOpacity = 0.92,
            ApplyHoverHighlight = false,
        });

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => TogglePolling();
        button.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(button, "إيقاف خدمة الفحص");

        var pulse = new PulseRing
        {
            WidthRequest = 134,
            HeightRequest = 134,
            StrokeThickness = 2,
            StrokeShape = new RoundRectangle { CornerRadius = 67 },
            DurationMs = (uint)PulseCycleMs,
            MaxScale = PulseMaxScale,
            StartOpacity = PulseMaxOpacity,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        pulse.SetDynamicResource(Border.StrokeProperty, "PositiveBrush");

        return (button, icon, label, pulse);
    }

    private (PressableRow Strip, HorizontalStackLayout DotsHost, Label StatusLabel) BuildPipelineStrip()
    {
        var dotsHost = new HorizontalStackLayout
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.Center,
        };

        var statusLabel = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 12,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
        };
        statusLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryStrong");

        var chevron = new FaIcon
        {
            Icon = FaGlyph.ChevronLeft,
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
        };
        chevron.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var leftGroup = new HorizontalStackLayout
        {
            Spacing = 8,
            VerticalOptions = LayoutOptions.Center,
            Children = { dotsHost, statusLabel },
        };

        var inner = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            ColumnSpacing = 8,
            Children = { leftGroup, chevron },
        };
        Grid.SetColumn(leftGroup, 0);
        Grid.SetColumn(chevron, 1);

        var strip = new PressableRow
        {
            IsCard = false,
            MinimumHeightRequest = 48,
            Padding = new Thickness(16, 12),
            StrokeShape = new RoundRectangle { CornerRadius = 0 },
            Content = inner,
        };
        strip.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        strip.Tapped += (_, _) => _ = OpenPipelineRadarAsync();
        SemanticProperties.SetDescription(strip, "فتح رادار خط المعالجة");

        return (strip, dotsHost, statusLabel);
    }

    private static Label CreateStatValueLabel(string colorTokenKey)
    {
        var label = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 24,
            LineHeight = 0.96,
            Text = "0",
        };
        label.SetDynamicResource(Label.TextColorProperty, colorTokenKey);
        return label;
    }

    private static Border BuildStatCard(string caption, Label valueLabel)
    {
        var captionLabel = new Label
        {
            Text = caption,
            FontFamily = "TajawalBold",
            FontSize = 11.5,
        };
        captionLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var card = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 15 },
            Padding = new Thickness(14, 13),
            Content = new VerticalStackLayout
            {
                Spacing = 4,
                Children = { captionLabel, valueLabel },
            },
        };
        card.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceCard");
        card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        return card;
    }

    private static Label BuildSectionHeading(string title)
    {
        var heading = new Label
        {
            Text = title,
            FontFamily = "TajawalExtraBold",
            FontSize = 14,
            Margin = new Thickness(2, 0, 2, 0),
        };
        heading.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        return heading;
    }

    private View BuildLatestHeading()
    {
        var heading = BuildSectionHeading("أحدث المشاريع اليوم");
        heading.Margin = Thickness.Zero;
        heading.VerticalOptions = LayoutOptions.Center;

        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Padding = new Thickness(2, 0, 2, 0),
            Children = { heading, _latestSourceLabel },
        };
        Grid.SetColumn(heading, 0);
        Grid.SetColumn(_latestSourceLabel, 1);
        return row;
    }

    private void SubscribeEvents()
    {
        if (_isSubscribed)
        {
            return;
        }

        _globalStatus.PropertyChanged += OnStatusChanged;
        BrandPalette.PaletteChanged += RefreshColors;
        ThemeTokens.TokensChanged += RefreshColors;
        if (_feedStore is not null)
        {
            _feedStore.SnapshotUpdated += OnFeedSnapshotUpdated;
        }

        if (_pipelineVm is not null)
        {
            _pipelineVm.PropertyChanged += OnPipelineVmPropertyChanged;
        }

        // Authority signals repaint the power card and pipeline strip the moment enablement
        // or polling state flips — no waiting for the next GlobalAppStatusService projection.
        if (_authorityBus is not null)
        {
            _authoritySubscriptions.Add(_authorityBus.Subscribe<SourceEnablementChanged>(
                _ => QueueUiRefresh(UiDirtyFlags.Power | UiDirtyFlags.Pipeline | UiDirtyFlags.Stats)));
            _authoritySubscriptions.Add(_authorityBus.Subscribe<PollingStateChanged>(
                _ => QueueUiRefresh(UiDirtyFlags.Power | UiDirtyFlags.Pipeline | UiDirtyFlags.Stats)));
        }

        _isSubscribed = true;
    }

    private void RefreshPowerCardAndStrip()
    {
        RefreshPower();
        RefreshPipelineStrip();
        RefreshStats();
        UpdatePulseTimerState();
    }

    private void UnsubscribeEvents()
    {
        if (!_isSubscribed)
        {
            return;
        }

        _globalStatus.PropertyChanged -= OnStatusChanged;
        BrandPalette.PaletteChanged -= RefreshColors;
        ThemeTokens.TokensChanged -= RefreshColors;
        if (_feedStore is not null)
        {
            _feedStore.SnapshotUpdated -= OnFeedSnapshotUpdated;
        }

        if (_pipelineVm is not null)
        {
            _pipelineVm.PropertyChanged -= OnPipelineVmPropertyChanged;
        }

        foreach (var subscription in _authoritySubscriptions)
        {
            subscription.Dispose();
        }
        _authoritySubscriptions.Clear();

        _isSubscribed = false;
    }

    /// <summary>Coalesces a burst of status/snapshot events into at most one repaint per frame.</summary>
    private void QueueUiRefresh(UiDirtyFlags flags)
    {
        Interlocked.Or(ref _uiDirtyFlags, (int)flags);
        if (Interlocked.Exchange(ref _uiRefreshQueued, 1) != 0)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(FlushPendingUiUpdates);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "HomePage_FlushPendingUiUpdates")]
    private void FlushPendingUiUpdates()
    {
        Interlocked.Exchange(ref _uiRefreshQueued, 0);
        if (!_isAppearing)
        {
            Interlocked.Exchange(ref _uiDirtyFlags, 0);
            Interlocked.Exchange(ref _pendingSnapshot, null);
            return;
        }

        var flags = (UiDirtyFlags)Interlocked.Exchange(ref _uiDirtyFlags, 0);
        var snapshot = Interlocked.Exchange(ref _pendingSnapshot, null);

        try
        {
            if ((flags & UiDirtyFlags.Source) != 0)
            {
                var nextSource = _globalStatus.ActiveSource;
                var sourceChanged = _activeSource != nextSource;
                _activeSource = nextSource;

                if (sourceChanged)
                {
                    _hasConfirmedProjects = false;
                    _hasStoreCounts = false;
                    _trackedCount = 0;
                    _unreadCount = 0;
                    _todayCount = 0;
                    _discovered24hCount = 0;
                    PaintFromPeek(nextSource);
                    _ = LoadLatestProjectsAsync(refreshRemote: true);
                }

                RefreshPowerCardAndStrip();
            }
            else
            {
                if ((flags & UiDirtyFlags.Power) != 0)
                {
                    RefreshPower();
                    UpdatePulseTimerState();
                }

                if ((flags & UiDirtyFlags.Pipeline) != 0)
                {
                    RefreshPipelineStrip();
                }

                if ((flags & UiDirtyFlags.Stats) != 0)
                {
                    RefreshStats();
                }
            }

            if ((flags & UiDirtyFlags.Feed) != 0 && snapshot is not null && snapshot.Source == _globalStatus.ActiveSource)
            {
                ApplyFeedSnapshot(snapshot);
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("HomePage.FlushPendingUiUpdates"), ex);
        }
    }

    private void OnStatusChanged(object? sender, PropertyChangedEventArgs e)
    {
        var flags = e.PropertyName switch
        {
            null or "" or nameof(GlobalAppStatusService.ActiveSource) => UiDirtyFlags.Source,
            nameof(GlobalAppStatusService.ProjectsAddedTodayCount)
                or nameof(GlobalAppStatusService.LastScanCompletedAt)
                or nameof(GlobalAppStatusService.LastScanNewCount)
                or nameof(GlobalAppStatusService.IsScanning)
                or nameof(GlobalAppStatusService.LastScanFailed)
                or nameof(GlobalAppStatusService.LastScanErrorMessage)
                or nameof(GlobalAppStatusService.LastScanFixMessage) => UiDirtyFlags.Power | UiDirtyFlags.Stats,
            nameof(GlobalAppStatusService.QueuePressure)
                or nameof(GlobalAppStatusService.QueueCount)
                or nameof(GlobalAppStatusService.WorkerStates) => UiDirtyFlags.Pipeline,
            _ => UiDirtyFlags.None,
        };

        if (flags != UiDirtyFlags.None)
        {
            QueueUiRefresh(flags);
        }
    }

    private void OnPipelineVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        QueueUiRefresh(UiDirtyFlags.Pipeline);
    }

    private void OnFeedSnapshotUpdated(FeedSnapshot snapshot)
    {
        if (!_isAppearing || snapshot.Source != _globalStatus.ActiveSource)
        {
            return;
        }

        Interlocked.Exchange(ref _pendingSnapshot, snapshot);
        QueueUiRefresh(UiDirtyFlags.Feed);
    }

    private void PaintFromPeek(SourceId source)
    {
        if (_feedStore?.Peek(source) is { Query: null } snapshot)
        {
            ApplyFeedSnapshot(snapshot);
        }
        else
        {
            RenderLatestSkeletons();
        }
    }

    private void ApplyFeedSnapshot(FeedSnapshot snapshot)
    {
        // Home only ever renders the recent list — a snapshot answering an active FTS search
        // belongs to ProjectsPage and must never paint (or be overwritten by) this preview.
        if (snapshot.Query is not null)
        {
            return;
        }

        if (!snapshot.IsProvisional.Value)
        {
            _trackedCount = snapshot.Counts.Tracked.Value;
            _unreadCount = snapshot.Counts.Unread.Value;
            _todayCount = snapshot.Counts.Today.Value;
            _discovered24hCount = snapshot.Counts.DiscoveredLast24h.Value;
            _hasStoreCounts = true;
            _chrome?.SetUnreadProjects(_unreadCount);
            RefreshStats();
        }

        var items = snapshot.Items
            .Where(static item => item.Summary is not null
                && item.State is FeedRowState.Confirmed or FeedRowState.Stale)
            .Take(LatestPreviewLimit)
            .Select(static item => item.Summary!)
            .ToList();

        if (items.Count > 0)
        {
            _hasConfirmedProjects = true;
            RenderLatestProjects(items);
            return;
        }

        if (snapshot.IsProvisional.Value)
        {
            RenderLatestSkeletons();
            return;
        }

        if (snapshot.Error is { } err)
        {
            if (!_hasConfirmedProjects)
            {
                RenderLatestError(err.ToString());
            }
            return;
        }

        _hasConfirmedProjects = false;
        RenderLatestEmpty();
    }

    private bool IsPollingRunning =>
        !_activePipeline.Poll.IsPaused.Value && _activePipeline.Poll.PlatformEnabled.Value;

    private void RefreshColors()
    {
        RefreshPower();
        RefreshPipelineStrip();
        RefreshStats();
    }

    private void RefreshPower()
    {
        var running = IsPollingRunning;
        var platformDisabled = !_activePipeline.Poll.PlatformEnabled.Value;
        var scanning = _globalStatus.IsScanning.Value;
        var lastScanFailed = _globalStatus.LastScanFailed.Value;
        _powerIcon.Icon = running ? FaGlyph.Pause : FaGlyph.Play;
        _powerLabel.Text = running ? "إيقاف" : "تشغيل";
        _powerButton.SetDynamicResource(VisualElement.BackgroundColorProperty, running ? "Positive" : "Danger");
        SemanticProperties.SetDescription(
            _powerButton,
            running ? "إيقاف خدمة الفحص" : "تشغيل خدمة الفحص");

        _powerStatusText.Text = platformDisabled
            ? "المنصة متوقفة — فعّلها من الإعدادات"
            : running
                ? (scanning ? "جارٍ الفحص الآن…" : "خدمة الفحص تعمل الآن")
                : "خدمة الفحص متوقفة";
        var statusToken = running && !platformDisabled ? "Positive" : "Danger";
        _powerStatusDot.SetFillToken(statusToken);
        _powerStatusText.SetDynamicResource(Label.TextColorProperty, statusToken);

        var descriptor = _registry.TryGet(_globalStatus.ActiveSource, out var activeDescriptor).Value
            ? activeDescriptor
            : null;
        var storedInterval = Math.Max(1, _settings.GetGlobal(
            SettingsKeys.PollIntervalSeconds,
            SourceCadence.DefaultPollIntervalSeconds.Primitive.Value));
        var interval = descriptor is not null
            ? descriptor.ClampPollInterval(
                PollIntervalSeconds.From(PlainInt.From(storedInterval))).Primitive.Value
            : storedInterval;
        var lastScan = _globalStatus.LastScanCompletedAt is { } at
            ? ArabicRelativeTime.Since(at).Value
            : MostaqlK.Core.Conventions.Placeholder.Unknown;
        var cadenceText = running
            ? $"يتم الفحص كل {interval} ثانية · آخر فحص {lastScan}"
            : platformDisabled
                ? "المنصة متوقفة — فعّلها من المزيد ثم أعد التشغيل"
                : "اضغط على الزر لإعادة التشغيل";
        if (lastScanFailed && _globalStatus.LastScanErrorMessage is { } scanError)
        {
            cadenceText += $" · {scanError.Value}";
        }

        _cadenceLabel.Text = cadenceText;
    }

    private void RefreshPipelineStrip()
    {
        var running = IsPollingRunning;
        var pressureValue = _pipelineVm?.QueuePressure ?? _globalStatus.QueuePressure.Value;
        var pressurePct = (int)Math.Round(Math.Clamp(pressureValue, 0.0, 1.0) * 100.0);

        WorkerState[] workerStates;
        if (_pipelineVm is { Workers.Count: > 0 } vm)
        {
            workerStates = vm.Workers.Select(static w => w.State).ToArray();
        }
        else
        {
            workerStates = _globalStatus.WorkerStates;
        }

        if (_workerDotsHost.Children.Count != workerStates.Length)
        {
            _workerDotsHost.Children.Clear();
            for (var i = 0; i < workerStates.Length; i++)
            {
                _workerDotsHost.Children.Add(CircleDot.Create(7, "TextFaint"));
            }
        }

        var activeWorkers = 0;
        for (var i = 0; i < workerStates.Length; i++)
        {
            var state = workerStates[i];
            if (state == WorkerState.Processing)
            {
                activeWorkers++;
            }

            if (_workerDotsHost.Children[i] is CircleDot dot)
            {
                var token = state switch
                {
                    WorkerState.Processing => "Positive",
                    WorkerState.Completed => "DataCompleted",
                    WorkerState.Error => "Danger",
                    _ => "TextFaint",
                };
                dot.SetFillToken(token);
                dot.Opacity = running ? 1.0 : 0.4;
            }
        }

        var text = !running
            ? "خط المعالجة · متوقف"
            : workerStates.Length > 0
                ? $"خط المعالجة · {activeWorkers}/{workerStates.Length} عمال · طابور {pressurePct}٪"
                : $"خط المعالجة · طابور {pressurePct}٪";

        _pipelineText.Text = text;
        SemanticProperties.SetDescription(_pipelineStrip, $"{text}. اضغط لفتح رادار خط المعالجة");
    }

    private void RefreshStats()
    {
        var source = _globalStatus.ActiveSource;
        var today = _hasStoreCounts ? _todayCount : _globalStatus.ProjectsAddedTodayCount.Value;
        _todayValue.Text = today.ToString(CultureInfo.InvariantCulture);
        _unreadValue.Text = _unreadCount.ToString(CultureInfo.InvariantCulture);
        _trackedValue.Text = _trackedCount.ToString(CultureInfo.InvariantCulture);
        _rateValue.Text = _hasStoreCounts
            ? $"{(_discovered24hCount / 24.0).ToString("0.#", CultureInfo.InvariantCulture)}/ساعة"
            : MostaqlK.Core.Conventions.Placeholder.Unknown;

        _latestSourceLabel.Text = ResolveSourceDisplayName(source);
    }

    private string ResolveSourceDisplayName(SourceId source)
    {
        if (_registry.TryGet(source, out var descriptor).Value)
        {
            return descriptor.DisplayNameAr.Value;
        }

        return _chrome?.SourceName ?? string.Empty;
    }

    private void TogglePolling()
    {
        var nextActive = !IsPollingRunning;
        // Single choke point: pauses/resumes EVERY pipeline, persists both flags, syncs the
        // OS background track, and updates the chrome indicator without a settings-read race.
        _pollingController?.SetPollingActive(PlainBool.From(nextActive));
        _chrome?.RefreshPolling();
        _haptics?.ImpactMedium();

        RefreshPower();
        RefreshPipelineStrip();
        RefreshStats();
        UpdatePulseTimerState();

        var message = nextActive ? "تم تشغيل خدمة الفحص" : "تم إيقاف خدمة الفحص مؤقتاً";
        _ = ShowToastAsync(message);
    }

    private void UpdatePulseTimerState() =>
        _powerPulse.IsActive = _isAppearing && IsPollingRunning && !MotionPreferences.IsReducedMotionRequested;

    private void StopPulseTimer() =>
        _powerPulse.IsActive = false;

    private void CancelPendingLoad()
    {
        var cts = Interlocked.Exchange(ref _loadCts, null);
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "HomePage_LoadLatestProjectsAsync")]
    private async Task LoadLatestProjectsAsync(bool refreshRemote, bool fromPullToRefresh = false)
    {
        CancelPendingLoad();
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var token = cts.Token;
        var source = _globalStatus.ActiveSource;

        try
        {
            if (_feedStore is not null)
            {
                if (refreshRemote)
                {
                    await _feedStore.RefreshAsync(source, cancellationToken: token);
                }

                if (token.IsCancellationRequested || _globalStatus.ActiveSource != source)
                {
                    return;
                }

                if (_feedStore.Peek(source) is { Query: null } snap)
                {
                    ApplyFeedSnapshot(snap);
                    if (fromPullToRefresh && snap.Error is not null && _hasConfirmedProjects)
                    {
                        _ = ShowToastAsync("تعذر تحديث المشاريع — يتم عرض آخر نسخة محفوظة");
                    }
                    return;
                }
            }

            // Fallback when SourceFeedStore is unavailable.
            var recentTask = _projects.GetRecentAsync(
                source,
                PositiveInt.From(PlainInt.From(LatestPreviewLimit)),
                token);
            var countsTask = _projects.CountTrackedAsync(source, token);
            var todayTask = _projects.CountAddedTodayAsync(source, token);
            await Task.WhenAll(recentTask, countsTask, todayTask);

            if (token.IsCancellationRequested || _globalStatus.ActiveSource != source)
            {
                return;
            }

            if (countsTask.Result.IsOk.Value)
            {
                _trackedCount = countsTask.Result.Value.Tracked.Value;
                _unreadCount = countsTask.Result.Value.Unread.Value;
                _chrome?.SetUnreadProjects(_unreadCount);
            }

            if (todayTask.Result.IsOk.Value)
            {
                _todayCount = todayTask.Result.Value.Value;
                _hasStoreCounts = true;
            }

            RefreshStats();

            if (!recentTask.Result.IsOk.Value)
            {
                if (_hasConfirmedProjects && fromPullToRefresh)
                {
                    _ = ShowToastAsync("تعذر تحديث المشاريع — يتم عرض آخر نسخة محفوظة");
                }
                else if (!_hasConfirmedProjects)
                {
                    RenderLatestError("تعذر تحميل أحدث المشاريع.");
                }
                return;
            }

            var rows = recentTask.Result.Value;
            if (rows.Count > 0)
            {
                _hasConfirmedProjects = true;
                RenderLatestProjects(rows);
            }
            else
            {
                _hasConfirmedProjects = false;
                RenderLatestEmpty();
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by source change or disappearing page.
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("HomePage.LoadLatest"), ex);
            if (_hasConfirmedProjects && fromPullToRefresh)
            {
                _ = ShowToastAsync("تعذر تحديث المشاريع — يتم عرض آخر نسخة محفوظة");
            }
            else if (!_hasConfirmedProjects)
            {
                RenderLatestError("تعذر تحميل أحدث المشاريع.");
            }
        }
    }

    private void RenderLatestSkeletons()
    {
        _latestList.Children.Clear();
        for (var i = 0; i < LatestPreviewLimit; i++)
        {
            var card = new Border
            {
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 15 },
                Padding = new Thickness(15, 13),
                Content = new VerticalStackLayout
                {
                    Spacing = 9,
                    Children =
                    {
                        ScreenStates.Skel(14, 0.80),
                        ScreenStates.Skel(10, 0.50),
                    },
                },
            };
            card.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceCard");
            card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
            _latestList.Children.Add(card);
        }
    }

    private void RenderLatestEmpty()
    {
        _latestList.Children.Clear();
        var card = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 15 },
            Padding = new Thickness(12, 16),
            Content = ScreenStates.Hint(
                FaGlyph.Inbox,
                "لا توجد مشاريع بعد — ستظهر هنا فور اكتشافها عند بدء الفحص."),
        };
        card.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceCard");
        card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        _latestList.Children.Add(card);
    }

    private void RenderLatestError(string detail)
    {
        _latestList.Children.Clear();
        var card = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 15 },
            Padding = new Thickness(12, 14),
            Content = ScreenStates.Hint(
                FaGlyph.TriangleExclamation,
                detail,
                "إعادة المحاولة",
                onAction: () =>
                {
                    RenderLatestSkeletons();
                    _ = LoadLatestProjectsAsync(refreshRemote: true);
                },
                isError: true),
        };
        card.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceCard");
        card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        _latestList.Children.Add(card);
    }

    private void RenderLatestProjects(IReadOnlyList<ProjectSummary> projects)
    {
        _latestList.Children.Clear();
        foreach (var project in projects)
        {
            _latestList.Children.Add(BuildProjectCard(project));
        }
    }

    private PressableRow BuildProjectCard(ProjectSummary p)
    {
        var cardDescriptor = _registry.TryGet(p.Source, out var descriptor).Value ? descriptor : null;
        var isUnread = p.IsUnread.Value;
        var title = p.Title.ToString();
        var client = string.IsNullOrWhiteSpace(p.ClientName.Value) ? "عميل" : p.ClientName.Value;
        var time = p.PublishTimeText.Value is { Length: > 0 } t
            ? t.Trim()
            : ArabicRelativeTime.Since(p.DiscoveredAt).Value;
        var budget = p.Budget is { } rawBudget && cardDescriptor is not null
            ? BudgetFormatter.Format(
                rawBudget.AsPlain(),
                PlainString.From(cardDescriptor.CurrencySuffix.Value),
                cardDescriptor.CurrencyPlacement).Value
            : string.Empty;

        var titleLabel = new Label
        {
            Text = title,
            FontFamily = "TajawalExtraBold",
            FontSize = 14,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 2,
            VerticalOptions = LayoutOptions.Center,
        };
        titleLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var headerRow = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            ColumnSpacing = 8,
            Children = { titleLabel },
        };
        Grid.SetColumn(titleLabel, 0);

        if (p.EnrichmentStatus is EnrichmentStatus.Failed or EnrichmentStatus.Pending)
        {
            var badgeLabel = new Label
            {
                Text = EnrichmentBadgeStyle.GetText(p.EnrichmentStatus).Value,
                FontFamily = "TajawalBold",
                FontSize = 10.5,
                TextColor = EnrichmentBadgeStyle.GetForegroundColor(p.EnrichmentStatus),
            };

            var badgeChip = new Border
            {
                Padding = new Thickness(7, 2),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 999 },
                VerticalOptions = LayoutOptions.Start,
                Content = badgeLabel,
                BackgroundColor = EnrichmentBadgeStyle.GetBackgroundColor(p.EnrichmentStatus),
            };
            Grid.SetColumn(badgeChip, 1);
            headerRow.Children.Add(badgeChip);
        }
        else if (isUnread)
        {
            var dot = CircleDot.Create(7, "Brand");
            dot.Margin = new Thickness(0, 6, 0, 0);
            dot.VerticalOptions = LayoutOptions.Start;
            Grid.SetColumn(dot, 1);
            headerRow.Children.Add(dot);
        }

        var contentStack = new VerticalStackLayout
        {
            Padding = new Thickness(14, 13),
            Spacing = 6,
            Children = { headerRow },
        };

        if (!string.IsNullOrWhiteSpace(p.Description.Value))
        {
            var descLabel = new Label
            {
                Text = p.Description.Value,
                FontFamily = "Tajawal",
                FontSize = 12.5,
                LineHeight = 1.35,
                LineBreakMode = LineBreakMode.TailTruncation,
                MaxLines = 2,
            };
            descLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondary");
            contentStack.Children.Add(descLabel);
        }

        var skills = SkillsFormatter.ParseTags(p.SkillsText)
            .Take(MaxSkillChipsPerCard)
            .ToArray();
        if (skills.Length > 0)
        {
            var skillsRow = new HorizontalStackLayout { Spacing = 6 };
            foreach (var skill in skills)
            {
                var chipLabel = new Label
                {
                    Text = skill.Value,
                    FontFamily = "TajawalBold",
                    FontSize = 10.5,
                };
                chipLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");

                var chip = new Border
                {
                    Padding = new Thickness(8, 3),
                    StrokeThickness = 0,
                    StrokeShape = new RoundRectangle { CornerRadius = 999 },
                    Content = chipLabel,
                };
                chip.SetDynamicResource(VisualElement.BackgroundColorProperty, "BrandSoft");
                skillsRow.Children.Add(chip);
            }
            contentStack.Children.Add(skillsRow);
        }

        var metaRow = new HorizontalStackLayout
        {
            Spacing = 8,
            VerticalOptions = LayoutOptions.Center,
        };

        if (!string.IsNullOrWhiteSpace(budget))
        {
            var budgetLabel = new Label
            {
                Text = budget,
                FontFamily = "TajawalBold",
                FontSize = 11.5,
                FlowDirection = cardDescriptor is not null
                    && DetailSchemaRenderer.MoneyNeedsLtr(cardDescriptor.CurrencySuffix).Value
                        ? FlowDirection.LeftToRight
                        : FlowDirection.RightToLeft,
            };
            budgetLabel.SetDynamicResource(Label.TextColorProperty, "Positive");

            var budgetPill = new Border
            {
                Padding = new Thickness(8, 2),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 999 },
                Content = budgetLabel,
            };
            budgetPill.SetDynamicResource(VisualElement.BackgroundColorProperty, "PositiveSoft");
            metaRow.Children.Add(budgetPill);
        }

        var clientTimeLabel = new Label
        {
            Text = $"{client} · {time}",
            FontFamily = "TajawalMedium",
            FontSize = 11.5,
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalOptions = LayoutOptions.Center,
        };
        clientTimeLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        metaRow.Children.Add(clientTimeLabel);

        contentStack.Children.Add(metaRow);

        var cardGrid = new Grid
        {
            Children = { contentStack },
        };
        if (isUnread)
        {
            cardGrid.Children.Add(new NewRibbonBadge { IsActive = true });
        }

        var card = new PressableRow
        {
            IsCard = true,
            Padding = Thickness.Zero,
            StrokeShape = new RoundRectangle { CornerRadius = 15 },
            Content = cardGrid,
        };
        if (isUnread)
        {
            card.SetDynamicResource(VisualElement.BackgroundColorProperty, "UnreadCardBg");
        }

        card.Tapped += (_, _) => _ = OpenProjectAsync(p);
        SemanticProperties.SetDescription(
            card,
            isUnread
                ? $"مشروع غير مقروء: {title}، العميل {client}"
                : $"مشروع: {title}، العميل {client}");

        return card;
    }

    private async void OnPullToRefresh(object? sender, EventArgs e)
    {
        _haptics?.ImpactMedium();
        try
        {
            // Nudge the poller immediately instead of waiting a full cadence, then repaint
            // from the freshest snapshot the store already holds.
            if (IsPollingRunning && !_activePipeline.Poll.IsPaused.Value)
            {
                _activePipeline.Poll.RequestCheckNow();
            }

            await LoadLatestProjectsAsync(refreshRemote: true, fromPullToRefresh: true);
            RefreshPower();
            RefreshPipelineStrip();
            RefreshStats();
        }
        finally
        {
            _refreshView.IsRefreshing = false;
        }
    }

    private void OnViewAllClicked(object? sender, EventArgs e)
    {
        _haptics?.Selection();
        _ = NavigateAbsoluteAsync("//MainWindowPage");
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "HomePage_OpenPipelineRadarAsync")]
    private async Task OpenPipelineRadarAsync()
    {
        if (_isOpeningRadar)
        {
            return;
        }

        _isOpeningRadar = true;
        try
        {
            _haptics?.ImpactLight();
            if (_sheetService is not null)
            {
                await _sheetService.ShowPipelineRadarAsync(CancellationToken.None);
            }
            else
            {
                await ShowToastAsync("رادار خط المعالجة غير متاح حالياً");
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("HomePage.OpenPipelineRadar"), ex);
        }
        finally
        {
            _isOpeningRadar = false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "HomePage_OpenProjectAsync")]
    private async Task OpenProjectAsync(ProjectSummary project)
    {
        if (_isNavigating)
        {
            return;
        }

        _isNavigating = true;
        try
        {
            _haptics?.ImpactLight();
            var identity = new SourceProjectId(project.Source, project.ProjectId);
            _feedStore?.ApplyOptimisticRead(identity.Source, identity.ProjectId);
            var readResult = await _projects.MarkAsReadAsync(identity, CancellationToken.None);
            if (!readResult.IsOk.Value)
            {
                InteractionLogger.Mark(
                    PlainString.From("HomePage.MarkAsRead"),
                    PlainString.From("FAULT"),
                    new { code = readResult.Error.Code, message = readResult.Error.ExternalMessage.Value });
            }

            await MainThread.InvokeOnMainThreadAsync(() =>
                AppRoutes.NavigateAsync(ProjectDetailsPage.RouteFor(project.Source, project.ProjectId)));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("HomePage.OpenProject"), ex);
        }
        finally
        {
            _isNavigating = false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "HomePage_NavigateAbsoluteAsync")]
    private async Task NavigateAbsoluteAsync(string route)
    {
        if (_isNavigating || Shell.Current is not { } shell)
        {
            return;
        }

        _isNavigating = true;
        try
        {
            await shell.GoToAsync(route);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("HomePage.NavigateAbsolute"), ex);
        }
        finally
        {
            _isNavigating = false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "HomePage_ShowToastAsync")]
    private async Task ShowToastAsync(string message)
    {
        if (_toastService is null)
        {
            return;
        }

        try
        {
            await _toastService.ShowAsync(message, ct: CancellationToken.None);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("HomePage.Toast"), ex);
        }
    }
}
