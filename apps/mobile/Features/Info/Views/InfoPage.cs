using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Chrome;
using MostaqlK.UI.Controls;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.Feedback;
using MostaqlK.UI.PlatformComponents;
using MostaqlK.UI.Sheets;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.Info.Views;

/// <summary>
/// Information and legal documents screen supporting <c>?doc=about|terms|privacy|help</c>.
/// Registered platform lists are resolved dynamically from <see cref="SourceRegistry"/> with zero
/// hardcoded platform names or inline hex colors.
/// </summary>
/// <summary>Closed document kinds supported by <see cref="InfoPage"/>.</summary>
public enum InfoDocumentKind
{
    About,
    Terms,
    Privacy,
    Help,
}

[QueryProperty(nameof(Doc), "doc")]
public sealed class InfoPage : ContentPage
{
    private readonly SourceRegistry? _registry;
    private readonly PlatformEnablement? _enablement;
    private readonly IProjectRepository? _projects;
    private readonly GlobalAppStatusService? _globalStatus;
    private readonly SourcePipelineOrchestrator? _orchestrator;
    private readonly IMobileSheetService? _sheets;
    private readonly IHapticService? _haptics;
    private readonly IToastService? _toast;
    private readonly VerticalStackLayout _body = new() { Spacing = 14 };
    private readonly MobileBackBar _bar;
    private InfoDocumentKind _docKind = InfoDocumentKind.About;

    public string Doc
    {
        get => _docKind.ToString().ToLowerInvariant();
        set
        {
            var normalized = CanonicalEnum.TryParseOrDefault(
                PlainString.From(value), InfoDocumentKind.About, ignoreCase: PlainBool.True);
            if (_docKind == normalized)
            {
                return;
            }

            _docKind = normalized;
            RenderDoc();
        }
    }

    public InfoPage()
    {
        var services = IPlatformApplication.Current?.Services;
        _registry = services?.GetService<SourceRegistry>();
        _enablement = services?.GetService<PlatformEnablement>();
        _projects = services?.GetService<IProjectRepository>();
        _globalStatus = services?.GetService<GlobalAppStatusService>();
        _orchestrator = services?.GetService<SourcePipelineOrchestrator>();
        _sheets = services?.GetService<IMobileSheetService>();
        _haptics = services?.GetService<IHapticService>();
        _toast = services?.GetService<IToastService>();

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        _bar = new MobileBackBar { Title = "حول التطبيق" };

        var scroll = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(14, 14, 14, 24),
                Children = { _body },
            },
        };

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
            Children = { _bar, scroll },
        };
        Grid.SetRow(scroll, 1);

        Content = root;
        RenderDoc();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        RenderDoc();
    }

    private void RenderDoc()
    {
        switch (_docKind)
        {
            case InfoDocumentKind.Terms:
                ShowTerms();
                break;
            case InfoDocumentKind.Privacy:
                ShowPrivacy();
                break;
            case InfoDocumentKind.Help:
                ShowHelp();
                break;
            default:
                ShowAbout();
                break;
        }
    }

    private IReadOnlyList<ISourceDescriptor> EnabledDescriptors() =>
        _registry is null
            ? []
            : [.. _registry.All.Where(d => _enablement?.IsEnabled(d.Id).Value ?? true)];

    private static string FormatCount(int count, string singular, string dual, string plural) => count switch
    {
        0 => "0 " + plural,
        1 => "1 " + singular,
        2 => "2 " + dual,
        _ => $"{count.ToString(CultureInfo.InvariantCulture)} {plural}",
    };

    private void ShowAbout()
    {
        _bar.Title = "حول التطبيق";
        _body.Children.Clear();

        var enabled = EnabledDescriptors();
        var platformCount = enabled.Count;
        var platformsList = platformCount > 0
            ? string.Join("، ", enabled.Select(d => d.DisplayNameAr.Value))
            : "لا توجد منصات مفعّلة";
        var channelTag = ChannelIdentity.IsCanary ? "Canary" : "Stable";
        var versionLabel = AppVersionDisplay.Format(
            PlainString.From(AppInfo.Current.VersionString),
            NonEmptyString.From(PlainString.From("0.0.0"))).Value;

        var logo = new MarkBadge
        {
            WidthRequest = 52,
            HeightRequest = 52,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center,
            Logo = ImageSource.FromFile("app_logo.png"),
            Glyph = "م",
            GlyphFontSize = 22,
            LogoPadding = new Thickness(8),
        };
        logo.SetDynamicResource(BackgroundColorProperty, "Brand");
        logo.GlyphColorResourceKey = "OnBrand";

        var nameLabel = new Label
        {
            Text = ChannelIdentity.BaseAppName,
            FontFamily = "TajawalExtraBold",
            FontSize = 15,
        };
        nameLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var versionText = new Label
        {
            Text = $"{versionLabel} ({AppInfo.Current.BuildString}) · Mobile · {channelTag} · DB sv{CoreSchemaModule.SchemaVersion}",
            FontFamily = "Tajawal",
            FontSize = 12,
        };
        versionText.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var titleBlock = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { nameLabel, versionText },
        };

        var heroGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 14,
            Children = { logo, titleBlock },
        };
        Grid.SetColumn(titleBlock, 1);

        var heroCard = BuildCard(new Thickness(18), heroGrid);
        _body.Children.Add(heroCard);

        var syncLabel = new Label { Text = "…", FontFamily = "TajawalBold", FontSize = 12.5, VerticalOptions = LayoutOptions.Center };
        syncLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryStrong");
        var trackedLabel = new Label { Text = "…", FontFamily = "TajawalBold", FontSize = 12.5, HorizontalTextAlignment = TextAlignment.End, LineBreakMode = LineBreakMode.WordWrap, VerticalOptions = LayoutOptions.Center };
        trackedLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryStrong");

        _body.Children.Add(BuildGroupCard(
        [
            InfoValueRow("المنصات المسجلة", FormatCount(platformCount, "منصة", "منصتان", "منصات"), "BrandInk"),
            InfoValueRow("المنصات النشطة", platformsList, "TextSecondaryStrong"),
            InfoValueRow("محرك المزامنة", syncLabel),
            InfoValueRow("المشاريع المتتبعة", trackedLabel),
            InfoValueRow("قناة البناء", channelTag, "TextSecondaryStrong"),
        ]));

        // The two runtime rows above render placeholders first; the real pipeline state + tracked
        // count land asynchronously (CountTrackedAsync is a DB read, never block the page).
        _ = RefreshRuntimeRowsAsync(syncLabel, trackedLabel);

        _body.Children.Add(BuildGroupCard(
        [
            BuildDocLinkRow(FaGlyph.FileLines, "الشروط والأحكام", "terms"),
            BuildDocLinkRow(FaGlyph.ShieldHalved, "سياسة الخصوصية", "privacy"),
            BuildDocLinkRow(FaGlyph.CircleQuestion, "المساعدة والدعم", "help"),
        ]));

        if (enabled.Count > 0)
        {
            _body.Children.Add(BuildGroupCard(
            [
                .. enabled.Select(d => BuildExternalLinkRow(d)),
            ]));
        }

        _body.Children.Add(BuildGroupCard(
        [
            BuildActionRow(FaGlyph.Link, "نسخ ملخص التشخيص", "إصدار وقناة ونظام ومخطط — بلا ملفات تعريف أو أسرار", CopyDiagnosticsAsync),
            BuildActionRow(FaGlyph.ShareNodes, "مشاركة سجل التشخيص", "ملف سجل التفاعل الكامل للمساعدة في بلاغ عطل", ShareDiagnosticsAsync),
        ]));

        _body.Children.Add(BuildMetaLabel($"{ChannelIdentity.BaseAppName} — الإصدار {AppInfo.Current.VersionString} · Mobile · {channelTag}"));
    }

    /// <summary>Fills the two runtime rows with live pipeline state (active/paused, cadence,
    /// worker count) and the tracked-project count for the active source.</summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "InfoPage_RefreshRuntimeRowsAsync")]
    private async Task RefreshRuntimeRowsAsync(Label syncLabel, Label trackedLabel)
    {
        try
        {
            var activeSource = _globalStatus?.ActiveSource ?? SourceId.LegacyDefaultSource;
            string syncText;
            if (_orchestrator is not null)
            {
                try
                {
                    var pipeline = _orchestrator.For(activeSource);
                    var descriptor = _registry?.Get(activeSource);
                    var state = !pipeline.Poll.PlatformEnabled.Value
                        ? "معطّلة"
                        : pipeline.Poll.IsPaused.Value
                            ? "متوقفة"
                            : "نشطة";
                    var interval = pipeline.Poll.PollIntervalSeconds.Primitive.Value;
                    var workers = pipeline.Pool.WorkerCount.Value;
                    var name = descriptor?.DisplayNameAr.Value ?? activeSource.ToString();
                    syncText = $"{name} — {state} · كل {interval} ث · {workers} عمال";
                }
                catch (KeyNotFoundException)
                {
                    syncText = "لا يوجد محرك نشط";
                }
            }
            else
            {
                syncText = "غير متاح";
            }

            string trackedText;
            if (_projects is not null)
            {
                var counted = await _projects.CountTrackedAsync(activeSource).ConfigureAwait(false);
                trackedText = counted.IsOk.Value
                    ? counted.Value.Tracked.Value.ToString("N0", CultureInfo.InvariantCulture) + " مشروع"
                    : "تعذّر القراءة";
            }
            else
            {
                trackedText = "غير متاح";
            }

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                syncLabel.Text = syncText;
                trackedLabel.Text = trackedText;
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("InfoPage.RuntimeRows"), ex);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                syncLabel.Text = "خطأ";
                trackedLabel.Text = "خطأ";
            }).ConfigureAwait(false);
        }
    }

    /// <summary>Tappable row opening the source's public site in the browser.</summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "InfoPage.BuildExternalLinkRow")]
    private View BuildExternalLinkRow(ISourceDescriptor descriptor)
    {
        var name = new Label
        {
            Text = descriptor.DisplayNameAr.Value,
            FontFamily = "TajawalBold",
            FontSize = 13.5,
            VerticalOptions = LayoutOptions.Center,
        };
        name.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var domain = new Label
        {
            Text = descriptor.Domain.ToString(),
            FontFamily = "Tajawal",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        domain.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var textStack = new VerticalStackLayout
        {
            Spacing = 1,
            VerticalOptions = LayoutOptions.Center,
            Children = { name, domain },
        };

        var glyph = new FaIcon
        {
            Icon = FaGlyph.ArrowUpRightFromSquare,
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center,
        };
        glyph.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var chevron = BuildRowChevron();
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 12,
            Children = { glyph, textStack, chevron },
        };
        Grid.SetColumn(textStack, 1);
        Grid.SetColumn(chevron, 2);

        var row = new PressableRow
        {
            IsCard = false,
            MinimumHeightRequest = 50,
            Padding = new Thickness(14, 10),
            StrokeShape = new RoundRectangle { CornerRadius = 0 },
            Content = grid,
        };
        row.Tapped += async (_, _) =>
        {
            _haptics?.Selection();
            try
            {
                await Launcher.Default.OpenAsync($"https://{descriptor.Domain}");
            }
            catch (Exception ex)
            {
                InteractionLogger.Fault(PlainString.From("InfoPage.OpenSource"), ex);
            }
        };
        SemanticProperties.SetDescription(row, $"فتح موقع {descriptor.DisplayNameAr.Value}");
        return row;
    }

    private static FaIcon BuildRowChevron()
    {
        var chevron = new FaIcon
        {
            Icon = FaGlyph.ChevronLeft,
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
        };
        chevron.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        return chevron;
    }

    /// <summary>Generic tappable settings-style row for the diagnostics actions.</summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "InfoPage.BuildActionRow")]
    private View BuildActionRow(FaGlyph icon, string title, string subtitle, Func<Task> action)
    {
        var glyph = new FaIcon
        {
            Icon = icon,
            FontSize = 15,
            WidthRequest = 22,
            VerticalOptions = LayoutOptions.Center,
        };
        glyph.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var titleLabel = new Label
        {
            Text = title,
            FontFamily = "TajawalBold",
            FontSize = 13.5,
            VerticalOptions = LayoutOptions.Center,
        };
        titleLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var subLabel = new Label
        {
            Text = subtitle,
            FontFamily = "Tajawal",
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
        };
        subLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var textStack = new VerticalStackLayout
        {
            Spacing = 1,
            VerticalOptions = LayoutOptions.Center,
            Children = { titleLabel, subLabel },
        };

        var chevron = BuildRowChevron();
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 12,
            Children = { glyph, textStack, chevron },
        };
        Grid.SetColumn(textStack, 1);
        Grid.SetColumn(chevron, 2);

        var row = new PressableRow
        {
            IsCard = false,
            MinimumHeightRequest = 50,
            Padding = new Thickness(14, 10),
            StrokeShape = new RoundRectangle { CornerRadius = 0 },
            Content = grid,
        };
        row.Tapped += async (_, _) =>
        {
            _haptics?.Selection();
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                InteractionLogger.Fault(PlainString.From("InfoPage.ActionRow"), ex);
            }
        };
        SemanticProperties.SetDescription(row, title);
        return row;
    }

    /// <summary>Version/channel/OS/schema + tracked counts — deliberately zero cookies, tokens or
    /// any credential material so the summary is safe to paste anywhere.</summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "InfoPage_CopyDiagnosticsAsync")]
    private async Task CopyDiagnosticsAsync()
    {
        var activeSource = _globalStatus?.ActiveSource.ToString() ?? "unknown";
        var lines = new List<string>
        {
            $"app={ChannelIdentity.BaseAppName}",
            $"version={AppInfo.Current.VersionString} build={AppInfo.Current.BuildString}",
            $"channel={(ChannelIdentity.IsCanary ? "canary" : "stable")}",
            $"os={CurrentPlatform.Current}",
            $"schema=sv{CoreSchemaModule.SchemaVersion}",
            $"source={activeSource}",
        };

        if (_projects is not null)
        {
            var counted = await _projects.CountTrackedAsync(_globalStatus?.ActiveSource ?? SourceId.LegacyDefaultSource).ConfigureAwait(false);
            if (counted.IsOk.Value)
            {
                lines.Add($"tracked={counted.Value.Tracked.Value} unread={counted.Value.Unread.Value}");
            }
        }

        var payload = string.Join('\n', lines);
        await MainThread.InvokeOnMainThreadAsync(() => Clipboard.Default.SetTextAsync(payload));
        if (_toast is not null)
        {
            await _toast.ShowAsync("تم نسخ ملخص التشخيص");
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "InfoPage_ShareDiagnosticsAsync")]
    private async Task ShareDiagnosticsAsync()
    {
        if (!File.Exists(AppPaths.LogFilePath))
        {
            if (_toast is not null)
            {
                await _toast.ShowAsync("لا يوجد سجل تشخيص لمشاركته بعد");
            }
            return;
        }

        await MainThread.InvokeOnMainThreadAsync(() =>
            Share.Default.RequestAsync(new ShareFileRequest(new ShareFile(AppPaths.LogFilePath))));
    }

    private void ShowTerms()
    {
        _bar.Title = "الشروط والأحكام";
        _body.Children.Clear();

        var enabled = EnabledDescriptors();
        var platformsList = enabled.Count > 0
            ? string.Join("، ", enabled.Select(d => d.DisplayNameAr.Value))
            : "المنصات المتاحة";

        var sections = new (string Heading, string[] Paras, string[]? Items)[]
        {
            ("1. مقدمة", [$"تحكم هذه الشروط استخدامك لتطبيق {ChannelIdentity.BaseAppName}، وهو أداة لمتابعة المشاريع المستقلة على المنصات المسجلة ({platformsList})."], null),
            ("2. الترخيص", [$"يمنحك {ChannelIdentity.BaseAppName} ترخيصًا شخصيًا غير حصري وغير قابل للتحويل لاستخدام التطبيق على أجهزتك الخاصة فقط."], null),
            ("3. حدود الخدمة", [],
            [
                "الفحص الدوري هو أداة مساعدة ولا يغني عن المراجعة اليدوية.",
                "قد تتأثر دقة النتائج بقيود المنصات أو انقطاع الاتصال.",
                "يُمنع استخدام التطبيق في أي غرض ينتهك شروط المنصات المتصلة.",
            ]),
            ("4. المحتوى", ["جميع البيانات المعروضة (عناوين المشاريع، الميزانيات، بيانات العملاء) ملك لأصحابها على المنصات الأصلية، ولا يدّعي التطبيق ملكيتها."], null),
            ("5. إخلاء المسؤولية", ["يُقدَّم التطبيق «كما هو» دون أي ضمانات. لا نتحمل مسؤولية أي قرارات مهنية أو مالية تتخذها استنادًا إلى بيانات التطبيق."], null),
            ("6. التعديلات", ["قد نحدّث هذه الشروط من وقت لآخر. استمرار استخدامك للتطبيق بعد التحديث يُعد قبولًا للشروط الجديدة."], null),
        };

        _body.Children.Add(BuildSectionsCard(sections));
        _body.Children.Add(BuildMetaLabel($"آخر تحديث: الإصدار {AppInfo.Current.VersionString}"));
    }

    private void ShowPrivacy()
    {
        _bar.Title = "سياسة الخصوصية";
        _body.Children.Clear();

        var sections = new (string Heading, string[] Paras, string[]? Items)[]
        {
            ("1. البيانات التي نجمعها", [],
            [
                "بيانات الحساب: بيانات تسجيل الدخول للمنصات التي تربطها بنفسك.",
                "بيانات المشاريع: ما تستعلمه المنصات أثناء الفحص الدوري.",
                "إعدادات التطبيق: الثيم، الوتيرة، التفضيلات — محفوظة محليًا على جهازك.",
            ]),
            ("2. كيف نستخدمها", [],
            [
                "عرض المشاريع الجديدة والإشعارات ذات الصلة.",
                "تخصيص وتيرة الفحص والفلاتر حسب تفضيلاتك داخل التطبيق.",
                "تحسين موثوقية الفحص وتقليل الاستهلاك.",
            ]),
            ("3. التخزين المحلي", ["البيانات المفضّلة والإعدادات تُخزَّن على جهازك فقط، ويمكنك حذفها في أي وقت من «المزيد ← مسح البيانات المحلية»."], null),
            ("4. المشاركة مع الغير", ["لا نبيع بياناتك ولا نشاركها مع أطراف ثالثة إلا بقدر ما تفرضه المنصات المتصلة لتقديم الخدمة."], null),
            ("5. أمان البيانات", ["نستخدم اتصالات مشفّرة (HTTPS) ولا نخزّن كلمات مرور المنصات على خوادمنا؛ المصادقة تتم عبر آلية المنصة نفسها."], null),
            ("6. حقوقك", ["يمكنك في أي وقت قطع الاتصال بأي منصة أو مسح كل البيانات المحلية من إعدادات التطبيق."], null),
        };

        _body.Children.Add(BuildSectionsCard(sections));
        _body.Children.Add(BuildMetaLabel($"آخر تحديث: الإصدار {AppInfo.Current.VersionString}"));
    }

    private void ShowHelp()
    {
        _bar.Title = "المساعدة والدعم";
        _body.Children.Clear();

        var activeSource = _globalStatus?.ActiveSource ?? SourceId.LegacyDefaultSource;

        _body.Children.Add(BuildHelpItem(
            FaGlyph.LayerGroup,
            "كيف أتنقل بين المنصات؟",
            "من «المزيد» أو من شاشة الإعداد: فعّل المنصات التي تريد رصدها وبدّل المنصة النشطة من شريط المنصات.",
            () => _sheets?.ShowPlatformsManagerAsync(() => { }) ?? Task.CompletedTask));

        _body.Children.Add(BuildHelpItem(
            FaGlyph.Bell,
            "كيف أتحكم في الإشعارات؟",
            "من «المزيد ← التنبيهات» تتحكم في التنبيهات الفورية لكل مشروع جديد، وتراجع سجل التنبيهات السابقة.",
            () => NavigateDetailAsync("NotificationsPage")));

        _body.Children.Add(BuildHelpItem(
            FaGlyph.Bookmark,
            "أين أجد المشاريع المحفوظة؟",
            "من «المزيد ← المحفوظات» — كل ما حفظته محليًا على جهازك، ويمكنك إزالته بالسحب أو من بطاقة المشروع.",
            () => NavigateDetailAsync("SavedPage")));

        _body.Children.Add(BuildHelpItem(
            FaGlyph.Key,
            "كيف أربط حسابي على المنصة؟",
            "من «المزيد ← الجلسة» تزرع كوكي جلسة المنصة حتى يقرأ التطبيق بيانات حسابك (الملف الشخصي والسجلات غير العامة).",
            () => _sheets?.ShowSessionCookieAsync(activeSource) ?? Task.CompletedTask));

        _body.Children.Add(BuildHelpItem(
            FaGlyph.ShieldHalved,
            "كيف أمسح بياناتي المحلية؟",
            "من «المزيد ← مسح البيانات المحلية» سيُطلب منك التأكيد قبل حذف المشاريع المؤرشفة والمحفوظات من الجهاز.",
            () => NavigateTabAsync("//MorePage")));

        _body.Children.Add(BuildMetaLabel($"{ChannelIdentity.BaseAppName} — مركز المساعدة"));
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "InfoPage.NavigateDetailAsync")]
    private async Task NavigateDetailAsync(string route)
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
            InteractionLogger.Fault(PlainString.From("InfoPage.HelpNav"), ex);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "InfoPage.NavigateTabAsync")]
    private async Task NavigateTabAsync(string route)
    {
        try
        {
            await AppRoutes.NavigateAsync(AppRoutePath.From(PlainString.From(route)));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("InfoPage.HelpNav"), ex);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "InfoPage.BuildDocLinkRow")]
    private View BuildDocLinkRow(FaGlyph icon, string title, string targetDoc)
    {
        var glyph = new FaIcon
        {
            Icon = icon,
            FontSize = 15,
            WidthRequest = 22,
            VerticalOptions = LayoutOptions.Center,
        };
        glyph.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var label = new Label
        {
            Text = title,
            FontFamily = "TajawalBold",
            FontSize = 13.5,
            VerticalOptions = LayoutOptions.Center,
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var chevron = new FaIcon
        {
            Icon = FaGlyph.ChevronLeft,
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
        };
        chevron.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 12,
            Children = { glyph, label, chevron },
        };
        Grid.SetColumn(label, 1);
        Grid.SetColumn(chevron, 2);

        var row = new PressableRow
        {
            IsCard = false,
            MinimumHeightRequest = 50,
            Padding = new Thickness(14, 10),
            StrokeShape = new RoundRectangle { CornerRadius = 0 },
            Content = grid,
        };
        row.Tapped += async (_, _) =>
        {
            _haptics?.Selection();
            try
            {
                if (Shell.Current is { } shell)
                {
                    await shell.GoToAsync($"InfoPage?doc={targetDoc}");
                }
            }
            catch (Exception ex)
            {
                InteractionLogger.Fault(PlainString.From("InfoPage.DocNav"), ex);
            }
        };
        SemanticProperties.SetDescription(row, title);
        return row;
    }

    private static View InfoValueRow(string labelText, string valueText, string valueToken)
    {
        var value = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 12.5,
            HorizontalTextAlignment = TextAlignment.End,
            LineBreakMode = LineBreakMode.WordWrap,
            VerticalOptions = LayoutOptions.Center,
            Text = valueText,
        };
        value.SetDynamicResource(Label.TextColorProperty, valueToken);
        return InfoValueRow(labelText, value);
    }

    /// <summary>Row variant taking a caller-owned value label so async data (pipeline state,
    /// tracked counts) can repaint the row after it lands.</summary>
    private static View InfoValueRow(string labelText, Label value)
    {
        var label = new Label
        {
            Text = labelText,
            FontFamily = "TajawalBold",
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center,
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 12,
            MinimumHeightRequest = 48,
            Padding = new Thickness(14, 10),
            Children = { label, value },
        };
        Grid.SetColumn(value, 1);
        return grid;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "InfoPage.BuildHelpItem")]
    private View BuildHelpItem(FaGlyph icon, string question, string answer, Func<Task>? onTap = null)
    {
        var glyph = new FaIcon
        {
            Icon = icon,
            FontSize = 15,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center,
        };
        glyph.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var tile = new Border
        {
            WidthRequest = 38,
            HeightRequest = 38,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            VerticalOptions = LayoutOptions.Start,
            Content = glyph,
        };
        tile.SetDynamicResource(BackgroundColorProperty, "BrandSoft");

        var qLabel = new Label
        {
            Text = question,
            FontFamily = "TajawalExtraBold",
            FontSize = 13.5,
        };
        qLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var aLabel = BuildBodyText(answer);

        var content = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 12,
            Children =
            {
                tile,
                new VerticalStackLayout { Spacing = 4, Children = { qLabel, aLabel } },
            },
        };
        Grid.SetColumn((BindableObject)content.Children[1], 1);

        var card = BuildCard(new Thickness(14), content);
        if (onTap is not null)
        {
            card.Behaviors.Add(new PressableEffect());
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) =>
            {
                _haptics?.Selection();
                try
                {
                    await onTap();
                }
                catch (Exception ex)
                {
                    InteractionLogger.Fault(PlainString.From("InfoPage.HelpAction"), ex);
                }
            };
            card.GestureRecognizers.Add(tap);
        }

        return card;
    }

    private static Border BuildSectionsCard((string Heading, string[] Paras, string[]? Items)[] sections)
    {
        var flow = new VerticalStackLayout { Spacing = 8 };
        foreach (var (heading, paras, items) in sections)
        {
            var headingLabel = new Label
            {
                Text = heading,
                FontFamily = "TajawalExtraBold",
                FontSize = 13.5,
                Margin = new Thickness(0, 4, 0, 0),
            };
            headingLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
            flow.Children.Add(headingLabel);

            foreach (var p in paras)
            {
                flow.Children.Add(BuildBodyText(p));
            }

            if (items is not null)
            {
                var list = new VerticalStackLayout { Spacing = 5, Padding = new Thickness(0, 0, 14, 0) };
                foreach (var item in items)
                {
                    list.Children.Add(BuildBullet(item));
                }

                flow.Children.Add(list);
            }
        }

        return BuildCard(new Thickness(16, 14), flow);
    }

    private static Border BuildGroupCard(IReadOnlyList<View> rows)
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

        return BuildCard(0, stack);
    }

    private static Border BuildCard(Thickness padding, View content)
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

    private static Label BuildBullet(string item)
    {
        var label = BuildBodyText(string.Empty);
        var formatted = new FormattedString();
        formatted.Spans.Add(new Span { Text = "• " });

        var colon = item.IndexOf(':', StringComparison.Ordinal);
        if (colon > 0)
        {
            formatted.Spans.Add(new Span { Text = item[..(colon + 1)] + " ", FontFamily = "TajawalBold" });
            formatted.Spans.Add(new Span { Text = item[(colon + 1)..].TrimStart() });
        }
        else
        {
            formatted.Spans.Add(new Span { Text = item });
        }

        label.FormattedText = formatted;
        return label;
    }

    private static Label BuildBodyText(string text)
    {
        var label = new Label
        {
            Text = text,
            FontFamily = "Tajawal",
            FontSize = 12.5,
            LineHeight = 1.65,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextSecondaryStrong");
        return label;
    }

    private static Label BuildMetaLabel(string text)
    {
        var label = new Label
        {
            Text = text,
            FontFamily = "Tajawal",
            FontSize = 11,
            HorizontalTextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0),
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        return label;
    }
}
