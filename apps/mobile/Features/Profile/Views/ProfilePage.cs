using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Home.ViewModels;
using MostaqlK.Features.Profile.ViewModels;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Chrome;
using MostaqlK.UI.Controls;
using MostaqlK.UI.Design;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.Feedback;
using MostaqlK.UI.PlatformComponents;
using MostaqlK.UI.PlatformComponents.Portrait;
using MostaqlK.UI.PlatformComponents.SourceRail;
using MostaqlK.UI.Sheets;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.Profile.Views;

/// <summary>
/// Profile screen backed by shared <see cref="ProfileEntryViewModel"/>,
/// <see cref="AvatarStage"/> (composing <see cref="CompletenessRing"/>), dynamic theme/brand
/// tokens, and registered <see cref="SourceRegistry"/> platform descriptors.
/// </summary>
public sealed class ProfilePage : ContentPage
{
    private readonly ProfileEntryViewModel? _viewModel;
    private readonly GlobalAppStatusService? _globalStatus;
    private readonly SourceRegistry? _registry;
    private readonly PlatformEnablement? _enablement;
    private readonly IHapticService? _haptics;
    private readonly IToastService? _toasts;
    private readonly IMobileSheetService? _sheets;
    private readonly MobileChromeViewModel? _chrome;
    private readonly IAuthorityBus? _authorityBus;
    private readonly List<IDisposable> _authoritySubscriptions = [];

    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(14, 14, 14, 28), Spacing = 14 };
    private readonly ScrollView _scroll;
    private readonly ContentView _stateHost = new() { IsVisible = false };

    private AvatarStage? _avatarStage;
    private Label? _displayNameLabel;
    private Label? _subtitleLabel;
    private CircleDot? _statusDot;
    private Label? _statusTextLabel;
    private Border? _statusChip;
    private Label? _completenessCaption;
    private Label? _completenessLegend;
    private VerticalStackLayout? _completenessSection;
    private Grid? _factsStrip;
    private VerticalStackLayout? _bioSection;
    private Label? _bioLabel;
    private FlexLayout? _skillsWrap;
    private Label? _skillsEmptyLabel;
    private VerticalStackLayout? _interestsSection;
    private FlexLayout? _interestsWrap;
    private VerticalStackLayout? _gapsSection;
    private VerticalStackLayout? _gapsList;
    private VerticalStackLayout? _platformsList;
    private readonly RefreshView _refreshView;
    private AppActionButton? _ctaButton;
    private Border? _statusBanner;
    private Label? _statusBannerText;
    private VerticalStackLayout? _sessionCard;
    private Label? _sessionHintLabel;
    private VerticalStackLayout? _syncCard;
    private Label? _syncStatusLabel;
    private Label? _syncErrorLabel;
    private VerticalStackLayout? _siteFactsSection;
    private Label? _siteFactsKicker;
    private FlexLayout? _siteFactsWrap;

    private SourceId? _lastLoadedSource;
    private bool _subscribed;
    private int _renderScheduled;
    private int _signalLoadQueued;

    public ProfilePage()
    {
        var services = IPlatformApplication.Current?.Services;
        _viewModel = services?.GetService<ProfileEntryViewModel>();
        _globalStatus = services?.GetService<GlobalAppStatusService>();
        _registry = services?.GetService<SourceRegistry>();
        _enablement = services?.GetService<PlatformEnablement>();
        _haptics = services?.GetService<IHapticService>();
        _toasts = services?.GetService<IToastService>();
        _sheets = services?.GetService<IMobileSheetService>();
        _chrome = services?.GetService<MobileChromeViewModel>();
        _authorityBus = services?.GetService<IAuthorityBus>();

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        var editIcon = new FaIcon
        {
            Icon = FaGlyph.Pen,
            FontSize = 16,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        editIcon.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var editButton = new Border
        {
            WidthRequest = 48,
            HeightRequest = 48,
            MinimumWidthRequest = 48,
            MinimumHeightRequest = 48,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Content = editIcon,
        };
        editButton.SetDynamicResource(BackgroundColorProperty, "SurfaceElevated");
        editButton.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        editButton.Behaviors.Add(new PressableEffect());
        var editTap = new TapGestureRecognizer();
        editTap.Tapped += async (_, _) =>
        {
            _haptics?.Selection();
            await NavigateToAsync("ProfileEditPage");
        };
        editButton.GestureRecognizers.Add(editTap);
        SemanticProperties.SetDescription(editButton, "تعديل الملف الشخصي");

        var bar = new MobileBackBar
        {
            Title = "الملف الشخصي",
            Trailing = editButton,
        };

        BuildBody();
        _scroll = new ScrollView { Content = _body };
        _refreshView = new RefreshView { Content = _scroll };
        _refreshView.SetDynamicResource(RefreshView.RefreshColorProperty, "Brand");
        _refreshView.Refreshing += async (_, _) =>
        {
            try
            {
                await RefreshAllAsync();
            }
            finally
            {
                _refreshView.IsRefreshing = false;
            }
        };

        var contentGrid = new Grid
        {
            Children = { _refreshView, _stateHost },
        };

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
            Children = { bar, contentGrid },
        };
        Grid.SetRow(bar, 0);
        Grid.SetRow(contentGrid, 1);
        Content = root;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Subscribe();
        Render();
        _ = LoadSafelyAsync();
    }

    protected override void OnDisappearing()
    {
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
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.Skills.CollectionChanged += OnTagsCollectionChanged;
            _viewModel.Interests.CollectionChanged += OnTagsCollectionChanged;
        }

        if (_globalStatus is not null)
        {
            _globalStatus.PropertyChanged += OnGlobalStatusChanged;
        }

        CookieStore.AnyCookiesChanged -= OnAnyCookiesChanged;
        CookieStore.AnyCookiesChanged += OnAnyCookiesChanged;

        // Authority signals reload the profile live (reactive plan R4.4): a finished background
        // ProfileCrawlRunner pass lands SiteFacts/CrawledAt without pull-to-refresh, cookie
        // invalidation refreshes the session card, and platform enablement flips re-evaluate
        // the platforms list and disabled state. Loads coalesce to one in-flight pass.
        if (_authorityBus is not null)
        {
            _authoritySubscriptions.Add(_authorityBus.Subscribe<ProfileSnapshotRecorded>(envelope =>
            {
                if (envelope.Signal.Source == _globalStatus?.ActiveSource)
                {
                    QueueSignalLoad();
                }
            }));
            _authoritySubscriptions.Add(_authorityBus.Subscribe<SessionCookiesInvalidated>(envelope =>
            {
                if (envelope.Signal.Source == _globalStatus?.ActiveSource)
                {
                    QueueSignalLoad();
                }
            }));
            _authoritySubscriptions.Add(_authorityBus.Subscribe<SourceEnablementChanged>(envelope =>
            {
                if (envelope.Signal.Source == _globalStatus?.ActiveSource)
                {
                    QueueSignalLoad();
                }
                else
                {
                    MainThread.BeginInvokeOnMainThread(RenderPlatforms);
                }
            }));
        }
    }

    private void OnAnyCookiesChanged(SourceId source)
    {
        if (source == _globalStatus?.ActiveSource)
        {
            QueueSignalLoad();
        }
    }

    private void QueueSignalLoad()
    {
        if (Interlocked.Exchange(ref _signalLoadQueued, 1) != 0)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            _signalLoadQueued = 0;
            _ = LoadSafelyAsync();
        });
    }

    private void Unsubscribe()
    {
        if (!_subscribed)
        {
            return;
        }

        _subscribed = false;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.Skills.CollectionChanged -= OnTagsCollectionChanged;
            _viewModel.Interests.CollectionChanged -= OnTagsCollectionChanged;
        }

        if (_globalStatus is not null)
        {
            _globalStatus.PropertyChanged -= OnGlobalStatusChanged;
        }

        CookieStore.AnyCookiesChanged -= OnAnyCookiesChanged;

        foreach (var subscription in _authoritySubscriptions)
        {
            subscription.Dispose();
        }
        _authoritySubscriptions.Clear();
    }

    /// <summary>
    /// Coalesced to at most one <see cref="Render"/> per frame: a single load raises ~20
    /// PropertyChanged notifications plus collection changes, and rebuilding the whole body per
    /// notification was 20 full re-renders per load.
    /// </summary>
    private void ScheduleRender()
    {
        if (Interlocked.Exchange(ref _renderScheduled, 1) != 0)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            _renderScheduled = 0;
            Render();
        });
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) => ScheduleRender();

    private void OnTagsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleRender();

    private void OnGlobalStatusChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_globalStatus is null)
        {
            return;
        }

        if ((e.PropertyName is null or "" or nameof(GlobalAppStatusService.ActiveSource))
            && _lastLoadedSource != _globalStatus.ActiveSource)
        {
            MainThread.BeginInvokeOnMainThread(() => _ = LoadSafelyAsync());
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProfilePage_LoadSafelyAsync")]
    private async Task LoadSafelyAsync()
    {
        if (_viewModel is null)
        {
            ShowUnavailableState();
            return;
        }

        try
        {
            if (_globalStatus is not null)
            {
                _lastLoadedSource = _globalStatus.ActiveSource;
            }

            await _viewModel.LoadAsync();
            ScheduleRender();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProfilePage.LoadSafelyAsync"), ex);
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _scroll.IsVisible = false;
                _stateHost.IsVisible = true;
                _stateHost.Content = ScreenStates.Error(
                    "تعذّر تحميل الملف الشخصي",
                    "حدث خطأ أثناء قراءة بيانات الملف المحلية.",
                    "إعادة المحاولة",
                    () => _ = LoadSafelyAsync());
            });
        }
    }

    private void ShowUnavailableState()
    {
        _scroll.IsVisible = false;
        _stateHost.IsVisible = true;
        _stateHost.Content = ScreenStates.Empty(
            "الملف الشخصي غير متاح",
            "يمكنك تعديل بياناتك بعد تهيئة خدمات التطبيق.");
    }

    private void BuildBody()
    {
        _body.Children.Clear();

        // Hero card with shared AvatarStage (embeds CompletenessRing).
        _avatarStage = new AvatarStage
        {
            Diameter = 120,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        _avatarStage.PickRequested += OnAvatarPickRequested;

        _displayNameLabel = new Label
        {
            FontFamily = "TajawalBlack",
            FontSize = 19,
            HorizontalTextAlignment = TextAlignment.Center,
        };
        _displayNameLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        _subtitleLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 12.5,
            HorizontalTextAlignment = TextAlignment.Center,
        };
        _subtitleLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        _statusDot = CircleDot.Create(8, "TextMuted");
        _statusTextLabel = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        _statusTextLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondary");

        _statusChip = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(10, 4),
            HorizontalOptions = LayoutOptions.Center,
            Content = new HorizontalStackLayout
            {
                Spacing = 6,
                VerticalOptions = LayoutOptions.Center,
                Children = { _statusDot, _statusTextLabel },
            },
        };
        _statusChip.SetDynamicResource(BackgroundColorProperty, "SurfaceElevated");

        var heroCard = CreateCard(new VerticalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.Center,
            Children = { _avatarStage, _displayNameLabel, _subtitleLabel, _statusChip },
        }, new Thickness(18, 20));
        _body.Children.Add(heroCard);

        // Inline status banner (save errors, avatar pick failures, sync problems).
        _statusBannerText = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 12,
            LineHeight = 1.5,
        };
        _statusBannerText.SetDynamicResource(Label.TextColorProperty, "Warning");
        _statusBanner = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Padding = new Thickness(12, 10),
            IsVisible = false,
            Content = _statusBannerText,
        };
        _statusBanner.SetDynamicResource(BackgroundColorProperty, "WarningSoft");
        _statusBanner.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        _body.Children.Add(_statusBanner);

        // Session card: the lock hint plus a CTA into the cookie sheet, shown only when the probe
        // actually answered (Alive counts too — it is the card that says what a live session reads).
        _sessionHintLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 12,
            LineHeight = 1.6,
        };
        _sessionHintLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondary");

        var sessionCta = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Padding = new Thickness(12, 8),
            HorizontalOptions = LayoutOptions.Start,
            Content = new Label
            {
                Text = "إدارة الكوكيز",
                FontFamily = "TajawalBold",
                FontSize = 12,
            },
        };
        sessionCta.SetDynamicResource(BackgroundColorProperty, "BrandSoft");
        var sessionCtaLabel = (Label)sessionCta.Content;
        sessionCtaLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");
        sessionCta.Behaviors.Add(new PressableEffect());
        var sessionCtaTap = new TapGestureRecognizer();
        sessionCtaTap.Tapped += async (_, _) => await OpenSessionCookieAsync();
        sessionCta.GestureRecognizers.Add(sessionCtaTap);
        SemanticProperties.SetDescription(sessionCta, "ربط جلسة المنصة أو إدارة الكوكيز");

        _sessionCard = new VerticalStackLayout
        {
            Spacing = 8,
            IsVisible = false,
            Children =
            {
                CreateCard(new VerticalStackLayout
                {
                    Spacing = 8,
                    Children = { _sessionHintLabel, sessionCta },
                }, new Thickness(14, 12)),
            },
        };
        _body.Children.Add(_sessionCard);

        // Own-profile sync card: «مزامنة الآن» plus the newest snapshot's age/failure kind.
        _syncStatusLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 12,
            LineHeight = 1.5,
        };
        _syncStatusLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        _syncErrorLabel = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 12,
            LineHeight = 1.5,
            IsVisible = false,
        };
        _syncErrorLabel.SetDynamicResource(Label.TextColorProperty, "Warning");

        var syncNowButton = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Padding = new Thickness(12, 8),
            HorizontalOptions = LayoutOptions.Start,
            Content = new Label
            {
                Text = "مزامنة الآن",
                FontFamily = "TajawalBold",
                FontSize = 12.5,
            },
        };
        syncNowButton.SetDynamicResource(BackgroundColorProperty, "SurfaceElevated");
        syncNowButton.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        var syncNowLabel = (Label)syncNowButton.Content;
        syncNowLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
        syncNowButton.Behaviors.Add(new PressableEffect());
        var syncNowTap = new TapGestureRecognizer();
        syncNowTap.Tapped += async (_, _) => await SyncProfileAsync();
        syncNowButton.GestureRecognizers.Add(syncNowTap);
        SemanticProperties.SetDescription(syncNowButton, "مزامنة الملف من المنصة الآن");

        _syncCard = new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                CreateCard(new VerticalStackLayout
                {
                    Spacing = 8,
                    Children = { syncNowButton, _syncStatusLabel, _syncErrorLabel },
                }, new Thickness(14, 12)),
            },
        };
        _body.Children.Add(_syncCard);

        // Completeness explanation section (shown only when active source provides a canon).
        _completenessCaption = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 13,
        };
        _completenessCaption.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        _completenessLegend = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 12,
            LineHeight = 1.6,
        };
        _completenessLegend.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        _completenessSection = new VerticalStackLayout
        {
            Spacing = 6,
            IsVisible = false,
            Children =
            {
                CreateCard(new VerticalStackLayout
                {
                    Spacing = 4,
                    Children = { _completenessCaption, _completenessLegend },
                }, new Thickness(14, 12)),
            },
        };
        _body.Children.Add(_completenessSection);

        // Primary CTA to edit/complete profile.
        _ctaButton = new AppActionButton
        {
            Text = "تعديل الملف الشخصي",
            Variant = AppButtonVariant.Primary,
            HorizontalOptions = LayoutOptions.Fill,
        };
        _ctaButton.Clicked += async (_, _) =>
        {
            _haptics?.ImpactLight();
            await NavigateToAsync("ProfileEditPage");
        };
        _body.Children.Add(_ctaButton);

        // Self-declared facts strip (populated directly from ViewModel Cells).
        _factsStrip = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
            },
        };
        _body.Children.Add(_factsStrip);

        // Bio section (hidden when empty).
        _bioLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 13.5,
            LineHeight = 1.7,
        };
        _bioLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondary");
        _bioSection = new VerticalStackLayout
        {
            Spacing = 6,
            IsVisible = false,
            Children =
            {
                SectionHeader("نبذة"),
                CreateCard(_bioLabel, new Thickness(14, 12)),
            },
        };
        _body.Children.Add(_bioSection);

        // Skills section.
        _skillsWrap = new FlexLayout { Wrap = FlexWrap.Wrap };
        _skillsEmptyLabel = new Label
        {
            Text = "لم تُضف مهارات بعد — أضف مهاراتك لتحسين دقة الترشيح.",
            FontFamily = "Tajawal",
            FontSize = 12.5,
            LineHeight = 1.5,
        };
        _skillsEmptyLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        _body.Children.Add(new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                SectionHeader("المهارات"),
                CreateCard(new VerticalStackLayout
                {
                    Spacing = 6,
                    Children = { _skillsWrap, _skillsEmptyLabel },
                }, new Thickness(14, 12)),
            },
        });

        // Site facts: the ShownAsFact canon slots the last usable crawl actually filled.
        // Absent entirely when no read exists — never a grid of dashes (R6.9).
        _siteFactsKicker = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 11.5,
            Margin = new Thickness(4, 0, 4, 0),
        };
        _siteFactsKicker.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        _siteFactsWrap = new FlexLayout { Wrap = FlexWrap.Wrap };
        _siteFactsSection = new VerticalStackLayout
        {
            Spacing = 6,
            IsVisible = false,
            Children =
            {
                SectionHeader("من المنصة"),
                _siteFactsKicker,
                CreateCard(_siteFactsWrap, new Thickness(14, 12)),
            },
        };
        _body.Children.Add(_siteFactsSection);

        // Interests section (hidden when empty).
        _interestsWrap = new FlexLayout { Wrap = FlexWrap.Wrap };
        _interestsSection = new VerticalStackLayout
        {
            Spacing = 6,
            IsVisible = false,
            Children =
            {
                SectionHeader("الاهتمامات"),
                CreateCard(_interestsWrap, new Thickness(14, 12)),
            },
        };
        _body.Children.Add(_interestsSection);

        // Missing completeness gaps section (hidden when no gaps).
        _gapsList = new VerticalStackLayout { Spacing = 8 };
        _gapsSection = new VerticalStackLayout
        {
            Spacing = 6,
            IsVisible = false,
            Children =
            {
                SectionHeader("خانات ناقصة"),
                CreateCard(_gapsList, new Thickness(14, 12)),
            },
        };
        _body.Children.Add(_gapsSection);

        // Linked platforms (dynamically read from SourceRegistry).
        _platformsList = new VerticalStackLayout { Spacing = 0 };
        _body.Children.Add(new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                SectionHeader("المنصات المسجلة"),
                CreateCard(_platformsList, new Thickness(0)),
            },
        });
    }

    private void Render()
    {
        if (_viewModel is null)
        {
            ShowUnavailableState();
            return;
        }

        if (_viewModel.IsLoading)
        {
            _scroll.IsVisible = false;
            _stateHost.IsVisible = true;
            _stateHost.Content = ScreenStates.SkeletonBlock(5);
            return;
        }

        _stateHost.IsVisible = false;
        _scroll.IsVisible = true;

        if (_avatarStage is not null)
        {
            _avatarStage.PhotoPath = _viewModel.AvatarPhotoPath;
            _avatarStage.Initials = _viewModel.InitialsText;
            _avatarStage.Ratio = _viewModel.HasCompleteness ? _viewModel.CompletenessRatio : 0d;
            _avatarStage.BadgeText = _viewModel.HasCompleteness ? _viewModel.CompletenessBadgeText : null;
            _avatarStage.HasSession = _viewModel.HasLiveSession;
        }

        if (_displayNameLabel is not null)
        {
            _displayNameLabel.Text = !string.IsNullOrWhiteSpace(_viewModel.DisplayName)
                ? _viewModel.DisplayName
                : _viewModel.IsNewProfile
                    ? "ملفك غير مكتمل"
                    : "ملفك الشخصي";
        }

        if (_subtitleLabel is not null)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(_viewModel.Headline))
            {
                parts.Add(_viewModel.Headline);
            }

            if (!string.IsNullOrWhiteSpace(_viewModel.SourceNameAr))
            {
                parts.Add(_viewModel.SourceNameAr);
            }

            _subtitleLabel.Text = string.Join(" · ", parts);
            _subtitleLabel.IsVisible = parts.Count > 0;
        }

        if (_statusBanner is not null && _statusBannerText is not null)
        {
            _statusBanner.IsVisible = _viewModel.HasStatusMessage;
            _statusBannerText.Text = _viewModel.StatusMessage;
        }

        if (_sessionCard is not null && _sessionHintLabel is not null)
        {
            _sessionCard.IsVisible = _viewModel.HasSessionInfo;
            _sessionHintLabel.Text = _viewModel.SessionLockHintAr;
        }

        if (_syncCard is not null && _syncStatusLabel is not null && _syncErrorLabel is not null)
        {
            _syncStatusLabel.Text = _viewModel.IsSyncing
                ? "جارٍت المزامنة من المنصة…"
                : _viewModel.HasLastSync
                    ? _viewModel.LastSyncText
                    : "لم تتم مزامنة الملف بعد — اضغط «مزامنة الآن».";
            _syncErrorLabel.Text = _viewModel.CrawlErrorText;
            _syncErrorLabel.IsVisible = _viewModel.HasCrawlError && !_viewModel.IsSyncing;
        }

        RenderStatusChip();

        if (_completenessSection is not null && _completenessCaption is not null && _completenessLegend is not null)
        {
            _completenessSection.IsVisible = _viewModel.HasCompleteness;
            _completenessCaption.Text = _viewModel.CompletenessCaptionAr;
            _completenessLegend.Text = _viewModel.CompletenessLegendAr;
        }

        if (_ctaButton is not null)
        {
            _ctaButton.Text = _viewModel.IsNewProfile || _viewModel.HasGaps
                ? "إكمال الملف الشخصي"
                : "تعديل الملف الشخصي";
        }

        RenderFactsStrip();

        if (_bioSection is not null && _bioLabel is not null)
        {
            var hasBio = !string.IsNullOrWhiteSpace(_viewModel.Bio);
            _bioSection.IsVisible = hasBio;
            _bioLabel.Text = _viewModel.Bio;
        }

        RenderTags(_skillsWrap, _skillsEmptyLabel, _viewModel.Skills);
        RenderSiteFacts();
        RenderInterests();
        RenderGaps();
        RenderPlatforms();
    }

    private void RenderSiteFacts()
    {
        if (_viewModel is null || _siteFactsSection is null || _siteFactsWrap is null || _siteFactsKicker is null)
        {
            return;
        }

        _siteFactsSection.IsVisible = _viewModel.HasSiteFacts;
        if (!_viewModel.HasSiteFacts)
        {
            return;
        }

        _siteFactsKicker.Text = _viewModel.SiteFactsKickerAr;
        _siteFactsWrap.Children.Clear();
        foreach (var fact in _viewModel.SiteFacts)
        {
            var valueLabel = new Label
            {
                Text = fact.Value.Value,
                FontFamily = "TajawalBlack",
                FontSize = 14,
            };
            valueLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

            var captionLabel = new Label
            {
                Text = fact.LabelAr.Value,
                FontFamily = "Tajawal",
                FontSize = 10.5,
                LineBreakMode = LineBreakMode.TailTruncation,
            };
            captionLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

            var card = new Border
            {
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(12, 9),
                MinimumWidthRequest = 96,
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 12 },
                Content = new VerticalStackLayout
                {
                    Spacing = 2,
                    Children = { valueLabel, captionLabel },
                },
            };
            card.SetDynamicResource(BackgroundColorProperty, "SurfaceElevated");
            card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
            _siteFactsWrap.Children.Add(card);
        }
    }

    private void RenderStatusChip()
    {
        if (_viewModel is null || _statusDot is null || _statusTextLabel is null || _statusChip is null)
        {
            return;
        }

        string bgToken;
        string dotToken;
        string textToken;
        string text;

        if (_viewModel.HasSessionInfo)
        {
            text = _viewModel.SessionStateAr;
            if (_viewModel.HasLiveSession)
            {
                bgToken = "PositiveSoft";
                dotToken = "Positive";
                textToken = "Positive";
            }
            else
            {
                bgToken = "WarningSoft";
                dotToken = "Warning";
                textToken = "Warning";
            }
        }
        else
        {
            var availCell = _viewModel.Cells.FirstOrDefault(static c => string.Equals(c.Key, ProfileEntryViewModel.AvailabilityKey, StringComparison.Ordinal));
            if (availCell is { HasValue: true })
            {
                text = $"التوفر: {availCell.Value}";
                bgToken = "BrandSoft";
                dotToken = "Brand";
                textToken = "BrandInk";
            }
            else
            {
                text = _viewModel.IsNewProfile ? "بانتظار الإعداد" : "ملف محلي";
                bgToken = "SurfaceElevated";
                dotToken = "TextMuted";
                textToken = "TextSecondary";
            }
        }

        _statusChip.SetDynamicResource(BackgroundColorProperty, bgToken);
        _statusDot.SetFillToken(dotToken);
        _statusTextLabel.SetDynamicResource(Label.TextColorProperty, textToken);
        _statusTextLabel.Text = text;
    }

    private void RenderFactsStrip()
    {
        if (_viewModel is null || _factsStrip is null)
        {
            return;
        }

        _factsStrip.Children.Clear();
        var col = 0;
        foreach (var cell in _viewModel.Cells.Take(3))
        {
            var valueLabel = new Label
            {
                Text = cell.DisplayValue,
                FontFamily = "TajawalBlack",
                FontSize = 15,
                HorizontalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.TailTruncation,
            };
            valueLabel.SetDynamicResource(Label.TextColorProperty, cell.HasValue ? "TextPrimary" : "TextMuted");

            var captionLabel = new Label
            {
                Text = cell.LabelAr,
                FontFamily = "TajawalBold",
                FontSize = 11,
                HorizontalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.TailTruncation,
            };
            captionLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

            var subText = string.Join(" · ", new[] { cell.SubAr, cell.SourceHintAr }
                .Where(s => !string.IsNullOrWhiteSpace(s)));
            Label? subLabel = null;
            if (subText.Length > 0)
            {
                subLabel = new Label
                {
                    Text = subText,
                    FontFamily = "Tajawal",
                    FontSize = 9.5,
                    HorizontalTextAlignment = TextAlignment.Center,
                    LineBreakMode = LineBreakMode.TailTruncation,
                };
                subLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");
            }

            var stack = new VerticalStackLayout
            {
                Spacing = 2,
                Children = { valueLabel, captionLabel },
            };
            if (subLabel is not null)
            {
                stack.Children.Add(subLabel);
            }

            var card = new Border
            {
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 14 },
                Padding = new Thickness(8, 12),
                Content = stack,
            };
            card.SetDynamicResource(BackgroundColorProperty, "SurfaceCard");
            card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");

            Grid.SetColumn(card, col++);
            _factsStrip.Children.Add(card);
        }
    }

    private static void RenderTags(FlexLayout? host, Label? emptyLabel, IReadOnlyList<ProfileTagItem> tags)
    {
        if (host is null)
        {
            return;
        }

        host.Children.Clear();
        foreach (var tag in tags)
        {
            host.Children.Add(BuildSkillChip(tag.Name));
        }

        if (emptyLabel is not null)
        {
            emptyLabel.IsVisible = tags.Count == 0;
        }
    }

    private void RenderInterests()
    {
        if (_viewModel is null || _interestsSection is null || _interestsWrap is null)
        {
            return;
        }

        _interestsSection.IsVisible = _viewModel.HasInterests;
        RenderTags(_interestsWrap, null, _viewModel.Interests);
    }

    private void RenderGaps()
    {
        if (_viewModel is null || _gapsSection is null || _gapsList is null)
        {
            return;
        }

        _gapsList.Children.Clear();
        var hasAny = _viewModel.HasMissingToEnter || _viewModel.HasMissingFromPublicRead || _viewModel.HasMissingNeedsSession;
        _gapsSection.IsVisible = hasAny;
        if (!hasAny)
        {
            return;
        }

        AddGapGroup("يمكنك إكمالها الآن", _viewModel.MissingToEnter, "Brand",
            onTap: () => _ = NavigateToAsync("ProfileEditPage"));
        AddGapGroup("تُقرأ من الصفحة العامة", _viewModel.MissingFromPublicRead, "TextMuted");
        AddGapGroup("تحتاج جلسة فعّالة", _viewModel.MissingNeedsSession, "Warning",
            onTap: () => _ = OpenSessionCookieAsync());
    }

    private void AddGapGroup(string title, IReadOnlyList<string> items, string dotToken, Action? onTap = null)
    {
        if (_gapsList is null || items.Count == 0)
        {
            return;
        }

        var heading = new Label
        {
            Text = title,
            FontFamily = "TajawalBold",
            FontSize = 12,
        };
        heading.SetDynamicResource(Label.TextColorProperty, "TextSecondary");

        var header = new HorizontalStackLayout
        {
            Spacing = 6,
            Children = { CircleDot.Create(7, dotToken), heading },
        };

        if (onTap is not null)
        {
            header.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(onTap) });
        }

        _gapsList.Children.Add(header);

        var chips = new FlexLayout { Wrap = FlexWrap.Wrap };
        foreach (var item in items)
        {
            var label = new Label
            {
                Text = item,
                FontFamily = "TajawalMedium",
                FontSize = 11.5,
            };
            label.SetDynamicResource(Label.TextColorProperty, "TextSecondary");

            var pill = new Border
            {
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(10, 4),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                Content = label,
            };
            pill.SetDynamicResource(BackgroundColorProperty, "SurfaceElevated");
            pill.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
            chips.Children.Add(pill);
        }

        _gapsList.Children.Add(chips);
    }

    private void RenderPlatforms()
    {
        if (_platformsList is null || _registry is null)
        {
            return;
        }

        _platformsList.Children.Clear();
        var descriptors = _registry.All;
        for (var i = 0; i < descriptors.Count; i++)
        {
            var descriptor = descriptors[i];
            var isEnabled = _enablement?.IsEnabled(descriptor.Id).Value ?? true;
            var isLast = i == descriptors.Count - 1;
            _platformsList.Children.Add(BuildPlatformRow(descriptor, isEnabled, isLast));
        }
    }

    /// <summary>Tapping a platform row morphs the app to that source and reloads the profile for it —
    /// the same switch the rail performs, reachable without leaving the page.</summary>
    private void OnPlatformRowTapped(SourceId source)
    {
        if (_globalStatus is null || _globalStatus.ActiveSource == source)
        {
            return;
        }

        _haptics?.Selection();
        _globalStatus.SetActiveProjection(source);
        _ = LoadSafelyAsync();
    }

    private View BuildPlatformRow(ISourceDescriptor descriptor, bool isEnabled, bool isLast)
    {
        var row = new Grid
        {
            ColumnSpacing = 12,
            Padding = new Thickness(14, 12),
            MinimumHeightRequest = 56,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
        };

        var tile = BuildSourceTile(descriptor);
        var nameLabel = new Label
        {
            Text = descriptor.DisplayNameAr.Value,
            FontFamily = "TajawalBold",
            FontSize = 13.5,
        };
        nameLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var domainLabel = new Label
        {
            Text = descriptor.Domain.ToString(),
            FontFamily = "Tajawal",
            FontSize = 11.5,
            FlowDirection = FlowDirection.LeftToRight,
            HorizontalOptions = LayoutOptions.Start,
        };
        domainLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var infoStack = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { nameLabel, domainLabel },
        };

        var stateLabel = new Label
        {
            Text = isEnabled ? "مفعّلة" : "متوقفة",
            FontFamily = "TajawalBold",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        stateLabel.SetDynamicResource(Label.TextColorProperty, isEnabled ? "Positive" : "TextMuted");

        var statusStack = new HorizontalStackLayout
        {
            Spacing = 6,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                CircleDot.Create(8, isEnabled ? "Positive" : "TextMuted"),
                stateLabel,
            },
        };

        Grid.SetColumn(tile, 0);
        Grid.SetColumn(infoStack, 1);
        Grid.SetColumn(statusStack, 2);
        row.Children.Add(tile);
        row.Children.Add(infoStack);
        row.Children.Add(statusStack);

        if (!isLast)
        {
            var hairline = new BoxView { HeightRequest = 1, VerticalOptions = LayoutOptions.End };
            hairline.SetDynamicResource(BoxView.ColorProperty, "Hairline");
            Grid.SetColumnSpan(hairline, 3);
            row.Children.Add(hairline);
        }

        var rowTap = new TapGestureRecognizer();
        rowTap.Tapped += (_, _) => OnPlatformRowTapped(descriptor.Id);
        row.GestureRecognizers.Add(rowTap);
        SemanticProperties.SetDescription(row, $"الانتقال إلى ملف {descriptor.DisplayNameAr.Value}");

        return row;
    }

    private static Border BuildSourceTile(ISourceDescriptor descriptor)
    {
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        var fillHex = (isDark ? descriptor.Brands.BrandDark : descriptor.Brands.Brand).ToString();
        var onHex = (isDark ? descriptor.Brands.OnBrandDark : descriptor.Brands.OnBrand).ToString();

        var fill = Color.TryParse(fillHex, out var parsedFill) ? parsedFill : Colors.Transparent;
        var onColor = Color.TryParse(onHex, out var parsedOn) ? parsedOn : Colors.White;

        View content = SourceGlyphImage.TryLoad(descriptor) is { } icon
            ? new Image { Source = icon, Aspect = Aspect.AspectFit }
            : new Label
            {
                Text = descriptor.RailGlyph.Value,
                FontFamily = "TajawalExtraBold",
                FontSize = 15,
                TextColor = onColor,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
            };

        return new Border
        {
            WidthRequest = 38,
            HeightRequest = 38,
            StrokeThickness = 0,
            BackgroundColor = fill,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            VerticalOptions = LayoutOptions.Center,
            Content = content,
        };
    }

    private static Border BuildSkillChip(string text)
    {
        var label = new Label
        {
            Text = text,
            FontFamily = "TajawalBold",
            FontSize = 12,
        };
        label.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var chip = new Border
        {
            Margin = new Thickness(0, 0, 7, 7),
            Padding = new Thickness(11, 5),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            Content = label,
        };
        chip.SetDynamicResource(BackgroundColorProperty, "BrandSoft");
        return chip;
    }

    private static Border CreateCard(View content, Thickness padding)
    {
        var card = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = padding,
            Content = content,
        };
        card.SetDynamicResource(BackgroundColorProperty, "SurfaceCard");
        card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        return card;
    }

    private static Label SectionHeader(string text)
    {
        var label = new Label
        {
            Text = text,
            FontFamily = "TajawalExtraBold",
            FontSize = 13,
            Margin = new Thickness(4, 0, 4, 0),
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextSecondary");
        return label;
    }

    private void OnAvatarPickRequested(object? sender, EventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        _haptics?.Selection();
        _ = ShowAvatarSheetAsync();
    }

    /// <summary>The mockup's avatar stage offers photo / initials / none: pick a new photo, or
    /// clear back to initials when a photo exists. A native action sheet keeps it one tap deep.</summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProfilePage.ShowAvatarSheetAsync")]
    private async Task ShowAvatarSheetAsync()
    {
        if (_viewModel is null)
        {
            return;
        }

        try
        {
            var choice = await DisplayActionSheetAsync(
                "صورة الملف",
                null,
                "إلغاء",
                _viewModel.HasAvatarPhoto ? "حذف الصورة" : null,
                "اختيار صورة");
            if (string.Equals(choice, "اختيار صورة", StringComparison.Ordinal) && _viewModel.ChoosePhotoCommand.CanExecute(null))
            {
                await _viewModel.ChoosePhotoCommand.ExecuteAsync(null);
                _chrome?.NotifyAvatarChanged();
                if (_viewModel.HasAvatarPhoto && _toasts is not null)
                {
                    await _toasts.ShowAsync("تم تحديث صورة الملف");
                }
            }
            else if (string.Equals(choice, "حذف الصورة", StringComparison.Ordinal) && _viewModel.ClearPhotoCommand.CanExecute(null))
            {
                _viewModel.ClearPhotoCommand.Execute(null);
                _chrome?.NotifyAvatarChanged();
                ScheduleRender();
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProfilePage.AvatarSheet"), ex);
        }
    }

    /// <summary>Pull-to-refresh and «مزامنة الآن» share one path: force the own-profile crawl for
    /// the visible source, then reload the local profile + scraped facts.</summary>
    private async Task RefreshAllAsync()
    {
        if (_viewModel is null)
        {
            return;
        }

        if (_viewModel.SyncProfileNowCommand.CanExecute(null))
        {
            await _viewModel.SyncProfileNowCommand.ExecuteAsync(null);
        }

        await LoadSafelyAsync();
    }

    private async Task SyncProfileAsync()
    {
        if (_viewModel is null || !_viewModel.SyncProfileNowCommand.CanExecute(null))
        {
            return;
        }

        _haptics?.Selection();
        await _viewModel.SyncProfileNowCommand.ExecuteAsync(null);
        ScheduleRender();
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProfilePage.OpenSessionCookieAsync")]
    private async Task OpenSessionCookieAsync()
    {
        var source = _globalStatus?.ActiveSource ?? _lastLoadedSource;
        if (_sheets is null || source is not { } active)
        {
            return;
        }

        try
        {
            await _sheets.ShowSessionCookieAsync(active);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProfilePage.SessionCookie"), ex);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProfilePage_NavigateToAsync")]
    private static async Task NavigateToAsync(string route)
    {
        try
        {
            await AppRoutes.NavigateAsync(AppRoutePath.From(PlainString.From(route)));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProfilePage.Navigate"), ex);
        }
    }
}
