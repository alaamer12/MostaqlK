using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Home.ViewModels;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Services;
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
    private static readonly (string Id, string Title, string Sub)[] ScanQueryOptions =
    [
        ("all", "كل المشاريع الجديدة", "عرض كل الاكتشافات دون تصفية"),
        ("unread", "غير المقروءة فقط", "إشعارات ومشاريع لم تُفتح بعد"),
        ("budget", "ذات ميزانية واضحة", "تصفية تلقائية للمشاريع ذات الميزانية المحددة"),
        ("custom", "استعلام مخصص", "كلمات مفتاحية ومنصات محددة — من شاشة المشاريع"),
    ];

    private static readonly SettingKey ScanQueryKey = SettingKey.From(PlainString.From("mostaqlk-scan-query"));
    private static readonly SettingKey InstantAlertsKey = SettingKey.From(PlainString.From("mostaqlk-ntf-instant"));
    private static readonly SettingKey IncludeAssetsKey = SettingKey.From(PlainString.From("mostaqlk-include-assets"));
    private static readonly SettingKey HideScoresKey = SettingKey.From(PlainString.From("mostaqlk-hide-scores"));
    private static readonly SettingKey NewProjectAlertsKey = SettingKey.From(PlainString.From("mostaqlk-ntf-new"));
    private static readonly SettingKey FailAlertsKey = SettingKey.From(PlainString.From("mostaqlk-ntf-fail"));
    private static readonly SettingKey DailyAlertsKey = SettingKey.From(PlainString.From("mostaqlk-ntf-daily"));
    private static readonly SettingKey SafeScanKey = SettingKey.From(PlainString.From("mostaqlk-safe-scan"));

    private readonly ISettingsRepository _settings;
    private readonly GlobalAppStatusService _globalStatus;
    private readonly ActivePipeline _activePipeline;
    private readonly SourceRegistry _registry;
    private readonly PlatformEnablement _platformEnablement;
    private readonly IBrandTokenProvider? _brandProvider;
    private readonly MobileChromeViewModel? _chrome;
    private readonly IMobileSheetService? _sheetService;
    private readonly IToastService? _toast;
    private readonly IHapticService? _haptics;
    private readonly IProjectRepository? _projects;

    private readonly Label _savedCountLabel;
    private readonly Label _alertsCountLabel;
    private readonly Label _sourcesCountLabel;
    private readonly Label _querySummaryLabel;
    private readonly SegmentedControl _intervalSeg;
    private readonly SegmentedControl _parallelSeg;
    private readonly SegmentedControl _rateSeg;
    private readonly SmoothToggleSwitch _darkSwitch;

    private bool _suppressControlEvents;
    private bool _isNavigating;
    private bool _isSheetOpen;

    public MorePage()
    {
        var services = IPlatformApplication.Current!.Services;
        _settings = services.GetRequiredService<ISettingsRepository>();
        _globalStatus = services.GetRequiredService<GlobalAppStatusService>();
        _activePipeline = services.GetRequiredService<ActivePipeline>();
        _registry = services.GetRequiredService<SourceRegistry>();
        _platformEnablement = services.GetRequiredService<PlatformEnablement>();
        _brandProvider = services.GetService<IBrandTokenProvider>();
        _chrome = services.GetService<MobileChromeViewModel>();
        _sheetService = services.GetService<IMobileSheetService>();
        _toast = services.GetService<IToastService>();
        _haptics = services.GetService<IHapticService>();
        _projects = services.GetService<IProjectRepository>();

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        _savedCountLabel = CreateBadgeLabel();
        _alertsCountLabel = CreateBadgeLabel();
        _sourcesCountLabel = CreateBadgeLabel();
        _querySummaryLabel = CreateBadgeLabel();

        _intervalSeg = new SegmentedControl(["15ث", "30ث", "60ث"]);
        _intervalSeg.SelectedIndexChanged += (_, index) =>
        {
            if (_suppressControlEvents)
            {
                return;
            }

            var seconds = new[] { 15, 30, 60 }[Math.Clamp(index, 0, 2)];
            _settings.SetGlobal(SettingsKeys.PollIntervalSeconds, seconds);
            _activePipeline.Poll.PollIntervalSeconds = PollIntervalSeconds.From(PlainInt.From(seconds));
            _haptics?.Selection();
        };

        _parallelSeg = new SegmentedControl(["1", "2", "3", "5"]);
        _parallelSeg.SelectedIndexChanged += (_, index) =>
        {
            if (_suppressControlEvents)
            {
                return;
            }

            var parallel = new[] { 1, 2, 3, 5 }[Math.Clamp(index, 0, 3)];
            _settings.SetGlobal(SettingsKeys.MaxConcurrentDetailFetches, parallel);
            _haptics?.Selection();
        };

        _rateSeg = new SegmentedControl(["30/د", "60/د", "120/د"]);
        _rateSeg.SelectedIndexChanged += (_, index) =>
        {
            if (_suppressControlEvents)
            {
                return;
            }

            var rate = new[] { 30, 60, 120 }[Math.Clamp(index, 0, 2)];
            _settings.Set(_globalStatus.ActiveSource, SettingsKeys.MaxRequestsPerMinute, rate);
            _haptics?.Selection();
        };

        _darkSwitch = CreateToggle(IsDarkTheme());
        _darkSwitch.Toggled += (_, on) => OnDarkToggled(on);

        var scroll = new ScrollView
        {
            Content = BuildBody(),
        };

        Content = new TabScaffold
        {
            Body = scroll,
        };
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        BrandPalette.PaletteChanged += OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged += OnPaletteOrThemeChanged;
        _globalStatus.PropertyChanged -= OnGlobalStatusPropertyChanged;
        _globalStatus.PropertyChanged += OnGlobalStatusPropertyChanged;
        SavedStore.Changed -= OnSavedStoreChanged;
        SavedStore.Changed += OnSavedStoreChanged;

        RefreshDynamicState();
    }

    protected override void OnDisappearing()
    {
        BrandPalette.PaletteChanged -= OnPaletteOrThemeChanged;
        ThemeTokens.TokensChanged -= OnPaletteOrThemeChanged;
        _globalStatus.PropertyChanged -= OnGlobalStatusPropertyChanged;
        SavedStore.Changed -= OnSavedStoreChanged;
        base.OnDisappearing();
    }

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
        stack.Children.Add(SettingsGroup(
        [
            SegmentedRow("وتيرة الفحص", "الفاصل الزمني بين دورات التحقق", _intervalSeg),
            NavRow(FaGlyph.Filter, "استعلام الفحص", "توجيه القائمة نحو تصفية محددة", () => _ = PickScanQueryAsync(), trailing: WithChevron(_querySummaryLabel)),
            SegmentedRow("الطلبات المتوازية", "عدد الاستعلامات المنفذة معًا", _parallelSeg),
            SegmentedRow("الوتيرة القصوى", "سقف الطلبات في الدقيقة للمنصة النشطة", _rateSeg),
            ToggleRow("وضع الفحص الآمن", "إيقاف مؤقت تلقائي عند استشعار قيود المنصة",
                _settings.GetGlobal(SafeScanKey, true),
                on => _settings.SetGlobal(SafeScanKey, on)),
        ]));

        // ---- التنبيهات والمرفقات ----
        stack.Children.Add(SectionHeading("التنبيهات والمرفقات"));
        stack.Children.Add(SettingsGroup(
        [
            ToggleRow("التنبيهات الفورية", null,
                _settings.GetGlobal(InstantAlertsKey, true),
                on => _settings.SetGlobal(InstantAlertsKey, on)),
            ToggleRow("تجميع التنبيهات", "دمج الاكتشافات المتقاربة في تنبيه واحد",
                _settings.GetGlobal(SettingsKeys.NotificationGroupingEnabled, true),
                on => _settings.SetGlobal(SettingsKeys.NotificationGroupingEnabled, on)),
            ToggleRow("تنزيل المرفقات", "حفظ صور وملفات المشروع محليًا",
                _settings.GetGlobal(IncludeAssetsKey, false),
                on => _settings.SetGlobal(IncludeAssetsKey, on)),
            ToggleRow("مشاريع جديدة", "تنبيه فوري عند اكتشاف مشروع مطابق",
                _settings.GetGlobal(NewProjectAlertsKey, true),
                on => _settings.SetGlobal(NewProjectAlertsKey, on)),
            ToggleRow("فشل الإثراء", "تنبيه عند تعذر جلب تفاصيل مشروع",
                _settings.GetGlobal(FailAlertsKey, true),
                on => _settings.SetGlobal(FailAlertsKey, on)),
            ToggleRow("الملخص اليومي", "تقرير يومي بعدد المشاريع المكتشفة",
                _settings.GetGlobal(DailyAlertsKey, false),
                on => _settings.SetGlobal(DailyAlertsKey, on)),
        ]));

        // ---- المنصات والمظهر ----
        stack.Children.Add(SectionHeading("المنصات والمظهر"));
        var sourcesRow = NavRow(FaGlyph.LayerGroup, "المنصات", "التبديل بين المنصات المسجلة وتفعيلها", () => _ = OpenSourceSwitcherAsync(), trailing: WithChevron(_sourcesCountLabel));
        stack.Children.Add(SettingsGroup(
        [
            sourcesRow,
            ToggleRow("إظهار مؤشر الفوز", null,
                !_settings.GetGlobal(HideScoresKey, false),
                on => _settings.SetGlobal(HideScoresKey, !on)),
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

    private View ToggleRow(string title, string? subtitle, bool initialValue, Action<bool> onChanged)
    {
        var toggle = CreateToggle(initialValue);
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
        tap.Tapped += (_, _) => toggle.IsOn = !toggle.IsOn;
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
        RefreshCounts();
        RefreshSegmentsAndQuery();
        SyncDarkToggle();
    }

    private void RefreshCounts()
    {
        _savedCountLabel.Text = SavedStore.Count().ToString(CultureInfo.InvariantCulture);
        _alertsCountLabel.Text = _globalStatus.UnreadNotificationCount.Value.ToString(CultureInfo.InvariantCulture);
        var enabledCount = _registry.All.Count(d => _platformEnablement.IsEnabled(d.Id).Value);
        _sourcesCountLabel.Text = $"{enabledCount.ToString(CultureInfo.InvariantCulture)} مفعّلة";
    }

    private void RefreshSegmentsAndQuery()
    {
        _suppressControlEvents = true;
        try
        {
            var interval = _settings.GetGlobal(SettingsKeys.PollIntervalSeconds, 30);
            _intervalSeg.SetSelectedIndexSilent(interval <= 15 ? 0 : interval <= 30 ? 1 : 2);

            var parallel = _settings.GetGlobal(SettingsKeys.MaxConcurrentDetailFetches, 2);
            _parallelSeg.SetSelectedIndexSilent(parallel <= 1 ? 0 : parallel <= 2 ? 1 : parallel <= 3 ? 2 : 3);

            var rate = _settings.Get(_globalStatus.ActiveSource, SettingsKeys.MaxRequestsPerMinute, 60);
            _rateSeg.SetSelectedIndexSilent(rate <= 30 ? 0 : rate <= 60 ? 1 : 2);

            var currentQuery = _settings.GetGlobal(ScanQueryKey, "all");
            var match = ScanQueryOptions.FirstOrDefault(o => string.Equals(o.Id, currentQuery, StringComparison.Ordinal));
            _querySummaryLabel.Text = string.IsNullOrEmpty(match.Title) ? ScanQueryOptions[0].Title : match.Title;
        }
        finally
        {
            _suppressControlEvents = false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MorePage_PickScanQueryAsync")]
    private async Task PickScanQueryAsync()
    {
        if (_isSheetOpen)
        {
            return;
        }

        _isSheetOpen = true;
        try
        {
            var labels = ScanQueryOptions.Select(o => o.Title).ToArray();
            var picked = await DisplayActionSheetAsync("استعلام الفحص", "إلغاء", null, labels);
            if (string.IsNullOrWhiteSpace(picked) || string.Equals(picked, "إلغاء", StringComparison.Ordinal))
            {
                return;
            }

            var selected = ScanQueryOptions.FirstOrDefault(o => string.Equals(o.Title, picked, StringComparison.Ordinal));
            if (string.IsNullOrEmpty(selected.Id))
            {
                return;
            }

            _settings.SetGlobal(ScanQueryKey, selected.Id);
            _querySummaryLabel.Text = selected.Title;
            _haptics?.Selection();
            if (_toast is not null)
            {
                await _toast.ShowAsync($"تم ضبط استعلام الفحص: {selected.Title}");
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MorePage.PickScanQuery"), ex);
        }
        finally
        {
            _isSheetOpen = false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MorePage_OpenSourceSwitcherAsync")]
    private async Task OpenSourceSwitcherAsync()
    {
        if (_isSheetOpen || _sheetService is null)
        {
            return;
        }

        _isSheetOpen = true;
        try
        {
            await _sheetService.ShowSourceSwitcherAsync(
                _globalStatus.ActiveSource,
                async source =>
                {
                    if (_brandProvider?.CurrentSource != source)
                    {
                        SourceMorphTransition.Run(
                            _sourcesCountLabel,
                            null,
                            () => SourceMorph.ApplyOptimistic(_settings, _globalStatus, _brandProvider, source),
                            SourceMorphTransition.SourceMorphDurationMs);
                    }

                    RefreshDynamicState();
                    if (_toast is not null && _registry.TryGet(source, out var desc).Value)
                    {
                        await _toast.ShowAsync($"تم التبديل إلى {desc.DisplayNameAr.Value}");
                    }
                });
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MorePage.OpenSourceSwitcher"), ex);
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
                    "سيتم حذف جميع البيانات المحلية المحفوظة على هذا الجهاز: المشاريع المؤرشفة والمحفوظات. لا يمكن التراجع عن هذا الإجراء.",
                    "مسح البيانات",
                    "إلغاء",
                    isDestructive: true)
                : await DisplayAlertAsync(
                    "مسح البيانات المحلية",
                    "سيتم حذف جميع البيانات المحلية المحفوظة على هذا الجهاز. لا يمكن التراجع عن هذا الإجراء.",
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
                    InteractionLogger.Fault(PlainString.From("MorePage.ClearLocalData"), new InvalidOperationException(cleared.Error.InternalMessage.Value));
                    if (_toast is not null)
                    {
                        await _toast.ShowAsync("تعذّر مسح البيانات، حاول مرة أخرى");
                    }

                    return;
                }
            }

            SavedStore.Clear();
            RefreshCounts();
            _haptics?.NotifySuccess();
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
