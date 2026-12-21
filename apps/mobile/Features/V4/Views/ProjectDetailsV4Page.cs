using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Chrome;
using MostaqlK.Features.Design;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.Tokens;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.V4Screens;

/// <summary>
/// <c>project-details.html</c> parity: <c>.pd-bar</c> back header with platform name + share/save
/// actions, hero (source tile · score · title · client line · status chip), the horizontal facts
/// strip, flowing content (fail banner, clamped desc + «عرض المزيد», skill chips, executor/client
/// person cards, requirements list), and the sticky CTA bar. Fixture projects render the mockup's
/// verbatim <c>DETAILS</c> records; anything else falls back to repository fields.
/// </summary>
[QueryProperty(nameof(ProjectDetailsV4Page.SourceIdText), "sourceId")]
[QueryProperty(nameof(ProjectDetailsV4Page.ProjectIdText), "projectId")]
public sealed class ProjectDetailsV4Page : ContentPage
{
    /// <summary>Mockup platform tiles — literal colors from project-details.html PLATFORMS.</summary>
    private sealed record PlatformMeta(string Name, string Tile, string Color, string On);

    private static readonly PlatformMeta MostaqlMeta = new("مستقل", "م", "#2386C8", "#FFFFFF");
    private static readonly PlatformMeta NafezlyMeta = new("نفذلي", "ن", "#FFA200", "#3A2A00");

    /// <summary>One .pd-fact: label, value, positive flag (budget also renders dir="ltr").</summary>
    private sealed record Fact(string Label, string Value, bool Positive);

    private sealed record PersonCardData(string Name, string Meta, (string Value, string Caption)[] Stats, bool Verified);

    /// <summary>The mockup's DETAILS record, verbatim.</summary>
    private sealed record DetailData(
        string Title,
        string Budget,
        Fact[] Facts,
        string Desc,
        string[] Skills,
        PersonCardData? Executor,
        PersonCardData Client,
        string[]? Reqs,
        string CtaLabel,
        bool Failed,
        bool Closed,
        int? Score);

    /// <summary>DETAILS + SCORES keyed by (source slug, seeded site project id).</summary>
    private static readonly IReadOnlyDictionary<(string Source, long Id), DetailData> Fixtures = new Dictionary<(string, long), DetailData>
    {
        [("mostaql", 1400144)] = new(
            Title: "تصميم موقع تعليمي تفاعلي",
            Budget: "2,500 – 5,500 $",
            Facts:
            [
                new("الميزانية", "2,500 – 5,500 $", true), new("مدة التنفيذ", "10 – 14 يوم", false),
                new("النوع", "تصميم + تطوير", false), new("العروض", "7", false), new("نُشر", "منذ 3 د", false),
            ],
            Desc: "موقع دورات أونلاين متكامل مع لوحة تحكم للمدرب، تتبع تقدم الطلاب، اختبارات تفاعلية، وشهادات إتمام تلقائية. التصميم يجب أن يكون عربيًا RTL بالكامل مع دعم المحتوى المرئي.",
            Skills: ["تصميم واجهات", "تجربة مستخدم", "React", "Laravel"],
            Executor: null,
            Client: new PersonCardData("أحمد العتيبي", "السعودية · على مستقل منذ 2022", [("12", "مشروع"), ("4.7", "تقييم"), ("85٪", "تم التشغيل")], false),
            Reqs: ["خبرة سابقة في منصات تعليمية", "التزام نهائي 100٪", "تسليم ملفات المصدر"],
            CtaLabel: "تقديم عرض",
            Failed: false, Closed: false, Score: 74),
        [("mostaql", 1400111)] = new(
            Title: "تطبيق جوال لإدارة المخازن ونقاط البيع",
            Budget: "8,000 – 12,000 $",
            Facts:
            [
                new("الميزانية", "8,000 – 12,000 $", false), new("مدة التنفيذ", "30 – 45 يوم", false),
                new("النوع", "تطبيق Flutter", false), new("العروض", "3", false), new("نُشر", "منذ 18 د", false),
            ],
            Desc: "تطبيق Flutter لإدارة المخازن ونقاط البيع مع مزامنة offline-first وربط بنظام المحاسبة الحالي، تقارير مبيعات يومية، ودعم أكثر من فرع.",
            Skills: ["Flutter", "Firebase", "SQL", "تقارير"],
            Executor: null,
            Client: new PersonCardData("خالد م", "الإمارات · على مستقل منذ 2020", [("8", "مشاريع"), ("4.5", "تقييم"), ("92٪", "تم التشغيل")], false),
            Reqs: ["محفظة تطبيقات منشورة", "خبرة POS أو ERP", "صيانة 3 أشهر"],
            CtaLabel: "تقديم عرض",
            Failed: false, Closed: false, Score: 41),
        [("mostaql", 1400158)] = new(
            Title: "ترجمة 12 مقالًا طبيًا من الإنجليزية للعربية",
            Budget: "300 – 450 $",
            Facts:
            [
                new("الميزانية", "300 – 450 $", true), new("مدة التنفيذ", "5 أيام", false),
                new("النوع", "ترجمة متخصصة", false), new("العروض", "14", false), new("نُشر", "منذ 40 د", false),
            ],
            Desc: "ترجمة مقالات طبية مراجعة من الإنجليزية إلى العربية الفصحى مع الالتزام بالمصطلحات الطبية المعتمدة، وتسليمها بصيغة Word منسقة.",
            Skills: ["ترجمة طبية", "تحرير لغوي"],
            Executor: null,
            Client: new PersonCardData("رنا", "السعودية · عميل موثّق", [("5", "مشاريع"), ("4.9", "تقييم"), ("100٪", "تم التشغيل")], false),
            Reqs: ["إلمام بالمصطلحات الطبية", "مراجعة ذاتية قبل التسليم"],
            CtaLabel: "تقديم عرض",
            Failed: false, Closed: false, Score: 88),
        [("mostaql", 1400139)] = new(
            Title: "تدقيق حساب متجر إلكتروني (زد · سلة)",
            Budget: "ملخص أولي",
            Facts:
            [
                new("الميزانية", "ملخص أولي", false), new("مدة التنفيذ", "—", false),
                new("النوع", "محاسبة", false), new("العروض", "—", false), new("نُشر", "منذ 3 س", false),
            ],
            Desc: "ملخص أولي فقط — تفاصيل المشروع لم تُثرَ بعد.",
            Skills: [],
            Executor: null,
            Client: new PersonCardData("سلطان", "السعودية", [("—", "مشاريع"), ("—", "تقييم"), ("—", "تشغيل")], false),
            Reqs: null,
            CtaLabel: "تقديم عرض",
            Failed: true, Closed: false, Score: 69),
        [("nafezly", 1400132)] = new(
            Title: "أتمتة تحسين السير الذاتية لمرشحين التوظيف",
            Budget: "10 – 25 $",
            Facts:
            [
                new("الميزانية", "10 – 25 $", true), new("مدة التسليم", "5 أيام", false),
                new("العروض", "4", false), new("الحالة", "مفتوح", true), new("نُشر", "منذ ساعة", false),
            ],
            Desc: "أحتاج إلى مسوّق إلكتروني أو جهة تسويق متخصصة لزيادة مبيعات مشروعي «لبسك علينا». يرجى توضيح خطة التسويق والقنوات والمؤشرات الأسبوعية.",
            Skills: ["Python", "أتمتة", "Excel"],
            Executor: new PersonCardData("محمد. أ", "منفّذ معتمد · على نفذلي منذ 2021", [("4.9", "التقييم (127)"), ("210", "مشروع ناجح")], true),
            Client: new PersonCardData("دوحة", "مصر · على نفذلي منذ 2023", [("7", "مشاريع"), ("61٪", "تم تشغيلها"), ("4.6", "تقييم")], true),
            Reqs: null,
            CtaLabel: "تقديم عرض",
            Failed: false, Closed: false, Score: 62),
        [("nafezly", 1400151)] = new(
            Title: "ربط API لبوابة دفع مع متجر Laravel",
            Budget: "150 – 300 $",
            Facts:
            [
                new("الميزانية", "150 – 300 $", false), new("مدة التسليم", "7 أيام", false),
                new("العروض", "9", false), new("الحالة", "مفتوح", true), new("نُشر", "منذ ساعتين", false),
            ],
            Desc: "ربط بوابة دفع محلية (فودافون كاش / انستاباي) مع متجر Laravel قائم مع Webhooks للتأكيدات و idempotency للمدفوعات.",
            Skills: ["Laravel", "PHP", "Webhooks", "بوابات دفع"],
            Executor: new PersonCardData("سارة.خ", "منفّذة معتمدة · على نفذلي منذ 2019", [("4.8", "التقييم (94)"), ("160", "مشروع ناجح")], true),
            Client: new PersonCardData("كريم", "مصر · على نفذلي منذ 2021", [("11", "مشاريع"), ("73٪", "تم تشغيلها"), ("4.4", "تقييم")], true),
            Reqs: null,
            CtaLabel: "تقديم عرض",
            Failed: false, Closed: false, Score: 81),
        [("nafezly", 1400117)] = new(
            Title: "تحليل بيانات حملات التسويق وبناء داشبورد",
            Budget: "ملخص أولي",
            Facts:
            [
                new("الميزانية", "ملخص أولي", false), new("مدة التسليم", "—", false),
                new("العروض", "—", false), new("الحالة", "—", false), new("نُشر", "منذ 4 س", false),
            ],
            Desc: "ملخص أولي فقط — تفاصيل المشروع لم تُثرَ بعد.",
            Skills: [],
            Executor: null,
            Client: new PersonCardData("نور", "مصر", [("—", "مشاريع"), ("—", "تقييم"), ("—", "تشغيل")], false),
            Reqs: null,
            CtaLabel: "تقديم عرض",
            Failed: true, Closed: false, Score: 47),
    };

    private readonly IProjectRepository _projects;
    private readonly ScrollView _scroller = new();
    private readonly Label _barLabel;
    private readonly Label _ctaLabel;
    private readonly Border _saveTop;
    private readonly Border _saveCta;
    private readonly Border _ctaButton;
    private readonly Grid _root;
    private readonly Border _toast;
    private readonly Label _toastLabel;
    private readonly Grid _ctaBar;
    private DetailData? _detail;
    private Label? _descLabel;
    private Label? _moreLabel;
    private bool _descExpanded;
    private bool _saved;

    /// <summary>Registered route for a project — shared by feed/home row taps and startup nav.</summary>
    public static AppRoutePath RouteFor(SourceId source, SiteProjectId projectId) =>
        AppRoutePath.From(PlainString.From(
            $"ProjectDetailsV4Page?sourceId={Uri.EscapeDataString(source.ToString())}&projectId={projectId.Primitive.Value}"));

    public string SourceIdText { get; set; } = string.Empty;

    public string ProjectIdText { get; set; } = string.Empty;

    public ProjectDetailsV4Page()
    {
        var services = IPlatformApplication.Current!.Services;
        _projects = services.GetRequiredService<IProjectRepository>();

        Title = string.Empty;
        BackgroundColor = V4.BgApp;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
#if ANDROID
        ParityChrome.Apply(this);
#endif

        (_root, _barLabel, _saveTop, _saveCta, _ctaButton, _ctaLabel, _ctaBar, _toast, _toastLabel) = BuildShell();
        Content = _root;
    }

    // Query properties land after construction but before navigation completes — the fixture
    // lookup must read them here, not in the ctor.
    private bool _loaded;

    protected override void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        if (_loaded)
        {
            return;
        }
        _loaded = true;
        _ = LoadAsync();
    }

    private (Grid Root, Label BarLabel, Border SaveTop, Border SaveCta, Border CtaButton, Label CtaLabel, Grid CtaBar, Border Toast, Label ToastLabel) BuildShell()
    {
        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
        };

        // ---------- .pd-bar ----------
        var back = new Border
        {
            WidthRequest = 36,
            HeightRequest = 36,
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Content = new FaIcon { Icon = FaGlyph.ArrowRight, FontSize = 15, TextColor = V4.Ink1 },
        };
        var backTap = new TapGestureRecognizer();
        backTap.Tapped += async (_, _) => await GoBackAsync();
        back.GestureRecognizers.Add(backTap);

        var barLabel = new Label
        {
            Text = "المشروع",
            FontFamily = V4.FontExtraBold,
            FontSize = 13,
            TextColor = V4.Ink2,
            VerticalOptions = LayoutOptions.Center,
        };
        var saveTop = V4Kit.IconButton(FaGlyph.Bookmark, regular: true, size: 15);
        WireSave(saveTop);
        var share = V4Kit.IconButton(FaGlyph.ArrowUpFromBracket, regular: false, size: 15);
        var shareTap = new TapGestureRecognizer();
        shareTap.Tapped += (_, _) => ShowToast("تم نسخ رابط المشروع — وضع النموذج الأولي");
        share.GestureRecognizers.Add(shareTap);
        var actions = new HorizontalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
        actions.Children.Add(share);
        actions.Children.Add(saveTop);

        var bar = new Grid
        {
            BackgroundColor = V4.Surface,
            Padding = new Thickness(10, 8),
            ColumnSpacing = 4,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            Children = { back, barLabel, actions },
        };
        Microsoft.Maui.Controls.Grid.SetColumn(barLabel, 1);
        Microsoft.Maui.Controls.Grid.SetColumn(actions, 3);
        var barLine = new BoxView { HeightRequest = 1, Color = V4.Line, VerticalOptions = LayoutOptions.End };
        Microsoft.Maui.Controls.Grid.SetColumnSpan(barLine, 4);
        bar.Children.Add(barLine);

        // ---------- .pd-cta (overlay at body bottom, like position:absolute) ----------
        var saveCta = new Border
        {
            WidthRequest = 46,
            HeightRequest = 46,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            BackgroundColor = V4.Surface,
            Content = new FaIcon { Icon = FaGlyph.Bookmark, Regular = true, FontSize = 15, TextColor = V4.Ink2 },
        };
        WireSave(saveCta);
        var ctaInner = new HorizontalStackLayout
        {
            Spacing = 7,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        ctaInner.Children.Add(new FaIcon { Icon = FaGlyph.PaperPlane, FontSize = 12, TextColor = V4.BrandOn });
        var ctaLabel = new Label
        {
            Text = "تقديم عرض",
            FontFamily = V4.FontExtraBold,
            FontSize = 14,
            TextColor = V4.BrandOn,
        };
        ctaInner.Children.Add(ctaLabel);
        var ctaButton = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            BackgroundColor = V4.Brand,
            Padding = new Thickness(18, 13),
            Content = ctaInner,
        };
        var ctaTap = new TapGestureRecognizer();
        ctaTap.Tapped += (_, _) => ShowToast("وضع النموذج الأولي — لا إرسال فعلي");
        ctaButton.GestureRecognizers.Add(ctaTap);

        var cta = new Grid
        {
            BackgroundColor = V4.Soft(V4.Surface, 0.92),
            Padding = new Thickness(16, 10),
            ColumnSpacing = 10,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            Children = { saveCta, ctaButton },
        };
        Microsoft.Maui.Controls.Grid.SetColumn(ctaButton, 1);
        var ctaLine = new BoxView { HeightRequest = 1, Color = V4.Line, VerticalOptions = LayoutOptions.Start };
        Microsoft.Maui.Controls.Grid.SetColumnSpan(ctaLine, 2);
        cta.Children.Add(ctaLine);
        cta.VerticalOptions = LayoutOptions.End;

        var bodyCell = new Grid { Children = { _scroller, cta } };
        Microsoft.Maui.Controls.Grid.SetRow(bodyCell, 1);
        root.Children.Add(bar);
        root.Children.Add(bodyCell);

        // ---------- .toast (bottom-center pill, hidden until fired) ----------
        var toastLabel = new Label
        {
            Text = string.Empty,
            FontFamily = V4.FontBold,
            FontSize = 12.5,
            TextColor = Colors.White,
        };
        var toast = new Border
        {
            BackgroundColor = V4.IsDark ? Color.FromArgb("#334155") : Color.FromArgb("#1E293B"),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(16, 9),
            Opacity = 0,
            InputTransparent = true,
            Content = toastLabel,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, 0, 110),
        };
        root.Children.Add(toast);
        Microsoft.Maui.Controls.Grid.SetRowSpan(toast, 2);

        return (root, barLabel, saveTop, saveCta, ctaButton, ctaLabel, cta, toast, toastLabel);
    }

    private void WireSave(Border button)
    {
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => ToggleSave();
        button.GestureRecognizers.Add(tap);
    }

    private void ToggleSave()
    {
        _saved = !_saved;
        SyncSaveButtons();
        ShowToast(_saved ? "حُفظ المشروع" : "أُزيل من المحفوظات");
    }

    private void SyncSaveButtons()
    {
        // saved → solid bookmark in brand-ink; unsaved → regular bookmark in ink-3.
        foreach (var b in new[] { _saveTop, _saveCta })
        {
            var icon = b.Content as FaIcon;
            if (icon is not null)
            {
                icon.Regular = !_saved;
                icon.TextColor = _saved ? V4.BrandInk : (b == _saveCta ? V4.Ink2 : V4.Ink3);
            }
            if (b == _saveCta)
            {
                b.Stroke = _saved ? V4.Soft(V4.Brand, 0.40) : V4.Line;
            }
        }
    }

    private async void ShowToast(string message)
    {
        _toastLabel.Text = message;
        _toast.Opacity = 1;
        try
        {
            await _toast.FadeTo(1, 120);
            await Task.Delay(2000);
            await _toast.FadeTo(0, 220);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetailsV4Page.Toast"), ex);
        }
    }

    private async Task LoadAsync()
    {
        DetailData? detail = null;
        var platform = MostaqlMeta;
        try
        {
            var isNafezly = SourceIdText.Equals("nafezly", StringComparison.OrdinalIgnoreCase);
            platform = isNafezly ? NafezlyMeta : MostaqlMeta;
            var sourceText = isNafezly ? "nafezly" : "mostaql";
            if (SourceId.TryFrom(PlainString.From(sourceText), out var source)
                && long.TryParse(ProjectIdText, out var rawId)
                && SiteProjectId.TryFrom(PlainLong.From(rawId), out var projectId))
            {
                var key = (sourceText, rawId);
                if (Fixtures.TryGetValue(key, out var fixture))
                {
                    detail = fixture;
                }
                else
                {
                    var result = await _projects.GetRecentAsync(source, PositiveInt.From(PlainInt.From(100)));
                    if (result.IsOk.Value)
                    {
                        var match = result.Value.FirstOrDefault(p => p.ProjectId == projectId);
                        if (match is not null)
                        {
                            detail = FromSummary(match, platform);
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetailsV4Page.Load"), ex);
        }

        _detail = detail;
        Render(platform);
    }

    private void Render(PlatformMeta platform)
    {
        _barLabel.Text = platform.Name;

        if (_detail is null || MobileStartupNavigation.ParityState == "not-found")
        {
            RenderNotFound();
            return;
        }

        var d = _detail;
        // .pd-body has no top padding (.pd-hero supplies 18px); bottom reserves the .pd-cta overlay.
        // Sections carry their own mockup padding (.pd-hero/.pd-facts/.pd-flow); no flex gap.
        var flow = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(0, 0, 0, 84) };
        flow.Children.Add(BuildHero(d, platform));
        flow.Children.Add(BuildFacts(d));
        flow.Children.Add(BuildFlow(d, platform));
        _scroller.Content = flow;
        _ctaLabel.Text = d.CtaLabel;
    }

    private View BuildHero(DetailData d, PlatformMeta platform)
    {
        var hero = new VerticalStackLayout { Padding = new Thickness(18, 18, 18, 6), Spacing = 0 };

        // .pd-srcline: tile + name + score pill (margin-inline-start:auto)
        var tile = new Border
        {
            WidthRequest = 26,
            HeightRequest = 26,
            BackgroundColor = Color.FromArgb(platform.Color),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            Content = new Label
            {
                Text = platform.Tile,
                FontFamily = V4.FontExtraBold,
                FontSize = 12,
                TextColor = Color.FromArgb(platform.On),
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
            },
        };
        var platformName = new Label
        {
            Text = platform.Name,
            FontFamily = V4.FontExtraBold,
            FontSize = 12,
            TextColor = V4.Ink3,
            VerticalOptions = LayoutOptions.Center,
        };
        var scorePill = new Border
        {
            BackgroundColor = V4.BrandSoft,
            Stroke = V4.Soft(V4.Brand, 0.30),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(12, 5),
            Content = new HorizontalStackLayout
            {
                Spacing = 6,
                Children =
                {
                    new FaIcon { Icon = FaGlyph.Star, FontSize = 10, TextColor = V4.BrandInk, VerticalOptions = LayoutOptions.Center },
                    new Label
                    {
                        Text = d.Score?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                        FontFamily = V4.FontExtraBold,
                        FontSize = 12,
                        TextColor = V4.BrandInk,
                        VerticalOptions = LayoutOptions.Center,
                    },
                },
            },
        };
        scorePill.IsVisible = d.Score is not null;
        var srcline = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 8,
            Margin = new Thickness(0, 0, 0, 12),
            Children = { tile, platformName, scorePill },
        };
        Microsoft.Maui.Controls.Grid.SetColumn(platformName, 1);
        Microsoft.Maui.Controls.Grid.SetColumn(scorePill, 3);

        var h1 = new Label
        {
            Text = d.Title,
            FontFamily = V4.FontBlack,
            FontSize = 20,
            LineHeight = 1.5,
            TextColor = V4.Ink1,
        };

        // .pd-client-line: user icon + name + dot + meta-head.
        var clientLine = new HorizontalStackLayout
        {
            Spacing = 6,
            Margin = new Thickness(0, 8, 0, 0),
            Children =
            {
                new FaIcon { Icon = FaGlyph.User, Regular = true, FontSize = 10, TextColor = V4.Ink3, VerticalOptions = LayoutOptions.Center },
                new Label
                {
                    Text = $"{d.Client.Name} · {ClientMetaHead(d.Client.Meta)}",
                    FontFamily = V4.FontMedium,
                    FontSize = 12.5,
                    TextColor = V4.Ink3,
                    VerticalOptions = LayoutOptions.Center,
                },
            },
        };

        // .pd-status-chip
        (Color bg, Color fg, FaGlyph icon, string text, bool open) chip = d.Closed
            ? (V4.Surface2, V4.Ink3, FaGlyph.Lock, "مغلق", false)
            : d.Failed
                ? (V4.Surface2, V4.Ink3, FaGlyph.TriangleExclamation, "ملخص أولي", false)
                : (V4.Soft(V4.Positive, 0.13), V4.Positive, FaGlyph.Circle, "مفتوح للتقديم", true);
        var chipContent = new HorizontalStackLayout { Spacing = 5 };
        if (chip.open)
        {
            chipContent.Children.Add(new BoxView { WidthRequest = 6, HeightRequest = 6, CornerRadius = 3, Color = V4.Positive, VerticalOptions = LayoutOptions.Center });
        }
        else
        {
            chipContent.Children.Add(new FaIcon { Icon = chip.icon, FontSize = 9, TextColor = chip.fg, VerticalOptions = LayoutOptions.Center });
        }
        chipContent.Children.Add(new Label
        {
            Text = chip.text,
            FontFamily = V4.FontExtraBold,
            FontSize = 11,
            TextColor = chip.fg,
            VerticalOptions = LayoutOptions.Center,
        });
        var chipBorder = new Border
        {
            BackgroundColor = chip.bg,
            Stroke = d.Closed ? V4.Line : Colors.Transparent,
            StrokeThickness = d.Closed ? 1 : 0,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(10, 4),
            Content = chipContent,
            Margin = new Thickness(0, 10, 0, 0),
            HorizontalOptions = LayoutOptions.Start,
        };

        hero.Children.Add(srcline);
        hero.Children.Add(h1);
        hero.Children.Add(clientLine);
        hero.Children.Add(chipBorder);
        return hero;
    }

    private static string ClientMetaHead(string meta)
    {
        var idx = meta.IndexOf('·');
        return (idx >= 0 ? meta[..idx] : meta).Trim();
    }

    private View BuildFacts(DetailData d)
    {
        // .pd-facts: horizontal snap strip, padding 14/18/6, gap 8.
        var strip = new HorizontalStackLayout { Spacing = 8 };
        foreach (var f in d.Facts)
        {
            var fact = new Border
            {
                BackgroundColor = V4.Surface2,
                Stroke = V4.Line,
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 14 },
                Padding = new Thickness(12, 10),
                MinimumWidthRequest = 78,
                Content = new VerticalStackLayout
                {
                    Spacing = 2,
                    Children =
                    {
                        new Label { Text = f.Label, FontFamily = V4.FontBold, FontSize = 10, TextColor = V4.Ink3 },
                        new Label
                        {
                            Text = f.Value,
                            FontFamily = V4.FontBlack,
                            FontSize = 13.5,
                            TextColor = f.Positive ? V4.Positive : V4.Ink1,
                            FlowDirection = f.Label == "الميزانية" ? FlowDirection.LeftToRight : FlowDirection.RightToLeft,
                        },
                    },
                },
            };
            strip.Children.Add(fact);
        }
        return new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            Padding = new Thickness(18, 14, 18, 6),
            Content = strip,
        };
    }

    private View BuildFlow(DetailData d, PlatformMeta platform)
    {
        var flow = new VerticalStackLayout { Spacing = 18, Padding = new Thickness(18, 14, 18, 0) };

        if (d.Failed)
        {
            // .pd-fail: warn wash banner, retry underlined at the inline end.
            var retry = new Label
            {
                Text = "إعادة المحاولة",
                FontFamily = V4.FontExtraBold,
                FontSize = 11.5,
                TextColor = V4.Warn,
                TextDecorations = TextDecorations.Underline,
            };
            var retryTap = new TapGestureRecognizer();
            retryTap.Tapped += (_, _) => ShowToast("إعادة المحاولة — وضع النموذج الأولي");
            retry.GestureRecognizers.Add(retryTap);
            var failBanner = new Border
            {
                BackgroundColor = Color.FromRgba(199, 119, 0, 0.10),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 14 },
                Padding = new Thickness(14, 12),
                Margin = new Thickness(18, 14, 18, 0),
                Content = new Grid
                {
                    ColumnDefinitions =
                    {
                        new ColumnDefinition(GridLength.Star),
                        new ColumnDefinition(GridLength.Auto),
                    },
                    Children =
                    {
                        new HorizontalStackLayout
                        {
                            Spacing = 10,
                            VerticalOptions = LayoutOptions.Center,
                            Children =
                            {
                                new FaIcon { Icon = FaGlyph.TriangleExclamation, FontSize = 14, TextColor = V4.Warn, VerticalOptions = LayoutOptions.Center },
                                new Label
                                {
                                    Text = "تعذّر إثراء التفاصيل — بعض الحقول غير متاحة.",
                                    FontFamily = V4.FontRegular,
                                    FontSize = 12,
                                    LineHeight = 1.7,
                                    TextColor = V4.Ink2,
                                    VerticalOptions = LayoutOptions.Center,
                                },
                            },
                        },
                        retry,
                    },
                },
            };
            Microsoft.Maui.Controls.Grid.SetColumn(retry, 1);
            flow.Children.Add(failBanner);
        }

        // desc + «عرض المزيد»
        _descLabel = new Label
        {
            Text = d.Desc,
            FontFamily = V4.FontRegular,
            FontSize = 13.5,
            LineHeight = 2,
            TextColor = V4.Ink2,
            MaxLines = _descExpanded ? int.MaxValue : 5,
        };
        _moreLabel = new Label
        {
            Text = _descExpanded ? "عرض أقل" : "عرض المزيد",
            FontFamily = V4.FontExtraBold,
            FontSize = 12.5,
            TextColor = V4.BrandInk,
            Margin = new Thickness(0, 8, 0, 0),
        };
        var moreTap = new TapGestureRecognizer();
        moreTap.Tapped += (_, _) =>
        {
            _descExpanded = !_descExpanded;
            if (_descLabel is not null)
            {
                _descLabel.MaxLines = _descExpanded ? int.MaxValue : 5;
            }
            if (_moreLabel is not null)
            {
                _moreLabel.Text = _descExpanded ? "عرض أقل" : "عرض المزيد";
            }
        };
        _moreLabel.GestureRecognizers.Add(moreTap);
        flow.Children.Add(new VerticalStackLayout { Spacing = 0, Children = { _descLabel, _moreLabel } });

        if (d.Skills.Length > 0)
        {
            var section = new VerticalStackLayout { Spacing = 0 };
            section.Children.Add(SectionLabel("المهارات المطلوبة"));
            var chips = new FlexLayout { Wrap = FlexWrap.Wrap };
            foreach (var s in d.Skills)
            {
                var chip = V4Kit.SkillChip(s);
                // .pd-chips gap 7 — FlexLayout has no gap; approximate with right+bottom margin.
                chip.Margin = new Thickness(0, 0, 7, 7);
                chips.Children.Add(chip);
            }
            section.Children.Add(chips);
            flow.Children.Add(section);
        }

        if (d.Executor is { } executor)
        {
            var section = new VerticalStackLayout { Spacing = 0 };
            section.Children.Add(SectionLabel("المنفذ المقترح"));
            section.Children.Add(PersonCard(executor));
            flow.Children.Add(section);
        }

        var clientSection = new VerticalStackLayout { Spacing = 0 };
        clientSection.Children.Add(SectionLabel("صاحب المشروع"));
        // verified badge: upwork/nafezly clients carry it in the mockup.
        var client = d.Client.Verified ? d.Client : d.Client with { Verified = platform.Name == "نفذلي" };
        clientSection.Children.Add(PersonCard(client));
        flow.Children.Add(clientSection);

        if (d.Reqs is { Length: > 0 } reqs)
        {
            var section = new VerticalStackLayout { Spacing = 0 };
            section.Children.Add(SectionLabel("متطلبات التقديم"));
            var card = new Border
            {
                BackgroundColor = V4.Surface,
                Stroke = V4.Line,
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 16 },
                Padding = new Thickness(14, 4),
                Content = new VerticalStackLayout(),
            };
            var list = (VerticalStackLayout)card.Content;
            for (var i = 0; i < reqs.Length; i++)
            {
                var reqLabel = new Label
                {
                    Text = reqs[i],
                    FontFamily = V4.FontMedium,
                    FontSize = 13,
                    TextColor = V4.Ink1,
                    VerticalOptions = LayoutOptions.Center,
                };
                var row = new Grid
                {
                    ColumnDefinitions =
                    {
                        new ColumnDefinition(GridLength.Auto),
                        new ColumnDefinition(GridLength.Star),
                    },
                    ColumnSpacing = 10,
                    Padding = new Thickness(0, 12),
                    Children =
                    {
                        new Border
                        {
                            WidthRequest = 22,
                            HeightRequest = 22,
                            BackgroundColor = V4.Soft(V4.Positive, 0.14),
                            StrokeThickness = 0,
                            StrokeShape = new RoundRectangle { CornerRadius = 7 },
                            Content = new FaIcon { Icon = FaGlyph.Check, FontSize = 10, TextColor = V4.Positive },
                        },
                        reqLabel,
                    },
                };
                Microsoft.Maui.Controls.Grid.SetColumn(reqLabel, 1);
                if (i > 0)
                {
                    var hairline = new BoxView { HeightRequest = 1, Color = V4.Line, VerticalOptions = LayoutOptions.Start };
                    Microsoft.Maui.Controls.Grid.SetColumnSpan(hairline, 2);
                    row.Children.Add(hairline);
                }
                list.Children.Add(row);
            }
            section.Children.Add(card);
            flow.Children.Add(section);
        }

        return flow;
    }

    /// <summary>.pd-label — 12px bold ink-2 with a 3×12 brand tick (::before).</summary>
    private static View SectionLabel(string text)
    {
        return new HorizontalStackLayout
        {
            Spacing = 7,
            Margin = new Thickness(2, 0, 2, 9),
            Children =
            {
                new Border
                {
                    WidthRequest = 3,
                    HeightRequest = 12,
                    BackgroundColor = V4.Brand,
                    StrokeThickness = 0,
                    StrokeShape = new RoundRectangle { CornerRadius = 3 },
                    VerticalOptions = LayoutOptions.Center,
                },
                new Label
                {
                    Text = text,
                    FontFamily = V4.FontExtraBold,
                    FontSize = 12,
                    TextColor = V4.Ink2,
                    VerticalOptions = LayoutOptions.Center,
                },
            },
        };
    }

    /// <summary>.pd-person — avatar + name/verified + meta + equal-width stat cells.</summary>
    private static View PersonCard(PersonCardData p)
    {
        var nameParts = p.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var initials = string.Concat(nameParts.Take(2).Select(w => w[0]));
        if (initials.Length == 0)
        {
            initials = "؟";
        }

        var avatar = new Border
        {
            WidthRequest = 46,
            HeightRequest = 46,
            BackgroundColor = V4.Surface2,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 23 },
            Content = new Label
            {
                Text = initials,
                FontFamily = V4.FontBlack,
                FontSize = 15,
                TextColor = V4.Ink2,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
            },
        };

        var nameRow = new HorizontalStackLayout { Spacing = 5 };
        nameRow.Children.Add(new Label
        {
            Text = p.Name,
            FontFamily = V4.FontExtraBold,
            FontSize = 14,
            TextColor = V4.Ink1,
            VerticalOptions = LayoutOptions.Center,
        });
        if (p.Verified)
        {
            nameRow.Children.Add(new FaIcon { Icon = FaGlyph.CircleCheck, FontSize = 12, TextColor = V4.Positive, VerticalOptions = LayoutOptions.Center });
        }

        var main = new VerticalStackLayout
        {
            Spacing = 0,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                nameRow,
                new Label { Text = p.Meta, FontFamily = V4.FontRegular, FontSize = 11.5, TextColor = V4.Ink3, Margin = new Thickness(0, 2, 0, 0) },
            },
        };

        // .pd-person-stats: cells split equally, top hairline, value over caption.
        var statsGrid = new Grid
        {
            Margin = new Thickness(0, 10, 0, 0),
            Padding = new Thickness(0, 9, 0, 0),
        };
        for (var i = 0; i < p.Stats.Length; i++)
        {
            statsGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var cell = new VerticalStackLayout { Spacing = 0, HorizontalOptions = LayoutOptions.Center };
            cell.Children.Add(new Label
            {
                Text = p.Stats[i].Value,
                FontFamily = V4.FontBlack,
                FontSize = 13.5,
                TextColor = V4.Ink1,
                HorizontalTextAlignment = TextAlignment.Center,
            });
            if (p.Stats[i].Caption.Length > 0)
            {
                cell.Children.Add(new Label
                {
                    Text = p.Stats[i].Caption,
                    FontFamily = V4.FontBold,
                    FontSize = 10,
                    TextColor = V4.Ink3,
                    HorizontalTextAlignment = TextAlignment.Center,
                });
            }
            Microsoft.Maui.Controls.Grid.SetColumn(cell, i);
            statsGrid.Children.Add(cell);
        }
        var statsLine = new BoxView { HeightRequest = 1, Color = V4.Line, VerticalOptions = LayoutOptions.Start };
        Microsoft.Maui.Controls.Grid.SetColumnSpan(statsLine, p.Stats.Length);
        statsGrid.Children.Add(statsLine);

        main.Children.Add(statsGrid);

        return new Border
        {
            BackgroundColor = V4.Surface,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = new Thickness(14, 13),
            Content = new HorizontalStackLayout
            {
                Spacing = 12,
                Children = { avatar, main },
            },
        };
    }

    private void RenderNotFound()
    {
        _scroller.Content = new VerticalStackLayout
        {
            Spacing = 10,
            Padding = new Thickness(24, 80, 24, 24),
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                new FaIcon { Icon = FaGlyph.FolderOpen, Regular = true, FontSize = 32, TextColor = V4.Ink3, HorizontalOptions = LayoutOptions.Center },
                new Label { Text = "المشروع غير موجود", FontFamily = V4.FontBold, FontSize = 14, TextColor = V4.Ink1, HorizontalTextAlignment = TextAlignment.Center },
                new Label { Text = "ربما أُزيل من القائمة أو تغيّرت المنصة النشطة.", FontFamily = V4.FontRegular, FontSize = 12, TextColor = V4.Ink3, HorizontalTextAlignment = TextAlignment.Center },
            },
        };
        // Empty state hides the CTA entirely (cta.innerHTML = '').
        if (_ctaBar is not null)
        {
            _ctaBar.IsVisible = false;
        }
    }

    private DetailData FromSummary(ProjectSummary p, PlatformMeta platform)
    {
        var skills = SkillsFormatter.ParseTags(p.SkillsText).Select(s => s.Value).ToArray();
        var budgetText = p.Budget is { } b ? b.AsPlain().Value : "—";
        var proposals = p.ProposalCount.Primitive.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var days = p.DeliveryDays?.Primitive.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "—";
        var time = p.PublishTimeText.Value is { Length: > 0 } t ? t.Trim() : ArabicRelativeTime.Since(p.DiscoveredAt).Value;
        return new DetailData(
            Title: p.Title.ToString(),
            Budget: budgetText,
            Facts:
            [
                new("الميزانية", budgetText, false),
                new("مدة التنفيذ", days, false),
                new("العروض", proposals, false),
                new("نُشر", time, false),
            ],
            Desc: p.Description.Value,
            Skills: skills,
            Executor: null,
            Client: new PersonCardData(
                string.IsNullOrWhiteSpace(p.ClientName.Value) ? "عميل" : p.ClientName.Value,
                platform.Name == "نفذلي" ? "على نفذلي" : "على مستقل",
                [(proposals, "عرض"), (days, "يوم"), ("—", "")],
                platform.Name == "نفذلي"),
            Reqs: null,
            CtaLabel: "تقديم عرض",
            Failed: p.EnrichmentStatus == EnrichmentStatus.Failed,
            Closed: p.ProjectStatus?.AsPlain().Value is "closed" or "awarded",
            Score: null);
    }

    private static async Task GoBackAsync()
    {
        try
        {
            if (Shell.Current is { } shell && shell.Navigation.NavigationStack.Count > 1)
            {
                await shell.GoToAsync("..");
            }
            else if (Shell.Current is { } s)
            {
                await s.GoToAsync("//MainWindowPage");
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetailsV4Page.GoBack"), ex);
        }
    }
}
