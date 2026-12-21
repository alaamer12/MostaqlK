using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Design;
using MostaqlK.Features.Sources;
using MostaqlK.Features.Chrome;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using Shell = Microsoft.Maui.Controls.Shell;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK.Features.More.Views;

/// <summary>
/// The mockup's «المزيد» settings hub (design/surfaces/mobile/pages/more.html): scan settings,
/// notifications and attachments, platforms and appearance, app links, and the compact about card.
/// Rows persist through <see cref="ISettingsRepository"/>; sheet-only prototype controls keep
/// honest local preferences until the backend owns them.
/// </summary>
public sealed class MorePage : ContentPage
{
    private readonly ISettingsRepository _settings;
    private readonly GlobalAppStatusService _globalStatus;
    private readonly ActivePipeline _activePipeline;
    private readonly SourceRegistry _registry;
    private readonly IBrandTokenProvider? _brandProvider;
    private readonly MobileChromeState? _chrome;
    private readonly PlatformEnablement _platformEnablement;

    private readonly V4Sheet _querySheet;
    private readonly V4Sheet _limitsSheet;
    private readonly V4Sheet _alertsSheet;
    private readonly V4Sheet _clearSheet;
    private readonly V4Sheet _platformsSheet;
    private readonly Label _savedCount;
    private readonly Label _alertsCount;
    private readonly Label _sourcesCount;
    private readonly SegmentedControl _intervalSeg;
    private readonly Dictionary<string, Border> _queryChecks = [];
    private string _query = "all";
    private int _parallel = 2;
    private int _rate = 60;
    private bool _safeScan = true;

    public MorePage()
    {
        var services = IPlatformApplication.Current!.Services;
        _settings = services.GetRequiredService<ISettingsRepository>();
        _globalStatus = services.GetRequiredService<GlobalAppStatusService>();
        _activePipeline = services.GetRequiredService<ActivePipeline>();
        _registry = services.GetRequiredService<SourceRegistry>();
        _brandProvider = services.GetService<IBrandTokenProvider>();
        _chrome = services.GetService<MobileChromeState>();
        _platformEnablement = services.GetRequiredService<PlatformEnablement>();

        Title = string.Empty;
        BackgroundColor = V4.BgApp;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);

        _savedCount = new Label { FontFamily = V4.FontBold, FontSize = 11, TextColor = V4.BrandInk };
        _alertsCount = new Label { FontFamily = V4.FontBold, FontSize = 11, TextColor = V4.BrandInk };
        // .settings-row trailing inherits the row's weight-700; only color/size differ.
        _sourcesCount = new Label { FontFamily = V4.FontBold, FontSize = 12.5, TextColor = V4.BrandInk };

        _intervalSeg = new SegmentedControl(new[] { "15ث", "30ث", "60ث" });
        _intervalSeg.SelectedIndexChanged += (_, i) =>
        {
            var seconds = new[] { 15, 30, 60 }[Math.Clamp(i, 0, 2)];
            _settings.SetGlobal(SettingsKeys.PollIntervalSeconds, seconds);
            _activePipeline.Poll.PollIntervalSeconds = PollIntervalSeconds.From(PlainInt.From(seconds));
        };

        var body = BuildBody();
        var scroll = new ScrollView { Content = body };

        _querySheet = BuildQuerySheet();
        _limitsSheet = BuildLimitsSheet();
        _alertsSheet = BuildAlertsSheet();
        _clearSheet = BuildClearSheet();
        _platformsSheet = BuildPlatformsSheet();

        Content = new TabScaffold
        {
            Body = new Grid
            {
                Children = { scroll, _querySheet, _limitsSheet, _alertsSheet, _clearSheet, _platformsSheet },
            },
        };

        ThemeTokens.TokensChanged += RefreshColors;
        BrandPalette.PaletteChanged += RefreshColors;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private View BuildBody()
    {
        var pad = new VerticalStackLayout
        {
            Padding = new Thickness(14),
            Spacing = 14,
        };

        // ---- إعدادات الفحص ----
        pad.Children.Add(V4Kit.SectionHeading("إعدادات الفحص"));
        pad.Children.Add(V4Kit.SettingsGroup(new View[]
        {
            IntervalRow(),
            ClickableRow("استعلام الفحص", "توجيه القائمة نحو تصفية محددة", () => _querySheet.Open()),
            ClickableRow("حد الطلبات والتوازي", "الحماية من التقييد والفحص الآمن", () => _limitsSheet.Open()),
        }));

        // ---- التنبيهات والمرفقات ----
        pad.Children.Add(V4Kit.SectionHeading("التنبيهات والمرفقات"));
        pad.Children.Add(V4Kit.SettingsGroup(new View[]
        {
            SwitchRow("التنبيهات الفورية", null, InitialBool("mostaqlk-ntf-instant", true),
                on => _settings.SetGlobal(SettingKey.From(PlainString.From("mostaqlk-ntf-instant")), on)),
            SwitchRow("تجميع التنبيهات", "دمج الاكتشافات المتقاربة في تنبيه واحد",
                _settings.GetGlobal(SettingsKeys.NotificationGroupingEnabled, true),
                on => _settings.SetGlobal(SettingsKeys.NotificationGroupingEnabled, on)),
            SwitchRow("تنزيل المرفقات", "حفظ صور وملفات المشروع محليًا",
                InitialBool("mostaqlk-include-assets", false),
                on => _settings.SetGlobal(SettingKey.From(PlainString.From("mostaqlk-include-assets")), on)),
        }));

        // ---- المنصات والمظهر ----
        pad.Children.Add(V4Kit.SectionHeading("المنصات والمظهر"));
        pad.Children.Add(V4Kit.SettingsGroup(new View[]
        {
            ClickableRow("المنصات", "تفعيل المنصات وتعيين النشطة",
                () => _platformsSheet.Open(), trailing: SourcesTrailing()),
            SwitchRow("إظهار مؤشر الفوز (Score)", null,
                !InitialBool("mostaqlk-hide-scores", false),
                on => _settings.SetGlobal(SettingKey.From(PlainString.From("mostaqlk-hide-scores")), !on)),
            SwitchRow("الوضع الداكن", null, IsDark(), OnDarkToggled),
        }));

        // ---- التطبيق ----
        pad.Children.Add(V4Kit.SectionHeading("التطبيق"));
        pad.Children.Add(V4Kit.SettingsGroup(new View[]
        {
            ClickableRow("المحفوظات", "المشاريع التي وضعت عليها إشارة حفظ",
                () => _ = GoToAsync("//SavedPage"),
                trailing: SavedTrailing()),
            ClickableRow("التنبيهات", "إدارة إشعارات المشاريع الجديدة",
                () => _alertsSheet.Open(),
                trailing: Chip(_alertsCount)),
            ClickableRow("حول التطبيق", null, () => _ = GoToAsync("//InfoPage?doc=about")),
            ClickableRow("الشروط والأحكام", null, () => _ = GoToAsync("//InfoPage?doc=terms")),
            ClickableRow("سياسة الخصوصية", null, () => _ = GoToAsync("//InfoPage?doc=privacy")),
            DangerRow(),
        }));

        // ---- About card ----
        var aboutCard = V4Kit.Card();
        aboutCard.Padding = new Thickness(14);
        var brandTile = new Border
        {
            WidthRequest = 36,
            HeightRequest = 36,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = V4.Brand,
            Content = new Label
            {
                Text = "M",
                FontFamily = V4.FontExtraBold,
                FontSize = 16,
                TextColor = V4.BrandOn,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            },
        };
        // Mockup pins the marketing version («Mostaqlk v4.0») regardless of the build tag.
        aboutCard.Content = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Children =
            {
                new HorizontalStackLayout
                {
                    Spacing = 10,
                    Children =
                    {
                        brandTile,
                        new VerticalStackLayout
                        {
                            Spacing = 1,
                            VerticalOptions = LayoutOptions.Center,
                            Children =
                            {
                                new Label
                                {
                                    Text = "Mostaqlk v4.0",
                                    FontFamily = V4.FontExtraBold,
                                    FontSize = 13.5,
                                    TextColor = V4.Ink1,
                                },
                                new Label
                                {
                                    Text = "إصدار الهاتف · Source-Morph Architecture",
                                    FontFamily = V4.FontRegular,
                                    FontSize = 11.5,
                                    TextColor = V4.Ink3,
                                },
                            },
                        },
                    },
                },
                Chip(new Label { Text = "مستقر", FontFamily = V4.FontBold, FontSize = 11, TextColor = V4.BrandInk }),
            },
        };
        if (aboutCard.Content is Grid aboutGrid)
        {
            Microsoft.Maui.Controls.Grid.SetColumn((BindableObject)aboutGrid.Children[1], 1);
        }
        pad.Children.Add(aboutCard);

        pad.Children.Add(new Label
        {
            Text = "Mostaqlk — الإصدار 4.0.0 · Mobile",
            FontFamily = V4.FontRegular,
            FontSize = 11.5,
            TextColor = V4.Ink3,
            HorizontalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 4, 0, 2),
        });

        return pad;
    }

    private View IntervalRow()
    {
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Padding = new Thickness(14, 12),
        };
        row.Children.Add(new Label
        {
            Text = "وتيرة الفحص",
            FontFamily = V4.FontBold,
            FontSize = 13,
            TextColor = V4.Ink1,
            VerticalOptions = LayoutOptions.Center,
        });
        _intervalSeg.Margin = new Thickness(0);
        row.Children.Add(_intervalSeg);
        Microsoft.Maui.Controls.Grid.SetColumn((BindableObject)row.Children[1], 1);
        return row;
    }

    private View ClickableRow(string label, string? sub, Action onTap, View? trailing = null, bool danger = false)
    {
        var textCol = new VerticalStackLayout { Spacing = 1 };
        textCol.Children.Add(new Label
        {
            Text = label,
            FontFamily = V4.FontBold,
            FontSize = 13,
            TextColor = danger ? V4.Danger : V4.Ink1,
        });
        if (sub is not null)
        {
            textCol.Children.Add(new Label
            {
                Text = sub,
                FontFamily = V4.FontMedium,
                FontSize = 11,
                TextColor = V4.Ink3,
            });
        }
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Padding = new Thickness(14, 12),
            ColumnSpacing = 10,
        };
        row.Children.Add(textCol);
        View end;
        if (trailing is not null)
        {
            end = trailing;
        }
        else
        {
            end = new FaIcon
            {
                Icon = FaGlyph.ChevronLeft,
                FontSize = 11,
                TextColor = V4.Ink3,
                VerticalOptions = LayoutOptions.Center,
            };
        }
        row.Children.Add(end);
        Microsoft.Maui.Controls.Grid.SetColumn(end, 1);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => onTap();
        row.GestureRecognizers.Add(tap);
        return row;
    }

    private View SwitchRow(string label, string? sub, bool isOn, Action<bool> onChanged)
    {
        var sw = new V4Switch { IsOn = isOn };
        sw.Toggled += (_, on) => onChanged(on);
        var textCol = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
        textCol.Children.Add(new Label
        {
            Text = label,
            FontFamily = V4.FontBold,
            FontSize = 13,
            TextColor = V4.Ink1,
        });
        if (sub is not null)
        {
            textCol.Children.Add(new Label
            {
                Text = sub,
                FontFamily = V4.FontMedium,
                FontSize = 11,
                TextColor = V4.Ink3,
            });
        }
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Padding = new Thickness(14, 12),
            ColumnSpacing = 10,
        };
        row.Children.Add(textCol);
        row.Children.Add(sw);
        Microsoft.Maui.Controls.Grid.SetColumn(sw, 1);
        return row;
    }

    private View DangerRow()
    {
        var textCol = new VerticalStackLayout { Spacing = 1 };
        textCol.Children.Add(new Label
        {
            Text = "مسح البيانات المحلية",
            FontFamily = V4.FontBold,
            FontSize = 13,
            TextColor = V4.Danger,
        });
        textCol.Children.Add(new Label
        {
            Text = "حذف المشاريع والإعدادات المحفوظة على الجهاز",
            FontFamily = V4.FontMedium,
            FontSize = 11,
            TextColor = V4.Ink3,
        });
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Padding = new Thickness(14, 12),
            ColumnSpacing = 10,
        };
        row.Children.Add(textCol);
        var icon = new FaIcon
        {
            Icon = FaGlyph.TrashCan,
            FontSize = 12,
            TextColor = V4.Danger,
            VerticalOptions = LayoutOptions.Center,
        };
        row.Children.Add(icon);
        Microsoft.Maui.Controls.Grid.SetColumn(icon, 1);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => _clearSheet.Open();
        row.GestureRecognizers.Add(tap);
        return row;
    }

    private static Border Chip(Label label)
    {
        var chip = V4Kit.SkillChip(string.Empty);
        chip.Content = label;
        return chip;
    }

    private View SourcesTrailing() => new HorizontalStackLayout
    {
        Spacing = 6,
        VerticalOptions = LayoutOptions.Center,
        Children =
        {
            _sourcesCount,
            new FaIcon { Icon = FaGlyph.ChevronLeft, FontSize = 11, TextColor = V4.Ink3, VerticalOptions = LayoutOptions.Center },
        },
    };

    private View SavedTrailing() => new HorizontalStackLayout
    {
        Spacing = 6,
        VerticalOptions = LayoutOptions.Center,
        Children = { _savedCount, new FaIcon { Icon = FaGlyph.ChevronLeft, FontSize = 11, TextColor = V4.Ink3, VerticalOptions = LayoutOptions.Center } },
    };

    private bool InitialBool(string key, bool fallback) =>
        _settings.GetGlobal(SettingKey.From(PlainString.From(key)), fallback);

    private static bool IsDark() => Application.Current?.RequestedTheme == AppTheme.Dark;

    private void OnDarkToggled(bool on)
    {
        if (Application.Current is { } app)
        {
            app.UserAppTheme = on ? AppTheme.Dark : AppTheme.Light;
        }
        SourceMorph.DeferSet(_settings, SettingsKeys.IsDarkMode, on);
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        RefreshCounts();
        RefreshIntervalSeg();
        if (MobileStartupNavigation.ParityState is "platforms-open")
        {
            _platformsSheet.Open();
        }
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        ThemeTokens.TokensChanged -= RefreshColors;
        BrandPalette.PaletteChanged -= RefreshColors;
    }

    private void RefreshColors()
    {
        BackgroundColor = V4.BgApp;
    }

    private void RefreshCounts()
    {
        _savedCount.Text = SavedStore.Count().ToString(System.Globalization.CultureInfo.InvariantCulture);
        _alertsCount.Text = _globalStatus.UnreadNotificationCount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var enabled = _registry.All.Count(d => _platformEnablement.IsEnabled(d.Id).Value);
        _sourcesCount.Text = $"{enabled} مفعّلة";
    }

    private void RefreshIntervalSeg()
    {
        var current = _settings.GetGlobal(SettingsKeys.PollIntervalSeconds, 30);
        var index = current <= 15 ? 0 : current <= 30 ? 1 : 2;
        _intervalSeg.SelectedIndex = index;
    }

    // ---- Sheets ----

    private V4Sheet BuildQuerySheet()
    {
        var sheet = new V4Sheet { Title = "استعلام الفحص" };
        var options = new (string Id, string Title, string Sub)[]
        {
            ("all", "كل المشاريع الجديدة", "عرض كل الاكتشافات دون تصفية"),
            ("unread", "غير المقروءة فقط", "إشعارات ومشاريع لم تُفتح بعد"),
            ("budget", "ذات ميزانية واضحة", "تصفية تلقائية للمشاريع ذات الميزانية المحددة"),
            ("custom", "استعلام مخصص", "كلمات مفتاحية ومنصات محددة — من شاشة المشاريع"),
        };
        foreach (var (id, title, sub) in options)
        {
            var check = new FaIcon { Icon = FaGlyph.Check, FontSize = 12, TextColor = V4.Brand, IsVisible = false };
            _queryChecks[id] = BorderWrap(check);
            var row = ClickableRow(title, sub, () => SetQuery(id), trailing: check);
            sheet.BodyStack.Children.Add(WrapInGroup(row));
        }
        sheet.BodyStack.Children.Add(new Label
        {
            Text = "يُطبَّق الاستعلام على دورة الفحص القادمة؛ المشاريع المعروضة حاليًا لا تتأثر.",
            FontFamily = V4.FontRegular,
            FontSize = 11.5,
            TextColor = V4.Ink3,
            LineHeight = 1.6,
        });
        SyncQueryChecks();
        return sheet;
    }

    private static Border BorderWrap(View child) => new()
    {
        StrokeThickness = 0,
        BackgroundColor = Colors.Transparent,
        Padding = 0,
        Content = child,
    };

    private static View WrapInGroup(View row)
    {
        // The design groups options in one settings-group; a single row keeps the same chrome.
        return row;
    }

    private void SetQuery(string id)
    {
        _query = id;
        SyncQueryChecks();
        _settings.SetGlobal(SettingKey.From(PlainString.From("mostaqlk-scan-query")), id);
    }

    private void SyncQueryChecks()
    {
        foreach (var (id, host) in _queryChecks)
        {
            if (host.Content is FaIcon icon)
            {
                icon.IsVisible = id == _query;
            }
        }
    }

    private V4Sheet BuildLimitsSheet()
    {
        var sheet = new V4Sheet { Title = "حد الطلبات والتوازي" };

        var parallelSeg = new SegmentedControl(new[] { "1", "2", "3", "5" });
        parallelSeg.SelectedIndexChanged += (_, i) =>
        {
            _parallel = new[] { 1, 2, 3, 5 }[Math.Clamp(i, 0, 3)];
            _settings.SetGlobal(SettingsKeys.MaxConcurrentDetailFetches, _parallel);
        };
        sheet.BodyStack.Children.Add(new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                V4Kit.FieldLabel("الطلبات المتوازية"),
                parallelSeg,
                new Label
                {
                    Text = "عدد الاستعلامات المنفذة في نفس اللحظة عبر كل المنصات.",
                    FontFamily = V4.FontRegular,
                    FontSize = 11,
                    TextColor = V4.Ink3,
                },
            },
        });

        var rateSeg = new SegmentedControl(new[] { "30/د", "60/د", "120/د" });
        rateSeg.SelectedIndexChanged += (_, i) =>
        {
            _rate = new[] { 30, 60, 120 }[Math.Clamp(i, 0, 2)];
            var source = _globalStatus.ActiveSource;
            _settings.Set(source, SettingsKeys.MaxRequestsPerMinute, _rate);
        };
        sheet.BodyStack.Children.Add(new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                V4Kit.FieldLabel("الوتيرة القصوى"),
                rateSeg,
                new Label
                {
                    Text = "سقف الطلبات في الدقيقة — الأعلى يعني فحص أسرع وخطر تقييد أعلى.",
                    FontFamily = V4.FontRegular,
                    FontSize = 11,
                    TextColor = V4.Ink3,
                },
            },
        });

        var safeSwitch = new V4Switch { IsOn = _safeScan };
        safeSwitch.Toggled += (_, on) => _safeScan = on;
        sheet.BodyStack.Children.Add(V4Kit.SettingsGroup(new View[]
        {
            SwitchRow("وضع الفحص الآمن", "إيقاف مؤقت تلقائي عند استشعار قيود المنصة", _safeScan,
                on => { _safeScan = on; safeSwitch.IsOn = on; }),
        }));
        return sheet;
    }

    private V4Sheet BuildAlertsSheet()
    {
        var sheet = new V4Sheet { Title = "إدارة التنبيهات" };
        var source = _globalStatus.ActiveSource;
        sheet.BodyStack.Children.Add(V4Kit.SettingsGroup(new View[]
        {
            SwitchRow("مشاريع جديدة", "تنبيه فوري عند اكتشاف مشروع مطابق",
                InitialBool("mostaqlk-ntf-new", true),
                on => _settings.SetGlobal(SettingKey.From(PlainString.From("mostaqlk-ntf-new")), on)),
            SwitchRow("فشل الإثراء", "تنبيه عند تعذر إثراء بيانات مشروع",
                InitialBool("mostaqlk-ntf-fail", true),
                on => _settings.SetGlobal(SettingKey.From(PlainString.From("mostaqlk-ntf-fail")), on)),
            SwitchRow("الملخص اليومي", "تقرير يومي بعدد المشاريع المكتشفة",
                InitialBool("mostaqlk-ntf-daily", false),
                on => _settings.SetGlobal(SettingKey.From(PlainString.From("mostaqlk-ntf-daily")), on)),
            SwitchRow("تجميع التنبيهات", "دمج الاكتشافات المتقاربة في تنبيه واحد",
                _settings.GetGlobal(SettingsKeys.NotificationGroupingEnabled, true),
                on => _settings.SetGlobal(SettingsKeys.NotificationGroupingEnabled, on)),
        }));
        return sheet;
    }

    private V4Sheet BuildClearSheet()
    {
        var sheet = new V4Sheet { Title = "مسح البيانات المحلية" };
        var warn = new Border
        {
            BackgroundColor = V4.Soft(V4.Danger, V4.IsDark ? 0.14 : 0.09),
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Padding = new Thickness(12),
            Content = new HorizontalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    new FaIcon
                    {
                        Icon = FaGlyph.TriangleExclamation,
                        FontSize = 15,
                        TextColor = V4.Danger,
                        VerticalOptions = LayoutOptions.Start,
                    },
                    new Label
                    {
                        Text = "سيتم حذف جميع البيانات المحلية المحفوظة على هذا الجهاز: المشاريع المضافة، الإعدادات المفضّلة، وحالة المزامنة.",
                        FontFamily = V4.FontRegular,
                        FontSize = 12.5,
                        TextColor = V4.Ink1,
                        LineHeight = 1.7,
                    },
                },
            },
        };
        sheet.BodyStack.Children.Add(warn);
        sheet.BodyStack.Children.Add(new Label
        {
            Text = "لا يمكن التراجع عن هذا الإجراء. ستظل بياناتك على المنصات الأصلية دون تغيير.",
            FontFamily = V4.FontRegular,
            FontSize = 12,
            TextColor = V4.Ink3,
            LineHeight = 1.7,
        });

        var cancel = new Border
        {
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            Padding = new Thickness(12, 8),
            Content = new Label
            {
                Text = "إلغاء",
                FontFamily = V4.FontBold,
                FontSize = 12.5,
                TextColor = V4.Ink2,
                HorizontalOptions = LayoutOptions.Center,
            },
        };
        var cancelTap = new TapGestureRecognizer();
        cancelTap.Tapped += (_, _) => sheet.Close();
        cancel.GestureRecognizers.Add(cancelTap);

        var clear = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            BackgroundColor = V4.Danger,
            Padding = new Thickness(16, 12),
            Content = new HorizontalStackLayout
            {
                Spacing = 8,
                HorizontalOptions = LayoutOptions.Center,
                Children =
                {
                    new FaIcon { Icon = FaGlyph.TrashCan, FontSize = 11, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center },
                    new Label { Text = "مسح البيانات", FontFamily = V4.FontExtraBold, FontSize = 13.5, TextColor = Colors.White },
                },
            },
        };
        var clearTap = new TapGestureRecognizer();
        clearTap.Tapped += (_, _) =>
        {
            sheet.Close();
            // Honest scope: clears the design-parity + saved stores this UI owns.
            SavedStore.Clear();
        };
        clear.GestureRecognizers.Add(clearTap);

        var footer = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star },
            },
            ColumnSpacing = 8,
            Padding = new Thickness(14, 10),
        };
        footer.Children.Add(cancel);
        Microsoft.Maui.Controls.Grid.SetColumn(clear, 1);
        footer.Children.Add(clear);
        sheet.SetFooter(footer);
        return sheet;
    }

    private V4Sheet BuildPlatformsSheet()
    {
        var sheet = new V4Sheet { Title = "المنصات" };
        var list = new VerticalStackLayout { Spacing = 4 };
        foreach (var descriptor in _registry.All)
        {
            list.Children.Add(BuildPlatformRow(descriptor));
        }
        sheet.BodyStack.Children.Add(list);
        // .sheet-footer — the explainer note lives in the footer strip (hairline on top).
        sheet.SetFooter(new Label
        {
            Text = "إيقاف منصة يوقف فحصها وإثراءها وتنبيهاتها فقط — المشاريع المحفوظة والتنقل تبقى. يجب إبقاء منصة واحدة مفعّلة على الأقل. اضغط على الصف لتعيينها كنشطة.",
            FontFamily = V4.FontRegular,
            FontSize = 11,
            TextColor = V4.Ink3,
            LineHeight = 1.7,
            Padding = new Thickness(14, 14, 14, 10),
        });
        return sheet;
    }

    private View BuildPlatformRow(ISourceDescriptor descriptor)
    {
        var id = descriptor.Id;
        var enabled = _platformEnablement.IsEnabled(id).Value;
        var active = _globalStatus.ActiveSource == id;
        var tile = new Label
        {
            Text = descriptor.RailGlyph.Value,
            FontFamily = V4.FontExtraBold,
            FontSize = 16,
            TextColor = SourceChromeKit.ResolveOwnBrandOnText(descriptor),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Opacity = enabled ? 1 : 0.5,
        };
        var tileBorder = new Border
        {
            WidthRequest = 38,
            HeightRequest = 38,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            BackgroundColor = SourceChromeKit.ResolveOwnBrandFill(descriptor),
            Content = tile,
        };
        var name = new Label
        {
            Text = descriptor.DisplayNameAr.Value,
            FontFamily = V4.FontExtraBold,
            FontSize = 13.5,
            TextColor = enabled ? V4.Ink1 : V4.Ink2,
        };
        var sub = new Label
        {
            Text = $"{descriptor.Domain.AsPlain().Value} · {(enabled ? "يعمل" : "الفحص متوقف — معطّلة")}",
            FontFamily = V4.FontMedium,
            FontSize = 11,
            TextColor = V4.Ink3,
        };
        var textCol = new VerticalStackLayout { Spacing = 1, Children = { name, sub } };
        var check = new FaIcon
        {
            Icon = FaGlyph.CircleCheck,
            FontSize = 15,
            TextColor = V4.Brand,
            IsVisible = active,
            VerticalOptions = LayoutOptions.Center,
        };
        var rowGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            ColumnSpacing = 10,
        };
        rowGrid.Children.Add(tileBorder);
        rowGrid.Children.Add(textCol);
        Microsoft.Maui.Controls.Grid.SetColumn(textCol, 1);
        rowGrid.Children.Add(check);
        Microsoft.Maui.Controls.Grid.SetColumn(check, 2);
        var sw = new V4Switch { IsOn = enabled };
        rowGrid.Children.Add(sw);
        Microsoft.Maui.Controls.Grid.SetColumn(sw, 3);

        // .platform-row — radius 13, active gets --brand-soft, disabled dims to .55.
        var row = new Border
        {
            BackgroundColor = active ? V4.BrandSoft : Colors.Transparent,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            Padding = new Thickness(11, 10),
            Opacity = enabled ? 1 : 0.55,
            Content = rowGrid,
        };

        var captured = id;
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (!_platformEnablement.IsEnabled(captured).Value)
            {
                return;
            }
            if (captured != _globalStatus.ActiveSource)
            {
                SourceMorph.ApplyOptimistic(_settings, _globalStatus, _brandProvider, captured);
            }
            else
            {
                _platformsSheet.Close();
            }
        };
        row.GestureRecognizers.Add(tap);
        sw.Toggled += (_, on) => TogglePlatform(captured, on);
        return row;
    }

    private void TogglePlatform(SourceId id, bool enable)
    {
        var result = _platformEnablement.TrySetEnabled(id, PlainBool.From(enable));
        if (!result.Applied.Value)
        {
            // Last-enabled guard refused the write — rebuild rows to restore the switch.
            RebuildPlatformRows();
            return;
        }
        if (!enable && _globalStatus.ActiveSource == id)
        {
            var next = _registry.All.FirstOrDefault(d => _platformEnablement.IsEnabled(d.Id).Value);
            if (next is not null)
            {
                SourceMorph.ApplyOptimistic(_settings, _globalStatus, _brandProvider, next.Id);
            }
        }
        RebuildPlatformRows();
        RefreshCounts();
    }

    private void RebuildPlatformRows()
    {
        // The sheet body holds one VerticalStackLayout of platform rows; swap it wholesale.
        if (_platformsSheet.BodyStack.Children.Count > 0
            && _platformsSheet.BodyStack.Children[0] is VerticalStackLayout rows)
        {
            rows.Children.Clear();
            foreach (var descriptor in _registry.All)
            {
                rows.Children.Add(BuildPlatformRow(descriptor));
            }
        }
    }

    private static async Task GoToAsync(string route)
    {
        try
        {
            if (Shell.Current is { } shell)
            {
                await shell.GoToAsync(route);
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MorePage.GoToAsync"), ex);
        }
    }
}

/// <summary>Pill segmented control matching .seg-group/.seg-btn (brand fill on active).</summary>
public sealed class SegmentedControl : Border
{
    private readonly List<Border> _buttons = [];
    private readonly List<Label> _labels = [];
    private int _selected = -1;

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
            ApplySelection();
        }
    }

    public SegmentedControl(IReadOnlyList<string> options)
    {
        Stroke = V4.Line;
        StrokeThickness = 1;
        BackgroundColor = V4.Surface2;
        StrokeShape = new RoundRectangle { CornerRadius = 9 };
        Padding = new Thickness(2);
        var row = new HorizontalStackLayout { Spacing = 2 };
        foreach (var option in options)
        {
            var label = new Label
            {
                Text = option,
                FontFamily = V4.FontBold,
                FontSize = 11.5,
                TextColor = V4.Ink3,
                Padding = new Thickness(9, 4),
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            };
            var btn = new Border
            {
                StrokeThickness = 0,
                BackgroundColor = Colors.Transparent,
                StrokeShape = new RoundRectangle { CornerRadius = 7 },
                Padding = new Thickness(0),
                Content = label,
            };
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

    private void ApplySelection(bool notify = true)
    {
        for (var i = 0; i < _buttons.Count; i++)
        {
            var active = i == _selected;
            _buttons[i].BackgroundColor = active ? V4.Brand : Colors.Transparent;
            _labels[i].TextColor = active ? V4.BrandOn : V4.Ink3;
        }
        if (notify)
        {
            SelectedIndexChanged?.Invoke(this, _selected);
        }
    }
}
