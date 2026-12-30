using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Home.ViewModels;
using MostaqlK.Features.Settings;
using MostaqlK.Features.Settings.ViewModels;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Services;
using MostaqlK.Services.Background;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Chrome;
using MostaqlK.UI.Controls;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;
using MostaqlK.UI.Feedback;
using MostaqlK.UI.PlatformComponents;
using MostaqlK.UI.Sheets;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.More.Views;

/// <summary>
/// Settings and navigation hub («المزيد») hosted in <see cref="TabScaffold"/>.
/// Uses dynamic theme/brand resources, <see cref="PressableRow"/>, <see cref="SmoothToggleSwitch"/>,
/// <see cref="IMobileSheetService"/>, <see cref="IToastService"/>, and relative push routes with
/// single-flight navigation guards.
/// </summary>
public sealed class MorePage : ContentPage
{
    private readonly ISettingsRepository _settings;
    private readonly SettingsViewModel _settingsVm;
    private readonly GlobalAppStatusService _globalStatus;
    private readonly SourceRegistry _registry;
    private readonly PlatformEnablement _platformEnablement;
    private readonly SourceContributionRegistry _contributions;
    private readonly MobileChromeViewModel? _chrome;
    private readonly IMobileSheetService? _sheetService;
    private readonly IToastService? _toast;
    private readonly IHapticService? _haptics;
    private readonly IProjectRepository? _projects;
    private readonly SavedProjectsStore _saved;
    private readonly MobilePollingController _pollController;
    private readonly IMobileBackgroundPollController? _bgController;
    private readonly SourceFeedStore? _feedStore;
    private readonly INotificationDispatcher? _notifications;
    private readonly ICookieStoreProvider? _cookieStores;
    private readonly IAuthorityBus? _authorityBus;
    private readonly List<IDisposable> _authoritySubscriptions = [];

    private readonly Label _savedCountLabel;
    private readonly Label _alertsCountLabel;
    private readonly Label _sourcesCountLabel;
    private readonly Label _querySummaryLabel;
    private readonly Label _groupingModeLabel;
    private readonly Label _groupingThresholdLabel;
    private readonly Label _cookieStatusLabel;
    private readonly SmoothToggleSwitch _darkSwitch;

    private readonly ScrollView _scroll;
    private SourceId _builtSource;
    private readonly Dictionary<SettingKey, SmoothToggleSwitch> _contribToggles = new();
    private readonly List<(SmoothToggleSwitch Toggle, Func<bool> Getter)> _toggleBindings = [];

    private bool _suppressControlEvents;
    private bool _isSubscribed;
    private bool _isNavigating;
    private bool _isSheetOpen;
    private bool _bodyDirty;

    public MorePage()
    {
        var services = IPlatformApplication.Current!.Services;
        _settings = services.GetRequiredService<ISettingsRepository>();
        _settingsVm = services.GetRequiredService<SettingsViewModel>();
        _globalStatus = services.GetRequiredService<GlobalAppStatusService>();
        _registry = services.GetRequiredService<SourceRegistry>();
        _platformEnablement = services.GetRequiredService<PlatformEnablement>();
        _contributions = services.GetRequiredService<SourceContributionRegistry>();
        _chrome = services.GetService<MobileChromeViewModel>();
        _sheetService = services.GetService<IMobileSheetService>();
        _toast = services.GetService<IToastService>();
        _haptics = services.GetService<IHapticService>();
        _projects = services.GetService<IProjectRepository>();
        _saved = services.GetRequiredService<SavedProjectsStore>();
        _pollController = services.GetRequiredService<MobilePollingController>();
        _bgController = services.GetService<IMobileBackgroundPollController>();
        _feedStore = services.GetService<SourceFeedStore>();
        _notifications = services.GetService<INotificationDispatcher>();
        _cookieStores = services.GetService<ICookieStoreProvider>();
        _authorityBus = services.GetService<IAuthorityBus>();

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        _savedCountLabel = CreateBadgeLabel();
        _alertsCountLabel = CreateBadgeLabel();
        _sourcesCountLabel = CreateBadgeLabel();
        _querySummaryLabel = CreateBadgeLabel();
        _groupingModeLabel = CreateBadgeLabel();
        _groupingThresholdLabel = CreateBadgeLabel();
        _cookieStatusLabel = CreateBadgeLabel();

        _darkSwitch = CreateToggle(IsDarkTheme());
        _darkSwitch.Toggled += (_, on) => OnDarkToggled(on);

        _scroll = new ScrollView
        {
            Content = BuildBody(),
        };
        _builtSource = _globalStatus.ActiveSource;
        Content = new TabScaffold
        {
            Body = _scroll,
        };
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (!_isSubscribed)
        {
            _isSubscribed = true;
            BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
            BrandPalette.PaletteChanged += OnPaletteOrThemeChanged;
            ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
            ThemeTokens.TokensChanged += OnPaletteOrThemeChanged;
            _globalStatus.PropertyChanged -= OnGlobalStatusPropertyChanged;
            _globalStatus.PropertyChanged += OnGlobalStatusPropertyChanged;
            _saved.Changed -= OnSavedStoreChanged;
            _saved.Changed += OnSavedStoreChanged;
            CookieStore.AnyCookiesChanged -= OnAnyCookiesChanged;
            CookieStore.AnyCookiesChanged += OnAnyCookiesChanged;
            if (_notifications is not null)
            {
                _notifications.HistoryChanged -= OnNotificationsHistoryChanged;
                _notifications.HistoryChanged += OnNotificationsHistoryChanged;
            }

            // Authority signals repaint badges/banner live (reactive plan R4.3): platform
            // enablement flips the sources count, cookie invalidation flips the session badge,
            // and polling flips rebuild the body so the "الفحص متوقف مؤقتًا" resume row appears.
            if (_authorityBus is not null)
            {
                _authoritySubscriptions.Add(_authorityBus.Subscribe<SourceEnablementChanged>(
                    _ => MainThread.BeginInvokeOnMainThread(RefreshCounts)));
                _authoritySubscriptions.Add(_authorityBus.Subscribe<SessionCookiesInvalidated>(
                    _ => MainThread.BeginInvokeOnMainThread(RefreshCounts)));
                _authoritySubscriptions.Add(_authorityBus.Subscribe<PollingStateChanged>(
                    _ => MainThread.BeginInvokeOnMainThread(() =>
                    {
                        _bodyDirty = true;
                        RefreshDynamicState();
                    })));
            }
        }

        RefreshDynamicState();
        _ = HydrateSavedAsync();
    }

    private void OnAnyCookiesChanged(SourceId source)
    {
        if (source == _globalStatus.ActiveSource)
        {
            MainThread.BeginInvokeOnMainThread(RefreshCounts);
        }
    }

    private async Task HydrateSavedAsync()
    {
        await _saved.EnsureHydratedAsync().ConfigureAwait(false);
        MainThread.BeginInvokeOnMainThread(RefreshCounts);
    }

    protected override void OnDisappearing()
    {
        if (_isSubscribed)
        {
            _isSubscribed = false;
            BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
            ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
            _globalStatus.PropertyChanged -= OnGlobalStatusPropertyChanged;
            _saved.Changed -= OnSavedStoreChanged;
            CookieStore.AnyCookiesChanged -= OnAnyCookiesChanged;
            if (_notifications is not null)
            {
                _notifications.HistoryChanged -= OnNotificationsHistoryChanged;
            }

            foreach (var subscription in _authoritySubscriptions)
            {
                subscription.Dispose();
            }
            _authoritySubscriptions.Clear();
        }

        base.OnDisappearing();
    }

    private void OnNotificationsHistoryChanged() =>
        MainThread.BeginInvokeOnMainThread(RefreshCounts);

    private void OnPaletteOrThemeChanged() =>
        MainThread.BeginInvokeOnMainThread(SyncDarkToggle);

    private void OnGlobalStatusPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or ""
            or nameof(GlobalAppStatusService.ActiveSource)
            or nameof(GlobalAppStatusService.UnreadNotificationCount))
        {
            MainThread.BeginInvokeOnMainThread(RefreshDynamicState);
        }
    }

    private void OnSavedStoreChanged() =>
        MainThread.BeginInvokeOnMainThread(RefreshCounts);

    private View BuildBody()
    {
        var stack = new VerticalStackLayout
        {
            Padding = new Thickness(14, 14, 14, 24),
            Spacing = 14,
        };

        // ---- الحساب والوصول السريع ----
        stack.Children.Add(SectionHeading("الحساب والوصول السريع"));
        stack.Children.Add(SettingsGroup(
        [
            NavRow(FaGlyph.CircleUser, "الملف الشخصي", "عرض وتعديل بياناتك ومهاراتك", () => _ = NavigateRelativeAsync("ProfilePage")),
            NavRow(FaGlyph.MagnifyingGlass, "البحث", "البحث الفوري في المشاريع المتتبَّعة", () => _ = NavigateRelativeAsync("SearchPage")),
            NavRow(FaGlyph.Bookmark, "المحفوظات", "المشاريع التي وضعت عليها إشارة حفظ", () => _ = NavigateRelativeAsync("SavedPage"), trailing: WithChevron(_savedCountLabel)),
            NavRow(FaGlyph.Bell, "الإشعارات", "عرض آخر إشعارات المشاريع الجديدة", () => _ = NavigateRelativeAsync("NotificationsPage"), trailing: WithChevron(_alertsCountLabel)),
        ]));

        // ---- إعدادات الفحص ----
        stack.Children.Add(SectionHeading("إعدادات الفحص"));
        stack.Children.Add(SettingsGroup(BuildScanSettingsRows()));

        // ---- التنبيهات والمرفقات ----
        stack.Children.Add(SectionHeading("التنبيهات والمرفقات"));
        stack.Children.Add(SettingsGroup(BuildAlertRows()));

        // ---- إعدادات المنصة (source-contributed toggles) ----
        var contributed = BuildContributedRows();
        if (contributed.Count > 0)
        {
            stack.Children.Add(SectionHeading($"إعدادات {_settingsVm.ActiveSourceName}"));
            stack.Children.Add(SettingsGroup(contributed));
        }

        // ---- المنصات والمظهر ----
        stack.Children.Add(SectionHeading("المنصات والمظهر"));
        var sourcesRow = NavRow(FaGlyph.LayerGroup, "المنصات", "التبديل بين المنصات المسجلة وتفعيلها", () => _ = OpenPlatformsManagerAsync(), trailing: WithChevron(_sourcesCountLabel));
        stack.Children.Add(SettingsGroup(
        [
            sourcesRow,
            NavRow(FaGlyph.Key, "ملف الجلسة (Cookies)", "ربط أو مراجعة جلسة تصفح المنصة النشطة", () => _ = OpenSessionCookieAsync(), trailing: WithChevron(_cookieStatusLabel)),
            ToggleRowWithControl("الوضع الداكن", null, _darkSwitch),
        ]));

        // ---- التطبيق ----
        stack.Children.Add(SectionHeading("التطبيق"));
        stack.Children.Add(SettingsGroup(
        [
            NavRow(FaGlyph.WandMagicSparkles, "جولة البدء", "إعادة عرض خطوات التعريف بالتطبيق", () => _ = NavigateRelativeAsync("OnboardingPage")),
            NavRow(FaGlyph.CircleInfo, "حول التطبيق", null, () => _ = NavigateRelativeAsync("InfoPage?doc=about")),
            NavRow(FaGlyph.FileLines, "الشروط والأحكام", null, () => _ = NavigateRelativeAsync("InfoPage?doc=terms")),
            NavRow(FaGlyph.ShieldHalved, "سياسة الخصوصية", null, () => _ = NavigateRelativeAsync("InfoPage?doc=privacy")),
            NavRow(FaGlyph.CircleQuestion, "المساعدة والدعم", null, () => _ = NavigateRelativeAsync("InfoPage?doc=help")),
            DangerRow(),
        ]));

        // ---- الخلفية ----
        var bgRows = BuildBackgroundRows();
        if (bgRows.Count > 0)
        {
            stack.Children.Add(SectionHeading("التشغيل في الخلفية"));
            stack.Children.Add(SettingsGroup(bgRows));
        }

        // ---- About card ----
        stack.Children.Add(BuildAboutCard());

        var channelTag = ChannelIdentity.IsCanary ? "Canary" : "Stable";
        var footerLabel = new Label
        {
            Text = $"{ChannelIdentity.BaseAppName} — الإصدار {AppInfo.Current.VersionString} · {channelTag}",
            FontFamily = "Tajawal",
            FontSize = 11.5,
            HorizontalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 4, 0, 2),
        };
        footerLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        stack.Children.Add(footerLabel);

        return stack;
    }

    private View BuildAboutCard()
    {
        var logoGlyph = new MarkBadge
        {
            WidthRequest = 38,
            HeightRequest = 38,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Logo = ImageSource.FromFile("app_logo.png"),
            Glyph = "م",
            GlyphFontSize = 16,
            LogoPadding = new Thickness(6),
        };
        logoGlyph.SetDynamicResource(VisualElement.BackgroundColorProperty, "Brand");
        logoGlyph.GlyphColorResourceKey = "OnBrand";

        var brandTile = logoGlyph;

        var title = new Label
        {
            Text = $"{ChannelIdentity.BaseAppName} v{AppInfo.Current.VersionString}",
            FontFamily = "TajawalExtraBold",
            FontSize = 13.5,
        };
        title.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var sub = new Label
        {
            Text = "إصدار الهاتف · Source-Morph Architecture",
            FontFamily = "Tajawal",
            FontSize = 11.5,
        };
        sub.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var badgeLabel = new Label
        {
            Text = ChannelIdentity.IsCanary ? "تجريبي" : "مستقر",
            FontFamily = "TajawalBold",
            FontSize = 11,
        };
        badgeLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var badge = Chip(badgeLabel);
        var leading = new HorizontalStackLayout
        {
            Spacing = 10,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                brandTile,
                new VerticalStackLayout
                {
                    Spacing = 1,
                    VerticalOptions = LayoutOptions.Center,
                    Children = { title, sub },
                },
            },
        };

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 10,
            Children = { leading, badge },
        };
        Grid.SetColumn(badge, 1);

        var card = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = new Thickness(14),
            Content = grid,
        };
        card.SetDynamicResource(BackgroundColorProperty, "SurfaceCard");
        card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        return card;
    }

    private static Label SectionHeading(string text)
    {
        var label = new Label
        {
            Text = text,
            FontFamily = "TajawalExtraBold",
            FontSize = 14,
            Margin = new Thickness(2, 2, 2, 0),
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
        return label;
    }

    private static Border SettingsGroup(IReadOnlyList<View> rows)
    {
        var stack = new VerticalStackLayout { Spacing = 0 };
        for (var i = 0; i < rows.Count; i++)
        {
            stack.Children.Add(rows[i]);
            if (i < rows.Count - 1)
            {
                var divider = new BoxView { HeightRequest = 1 };
                divider.SetDynamicResource(BoxView.ColorProperty, "Hairline");
                stack.Children.Add(divider);
            }
        }

        var card = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = 0,
            Content = stack,
        };
        card.SetDynamicResource(BackgroundColorProperty, "SurfaceCard");
        card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        return card;
    }

    private PressableRow NavRow(FaGlyph icon, string title, string? subtitle, Action onTap, View? trailing = null)
    {
        var glyph = new FaIcon
        {
            Icon = icon,
            FontSize = 15,
            WidthRequest = 22,
            VerticalOptions = LayoutOptions.Center,
        };
        glyph.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var textStack = BuildTextStack(title, subtitle, isDanger: false);
        var end = trailing ?? CreateChevron();

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 12,
            Children = { glyph, textStack, end },
        };
        Grid.SetColumn(textStack, 1);
        Grid.SetColumn(end, 2);

        var row = new PressableRow
        {
            IsCard = false,
            MinimumHeightRequest = 52,
            Padding = new Thickness(14, 10),
            StrokeShape = new RoundRectangle { CornerRadius = 0 },
            Content = grid,
        };
        row.Tapped += (_, _) =>
        {
            _haptics?.Selection();
            onTap();
        };
        SemanticProperties.SetDescription(row, title);
        return row;
    }

    private PressableRow DangerRow()
    {
        var glyph = new FaIcon
        {
            Icon = FaGlyph.TrashCan,
            FontSize = 15,
            WidthRequest = 22,
            VerticalOptions = LayoutOptions.Center,
        };
        glyph.SetDynamicResource(Label.TextColorProperty, "Danger");

        var textStack = BuildTextStack(
            "مسح البيانات المحلية",
            "حذف المشاريع المؤرشفة والمحفوظات من الجهاز",
            isDanger: true);

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 12,
            Children = { glyph, textStack },
        };
        Grid.SetColumn(textStack, 1);

        var row = new PressableRow
        {
            IsCard = false,
            MinimumHeightRequest = 52,
            Padding = new Thickness(14, 10),
            StrokeShape = new RoundRectangle { CornerRadius = 0 },
            Content = grid,
        };
        row.Tapped += async (_, _) => await ConfirmClearLocalDataAsync();
        SemanticProperties.SetDescription(row, "مسح البيانات المحلية");
        return row;
    }

    private View ToggleRow(string title, string? subtitle, Func<bool> getValue, Action<bool> onChanged)
    {
        var toggle = CreateToggle(getValue());
        _toggleBindings.Add((toggle, getValue));
        toggle.Toggled += (_, on) =>
        {
            if (_suppressControlEvents)
            {
                return;
            }

            onChanged(on);
        };
        return ToggleRowWithControl(title, subtitle, toggle);
    }

    private static View ToggleRowWithControl(string title, string? subtitle, SmoothToggleSwitch toggle)
    {
        var textStack = BuildTextStack(title, subtitle, isDanger: false);
        toggle.VerticalOptions = LayoutOptions.Center;

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 12,
            MinimumHeightRequest = 52,
            Padding = new Thickness(14, 10),
            Children = { textStack, toggle },
        };
        Grid.SetColumn(toggle, 1);

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => toggle.Toggle();
        grid.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(grid, title);
        return grid;
    }

    private static View SegmentedRow(string title, string? subtitle, SegmentedControl control)
    {
        var textStack = BuildTextStack(title, subtitle, isDanger: false);
        control.VerticalOptions = LayoutOptions.Center;

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 10,
            MinimumHeightRequest = 52,
            Padding = new Thickness(14, 10),
            Children = { textStack, control },
        };
        Grid.SetColumn(control, 1);
        return grid;
    }

    private static VerticalStackLayout BuildTextStack(string title, string? subtitle, bool isDanger)
    {
        var stack = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
        };

        var titleLabel = new Label
        {
            Text = title,
            FontFamily = "TajawalBold",
            FontSize = 13.5,
        };
        titleLabel.SetDynamicResource(Label.TextColorProperty, isDanger ? "Danger" : "TextPrimary");
        stack.Children.Add(titleLabel);

        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var subLabel = new Label
            {
                Text = subtitle,
                FontFamily = "TajawalMedium",
                FontSize = 11.5,
                LineBreakMode = LineBreakMode.WordWrap,
            };
            subLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");
            stack.Children.Add(subLabel);
        }

        return stack;
    }

    private static SmoothToggleSwitch CreateToggle(bool isOn)
    {
        var toggle = new SmoothToggleSwitch
        {
            IsOn = isOn,
            VerticalOptions = LayoutOptions.Center,
        };
        toggle.SetDynamicResource(SmoothToggleSwitch.OnColorProperty, "Brand");
        toggle.SetDynamicResource(SmoothToggleSwitch.OffColorProperty, "BorderMuted");
        toggle.SetDynamicResource(SmoothToggleSwitch.ThumbColorProperty, "SwitchThumb");
        return toggle;
    }

    private static Label CreateBadgeLabel()
    {
        var label = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        label.SetDynamicResource(Label.TextColorProperty, "BrandInk");
        return label;
    }

    private static Border Chip(Label label)
    {
        var chip = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(9, 3),
            VerticalOptions = LayoutOptions.Center,
            Content = label,
        };
        chip.SetDynamicResource(BackgroundColorProperty, "BrandSoft");
        return chip;
    }

    private static FaIcon CreateChevron()
    {
        var icon = new FaIcon
        {
            Icon = FaGlyph.ChevronLeft,
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
        };
        icon.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        return icon;
    }

    private static View WithChevron(Label valueLabel) => new HorizontalStackLayout
    {
        Spacing = 6,
        VerticalOptions = LayoutOptions.Center,
        Children = { Chip(valueLabel), CreateChevron() },
    };

    private static bool IsDarkTheme() =>
        Application.Current?.RequestedTheme == AppTheme.Dark;

    private void OnDarkToggled(bool on)
    {
        if (_suppressControlEvents)
        {
            return;
        }

        SourceMorphTransition.Run(
            _darkSwitch,
            null,
            () =>
            {
                SourceMorph.DeferSet(_settings, SettingsKeys.IsDarkMode, on);
                if (Application.Current is { } app)
                {
                    app.UserAppTheme = on ? AppTheme.Dark : AppTheme.Light;
                }

                _chrome?.RefreshTheme();
            },
            SourceMorphTransition.ThemeMorphDurationMs);
        _ = Task.Run(() => SourceMorph.FlushDeferredPersistence(TimeSpan.FromSeconds(2)));
    }

    private void SyncDarkToggle()
    {
        _suppressControlEvents = true;
        try
        {
            _darkSwitch.IsOn = IsDarkTheme();
        }
        finally
        {
            _suppressControlEvents = false;
        }
    }

    private void RefreshDynamicState()
    {
        // Source morph — or a polling-state flip that changed which background rows exist —
        // rebuilds the body once: per-source rows, descriptor-driven option sets and contributed
        // toggles all change identity.
        if (_bodyDirty || _builtSource != _globalStatus.ActiveSource)
        {
            _bodyDirty = false;
            _builtSource = _globalStatus.ActiveSource;
            _settingsVm.RefreshForActiveSource();
            _contribToggles.Clear();
            _toggleBindings.Clear();
            _scroll.Content = BuildBody();
        }

        RefreshCounts();
        RefreshSegmentsAndQuery();
        SyncToggles();
        SyncDarkToggle();
    }

    /// <summary>Re-syncs every retained toggle with its backing setting (OnAppearing / source morph).</summary>
    private void SyncToggles()
    {
        _suppressControlEvents = true;
        try
        {
            foreach (var (toggle, getter) in _toggleBindings)
            {
                var value = getter();
                if (toggle.IsOn != value)
                {
                    toggle.IsOn = value;
                }
            }
        }
        finally
        {
            _suppressControlEvents = false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Ignored, Label = "MorePage.RefreshCounts")]
    private void RefreshCounts()
    {
        var active = _globalStatus.ActiveSource;
        _savedCountLabel.Text = _saved.Count.Value.ToString(CultureInfo.InvariantCulture);
        var activeUnread = _notifications is not null
            ? _notifications.RecentHistory.Count(p => p.Source == active && p.IsUnread.Value)
            : _globalStatus.UnreadNotificationCount.Value;
        _alertsCountLabel.Text = activeUnread.ToString(CultureInfo.InvariantCulture);
        var enabledCount = _registry.All.Count(d => _platformEnablement.IsEnabled(d.Id).Value);
        _sourcesCountLabel.Text = $"{enabledCount.ToString(CultureInfo.InvariantCulture)} مفعّلة";
        var cookieLinked = false;
        try
        {
            cookieLinked = _cookieStores?.For(active).HasCookie.Value == true;
        }
        catch (KeyNotFoundException ex)
        {
            // Source not registered in the cookie provider — treat as unlinked.
            InteractionLogger.Fault(PlainString.From("MorePage.CookieStatus"), ex);
        }

        _cookieStatusLabel.Text = cookieLinked ? "مرتبطة" : "غير مرتبطة";
    }

    private ISourceDescriptor? ActiveDescriptor =>
        _registry.TryGet(_globalStatus.ActiveSource, out var d).Value ? d : null;

    /// <summary>Poll-cadence choices floored at the active descriptor's safe minimum.</summary>
    private List<int> PollIntervalOptions()
    {
        var floor = ActiveDescriptor?.MinSafePollIntervalSeconds.Primitive.Value ?? 10;
        var options = new[] { 15, 30, 60, 120, 300 }
            .Where(s => s >= floor)
            .ToList();
        var stored = _settingsVm.PollIntervalSeconds;
        if (!options.Contains(stored))
        {
            options.Add(stored);
            options.Sort();
        }

        return options;
    }

    /// <summary>RPM presets clamped to the active descriptor's hard ceiling, default first.</summary>
    private List<int> RateOptions()
    {
        var descriptor = ActiveDescriptor;
        var ceiling = descriptor?.MaxRequestsPerMinute.Primitive.Value ?? int.MaxValue;
        var candidates = new SortedSet<int> { 2, 5, 10, 20, 30, 60 };
        if (descriptor is not null)
        {
            candidates.Add(descriptor.DefaultRequestsPerMinute.Primitive.Value);
            if (descriptor.MaxRequestsPerMinute.Primitive.Value != int.MaxValue)
            {
                candidates.Add(descriptor.MaxRequestsPerMinute.Primitive.Value);
            }
        }

        var options = candidates.Where(r => r >= 1 && r <= ceiling).Take(6).ToList();
        if (options.Count == 0)
        {
            options.Add(Math.Max(1, ceiling));
        }

        return options;
    }

    private List<View> BuildScanSettingsRows()
    {
        var intervalOptions = PollIntervalOptions();
        var intervalSeg = new SegmentedControl(intervalOptions.Select(s => $"{s}ث").ToArray());
        var intervalValues = intervalOptions.ToArray();
        var storedInterval = Math.Clamp(_settingsVm.PollIntervalSeconds, 0, int.MaxValue);
        intervalSeg.SelectedIndexChanged += (_, index) =>
        {
            if (_suppressControlEvents)
            {
                return;
            }

            _settingsVm.PollIntervalSeconds = intervalValues[Math.Clamp(index, 0, intervalValues.Length - 1)];
            _haptics?.Selection();
        };

        var floor = ActiveDescriptor?.MinSafePollIntervalSeconds.Primitive.Value ?? 10;
        var intervalSubtitle = floor > 15
            ? $"الفاصل الزمني بين دورات التحقق · حد أدنى آمن {floor} ثانية لهذا المصدر"
            : "الفاصل الزمني بين دورات التحقق";

        var parallelValues = new[] { 1, 2, 3, 5 };
        var parallelSeg = new SegmentedControl(["1", "2", "3", "5"]);
        parallelSeg.SetSelectedIndexSilent(Array.FindIndex(parallelValues, v => v == Math.Clamp(_settingsVm.MaxConcurrentDetailFetches, 1, 5)));
        parallelSeg.SelectedIndexChanged += (_, index) =>
        {
            if (_suppressControlEvents)
            {
                return;
            }

            _settingsVm.MaxConcurrentDetailFetches = parallelValues[Math.Clamp(index, 0, parallelValues.Length - 1)];
            _haptics?.Selection();
        };

        var rateOptions = RateOptions();
        var rateValues = rateOptions.ToArray();
        var rateSeg = new SegmentedControl(rateOptions.Select(r => $"{r}/د").ToArray());
        rateSeg.SetSelectedIndexSilent(Math.Max(0, Array.FindIndex(rateValues, v => v == Math.Clamp(_settingsVm.RequestsPerMinute, 1, int.MaxValue))));
        rateSeg.SelectedIndexChanged += (_, index) =>
        {
            if (_suppressControlEvents)
            {
                return;
            }

            _settingsVm.RequestsPerMinute = rateValues[Math.Clamp(index, 0, rateValues.Length - 1)];
            _haptics?.Selection();
        };

        intervalSeg.SetSelectedIndexSilent(Math.Max(0, Array.FindIndex(intervalValues, v => v == storedInterval)));
        return
        [
            SegmentedRow("وتيرة الفحص", intervalSubtitle, intervalSeg),
            NavRow(FaGlyph.Filter, "معاملات الفحص", "باراميترات URL إضافية تُمرَّر لصفحة مشاريع المنصة", () => _ = EditQueryParamsAsync(), trailing: WithChevron(_querySummaryLabel)),
            SegmentedRow("الطلبات المتوازية", "عدد الاستعلامات المنفذة معًا", parallelSeg),
            SegmentedRow("الوتيرة القصوى", "سقف الطلبات في الدقيقة للمنصة النشطة", rateSeg),
            ToggleRow("الطلبات الآمنة", _settingsVm.SafeRequestsHintText, () => _settingsVm.SafeRequests, on => _settingsVm.SafeRequests = on),
        ];
    }

    private List<View> BuildAlertRows()
    {
        var rows = new List<View>
        {
            ToggleRow("تنبيهات هذه المنصة", "إشعارات فورية عند اكتشاف مشاريع جديدة",
                () => _settingsVm.SourceNotificationsEnabled, on => _settingsVm.SourceNotificationsEnabled = on),
            ToggleRow("تجميع التنبيهات", "دمج الاكتشافات المتقاربة في تنبيه واحد",
                () => _settingsVm.NotificationGroupingEnabled, on => _settingsVm.NotificationGroupingEnabled = on),
        };

        if (_settingsVm.NotificationGroupingEnabled)
        {
            rows.Add(NavRow(FaGlyph.RectangleList, "نمط التجميع", GroupingModeTitle(_settingsVm.GroupingMode), () => _ = PickGroupingModeAsync(), trailing: WithChevron(_groupingModeLabel)));
            if (_settingsVm.GroupingMode != NotificationGroupingMode.EndOfMinute)
            {
                rows.Add(NavRow(FaGlyph.Clock, "عتبة التجميع", GroupingThresholdSummary(), () => _ = EditGroupingThresholdAsync(), trailing: WithChevron(_groupingThresholdLabel)));
            }
        }

        rows.Add(ToggleRow("تذكر آخر منصة", "استعادة آخر منصة مفتوحة عند تشغيل التطبيق",
            () => _settingsVm.RememberLastSource, on => _settingsVm.RememberLastSource = on));
        rows.Add(ToggleRow("تنزيل المرفقات", "حفظ صور وملفات المشروع محليًا",
            () => _settingsVm.IncludeAssets, on => _settingsVm.IncludeAssets = on));
        return rows;
    }

    /// <summary>
    /// Source-contributed toggle rows (plan 3.3): rendered straight from
    /// <see cref="SourceContributionRegistry"/> + <see cref="SettingsCatalog.Compose"/> so a
    /// module's own switches appear with zero shared-code edits. Non-toggle shapes are skipped —
    /// the mobile page only hosts simple switches today.
    /// </summary>
    private List<View> BuildContributedRows()
    {
        var rows = new List<View>();
        var descriptor = ActiveDescriptor;
        if (descriptor is null)
        {
            return rows;
        }

        var contribs = _contributions.SettingsContribsFor(descriptor.Id);
        if (contribs.Count == 0)
        {
            return rows;
        }

        var composed = SettingsCatalog.Compose(descriptor, contribs).Descriptors;
        var builtinKeys = SettingsCatalog.BuiltinByKey.Keys.ToHashSet();
        var activeSource = _globalStatus.ActiveSource;

        foreach (var row in composed
                     .Where(d => d.Shape == SettingsShape.Toggle
                         && !builtinKeys.Contains(d.Key)
                         && d.Visible.Value
                         && EvaluateVisibilityFlag(d.VisibilityFlag, descriptor))
                     .OrderBy(d => d.Order.Value))
        {
            var fallback = row.DefaultLiteral is { Length: > 0 } lit
                && bool.TryParse(lit.ToString(), out var parsed) && parsed;
            var initial = _settings.ReadScoped(row.Scope, activeSource, row.Key, fallback);
            var captured = row;
            var toggle = CreateToggle(initial);
            toggle.Toggled += (_, on) =>
            {
                if (_suppressControlEvents)
                {
                    return;
                }

                DeferredPreferences.SetScoped(_settings, captured.Scope, activeSource, captured.Key, on);
                _contribToggles[captured.Key] = toggle;
                _haptics?.Selection();
            };
            _contribToggles[row.Key] = toggle;
            _toggleBindings.Add((toggle, () => _settings.ReadScoped(captured.Scope, activeSource, captured.Key, fallback)));
            rows.Add(ToggleRowWithControl(row.LabelAr.Value, row.HintAr?.Value, toggle));
        }

        return rows;
    }

    private static bool EvaluateVisibilityFlag(PlainString flag, ISourceDescriptor source) => flag.Value switch
    {
        "" => true,
        "NeedsSessionForFullEnrichment" => source.Capabilities.NeedsSessionForFullEnrichment.Value,
        "WorksWithoutSession" => !source.Capabilities.NeedsSessionForFullEnrichment.Value,
        "HasSupervisedFlag" => source.Capabilities.HasSupervisedFlag.Value,
        "HasCurrencySuffix" => !string.IsNullOrEmpty(source.CurrencySuffix.Value),
        "HasTokenMint" => CurrentPlatform.Current is AppPlatform.Windows or AppPlatform.Android or AppPlatform.iOS,
        "Never" => false,
        _ => true,
    };

    private List<View> BuildBackgroundRows()
    {
        var rows = new List<View>();
        var controller = _bgController;
        if (controller is null)
        {
            return rows;
        }

        if (controller.Capabilities.SupportsModeSwitching.Value)
        {
            var modeOptions = new List<(MobileBackgroundMode Mode, string Label)>();
            if (controller.Capabilities.SupportsPersistentService.Value)
            {
                modeOptions.Add((MobileBackgroundMode.SideloadPersistent, "مستمر (خدمة أمامية)"));
            }

            modeOptions.Add((MobileBackgroundMode.StoreCompliant, "موفّر للمتاجر (مهام دورية)"));

            var current = controller.ActiveMode;
            var currentLabel = modeOptions.FirstOrDefault(o => o.Mode == current).Label;
            rows.Add(NavRow(FaGlyph.Bolt, "وضع التشغيل الخلفي",
                string.IsNullOrEmpty(currentLabel) ? current.ToString() : currentLabel,
                () => _ = PickBackgroundModeAsync(controller, modeOptions),
                trailing: CreateChevron()));

            if (!controller.IsBatteryOptimizationIgnored.Value
                && controller.Capabilities.SupportsBatteryExemption.Value)
            {
                rows.Add(NavRow(FaGlyph.Plug, "تحسين البطارية",
                    "اطلب استثناءً من قيود البطارية لضمان استمرارية الفحص",
                    async () =>
                    {
                        var result = await controller.RequestBatteryOptimizationExemptionAsync();
                        if (result.IsOk.Value)
                        {
                            _haptics?.Selection();
                        }
                    },
                    trailing: CreateChevron()));
            }
        }
        else if (controller.Capabilities.UnsupportedReasonAr is { } reason)
        {
            rows.Add(NavRow(FaGlyph.Bolt, "التشغيل في الخلفية", reason.Value, () => { }, trailing: CreateChevron()));
        }

        if (controller.IsUserStopped.Value)
        {
            rows.Add(NavRow(FaGlyph.Play, "الفحص متوقف مؤقتًا",
                "أوقف الفحص من الإشعار أو الإعدادات — استأنف الآن",
                () =>
                {
                    _pollController.SetPollingActive(PlainBool.True);
                    _haptics?.Selection();
                },
                trailing: CreateChevron()));
        }

        return rows;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MorePage.PickBackgroundModeAsync")]
    private async Task PickBackgroundModeAsync(
        IMobileBackgroundPollController controller,
        IReadOnlyList<(MobileBackgroundMode Mode, string Label)> modeOptions)
    {
        if (_isSheetOpen)
        {
            return;
        }

        _isSheetOpen = true;
        try
        {
            var picked = await DisplayActionSheetAsync(
                "وضع التشغيل الخلفي", "إلغاء", null,
                modeOptions.Select(o => o.Label).ToArray());
            var chosen = modeOptions.FirstOrDefault(o => string.Equals(o.Label, picked, StringComparison.Ordinal));
            if (chosen.Label is null)
            {
                return;
            }

            var applied = controller.SetMode(chosen.Mode);
            if (applied.IsOk.Value)
            {
                _haptics?.Selection();
                RefreshDynamicState();
            }
            else if (_toast is not null)
            {
                await _toast.ShowAsync("تعذّر تغيير وضع التشغيل الخلفي");
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MorePage.PickBackgroundMode"), ex);
        }
        finally
        {
            _isSheetOpen = false;
        }
    }

    private void RefreshSegmentsAndQuery()
    {
        _suppressControlEvents = true;
        try
        {
            var query = _settingsVm.QueryParams;
            _querySummaryLabel.Text = string.IsNullOrWhiteSpace(query)
                ? "افتراضي"
                : (query.Length <= 24 ? query : query[..24] + "…");
            _groupingModeLabel.Text = GroupingModeTitle(_settingsVm.GroupingMode);
            _groupingThresholdLabel.Text = GroupingThresholdSummary();
        }
        finally
        {
            _suppressControlEvents = false;
        }
    }

    private static string GroupingModeTitle(NotificationGroupingMode mode) => mode switch
    {
        NotificationGroupingMode.AfterMinutes => "بعد مدة زمنية",
        NotificationGroupingMode.AfterCount => "بعد عدد مشاريع",
        _ => "نهاية الدقيقة",
    };

    private string GroupingThresholdSummary()
    {
        var value = _settingsVm.GroupingThreshold;
        return _settingsVm.GroupingMode == NotificationGroupingMode.AfterCount
            ? $"{value} مشاريع"
            : $"{value} دقيقة";
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MorePage.EditQueryParamsAsync")]
    private async Task EditQueryParamsAsync()
    {
        if (_isSheetOpen)
        {
            return;
        }

        _isSheetOpen = true;
        try
        {
            var result = await DisplayPromptAsync(
                "معاملات الفحص",
                $"باراميترات URL إضافية تُمرَّر لصفحة مشاريع {_settingsVm.ActiveSourceName} (مثل: category=software-dev). اترك الحقل فارغًا للرجوع إلى الافتراضي.",
                "حفظ",
                "إلغاء",
                placeholder: "مثال: category=software-dev",
                initialValue: _settingsVm.QueryParams);
            if (result is null)
            {
                return;
            }

            _settingsVm.QueryParams = result.Trim();
            RefreshSegmentsAndQuery();
            _haptics?.Selection();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MorePage.EditQueryParams"), ex);
        }
        finally
        {
            _isSheetOpen = false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MorePage.PickGroupingModeAsync")]
    private async Task PickGroupingModeAsync()
    {
        if (_isSheetOpen)
        {
            return;
        }

        _isSheetOpen = true;
        try
        {
            var labels = new[] { "نهاية الدقيقة", "بعد مدة زمنية", "بعد عدد مشاريع" };
            var picked = await DisplayActionSheetAsync("نمط التجميع", "إلغاء", null, labels);
            if (string.IsNullOrWhiteSpace(picked) || string.Equals(picked, "إلغاء", StringComparison.Ordinal))
            {
                return;
            }

            _settingsVm.GroupingMode = picked switch
            {
                "بعد مدة زمنية" => NotificationGroupingMode.AfterMinutes,
                "بعد عدد مشاريع" => NotificationGroupingMode.AfterCount,
                _ => NotificationGroupingMode.EndOfMinute,
            };
            RefreshSegmentsAndQuery();
            _ = RebuildBodyForThresholdVisibilityAsync();
            _haptics?.Selection();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MorePage.PickGroupingMode"), ex);
        }
        finally
        {
            _isSheetOpen = false;
        }
    }

    private async Task RebuildBodyForThresholdVisibilityAsync()
    {
        await Task.Yield();
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _bodyDirty = true;
            RefreshDynamicState();
        });
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MorePage.EditGroupingThresholdAsync")]
    private async Task EditGroupingThresholdAsync()
    {
        if (_isSheetOpen)
        {
            return;
        }

        _isSheetOpen = true;
        try
        {
            var isCount = _settingsVm.GroupingMode == NotificationGroupingMode.AfterCount;
            var presets = isCount ? new[] { "3", "5", "10", "20" } : new[] { "1", "2", "5", "10", "15", "30", "60" };
            var picked = await DisplayActionSheetAsync(
                "عتبة التجميع",
                "إلغاء",
                null,
                presets);
            if (string.IsNullOrWhiteSpace(picked) || string.Equals(picked, "إلغاء", StringComparison.Ordinal))
            {
                return;
            }

            if (int.TryParse(picked, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0)
            {
                _settingsVm.GroupingThreshold = value;
                RefreshSegmentsAndQuery();
                _haptics?.Selection();
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MorePage.EditGroupingThreshold"), ex);
        }
        finally
        {
            _isSheetOpen = false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MorePage_OpenPlatformsManagerAsync")]
    private async Task OpenPlatformsManagerAsync()
    {
        if (_isSheetOpen || _sheetService is null)
        {
            return;
        }

        _isSheetOpen = true;
        try
        {
            await _sheetService.ShowPlatformsManagerAsync(() =>
            {
                RefreshDynamicState();
                if (_toast is not null)
                {
                    _ = _toast.ShowAsync("تم تحديث حالة المنصات");
                }
            });
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MorePage.OpenPlatformsManager"), ex);
        }
        finally
        {
            _isSheetOpen = false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MorePage_OpenSessionCookieAsync")]
    private async Task OpenSessionCookieAsync()
    {
        if (_isSheetOpen || _sheetService is null)
        {
            return;
        }

        _isSheetOpen = true;
        try
        {
            await _sheetService.ShowSessionCookieAsync(_globalStatus.ActiveSource);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MorePage.OpenSessionCookie"), ex);
        }
        finally
        {
            _isSheetOpen = false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MorePage_ConfirmClearLocalDataAsync")]
    private async Task ConfirmClearLocalDataAsync()
    {
        if (_isSheetOpen)
        {
            return;
        }

        _isSheetOpen = true;
        try
        {
            _haptics?.NotifyWarning();
            var confirmed = _sheetService is not null
                ? await _sheetService.ShowConfirmAsync(
                    "مسح البيانات المحلية",
                    "سيتم حذف المشاريع المؤرشفة والمحفوظات والمرفقات المحفوظة على هذا الجهاز. ستبقى إعداداتك وملفك الشخصي وجلسات المنصات محفوظة. لا يمكن التراجع عن هذا الإجراء.",
                    "مسح البيانات",
                    "إلغاء",
                    isDestructive: true)
                : await DisplayAlertAsync(
                    "مسح البيانات المحلية",
                    "سيتم حذف المشاريع المؤرشفة والمحفوظات والمرفقات. ستبقى إعداداتك وملفك الشخصي وجلسات المنصات محفوظة. لا يمكن التراجع عن هذا الإجراء.",
                    "مسح البيانات",
                    "إلغاء");

            if (!confirmed)
            {
                return;
            }

            if (_projects is not null)
            {
                var cleared = await _projects.ClearAllAsync();
                if (!cleared.IsOk.Value)
                {
                    InteractionLogger.Failure(PlainString.From("MorePage.ClearLocalData"), cleared.Error);
                    if (_toast is not null)
                    {
                        await _toast.ShowAsync("تعذّر مسح البيانات، حاول مرة أخرى");
                    }

                    return;
                }
            }

            // SavedProjectsStore logs its own Failure on a rejected clear — no second report here.
            _ = await _saved.ClearAllAsync();

            _notifications?.ClearHistory();

            if (_feedStore is not null)
            {
                foreach (var source in _registry.All)
                {
                    _ = _feedStore.RefreshAsync(source.Id);
                }
            }

            try
            {
                var attachmentsDir = AppPaths.AttachmentsDirectory;
                if (Directory.Exists(attachmentsDir))
                {
                    Directory.Delete(attachmentsDir, recursive: true);
                }
            }
            catch (Exception ex)
            {
                InteractionLogger.Fault(PlainString.From("MorePage.ClearLocalData.Attachments"), ex);
            }

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                RefreshCounts();
                _haptics?.NotifySuccess();
            });
            if (_toast is not null)
            {
                await _toast.ShowAsync("تم مسح البيانات المحلية بنجاح");
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MorePage.ClearLocalData"), ex);
        }
        finally
        {
            _isSheetOpen = false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MorePage_NavigateRelativeAsync")]
    private async Task NavigateRelativeAsync(string route)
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
            InteractionLogger.Fault(PlainString.From("MorePage.NavigateRelative"), ex);
        }
        finally
        {
            _isNavigating = false;
        }
    }
}

/// <summary>Pill segmented control styled strictly via dynamic theme and brand tokens.</summary>
public sealed class SegmentedControl : Border
{
    private readonly List<Border> _buttons = [];
    private readonly List<Label> _labels = [];
    private int _selected;

    public event EventHandler<int>? SelectedIndexChanged;

    public int SelectedIndex
    {
        get => _selected;
        set
        {
            if (_selected == value)
            {
                return;
            }

            _selected = value;
            ApplySelection(notify: true);
        }
    }

    public SegmentedControl(IReadOnlyList<string> options)
    {
        StrokeThickness = 1;
        StrokeShape = new RoundRectangle { CornerRadius = 10 };
        Padding = new Thickness(3);
        SetDynamicResource(BackgroundColorProperty, "SurfaceElevated");
        SetDynamicResource(StrokeProperty, "HairlineBrush");

        var row = new HorizontalStackLayout { Spacing = 2 };
        foreach (var option in options)
        {
            var label = new Label
            {
                Text = option,
                FontFamily = "TajawalBold",
                FontSize = 11.5,
                Padding = new Thickness(9, 5),
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            };
            label.SetDynamicResource(Label.TextColorProperty, "TextMuted");

            var btn = new Border
            {
                MinimumHeightRequest = 34,
                StrokeThickness = 0,
                BackgroundColor = Colors.Transparent,
                StrokeShape = new RoundRectangle { CornerRadius = 7 },
                Padding = new Thickness(0),
                Content = label,
            };
            btn.Behaviors.Add(new PressableEffect());

            var captured = _buttons.Count;
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => SelectedIndex = captured;
            btn.GestureRecognizers.Add(tap);

            _buttons.Add(btn);
            _labels.Add(label);
            row.Children.Add(btn);
        }

        Content = row;
        _selected = 0;
        ApplySelection(notify: false);
    }

    /// <summary>Updates selection state without raising <see cref="SelectedIndexChanged"/>.</summary>
    public void SetSelectedIndexSilent(int index)
    {
        var clamped = Math.Clamp(index, 0, Math.Max(0, _buttons.Count - 1));
        _selected = clamped;
        ApplySelection(notify: false);
    }

    private void ApplySelection(bool notify)
    {
        for (var i = 0; i < _buttons.Count; i++)
        {
            var active = i == _selected;
            if (active)
            {
                _buttons[i].SetDynamicResource(BackgroundColorProperty, "Brand");
                _labels[i].SetDynamicResource(Label.TextColorProperty, "OnBrand");
            }
            else
            {
                _buttons[i].RemoveDynamicResource(BackgroundColorProperty);
                _buttons[i].BackgroundColor = Colors.Transparent;
                _labels[i].SetDynamicResource(Label.TextColorProperty, "TextMuted");
            }
        }

        if (notify)
        {
            SelectedIndexChanged?.Invoke(this, _selected);
        }
    }
}
