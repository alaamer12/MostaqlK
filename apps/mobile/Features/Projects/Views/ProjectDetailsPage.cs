using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using Microsoft.Maui.Networking;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Sources;
using MostaqlK.Features.More.Views;
using MostaqlK.Features.Projects.ViewModels;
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

namespace MostaqlK.Features.Projects.Views;

/// <summary>
/// Real project details page backed by <see cref="ProjectDetailsViewModel"/> with zero hardcoded
/// mock records and zero fabricated scores. Uses <see cref="MobileBackBar"/>, dynamic theme/brand
/// resources, verified <see cref="FaGlyph.ArrowUpFromBracket"/> share action, <see cref="SavedProjectsStore"/>
/// bookmarks, <see cref="IToastService"/> feedback, and <see cref="AppActionButton"/> primary CTA.
/// </summary>
[QueryProperty(nameof(SourceIdParam), "sourceId")]
[QueryProperty(nameof(ProjectIdParam), "projectId")]
public sealed class ProjectDetailsPage : ContentPage
{
    private readonly ProjectDetailsViewModel _viewModel;
    private readonly SourceRegistry _registry;
    private readonly IToastService? _toast;
    private readonly IHapticService? _haptics;
    private readonly IConnectivity _connectivity;
    private readonly SavedProjectsStore _saved;
    private readonly SourceFeedStore _feedStore;
    private readonly PipelineStoreBridge? _bridge;

    private readonly MobileBackBar _backBar;
    private readonly FaIcon _topBookmarkIcon;
    private readonly FaIcon _ctaBookmarkIcon;
    private readonly Border _ctaBookmarkButton;
    private readonly AppActionButton _openButton;
    private readonly Grid _ctaBar;
    private readonly ScrollView _scroller;
    private readonly VerticalStackLayout _bodyStack;
    private readonly View _loadingView;
    private readonly Grid _errorHost;
    private readonly Border _offlineBanner;

    private SourceProjectId? _loadedIdentity;
    private SourceProjectId? _currentIdentity;
    private Label? _descLabel;
    private Label? _descToggleLabel;
    [Flags]
    private enum DetailsDirtyFlags
    {
        None = 0,
        Description = 1 << 0,
        Body = 1 << 1,
    }

    private bool _isSubscribed;
    private bool _isOffline;
    private int _renderQueued;
    private int _renderDirtyFlags;
    private readonly List<(AttachmentItemViewModel Item, PropertyChangedEventHandler Handler)> _attachmentHandlers = [];

    /// <summary>Registered route for a project — shared by feed/home row taps and startup navigation.</summary>
    public static AppRoutePath RouteFor(SourceId source, SiteProjectId projectId) =>
        AppRoutePath.From(PlainString.From(
            $"ProjectDetailsPage?sourceId={Uri.EscapeDataString(source.ToString())}&projectId={projectId.Primitive.Value}"));

    public string SourceIdParam { get; set; } = string.Empty;

    public string ProjectIdParam { get; set; } = string.Empty;

    public ProjectDetailsPage()
    {
        var services = IPlatformApplication.Current!.Services;
        _viewModel = services.GetRequiredService<ProjectDetailsViewModel>();
        _registry = services.GetRequiredService<SourceRegistry>();
        _toast = services.GetService<IToastService>();
        _haptics = services.GetService<IHapticService>();
        _connectivity = services.GetService<IConnectivity>() ?? Connectivity.Current;
        _saved = services.GetRequiredService<SavedProjectsStore>();
        _feedStore = services.GetRequiredService<SourceFeedStore>();
        _bridge = services.GetService<PipelineStoreBridge>();

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        // --- Header bar (MobileBackBar + Share + Bookmark) ---
        var shareIcon = new FaIcon
        {
            Icon = FaGlyph.ArrowUpFromBracket,
            FontSize = 15,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        shareIcon.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var copyIcon = new FaIcon
        {
            Icon = FaGlyph.Link,
            FontSize = 15,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        copyIcon.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var copyButton = BuildIconAction(copyIcon, "نسخ رابط المشروع", () => _ = CopyProjectLinkAsync());

        var shareButton = BuildIconAction(shareIcon, "مشاركة المشروع", () => _ = ShareProjectAsync());

        _topBookmarkIcon = new FaIcon
        {
            Icon = FaGlyph.Bookmark,
            Regular = true,
            FontSize = 15,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        _topBookmarkIcon.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var topBookmarkButton = BuildIconAction(_topBookmarkIcon, "حفظ المشروع", ToggleBookmark);

        _backBar = new MobileBackBar
        {
            Title = "تفاصيل المشروع",
            Trailing = new HorizontalStackLayout
            {
                Spacing = 2,
                VerticalOptions = LayoutOptions.Center,
                Children = { copyButton, shareButton, topBookmarkButton },
            },
        };

        // --- Scrollable body ---
        _bodyStack = new VerticalStackLayout
        {
            Spacing = 16,
            Padding = new Thickness(16, 16, 16, 24),
        };
        _scroller = new ScrollView
        {
            Content = _bodyStack,
            IsVisible = false,
        };

        _offlineBanner = BuildOfflineBanner();
        _loadingView = BuildLoadingSkeleton();
        _errorHost = new Grid { IsVisible = false };

        var contentHost = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
            Children = { _offlineBanner, _scroller, _loadingView, _errorHost },
        };
        Grid.SetRow(_offlineBanner, 0);
        Grid.SetRow(_scroller, 1);
        Grid.SetRow(_loadingView, 1);
        Grid.SetRow(_errorHost, 1);

        // --- Sticky bottom CTA bar ---
        _ctaBookmarkIcon = new FaIcon
        {
            Icon = FaGlyph.Bookmark,
            Regular = true,
            FontSize = 16,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        _ctaBookmarkIcon.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        _ctaBookmarkButton = new Border
        {
            WidthRequest = 48,
            HeightRequest = 48,
            MinimumWidthRequest = 48,
            MinimumHeightRequest = 48,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            VerticalOptions = LayoutOptions.Center,
            Content = _ctaBookmarkIcon,
        };
        _ctaBookmarkButton.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        _ctaBookmarkButton.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        _ctaBookmarkButton.Behaviors.Add(new PressableEffect());
        var ctaSaveTap = new TapGestureRecognizer();
        ctaSaveTap.Tapped += (_, _) => ToggleBookmark();
        _ctaBookmarkButton.GestureRecognizers.Add(ctaSaveTap);
        SemanticProperties.SetDescription(_ctaBookmarkButton, "حفظ المشروع");

        _openButton = new AppActionButton
        {
            Text = "فتح المشروع",
            Variant = AppButtonVariant.Primary,
            MinimumHeightRequest = 48,
            HorizontalOptions = LayoutOptions.Fill,
        };
        _openButton.Clicked += (_, _) => _ = OpenOnSourceAsync();

        var ctaContent = new Grid
        {
            Padding = new Thickness(16, 10),
            ColumnSpacing = 10,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            Children = { _ctaBookmarkButton, _openButton },
        };
        Grid.SetColumn(_ctaBookmarkButton, 0);
        Grid.SetColumn(_openButton, 1);

        var ctaLine = new BoxView { HeightRequest = 1 };
        ctaLine.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        _ctaBar = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
            },
            Children = { ctaLine, ctaContent },
        };
        Grid.SetRow(ctaLine, 0);
        Grid.SetRow(ctaContent, 1);
        _ctaBar.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceCard");

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto),
            },
            Children = { _backBar, contentHost, _ctaBar },
        };
        Grid.SetRow(_backBar, 0);
        Grid.SetRow(contentHost, 1);
        Grid.SetRow(_ctaBar, 2);

        Content = root;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Subscribe();
        UpdateConnectivityState();
        SyncBookmarkButtons();
        SyncOfflineBanner();
        _ = HydrateSavedAsync();
    }

    private async Task HydrateSavedAsync()
    {
        await _saved.EnsureHydratedAsync().ConfigureAwait(false);
        MainThread.BeginInvokeOnMainThread(SyncBookmarkButtons);
    }

    protected override void OnDisappearing()
    {
        Unsubscribe();
        base.OnDisappearing();
    }

    protected override void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        if (!TryParseRouteIdentity(out var identity))
        {
            _currentIdentity = null;
            _loadedIdentity = null;
            _viewModel.SetError(PlainString.From("معرّف المشروع غير صالح أو مفقود."));
            SyncStateViews();
            return;
        }

        _currentIdentity = identity;
        SyncBookmarkButtons();
        if (_loadedIdentity == identity && _viewModel.Details is not null)
        {
            SyncStateViews();
            return;
        }

        _loadedIdentity = identity;
        _ = LoadIdentityAsync(identity);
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
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        BrandPalette.PaletteChanged += OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged += OnPaletteOrThemeChanged;
        _connectivity.ConnectivityChanged -= OnConnectivityChanged;
        _connectivity.ConnectivityChanged += OnConnectivityChanged;
        _feedStore.SnapshotUpdated += OnFeedSnapshotUpdated;
        _saved.Changed += OnSavedChanged;
        if (_bridge is not null)
        {
            _bridge.ProjectEnriched += OnProjectEnriched;
        }
    }

    private void Unsubscribe()
    {
        if (!_isSubscribed)
        {
            return;
        }

        _isSubscribed = false;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
        _connectivity.ConnectivityChanged -= OnConnectivityChanged;
        _feedStore.SnapshotUpdated -= OnFeedSnapshotUpdated;
        _saved.Changed -= OnSavedChanged;
        if (_bridge is not null)
        {
            _bridge.ProjectEnriched -= OnProjectEnriched;
        }

        DetachAttachmentHandlers();
    }

    private void DetachAttachmentHandlers()
    {
        foreach (var (item, handler) in _attachmentHandlers)
        {
            item.PropertyChanged -= handler;
        }

        _attachmentHandlers.Clear();
    }

    private bool TryParseRouteIdentity(out SourceProjectId identity)
    {
        identity = default;
        var source = SourceId.LegacyDefaultSource;
        if (!string.IsNullOrWhiteSpace(SourceIdParam))
        {
            var decoded = Uri.UnescapeDataString(SourceIdParam.Trim());
            if (!SourceId.TryFrom(PlainString.From(decoded), out source))
            {
                return false;
            }
        }

        if (!long.TryParse(ProjectIdParam?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rawId)
            || rawId <= 0
            || !SiteProjectId.TryFrom(PlainLong.From(rawId), out var projectId))
        {
            return false;
        }

        identity = new SourceProjectId(source, projectId);
        return true;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectDetailsPage_LoadIdentityAsync")]
    private async Task LoadIdentityAsync(SourceProjectId identity)
    {
        try
        {
            SyncStateViews();
            await _viewModel.LoadAsync(identity);

            // Mark-read on open: optimistic store overlay + deferred DB write (same path the
            // feed row tap uses). Covers both unread feed rows and rows outside the top-100 slice.
            if (_viewModel.ShouldMarkReadOnOpen)
            {
                _ = _viewModel.MarkAsReadAsync();
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetailsPage.Load"), ex);
            _viewModel.SetError(PlainString.From("تعذر تحميل تفاصيل المشروع."));
        }
        finally
        {
            MainThread.BeginInvokeOnMainThread(SyncStateViews);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        var flag = DetailsDirtyFlags.None;
        if (string.Equals(e.PropertyName, nameof(ProjectDetailsViewModel.IsDescriptionExpanded), StringComparison.Ordinal))
        {
            flag = DetailsDirtyFlags.Description;
        }
        else if (e.PropertyName is nameof(ProjectDetailsViewModel.Details)
            or nameof(ProjectDetailsViewModel.IsLoading)
            or nameof(ProjectDetailsViewModel.HasError)
            or nameof(ProjectDetailsViewModel.ShowDetails)
            or nameof(ProjectDetailsViewModel.HasSkills)
            or nameof(ProjectDetailsViewModel.HasAttachments)
            or nameof(ProjectDetailsViewModel.HasBidders)
            or nameof(ProjectDetailsViewModel.DecisionFacts)
            or nameof(ProjectDetailsViewModel.SchemaSections)
            or nameof(ProjectDetailsViewModel.OwnerStats)
            or nameof(ProjectDetailsViewModel.HasOwnerRecentProjects)
            or nameof(ProjectDetailsViewModel.IsLoadedUnread))
        {
            flag = DetailsDirtyFlags.Body;
        }

        if (flag == DetailsDirtyFlags.None)
        {
            return;
        }

        // Coalesce the LoadAsync property storm (Details → Skills → Attachments → Bidders →
        // MetaSections → …) into ONE body rebuild per UI frame instead of 8–10 full rebuilds.
        Interlocked.Or(ref _renderDirtyFlags, (int)flag);
        if (Interlocked.Exchange(ref _renderQueued, 1) != 0)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(FlushPendingRender);
    }

    private void FlushPendingRender()
    {
        Interlocked.Exchange(ref _renderQueued, 0);
        if (!_isSubscribed)
        {
            Interlocked.Exchange(ref _renderDirtyFlags, 0);
            return;
        }

        var flags = (DetailsDirtyFlags)Interlocked.Exchange(ref _renderDirtyFlags, 0);
        if ((flags & DetailsDirtyFlags.Body) != 0)
        {
            SyncStateViews();
        }
        else if ((flags & DetailsDirtyFlags.Description) != 0)
        {
            SyncDescriptionClamp();
        }
    }

    /// <summary>
    /// Live reload: when the feed store publishes a snapshot whose row for the open project just
    /// flipped to <see cref="EnrichmentStatus.Enriched"/>, re-run the details load so the page
    /// refines in place (Provisional shell → Confirmed) without a manual refresh.
    /// </summary>
    private void OnFeedSnapshotUpdated(FeedSnapshot snapshot)
    {
        if (_viewModel.Details is not { } details
            || details.EnrichmentStatus == EnrichmentStatus.Enriched
            || snapshot.Source != details.Source)
        {
            return;
        }

        var enriched = snapshot.Items.Any(i =>
            i.ProjectId == details.ProjectId && i.Summary?.EnrichmentStatus == EnrichmentStatus.Enriched);
        if (!enriched)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_currentIdentity is { } identity)
            {
                _ = LoadIdentityAsync(identity);
            }
        });
    }

    /// <summary>
    /// Live enrichment beyond the feed slice (reactive plan R3.1): the bridge names the exact
    /// <see cref="SourceProjectId"/> a worker finished — including projects older than the
    /// top-100 recent window opened from Saved/Search — so the open page reloads into full
    /// details the moment enrichment lands, with no pull-to-refresh.
    /// </summary>
    private void OnProjectEnriched(SourceProjectId enrichedId)
    {
        if (_currentIdentity != enrichedId)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_currentIdentity == enrichedId)
            {
                _ = LoadIdentityAsync(enrichedId);
            }
        });
    }

    /// <summary>Bookmark flips from any surface repaint this page's header + CTA icons live.</summary>
    private void OnSavedChanged() =>
        MainThread.BeginInvokeOnMainThread(SyncBookmarkButtons);

    private void OnPaletteOrThemeChanged()
    {
        MainThread.BeginInvokeOnMainThread(SyncBookmarkButtons);
    }

    private void OnConnectivityChanged(object? sender, ConnectivityChangedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            UpdateConnectivityState();
            SyncOfflineBanner();
            if (_viewModel.HasError && _viewModel.Details is null)
            {
                SyncStateViews();
            }
        });
    }

    private void UpdateConnectivityState() =>
        _isOffline = _connectivity.NetworkAccess is NetworkAccess.None or NetworkAccess.Unknown;

    private void SyncOfflineBanner() =>
        _offlineBanner.IsVisible = _isOffline && _viewModel.Details is not null;

    private void SyncStateViews()
    {
        if (!string.IsNullOrWhiteSpace(_viewModel.SourceNameAr))
        {
            _backBar.Title = _viewModel.SourceNameAr;
        }

        _openButton.Text = string.IsNullOrWhiteSpace(_viewModel.SourceNameAr)
            ? "فتح المشروع"
            : _viewModel.OpenOnSourceLabel;

        var showLoading = _viewModel.IsLoading && _viewModel.Details is null;
        var showError = _viewModel.HasError && _viewModel.Details is null;
        var showDetails = _viewModel.Details is not null && !showLoading;

        _loadingView.IsVisible = showLoading;
        _errorHost.IsVisible = showError;
        _scroller.IsVisible = showDetails;
        _ctaBar.IsVisible = showDetails;
        SyncOfflineBanner();

        if (showError)
        {
            _errorHost.Children.Clear();
            _errorHost.Children.Add(_isOffline
                ? ScreenStates.Offline(onRetry: RetryLoad)
                : ScreenStates.Error(
                    "تعذر تحميل المشروع",
                    string.IsNullOrWhiteSpace(_viewModel.ErrorMessage)
                        ? "لم يتم العثور على تفاصيل هذا المشروع."
                        : _viewModel.ErrorMessage,
                    "إعادة المحاولة",
                    RetryLoad));
            return;
        }

        if (showDetails && _viewModel.Details is { } details)
        {
            RenderDetails(details);
        }
    }

    private void RetryLoad()
    {
        _haptics?.Selection();
        if (_currentIdentity is { } identity)
        {
            _ = LoadIdentityAsync(identity);
        }
    }

    private void RenderDetails(ProjectDetails details)
    {
        DetachAttachmentHandlers();
        _bodyStack.Children.Clear();
        _descLabel = null;
        _descToggleLabel = null;

        _bodyStack.Children.Add(BuildHero(details));

        if (_viewModel.ShowRetryAffordance)
        {
            _bodyStack.Children.Add(BuildEnrichmentFailedBanner());
        }

        if (_viewModel.HasDecisionFacts)
        {
            _bodyStack.Children.Add(BuildDecisionStrip());
        }

        if (_viewModel.HasDescription)
        {
            _bodyStack.Children.Add(BuildDescriptionSection(details));
        }

        if (_viewModel.HasSkills)
        {
            _bodyStack.Children.Add(BuildSkillsSection());
        }

        if (_viewModel.ShowOwnerCard)
        {
            _bodyStack.Children.Add(BuildOwnerCard());
        }

        if (_viewModel.HasSchemaSections)
        {
            foreach (var section in _viewModel.SchemaSections)
            {
                _bodyStack.Children.Add(BuildSchemaSectionCard(section));
            }
        }

        if (_viewModel.HasAttachments)
        {
            _bodyStack.Children.Add(BuildAttachmentsSection());
        }

        if (_viewModel.HasBidders)
        {
            _bodyStack.Children.Add(BuildBiddersSection());
        }
    }

    private View BuildHero(ProjectDetails details)
    {
        _registry.TryGet(details.Source, out var descriptor);

        var sourceTile = new MarkBadge
        {
            WidthRequest = 26,
            HeightRequest = 26,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            Logo = descriptor is not null ? SourceGlyphImage.TryLoad(descriptor) : null,
            Glyph = descriptor?.RailGlyph.Value ?? "•",
            GlyphFontSize = 12,
            LogoPadding = new Thickness(4),
        };
        if (descriptor is not null)
        {
            sourceTile.SetDynamicResource(VisualElement.BackgroundColorProperty, "Brand");
            sourceTile.GlyphColorResourceKey = "OnBrand";
        }
        else
        {
            sourceTile.BackgroundColor = Colors.Transparent;
        }

        var sourceName = new Label
        {
            Text = descriptor?.DisplayNameAr.Value ?? details.Source.ToString(),
            FontFamily = "TajawalExtraBold",
            FontSize = 12,
            VerticalOptions = LayoutOptions.Center,
        };
        sourceName.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var enrichmentBadge = BuildEnrichmentBadge();

        // "· اكتُشف {date}" caption under the title line — empty string hides it.
        var discovered = new Label
        {
            Text = string.IsNullOrEmpty(_viewModel.DiscoveredAtText)
                ? string.Empty
                : $"· اكتُشف {_viewModel.DiscoveredAtText}",
            FontFamily = "Tajawal",
            FontSize = 11.5,
            IsVisible = !string.IsNullOrEmpty(_viewModel.DiscoveredAtText),
        };
        discovered.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var sourceLine = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 8,
            Children = { sourceTile, sourceName, enrichmentBadge },
        };
        Grid.SetColumn(sourceName, 1);
        Grid.SetColumn(enrichmentBadge, 3);

        var title = new Label
        {
            Text = details.Title.ToString(),
            FontFamily = "TajawalBlack",
            FontSize = 20,
            LineHeight = 1.45,
        };
        title.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var clientIcon = new FaIcon
        {
            Icon = FaGlyph.User,
            Regular = true,
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
        };
        clientIcon.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var clientSummary = _viewModel.HasOwnerSub
            ? $"{_viewModel.OwnerName} · {_viewModel.OwnerSubLine}"
            : _viewModel.OwnerName;
        var clientText = new Label
        {
            Text = clientSummary,
            FontFamily = "TajawalMedium",
            FontSize = 12.5,
            VerticalOptions = LayoutOptions.Center,
        };
        clientText.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var hero = new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                sourceLine,
                title,
                discovered,
                new HorizontalStackLayout
                {
                    Spacing = 6,
                    Children = { clientIcon, clientText },
                },
            },
        };

        // NOTE: no ProjectStatus chip here — the status already renders as an accent fact in the
        // decision strip; a second chip duplicated it.
        return hero;
    }

    /// <summary>Enrichment badge driven by the shared VM's badge contract (text + icon + tones).</summary>
    private Border BuildEnrichmentBadge()
    {
        var label = new Label
        {
            Text = _viewModel.EnrichmentBadgeText,
            FontFamily = "TajawalBold",
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var badge = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(10, 4),
            VerticalOptions = LayoutOptions.Center,
            Content = new HorizontalStackLayout
            {
                Spacing = 5,
                Children =
                {
                    new AppIcon
                    {
                        Icon = _viewModel.EnrichmentBadgeIcon,
                        FontSize = 11,
                        VerticalOptions = LayoutOptions.Center,
                    },
                    label,
                },
            },
        };
        badge.BackgroundColor = Color.FromArgb(_viewModel.EnrichmentBadgeBackground);
        label.TextColor = Color.FromArgb(_viewModel.EnrichmentBadgeForeground);
        return badge;
    }

    private View BuildEnrichmentFailedBanner()
    {
        var icon = new FaIcon
        {
            Icon = FaGlyph.TriangleExclamation,
            FontSize = 14,
            VerticalOptions = LayoutOptions.Center,
        };
        icon.SetDynamicResource(Label.TextColorProperty, "Warning");

        var msg = new Label
        {
            Text = "تعذّر إثراء التفاصيل — بعض الحقول غير متاحة.",
            FontFamily = "Tajawal",
            FontSize = 12,
            LineHeight = 1.5,
            VerticalOptions = LayoutOptions.Center,
        };
        msg.SetDynamicResource(Label.TextColorProperty, "TextSecondaryStrong");

        var retryLabel = new Label
        {
            Text = "إعادة المحاولة",
            FontFamily = "TajawalExtraBold",
            FontSize = 12,
            VerticalOptions = LayoutOptions.Center,
            TextDecorations = TextDecorations.Underline,
        };
        retryLabel.SetDynamicResource(Label.TextColorProperty, "Warning");

        var retryTap = new TapGestureRecognizer();
        retryTap.Tapped += (_, _) => _ = RetryEnrichmentAsync();
        retryLabel.GestureRecognizers.Add(retryTap);

        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 8,
            Children = { icon, msg, retryLabel },
        };
        Grid.SetColumn(msg, 1);
        Grid.SetColumn(retryLabel, 2);

        var banner = new Border
        {
            Padding = new Thickness(14, 12),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            Content = row,
        };
        banner.SetDynamicResource(VisualElement.BackgroundColorProperty, "WarningSoft");
        return banner;
    }

    private View BuildDecisionStrip()
    {
        var strip = new HorizontalStackLayout { Spacing = 8 };
        foreach (var fact in _viewModel.DecisionFacts)
        {
            var label = new Label
            {
                Text = fact.LabelAr,
                FontFamily = "TajawalBold",
                FontSize = 10.5,
            };
            label.SetDynamicResource(Label.TextColorProperty, "TextMuted");

            var value = new Label
            {
                Text = fact.Value,
                FontFamily = "TajawalBlack",
                FontSize = 13.5,
                FlowDirection = fact.IsMoney ? FlowDirection.LeftToRight : FlowDirection.RightToLeft,
            };
            value.SetDynamicResource(Label.TextColorProperty, fact.IsMoney ? "Positive" : "TextPrimary");

            var card = new Border
            {
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 14 },
                Padding = new Thickness(12, 10),
                MinimumWidthRequest = 84,
                Content = new VerticalStackLayout
                {
                    Spacing = 2,
                    Children = { label, value },
                },
            };
            card.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
            card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
            strip.Children.Add(card);
        }

        return new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = strip,
        };
    }

    private View BuildDescriptionSection(ProjectDetails details)
    {
        var section = new VerticalStackLayout { Spacing = 8 };
        section.Children.Add(BuildSectionHeader("وصف المشروع"));

        _descLabel = new Label
        {
            Text = details.Description.Value,
            FontFamily = "Tajawal",
            FontSize = 13.5,
            LineHeight = 1.85,
        };
        _descLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondary");

        var card = new VerticalStackLayout { Spacing = 4, Children = { _descLabel } };
        if (_viewModel.ShowDescriptionToggle)
        {
            _descToggleLabel = new Label
            {
                FontFamily = "TajawalExtraBold",
                FontSize = 12.5,
                MinimumHeightRequest = 44,
                VerticalTextAlignment = TextAlignment.Center,
            };
            _descToggleLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");

            var toggleTap = new TapGestureRecognizer();
            toggleTap.Tapped += (_, _) => _viewModel.IsDescriptionExpanded = !_viewModel.IsDescriptionExpanded;
            _descToggleLabel.GestureRecognizers.Add(toggleTap);
            card.Children.Add(_descToggleLabel);
        }

        SyncDescriptionClamp();

        var container = BuildCard(card);
        section.Children.Add(container);
        return section;
    }

    private void SyncDescriptionClamp()
    {
        if (_descLabel is null)
        {
            return;
        }

        var expanded = _viewModel.IsDescriptionExpanded;
        // Clamp budget comes from the VM (2 lines collapsed) so the "عرض المزيد" heuristic and
        // the rendered clamp can never disagree again.
        _descLabel.MaxLines = expanded ? int.MaxValue : _viewModel.DescriptionMaxLines;
        _descLabel.LineBreakMode = _viewModel.DescriptionLineBreakMode;
        if (_descToggleLabel is not null)
        {
            _descToggleLabel.Text = expanded ? "عرض أقل" : "عرض المزيد";
        }
    }

    private View BuildSkillsSection()
    {
        var chips = new FlexLayout { Wrap = FlexWrap.Wrap };
        foreach (var skill in _viewModel.Skills)
        {
            var label = new Label
            {
                Text = skill.Name.ToString(),
                FontFamily = "TajawalBold",
                FontSize = 11.5,
            };
            label.SetDynamicResource(Label.TextColorProperty, "BrandInk");

            var chip = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                Padding = new Thickness(10, 5),
                Margin = new Thickness(0, 0, 7, 7),
                Content = label,
            };
            chip.SetDynamicResource(VisualElement.BackgroundColorProperty, "BrandSoft");
            chips.Children.Add(chip);
        }

        return new VerticalStackLayout
        {
            Spacing = 8,
            Children = { BuildSectionHeader("المهارات المطلوبة"), chips },
        };
    }

    private View BuildOwnerCard()
    {
        var initials = new Label
        {
            Text = string.IsNullOrWhiteSpace(_viewModel.OwnerInitials) ? "؟" : _viewModel.OwnerInitials,
            FontFamily = "TajawalBlack",
            FontSize = 15,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
        };
        initials.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        // Avatar: real profile image when the source carried a valid http/https URL, initials badge otherwise.
        View avatarContent = initials;
        if (!string.IsNullOrWhiteSpace(_viewModel.OwnerAvatarUrl)
            && Uri.TryCreate(_viewModel.OwnerAvatarUrl, UriKind.Absolute, out var avatarUri)
            && (avatarUri.Scheme == Uri.UriSchemeHttp || avatarUri.Scheme == Uri.UriSchemeHttps))
        {
            avatarContent = new Image
            {
                Source = ImageSource.FromUri(avatarUri),
                Aspect = Aspect.AspectFill,
            };
        }

        var avatar = new Border
        {
            WidthRequest = 46,
            HeightRequest = 46,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 23 },
            VerticalOptions = LayoutOptions.Start,
            Content = avatarContent,
        };
        avatar.SetDynamicResource(VisualElement.BackgroundColorProperty, "BrandSoft");
        avatar.SetDynamicResource(Border.StrokeProperty, "BrandBrush");

        var name = new Label
        {
            Text = _viewModel.OwnerName,
            FontFamily = "TajawalExtraBold",
            FontSize = 14,
        };
        name.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var identityStack = new VerticalStackLayout { Spacing = 2, Children = { name } };
        if (_viewModel.HasOwnerSub)
        {
            var sub = new Label
            {
                Text = _viewModel.OwnerSubLine,
                FontFamily = "Tajawal",
                FontSize = 11.5,
            };
            sub.SetDynamicResource(Label.TextColorProperty, "TextMuted");
            identityStack.Children.Add(sub);
        }

        if (_viewModel.HasClientMeta)
        {
            var meta = new Label
            {
                Text = _viewModel.ClientMeta,
                FontFamily = "Tajawal",
                FontSize = 11.5,
            };
            meta.SetDynamicResource(Label.TextColorProperty, "TextMuted");
            identityStack.Children.Add(meta);
        }

        // Rating + completed-projects chips beside the identity when the site carries them.
        var factChips = new HorizontalStackLayout { Spacing = 6 };
        if (_viewModel.HasOwnerRating)
        {
            factChips.Children.Add(BuildOwnerFactChip($"★ {_viewModel.OwnerRatingText}"));
        }

        if (_viewModel.HasOwnerCompletedProjects)
        {
            factChips.Children.Add(BuildOwnerFactChip($"{_viewModel.OwnerCompletedProjectsText} مشروع مكتمل"));
        }

        if (factChips.Children.Count > 0)
        {
            identityStack.Children.Add(factChips);
        }

        var headerRow = new HorizontalStackLayout
        {
            Spacing = 12,
            Children = { avatar, identityStack },
        };

        var cardStack = new VerticalStackLayout { Spacing = 10, Children = { headerRow } };

        if (_viewModel.HasOwnerStats)
        {
            var line = new BoxView { HeightRequest = 1 };
            line.SetDynamicResource(BoxView.ColorProperty, "Hairline");
            cardStack.Children.Add(line);

            var statsGrid = new Grid { ColumnSpacing = 8 };
            var count = _viewModel.OwnerStats.Count;
            for (var i = 0; i < count; i++)
            {
                var stat = _viewModel.OwnerStats[i];
                statsGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

                var value = new Label
                {
                    Text = stat.Value,
                    FontFamily = "TajawalBlack",
                    FontSize = 13,
                    HorizontalTextAlignment = TextAlignment.Center,
                    FlowDirection = stat.IsMoney ? FlowDirection.LeftToRight : FlowDirection.RightToLeft,
                };
                value.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

                var caption = new Label
                {
                    Text = stat.LabelAr,
                    FontFamily = "TajawalBold",
                    FontSize = 10,
                    HorizontalTextAlignment = TextAlignment.Center,
                };
                caption.SetDynamicResource(Label.TextColorProperty, "TextMuted");

                var cell = new VerticalStackLayout
                {
                    Spacing = 2,
                    HorizontalOptions = LayoutOptions.Center,
                    Children = { value, caption },
                };
                Grid.SetColumn(cell, i);
                statsGrid.Children.Add(cell);
            }

            cardStack.Children.Add(statsGrid);
        }

        if (_viewModel.HasOwnerProfileUrl)
        {
            var line = new BoxView { HeightRequest = 1 };
            line.SetDynamicResource(BoxView.ColorProperty, "Hairline");
            cardStack.Children.Add(line);

            var profileLabel = new Label
            {
                Text = "عرض ملف العميل",
                FontFamily = "TajawalExtraBold",
                FontSize = 12.5,
                HorizontalOptions = LayoutOptions.Center,
            };
            profileLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");

            var profileTap = new TapGestureRecognizer();
            profileTap.Tapped += (_, _) => _ = OpenOwnerProfileAsync();
            profileLabel.GestureRecognizers.Add(profileTap);
            SemanticProperties.SetDescription(profileLabel, "عرض ملف العميل");
            cardStack.Children.Add(profileLabel);
        }

        if (_viewModel.HasOwnerRecentProjects)
        {
            var line = new BoxView { HeightRequest = 1 };
            line.SetDynamicResource(BoxView.ColorProperty, "Hairline");
            cardStack.Children.Add(line);

            var recentHeader = new Label
            {
                Text = "مشاريع أخرى لهذا العميل",
                FontFamily = "TajawalExtraBold",
                FontSize = 12,
            };
            recentHeader.SetDynamicResource(Label.TextColorProperty, "TextSecondaryStrong");
            cardStack.Children.Add(recentHeader);

            foreach (var summary in _viewModel.OwnerRecentProjects)
            {
                cardStack.Children.Add(BuildOwnerRecentRow(summary));
            }
        }

        return new VerticalStackLayout
        {
            Spacing = 8,
            Children = { BuildSectionHeader("صاحب المشروع"), BuildCard(cardStack) },
        };
    }

    private static Border BuildOwnerFactChip(string text)
    {
        var label = new Label
        {
            Text = text,
            FontFamily = "TajawalBold",
            FontSize = 10.5,
            VerticalOptions = LayoutOptions.Center,
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextSecondaryStrong");

        var chip = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(8, 3),
            Content = label,
        };
        chip.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        chip.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        return chip;
    }

    private View BuildOwnerRecentRow(ProjectSummary summary)
    {
        var title = new Label
        {
            Text = summary.Title.ToString(),
            FontFamily = "TajawalBold",
            FontSize = 12.5,
            MaxLines = 2,
            LineBreakMode = LineBreakMode.TailTruncation,
        };
        title.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var row = new PressableRow
        {
            IsCard = false,
            Padding = new Thickness(0, 8),
            MinimumHeightRequest = 44,
            Command = new Command(() => _ = OpenOwnerRecentAsync(summary)),
            Content = title,
        };
        return row;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectDetailsPage.OpenOwnerRecentAsync")]
    private async Task OpenOwnerRecentAsync(ProjectSummary summary)
    {
        try
        {
            _haptics?.Selection();
            await Shell.Current.GoToAsync(AppRoutes.ProjectDetails(summary.Source, summary.ProjectId));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetailsPage.OpenOwnerRecent"), ex);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectDetailsPage.OpenOwnerProfileAsync")]
    private async Task OpenOwnerProfileAsync()
    {
        if (_viewModel.OwnerProfileUrl is not { } url || string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        try
        {
            await Launcher.Default.OpenAsync(url);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetailsPage.OpenOwnerProfile"), ex);
            if (_toast is not null)
            {
                await _toast.ShowAsync("تعذر فتح ملف العميل");
            }
        }
    }

    private static View BuildSchemaSectionCard(DetailSectionGroupBinding section)
    {
        var list = new VerticalStackLayout { Spacing = 0 };
        for (var i = 0; i < section.Rows.Count; i++)
        {
            var rowData = section.Rows[i];
            if (i > 0)
            {
                var line = new BoxView { HeightRequest = 1 };
                line.SetDynamicResource(BoxView.ColorProperty, "Hairline");
                list.Children.Add(line);
            }

            var label = new Label
            {
                Text = rowData.LabelAr,
                FontFamily = "TajawalBold",
                FontSize = 12,
                VerticalOptions = LayoutOptions.Center,
            };
            label.SetDynamicResource(Label.TextColorProperty, "TextMuted");

            var value = new Label
            {
                Text = rowData.Value,
                FontFamily = "TajawalBold",
                FontSize = 13,
                HorizontalTextAlignment = TextAlignment.End,
                VerticalOptions = LayoutOptions.Center,
                FlowDirection = rowData.IsMoney ? FlowDirection.LeftToRight : FlowDirection.RightToLeft,
            };
            value.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

            var row = new Grid
            {
                Padding = new Thickness(0, 10),
                ColumnSpacing = 12,
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Star),
                },
                Children = { label, value },
            };
            Grid.SetColumn(value, 1);
            list.Children.Add(row);
        }

        return new VerticalStackLayout
        {
            Spacing = 8,
            Children = { BuildSectionHeader(section.HeaderAr), BuildCard(list) },
        };
    }

    private View BuildAttachmentsSection()
    {
        var list = new VerticalStackLayout { Spacing = 0 };
        for (var i = 0; i < _viewModel.Attachments.Count; i++)
        {
            var item = _viewModel.Attachments[i];
            if (i > 0)
            {
                var line = new BoxView { HeightRequest = 1 };
                line.SetDynamicResource(BoxView.ColorProperty, "Hairline");
                list.Children.Add(line);
            }

            // Auth-gated attachments get a lock glyph instead of the paperclip.
            var icon = new FaIcon
            {
                Icon = item.Asset.RequiresAuth.Value ? FaGlyph.Lock : FaGlyph.Paperclip,
                FontSize = 13,
                VerticalOptions = LayoutOptions.Center,
            };
            icon.SetDynamicResource(Label.TextColorProperty, "BrandInk");

            var name = new Label
            {
                Text = item.FileName,
                FontFamily = "TajawalBold",
                FontSize = 13,
                LineBreakMode = LineBreakMode.TailTruncation,
                VerticalOptions = LayoutOptions.Center,
            };
            name.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

            var badges = new HorizontalStackLayout { Spacing = 6 };
            if (item.IsDownloaded)
            {
                badges.Children.Add(BuildAttachmentBadge("تم التنزيل", FaGlyph.Check));
            }

            var size = new Label
            {
                Text = item.SizeText ?? string.Empty,
                FontFamily = "Tajawal",
                FontSize = 11.5,
                VerticalOptions = LayoutOptions.Center,
            };
            size.SetDynamicResource(Label.TextColorProperty, "TextMuted");

            var trailing = new HorizontalStackLayout { Spacing = 6, Children = { badges, size } };
            var headerGrid = new Grid
            {
                ColumnSpacing = 10,
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                },
                Children = { icon, name, trailing },
            };
            Grid.SetColumn(name, 1);
            Grid.SetColumn(trailing, 2);

            // Live status + action row: rebuilt whenever the item VM raises PropertyChanged
            // (resolve progress, download completion, reveal availability).
            var actionsBox = new VerticalStackLayout { Spacing = 6 };
            PropertyChangedEventHandler handler = (_, e) =>
                MainThread.BeginInvokeOnMainThread(() => SyncAttachmentActions(item, actionsBox));
            item.PropertyChanged += handler;
            _attachmentHandlers.Add((item, handler));
            SyncAttachmentActions(item, actionsBox);

            var itemBox = new VerticalStackLayout
            {
                Spacing = 6,
                Padding = new Thickness(0, 10),
                Children = { headerGrid, actionsBox },
            };
            list.Children.Add(itemBox);
        }

        return new VerticalStackLayout
        {
            Spacing = 8,
            Children = { BuildSectionHeader("المرفقات"), BuildCard(list) },
        };
    }

    private static Border BuildAttachmentBadge(string text, FaGlyph glyph)
    {
        var icon = new FaIcon { Icon = glyph, FontSize = 10, VerticalOptions = LayoutOptions.Center };
        icon.SetDynamicResource(Label.TextColorProperty, "Positive");

        var label = new Label
        {
            Text = text,
            FontFamily = "TajawalBold",
            FontSize = 10.5,
            VerticalOptions = LayoutOptions.Center,
        };
        label.SetDynamicResource(Label.TextColorProperty, "Positive");

        var badge = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(8, 3),
            Content = new HorizontalStackLayout { Spacing = 4, Children = { icon, label } },
        };
        badge.SetDynamicResource(VisualElement.BackgroundColorProperty, "PositiveSoft");
        return badge;
    }

    /// <summary>Rebuilds one attachment's status line + action buttons from the item VM's live state.</summary>
    private static void SyncAttachmentActions(AttachmentItemViewModel item, VerticalStackLayout box)
    {
        box.Children.Clear();

        if (item.IsResolving)
        {
            var spinner = new ActivityIndicator
            {
                IsRunning = true,
                HeightRequest = 20,
                HorizontalOptions = LayoutOptions.Start,
            };
            spinner.SetDynamicResource(ActivityIndicator.ColorProperty, "Brand");
            box.Children.Add(spinner);
        }

        if (!string.IsNullOrEmpty(item.StatusMessage))
        {
            var status = new Label
            {
                Text = item.StatusMessage,
                FontFamily = "Tajawal",
                FontSize = 11.5,
                MaxLines = 2,
                LineBreakMode = LineBreakMode.TailTruncation,
            };
            status.SetDynamicResource(Label.TextColorProperty, "TextMuted");
            box.Children.Add(status);
        }

        var actions = new HorizontalStackLayout { Spacing = 8 };

        var resolve = BuildAttachmentAction("تحميل / فتح", () => item.ResolveCommand.ExecuteAsync(null), enabled: !item.IsResolving);
        actions.Children.Add(resolve);

        if (!string.IsNullOrEmpty(item.Asset.RawUrl?.Value ?? item.Asset.Url?.ToString()))
        {
            actions.Children.Add(BuildAttachmentAction("تصفح", () => item.BrowseCommand.ExecuteAsync(null)));
        }

        if (item.IsDownloaded)
        {
            actions.Children.Add(BuildAttachmentAction("إظهار", () => item.RevealCommand.ExecuteAsync(null)));
        }

        if (actions.Children.Count > 0)
        {
            box.Children.Add(actions);
        }
    }

    private static Border BuildAttachmentAction(string text, Func<Task>? action, bool enabled = true)
    {
        var label = new Label
        {
            Text = text,
            FontFamily = "TajawalExtraBold",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        label.SetDynamicResource(Label.TextColorProperty, enabled ? "BrandInk" : "TextMuted");

        var button = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Padding = new Thickness(10, 5),
            Opacity = enabled ? 1 : 0.5,
            Content = label,
        };
        button.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        button.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");

        if (enabled && action is not null)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => _ = RunAttachmentActionSafelyAsync(action);
            button.GestureRecognizers.Add(tap);
        }

        SemanticProperties.SetDescription(button, text);
        return button;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectDetailsPage.RunAttachmentActionSafelyAsync")]
    private static async Task RunAttachmentActionSafelyAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetailsPage.AttachmentAction"), ex);
        }
    }

    private View BuildBiddersSection()
    {
        var list = new VerticalStackLayout { Spacing = 0 };
        for (var i = 0; i < _viewModel.Bidders.Count; i++)
        {
            var bidder = _viewModel.Bidders[i];
            if (i > 0)
            {
                var line = new BoxView { HeightRequest = 1 };
                line.SetDynamicResource(BoxView.ColorProperty, "Hairline");
                list.Children.Add(line);
            }

            list.Children.Add(BuildBidderRow(bidder));
        }

        var header = string.IsNullOrWhiteSpace(_viewModel.BidderCountText)
            ? "العروض المقدمة"
            : $"العروض المقدمة ({_viewModel.BidderCountText})";

        return new VerticalStackLayout
        {
            Spacing = 8,
            Children = { BuildSectionHeader(header), BuildCard(list) },
        };
    }

    private View BuildBidderRow(BidderItemViewModel bidder)
    {
        var name = new Label
        {
            Text = bidder.DisplayName,
            FontFamily = "TajawalBold",
            FontSize = 13,
        };
        name.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var nameRow = new HorizontalStackLayout { Spacing = 6 };
        nameRow.Children.Add(name);
        if (!bidder.HasResolvedIdentity)
        {
            var unresolved = new Label
            {
                Text = "بلا معرّف",
                FontFamily = "TajawalBold",
                FontSize = 10,
            };
            unresolved.SetDynamicResource(Label.TextColorProperty, "Warning");
            nameRow.Children.Add(unresolved);
        }

        if (bidder.HasLivePresence)
        {
            var presence = new Label
            {
                Text = bidder.LivePresenceText,
                FontFamily = "TajawalBold",
                FontSize = 10,
            };
            presence.SetDynamicResource(Label.TextColorProperty, "Positive");
            nameRow.Children.Add(presence);
        }

        var rowStack = new VerticalStackLayout
        {
            Spacing = 4,
            Padding = new Thickness(0, 10),
            Children = { nameRow },
        };

        // Offer facts: amount · delivery days · state — each only when the page stated it.
        var facts = new List<string>();
        if (bidder.HasBidAmount)
        {
            var descriptor = _viewModel.Details is { } d && _registry.TryGet(d.Source, out var found).Value
                ? found
                : null;
            var bidText = descriptor is not null
                ? MostaqlK.Core.Formatting.BudgetFormatter.Format(
                    PlainString.From(bidder.BidAmountText),
                    descriptor.CurrencySuffix.AsPlain(),
                    descriptor.CurrencyPlacement).Value
                : bidder.BidAmountText;
            facts.Add(bidText);
        }

        if (bidder.HasDeliveredDays)
        {
            facts.Add($"تسليم خلال {bidder.DeliveredDaysText}");
        }

        if (bidder.HasState)
        {
            facts.Add(bidder.StateText);
        }

        if (facts.Count > 0)
        {
            var factLabel = new Label
            {
                Text = string.Join(" · ", facts),
                FontFamily = "Tajawal",
                FontSize = 11.5,
            };
            factLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");
            rowStack.Children.Add(factLabel);
        }

        if (bidder.HasBidText)
        {
            var snippet = new Label
            {
                Text = bidder.BidText,
                FontFamily = "Tajawal",
                FontSize = 12,
                MaxLines = 3,
                LineBreakMode = LineBreakMode.TailTruncation,
            };
            snippet.SetDynamicResource(Label.TextColorProperty, "TextSecondary");
            rowStack.Children.Add(snippet);
        }

        // Hydrated performer stats — only rendered when the rival resolved to a person id AND
        // the performers table carries a file for them.
        if (bidder.HasPerformer)
        {
            var stats = new List<string>();
            if (bidder.HasRating)
            {
                stats.Add($"تقييم {bidder.RatingText}");
            }

            if (bidder.HasCompletedProjects)
            {
                stats.Add($"{bidder.CompletedProjectsText} مشروع");
            }

            if (bidder.HasCompletionRate)
            {
                stats.Add($"إنجاز {bidder.CompletionRateText}");
            }

            if (stats.Count > 0)
            {
                var statsLabel = new Label
                {
                    Text = string.Join(" · ", stats),
                    FontFamily = "TajawalBold",
                    FontSize = 11,
                };
                statsLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");
                rowStack.Children.Add(statsLabel);
            }
        }

        if (bidder.HasProfileUrl)
        {
            var profileTap = new TapGestureRecognizer();
            profileTap.Tapped += async (_, _) => await OpenBidderProfileAsync(bidder.ProfileUrl!);
            rowStack.GestureRecognizers.Add(profileTap);
        }

        return rowStack;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectDetailsPage.OpenBidderProfileAsync")]
    private async Task OpenBidderProfileAsync(string url)
    {
        try
        {
            _haptics?.Selection();
            await Launcher.Default.OpenAsync(url);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetailsPage.OpenBidderProfile"), ex);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectDetailsPage_RetryEnrichmentAsync")]
    private async Task RetryEnrichmentAsync()
    {
        try
        {
            _haptics?.Selection();
            var enqueued = await _viewModel.RetryEnrichmentAsync();
            if (_toast is not null)
            {
                // Honest toast: only claim rescheduling when the reset+enqueue actually landed.
                await _toast.ShowAsync(enqueued.Value
                    ? "أُعيدت جدولة تحديث تفاصيل المشروع"
                    : "تعذر إعادة جدولة التحديث — حاول مرة أخرى");
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetailsPage.RetryEnrichment"), ex);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectDetailsPage.ToggleBookmark")]
    private async void ToggleBookmark()
    {
        if (_currentIdentity is not { } identity)
        {
            return;
        }

        try
        {
            var saved = await _saved.ToggleAsync(identity).ConfigureAwait(false);
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _haptics?.NotifySuccess();
                SyncBookmarkButtons();
                if (_toast is not null)
                {
                    _ = _toast.ShowAsync(saved.Value ? "حُفظ المشروع في المحفوظات" : "أُزيل من المحفوظات");
                }
            });
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetailsPage.ToggleBookmark"), ex);
        }
    }

    private void SyncBookmarkButtons()
    {
        var saved = _currentIdentity is { } identity && _saved.IsSaved(identity).Value;

        _topBookmarkIcon.Icon = saved ? FaGlyph.BookmarkCheck : FaGlyph.Bookmark;
        _topBookmarkIcon.Regular = !saved;
        _topBookmarkIcon.SetDynamicResource(Label.TextColorProperty, saved ? "BrandInk" : "TextPrimary");

        _ctaBookmarkIcon.Icon = saved ? FaGlyph.BookmarkCheck : FaGlyph.Bookmark;
        _ctaBookmarkIcon.Regular = !saved;
        _ctaBookmarkIcon.SetDynamicResource(Label.TextColorProperty, saved ? "BrandInk" : "TextPrimary");
        _ctaBookmarkButton.SetDynamicResource(Border.StrokeProperty, saved ? "BrandBrush" : "HairlineBrush");
        _ctaBookmarkButton.SetDynamicResource(VisualElement.BackgroundColorProperty, saved ? "BrandSoft" : "SurfaceElevated");
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectDetailsPage_ShareProjectAsync")]
    private async Task ShareProjectAsync()
    {
        try
        {
            _haptics?.Selection();
            var url = ResolveShareUrl();
            var title = _viewModel.Details?.Title.ToString() ?? "مشروع";
            await Share.Default.RequestAsync(new ShareTextRequest
            {
                Title = title,
                Text = string.IsNullOrWhiteSpace(url) ? title : $"{title}\n{url}",
                Uri = string.IsNullOrWhiteSpace(url) ? null : url,
            });
            // No success toast: the OS share sheet returns void on cancel — claiming a share
            // happened unconditionally would be a lie.
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetailsPage.Share"), ex);
            if (_toast is not null)
            {
                await _toast.ShowAsync("تعذرت مشاركة الرابط");
            }
        }
    }

    private string ResolveShareUrl()
    {
        if (_viewModel.Details is not { } details)
        {
            return string.Empty;
        }

        var url = details.Url.ToString();
        if (!string.IsNullOrWhiteSpace(url))
        {
            return url;
        }

        return _registry.TryGet(details.Source, out var descriptor).Value
            ? descriptor.BuildProjectUrl(details.ProjectId).ToString()
            : string.Empty;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectDetailsPage_OpenOnSourceAsync")]
    private async Task OpenOnSourceAsync()
    {
        try
        {
            _haptics?.ImpactLight();
            var opened = await _viewModel.OpenOnSourceAsync();
            if (!opened.Value && _toast is not null)
            {
                await _toast.ShowAsync("تعذر فتح رابط المشروع");
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetailsPage.OpenOnSource"), ex);
            if (_toast is not null)
            {
                await _toast.ShowAsync("تعذر فتح رابط المشروع");
            }
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProjectDetailsPage_CopyProjectLinkAsync")]
    private async Task CopyProjectLinkAsync()
    {
        try
        {
            var url = ResolveShareUrl();
            if (string.IsNullOrWhiteSpace(url))
            {
                return;
            }

            _haptics?.Selection();
            await Clipboard.Default.SetTextAsync(url);
            if (_toast is not null)
            {
                await _toast.ShowAsync("تم نسخ رابط المشروع");
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetailsPage.CopyProjectLink"), ex);
        }
    }

    private static Border BuildIconAction(FaIcon icon, string description, Action onTap)
    {
        var button = new Border
        {
            WidthRequest = 44,
            HeightRequest = 44,
            MinimumWidthRequest = 44,
            MinimumHeightRequest = 44,
            BackgroundColor = Colors.Transparent,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            VerticalOptions = LayoutOptions.Center,
            Content = icon,
        };
        button.Behaviors.Add(new PressableEffect());
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => onTap();
        button.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(button, description);
        return button;
    }

    private static View BuildSectionHeader(string text)
    {
        var tick = new Border
        {
            WidthRequest = 3,
            HeightRequest = 13,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 2 },
            VerticalOptions = LayoutOptions.Center,
        };
        tick.SetDynamicResource(VisualElement.BackgroundColorProperty, "Brand");

        var label = new Label
        {
            Text = text,
            FontFamily = "TajawalExtraBold",
            FontSize = 12.5,
            VerticalOptions = LayoutOptions.Center,
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextSecondaryStrong");

        return new HorizontalStackLayout
        {
            Spacing = 7,
            Children = { tick, label },
        };
    }

    private static Border BuildCard(View content)
    {
        var card = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = new Thickness(14, 12),
            Content = content,
        };
        card.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceCard");
        card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        return card;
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

        var label = new Label
        {
            Text = "أنت غير متصل — تعرض النسخة المحفوظة محلياً",
            FontFamily = "TajawalBold",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        label.SetDynamicResource(Label.TextColorProperty, "Warning");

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
                Children = { icon, label },
            },
        };
        banner.SetDynamicResource(VisualElement.BackgroundColorProperty, "WarningSoft");
        return banner;
    }

    private static View BuildLoadingSkeleton()
    {
        var stack = new VerticalStackLayout
        {
            Spacing = 14,
            Padding = new Thickness(16),
            Children =
            {
                ScreenStates.Skel(12, 0.35),
                ScreenStates.Skel(22, 0.90),
                ScreenStates.Skel(14, 0.55),
                BuildCard(ScreenStates.SkeletonBlock(5)),
                BuildCard(ScreenStates.SkeletonBlock(3)),
            },
        };
        stack.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfacePage");
        return stack;
    }
}
