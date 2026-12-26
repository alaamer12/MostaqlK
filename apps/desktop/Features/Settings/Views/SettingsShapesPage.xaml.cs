using MostaqlK.Core.Sources;
using MostaqlK.Features.Settings;
using MostaqlK.Services;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.PlatformComponents.SettingsRow;

namespace MostaqlK.Features.Settings.Views;

/// <summary>
/// Dev-only CRAFT gallery: the MAUI twin of
/// <c>design/surfaces/desktop/pages/settings-shapes.html</c>. Every row is produced by
/// <see cref="SettingsRow"/> from a <see cref="SettingsDescriptor"/> alone — the page contains no
/// row markup at all, which is the point of the plugin system.
/// <para>
/// The fixture content mirrors the mockup's literal copy cell for cell (same Arabic, same order,
/// same states), because a parity score against different dummy data can never converge: the
/// renderer is what is being measured, not the wording. One cell is NOT synthetic — the
/// "partially overridden" cookie row is the real <see cref="SettingsCatalog.Compose"/> output for
/// Nafezly with a label-only override, so the layer merge is proven end to end on screen.
/// </para>
/// <para>
/// Reached only through <c>--default-page=settings-shapes</c> (the parity harness); no user-facing
/// navigation leads here. <c>--parity-shape=&lt;shape&gt;</c> and <c>--parity-state=&lt;state&gt;</c>
/// isolate one section / one cell so every gallery cell is screenshot-addressable at 1280x800
/// without scrolling, mirroring the mockup's <c>?shape=</c> / <c>?state=</c> force script.
/// </para>
/// </summary>
public partial class SettingsShapesPage : ContentPage
{
    private readonly Dictionary<string, object?> _store = new(StringComparer.Ordinal);
    private readonly string? _shapeFilter;
    private readonly string? _stateFilter;

    public SettingsShapesPage()
    {
        InitializeComponent();
        var args = Environment.GetCommandLineArgs().Select(static arg => PlainString.From(arg)).ToArray();
        _shapeFilter = ParityLaunchFlags.ParityShape(args)?.Value;
        _stateFilter = ParityLaunchFlags.ParityStateFilter(args)?.Value;
        Build();
    }

    /// <summary>One gallery cell: a variant caption plus the descriptor that renders it.</summary>
    private sealed record Cell(
        string Caption,
        string State,
        SettingsDescriptor Descriptor,
        object? Value = null,
        string? ValueText = null,
        string? ErrorText = null,
        bool Disabled = false,
        // Only the PlatformSwitches cells carry these; every other shape leaves them empty.
        IReadOnlyList<SettingsPlatformSwitchItem>? Platforms = null);

    /// <summary>One shape section: the mockup's sticky head plus its variant cells.</summary>
    private sealed record ShapeSpec(
        string Shape,
        string EyebrowText,
        string TitleAr,
        string? HintAr,
        bool UseGrid,
        IReadOnlyList<Cell> Cells);

    private void Build()
    {
        Host.Children.Clear();
        BackgroundColor = BgApp;

        Host.Children.Add(Toolbar());
        foreach (var section in Sections())
        {
            if (_shapeFilter is not null && !section.Shape.Equals(_shapeFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Host.Children.Add(SectionHead(section));
            var cells = section.Cells
                .Where(c => _stateFilter is null || c.State.Equals(_stateFilter, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (cells.Count > 0)
            {
                Host.Children.Add(SectionPad(section.UseGrid, cells));
            }
        }

        Host.Children.Add(new BoxView { HeightRequest = 40, Color = Surface });
    }

    // ------------------------------------------------------------------ fixture

    /// <summary>
    /// The catalog the mockup draws, as data. Section order, captions and copy are the mockup's;
    /// nothing here is a production setting (the production inventory is
    /// <c>SettingsCatalog.Builtin</c>) except the composed cookie override below.
    /// </summary>
    private static IReadOnlyList<ShapeSpec> Sections()
    {
        var overriddenCookie = ComposedCookieRow();

        return
        (global::MostaqlK.Features.Settings.Views.SettingsShapesPage.ShapeSpec[])[
            new("toggle", "Toggle", "مفتاح",
                "قيمة منطقية واحدة: تشغيل/إيقاف. يُكتب فورًا عبر الطابور المؤجَّل.", true,
                (global::MostaqlK.Features.Settings.Views.SettingsShapesPage.Cell[])[
                    new Cell("صحيح — مفعّل", "valid",
                        Toggle("gallery.toggle.on", "تنبيهات هذه المنصة") with
                        { HintAr = S("لن تصلك تنبيهات من هذه المنصة أثناء الإيقاف") }, Value: true),
                    new Cell("صحيح — متوقف", "off",
                        Toggle("gallery.toggle.off", "تخطي المشاريع المغلقة"), Value: false),
                    new Cell("معطّل (لا تملكه هذه المنصة)", "disabled",
                        Toggle("gallery.toggle.disabled", "تجميع التنبيهات") with
                        { HintAr = S("متاح على مستوى النظام فقط") }, Value: true, Disabled: true),
                ]),

            new("numeric", "NumericBounded", "رقم ذو حدَّين",
                "min/max/step + وحدة + رسالة خطأ من الـ descriptor نفسه (Template {0}={min} {1}={max}).", true,
                (global::MostaqlK.Features.Settings.Views.SettingsShapesPage.Cell[])[
                    new Cell("صحيح", "valid", Numeric("gallery.numeric.interval", "فاصل الفحص", "ثانية"), Value: 30),
                    new Cell("مقصوص عند الحد", "clamped", Numeric("gallery.numeric.clamped", "حد الطلبات", "طلب/دقيقة") with
                    {
                        Max = Pos(60),
                        HintAr = S("ضُبط تلقائيًا على الحد الأقصى (60)"),
                        HintTone = SettingsHintTone.Brand,
                    }, Value: 60),
                    new Cell("خطأ — خارج المدى", "error", Numeric("gallery.numeric.error", "فاصل الفحص", "ثانية"),
                        Value: 5000, ErrorText: "القيمة يجب أن تكون بين 10 و3600 ثانية — المدخل 5000."),
                    new Cell("معطّل", "disabled", Numeric("gallery.numeric.parallel", "طلبات متزامنة", "بالتوازي"),
                        Value: 4, Disabled: true),
                ]),

            new("text", "TextEntry", "نص",
                "عزل LTR إلزامي للقيم التقنية داخل واجهة عربية.", true,
                (global::MostaqlK.Features.Settings.Views.SettingsShapesPage.Cell[])[
                    new Cell("صحيح — معزول LTR", "valid",
                        Text("gallery.text.params", "معاملات البحث") with
                        { HintAr = S("تُضاف كما هي إلى رابط بحث المنصة") },
                        Value: "category=development&sort=latest"),
                    new Cell("خطأ — ترميز غير مقبول", "error", Text("gallery.text.error", "معاملات البحث"),
                        Value: "q=<script>", ErrorText: "الحرف \"<\" غير مسموح في روابط المنصات."),
                ]),

            new("enum", "EnumPicker", "قائمة اختيار",
                "خياراتها من Options في الـ descriptor — لا مصفوفات عربية في الكود.", true,
                (global::MostaqlK.Features.Settings.Views.SettingsShapesPage.Cell[])[
                    new Cell("صحيح", "valid", GroupingMode("gallery.enum.mode"), Value: "batch"),
                    new Cell("معطّل", "disabled", GroupingMode("gallery.enum.disabled"), Value: "batch", Disabled: true),
                ]),

            new("cookie", "CookieEditor", "محرر الجلسة",
                "مركّب: حالة + رفع + حفظ + مسح، بحالات انشغال/نجاح/فشل. النص قابل للتجاوز الجزئي من كل منصة.", true,
                (global::MostaqlK.Features.Settings.Views.SettingsShapesPage.Cell[])[
                    new Cell("مرتبط", "valid",
                        Cookie("gallery.cookie.linked", "ارفع ملف ال cookies الخاص بك") with
                        { SecondaryLabelAr = S("إلغاء الربط"), HintTone = SettingsHintTone.Success },
                        ValueText: "جلسة محفوظة (24 كوكيز) — آخر تحديث 2026-10-27 09:14"),
                    new Cell("قيد التحقق", "busy",
                        Cookie("gallery.cookie.busy", "ارفع ملف ال cookies الخاص بك") with
                        { HintTone = SettingsHintTone.Brand },
                        ValueText: "جارٍ التحقق من الملف وتشفيره…", Disabled: true),
                    new Cell("فشل التحليل", "error",
                        Cookie("gallery.cookie.failed", "ارفع ملف ال cookies الخاص بك") with
                        { ActionLabelAr = S("أعد المحاولة") },
                        ErrorText: "لم يُعثر على أي كوكيز صالحة في الملف. صدّر الملف بصيغة Netscape من متصفحك."),
                    new Cell("نص متجاوز جزئيًا (نفذلي)", "overridden",
                        overriddenCookie with
                        { HintAr = S("نفس الشكل والقيم — النص فقط تجاوزته المنصة") },
                        ValueText: null),
                ]),

            new("switches", "PlatformSwitches", "مفاتيح المنصات",
                "مركّب: مفتاح لكل منصة مسجّلة — تُسرَد المنصات من سجلّها، فلا يُسمّى أي منها في الشيفرة. الإيقاف صمتٌ شبكي لا حذف: يتوقف الفحص والإثراء والتنبيهات وتبقى المشاريع والتنقّل. آخر منصة مفعّلة تُرسم مقفلة مع سببها بدل أن يُرفض نقرها.", true,
                (global::MostaqlK.Features.Settings.Views.SettingsShapesPage.Cell[])[
                    new Cell("كلها مفعّلة", "valid", PlatformSwitches("gallery.switches.all"),
                        Platforms: SwitchItems(secondOn: true)),
                    new Cell("منصة معطّلة — الباقية مقفلة", "locked",
                        PlatformSwitches("gallery.switches.locked") with
                        { HintAr = S("منصة واحدة على الأقل يجب أن تبقى مفعّلة — لا يمكن إيقاف آخر منصة مفعّلة.") },
                        Platforms: SwitchItems(secondOn: false)),
                ]),

            new("stat", "ReadOnlyStat", "إحصاء + فعل", null, false,
                (global::MostaqlK.Features.Settings.Views.SettingsShapesPage.Cell[])[
                    new Cell("صحيح", "valid",
                        new SettingsDescriptor(K("gallery.stat.archive"), SettingsShape.ReadOnlyStat, SettingsScope.PerSource,
                            S("الأرشيف"), S("gallery"), N(0)) { SecondaryLabelAr = S("عرض"), CommandName = S("ViewArchive") },
                        ValueText: "98 مشروعًا"),
                ]),

            new("action", "ActionButton", "زر فعل", null, true,
                (global::MostaqlK.Features.Settings.Views.SettingsShapesPage.Cell[])[
                    new Cell("أساسي / شبحي", "valid",
                        new SettingsDescriptor(K("gallery.action.save"), SettingsShape.ActionButton, SettingsScope.Global,
                            S("حفظ التغييرات"), S("gallery"), N(0))
                        { ActionLabelAr = S("حفظ"), SecondaryLabelAr = S("إعادة تعيين"), CommandName = S("Save") }),
                    new Cell("معطّل (لا تغييرات)", "disabled",
                        new SettingsDescriptor(K("gallery.action.saveDisabled"), SettingsShape.ActionButton, SettingsScope.Global,
                            S("حفظ التغييرات"), S("gallery"), N(0)) { ActionLabelAr = S("حفظ"), CommandName = S("Save") },
                        Disabled: true),
                ]),

            new("link", "LinkOut", "رابط خارجي", null, false,
                (global::MostaqlK.Features.Settings.Views.SettingsShapesPage.Cell[])[
                    new Cell("صحيح", "valid",
                        new SettingsDescriptor(K("gallery.link.source"), SettingsShape.LinkOut, SettingsScope.PerSource,
                            S("صفحة المنصة"), S("gallery"), N(0))
                        { ActionLabelAr = S("عرض في مستقل"), CommandName = S("OpenSource") }),
                ]),

            new("info", "InfoBanner", "تنويه", null, false,
                (global::MostaqlK.Features.Settings.Views.SettingsShapesPage.Cell[])[
                    new Cell("صحيح", "valid",
                        new SettingsDescriptor(K("gallery.info.v1"), SettingsShape.InfoBanner, SettingsScope.Global,
                            S("هذه إعدادات النسخة الأولى؛ التخصيص الذكي لكل منصة يصل لاحقًا."), S("gallery"), N(0))),
                ]),

            // The mockup renders this shape AS its own section head, so the section has no pad.
            new("header", "SectionHeader", "رأس قسم",
                "هذا الرأس الذي تقرأه الآن هو الشكل — لاصق، بشعيرة سفلية، وأيقونة من الـ descriptor (fa-plug / fa-sliders).",
                false, []),

            new("slider", "Slider", "مؤشر متدرّج", "مدى + قيمة حية بجانب المقبض.", true,
                (global::MostaqlK.Features.Settings.Views.SettingsShapesPage.Cell[])[
                    new Cell("صحيح", "valid", RateSlider("gallery.slider.ceiling", "سقف الطلبات في الدقيقة"), Value: 12),
                    new Cell("معطّل", "disabled", RateSlider("gallery.slider.ceilingDisabled", "سقف الطلبات"), Value: 30, Disabled: true),
                ]),

            new("chips", "MultiChoiceChips", "رقائق متعددة",
                "نفس شكل رقائق الفلاتر — مجموعة قيم مقبولة من Options.", true,
                (global::MostaqlK.Features.Settings.Views.SettingsShapesPage.Cell[])[
                    new Cell("محدد/غير محدد", "valid", Skills("gallery.chips.skills"),
                        Value: new List<string> { "web", "design" }),
                    new Cell("لا اختيار", "error", Skills("gallery.chips.none"),
                        Value: Array.Empty<string>(), ErrorText: "اختر مهارة واحدة على الأقل."),
                ]),

            new("segmented", "SegmentedButtons", "أزرار مجزّأة", null, true,
                (global::MostaqlK.Features.Settings.Views.SettingsShapesPage.Cell[])[
                    new Cell("ثلاث حالات", "valid", Appearance("gallery.segmented.theme"), Value: "dark"),
                    new Cell("معطّل", "disabled", Appearance("gallery.segmented.disabled"), Value: "light", Disabled: true),
                ]),

            new("file", "FilePicker", "اختيار ملف", "اسم الملف فقط يظهر؛ المحتوى لا يُنسخ لأي مكان.", true,
                (global::MostaqlK.Features.Settings.Views.SettingsShapesPage.Cell[])[
                    new Cell("ملف مختار", "valid",
                        new SettingsDescriptor(K("gallery.file.picked"), SettingsShape.FilePicker, SettingsScope.PerSource,
                            S("ملف الجلسة"), S("gallery"), N(0)) { SecondaryLabelAr = S("تغيير"), CommandName = S("PickFile") },
                        ValueText: "cookies.txt"),
                    new Cell("فارغ", "empty",
                        new SettingsDescriptor(K("gallery.file.empty"), SettingsShape.FilePicker, SettingsScope.PerSource,
                            S("ملف الجلسة"), S("gallery"), N(0))
                        { HintAr = S("لم يُختر ملف بعد"), ActionLabelAr = S("اختيار ملف…"), CommandName = S("PickFile") }),
                ]),
        ];
    }

    private static NonEmptyString S(string value) => NonEmptyString.From(PlainString.From(value));
    private static PlainString P(string value) => PlainString.From(value);
    private static SettingKey K(string value) => SettingKey.From(PlainString.From(value));
    private static NonNegativeInt N(int value) => NonNegativeInt.From(PlainInt.From(value));
    private static PositiveInt Pos(int value) => PositiveInt.From(PlainInt.From(value));
    private static FilterFacetOption Opt(string value, string labelAr) => new(FilterFacetValue.From(PlainString.From(value)), S(labelAr));

    private static SettingsDescriptor Toggle(string key, string label) =>
        new(K(key), SettingsShape.Toggle, SettingsScope.PerSource, S(label), S("gallery"), N(0)) { Value = SettingsValueKind.Bool };

    private static SettingsDescriptor Numeric(string key, string label, string unit) =>
        new(K(key), SettingsShape.NumericBounded, SettingsScope.PerSource, S(label), S("gallery"), N(0))
        { Min = N(10), Max = Pos(3600), UnitAr = S(unit), Value = SettingsValueKind.Int, Validation = SettingsValidationKind.IntRange };

    private static SettingsDescriptor Text(string key, string label) =>
        new(K(key), SettingsShape.TextEntry, SettingsScope.PerSource, S(label), S("gallery"), N(0))
        { Value = SettingsValueKind.String, IsLtr = PlainBool.True };

    private static SettingsDescriptor Cookie(string key, string label) =>
        new(K(key), SettingsShape.CookieEditor, SettingsScope.PerSource, S(label), S("gallery"), N(0))
        { ActionLabelAr = S("رفع ملف"), AutomationId = P(key) };

    private static SettingsDescriptor PlatformSwitches(string key) =>
        new(K(key), SettingsShape.PlatformSwitches, SettingsScope.Global, S("المنصات"), S("gallery"), N(0))
        {
            HintAr = S("منصة واحدة على الأقل يجب أن تبقى مفعّلة. الإيقاف يوقف الفحص والإثراء والتنبيهات فقط — المشاريع المحفوظة والتنقّل والروابط تبقى كما هي."),
            AutomationId = P(key),
        };

    /// <summary>
    /// The gallery's switch lines, enumerated from the registered source descriptors (so the fixture
    /// names no platform either) with the lock derived exactly as <c>PlatformEnablement.LockedSource</c>
    /// derives it — the only enabled platform is the locked one — instead of hand-drawing a state the
    /// product cannot reach.
    /// </summary>
    private static IReadOnlyList<SettingsPlatformSwitchItem> SwitchItems(bool secondOn)
    {
        var sources = new SourceRegistry((global::MostaqlK.Core.Sources.ISourceDescriptor[])[MostaqlSource.Instance, NafezlySource.Instance]).All;
        var flags = sources.Select((_, index) => index == 0 || secondOn).ToList();
        var enabledCount = flags.Count(on => on);

        return sources.Select((source, index) => new SettingsPlatformSwitchItem(
            source.Id,
            source.DisplayNameAr,
            PlainBool.From(flags[index]),
            PlainBool.From(flags[index] && enabledCount == 1),
            P($"Settings_PlatformSwitch_{source.Id.ToString()}"))).ToList();
    }

    private static SettingsDescriptor GroupingMode(string key) =>
        new(K(key), SettingsShape.EnumPicker, SettingsScope.Global, S("نمط التجميع"), S("gallery"), N(0))
        {
            Value = SettingsValueKind.Enum,
            Options = (global::MostaqlK.Core.Sources.FilterFacetOption[])[Opt("platform", "حسب المنصة"), Opt("batch", "دفعة واحدة"), Opt("single", "فردي")],
        };

    private static SettingsDescriptor RateSlider(string key, string label) =>
        new(K(key), SettingsShape.Slider, SettingsScope.PerSource, S(label), S("gallery"), N(0))
        { Min = N(1), Max = Pos(60), Value = SettingsValueKind.Int };

    private static SettingsDescriptor Skills(string key) =>
        new(K(key), SettingsShape.MultiChoiceChips, SettingsScope.PerSource, S("المهارات المتابَعة"), S("gallery"), N(0))
        {
            Value = SettingsValueKind.String,
            Options = (global::MostaqlK.Core.Sources.FilterFacetOption[])[Opt("web", "تطوير الويب"), Opt("design", "تصميم جرافيك"), Opt("content", "كتابة محتوى")],
        };

    private static SettingsDescriptor Appearance(string key) =>
        new(K(key), SettingsShape.SegmentedButtons, SettingsScope.Global, S("المظهر"), S("gallery"), N(0))
        {
            Value = SettingsValueKind.Enum,
            Options = (global::MostaqlK.Core.Sources.FilterFacetOption[])[Opt("light", "فاتح"), Opt("dark", "داكن"), Opt("auto", "تلقائي")],
        };

    /// <summary>
    /// The one non-synthetic cell: the real composition path (base catalog + a Nafezly patch that
    /// sets ONLY <c>LabelAr</c>), proving the merge end to end — shape, bounds and ids stay global.
    /// </summary>
    private static SettingsDescriptor ComposedCookieRow()
    {
        var composed = SettingsCatalog.Compose(NafezlySource.Instance, (global::MostaqlK.Core.Sources.ISourceSettingsContribution[])[new CookieLabelOverride()]);
        return composed.Descriptors.FirstOrDefault(d => string.Equals(d.Key.AsPlain().Value, "session-cookie", StringComparison.Ordinal))
            ?? Cookie("session-cookie", "ارفع ملف ال cookies الخاص بك لموقع نفذلي");
    }

    private sealed class CookieLabelOverride : ISourceSettingsContribution
    {
        public SourceId Source => NafezlySource.Instance.Id;

        public IReadOnlyList<SettingsDescriptor> Adds => [];

        public IReadOnlyList<SettingsDescriptorPatch> Overrides =>
        (global::MostaqlK.Core.Sources.SettingsDescriptorPatch[])[
            new(K("session-cookie")) { LabelAr = S("ارفع ملف ال cookies الخاص بك لموقع نفذلي") },
        ];
    }

    // ------------------------------------------------------------------ chrome

    private static bool IsDark => Application.Current?.RequestedTheme == AppTheme.Dark;
    private static Color Ink1 => MostaqlK.UI.DesignSystem.Tokens.ThemeTokens.TextPrimary;
    private static Color Ink2 => MostaqlK.UI.DesignSystem.Tokens.ThemeTokens.TextSecondaryStrong;
    private static Color Ink3 => MostaqlK.UI.DesignSystem.Tokens.ThemeTokens.TextMuted;
    private static Color Line => MostaqlK.UI.DesignSystem.Tokens.ThemeTokens.Border;
    private static Color Surface => MostaqlK.UI.DesignSystem.Tokens.ThemeTokens.SurfaceRaised;
    private static Color Surface2 => MostaqlK.UI.DesignSystem.Tokens.ThemeTokens.SurfaceHover;
    private static Color BgApp => MostaqlK.UI.DesignSystem.Tokens.ThemeTokens.BackgroundChrome;

    private static View Hairline() => new BoxView { HeightRequest = 1, Color = Line };

    /// <summary>The mockup's toolbar: title, one-line purpose, source tiles, theme tile.</summary>
    private static View Toolbar()
    {
        var title = new Label
        {
            Text = "كتالوج الأشكال",
            FontFamily = "TajawalBold",
            LineHeight = 1.5,
            FontSize = 14,
            TextColor = Ink1,
            VerticalTextAlignment = TextAlignment.Center,
        };

        var subtitle = new HorizontalStackLayout
        {
            Spacing = 6,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = "— كل", FontFamily = "Tajawal", FontSize = 12, TextColor = Ink3 },
                Eyebrow("SettingsShape"),
                new Label
                {
                    Text = "وكل حالة، كما سيصنعها الـ renderer من الـ descriptor وحده",
                    FontFamily = "Tajawal",
                    LineHeight = 1.5,
                    FontSize = 12,
                    TextColor = Ink3,
                },
            },
        };

        var bar = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 10,
            Padding = new Thickness(32, 11),
            BackgroundColor = Surface,
        };
        title.HorizontalOptions = LayoutOptions.Start;
        var mostaqlTile = SourceTile("م", MostaqlBrush, MostaqlOnBrush, isMostaqlTile: true);
        var nafezlyTile = SourceTile("ن", NafezlyBrush, NafezlyOnBrush, isMostaqlTile: false);
        var themeTile = ThemeTile();
        Grid.SetColumn(title, 0);
        Grid.SetColumn(subtitle, 1);
        Grid.SetColumn(mostaqlTile, 3);
        Grid.SetColumn(nafezlyTile, 4);
        Grid.SetColumn(themeTile, 5);
        bar.Children.Add(title);
        bar.Children.Add(subtitle);
        bar.Children.Add(mostaqlTile);
        bar.Children.Add(nafezlyTile);
        bar.Children.Add(themeTile);

        return new VerticalStackLayout { Spacing = 0, Children = { bar, Hairline() } };
    }

    // The tiles show BOTH identities at once, so their colors come from each source's descriptor
    // (the same BrandTokenSet BrandPalette projects), never from a literal.
    private static BrandTokenSet MostaqlBrands => MostaqlSource.Instance.Brands;
    private static BrandTokenSet NafezlyBrands => NafezlySource.Instance.Brands;

    private static Color MostaqlBrush => Color.FromArgb((IsDark ? MostaqlBrands.BrandDark : MostaqlBrands.Brand).ToString());
    private static Color MostaqlOnBrush => Color.FromArgb((IsDark ? MostaqlBrands.OnBrandDark : MostaqlBrands.OnBrand).ToString());
    private static Color NafezlyBrush => Color.FromArgb((IsDark ? NafezlyBrands.BrandDark : NafezlyBrands.Brand).ToString());
    private static Color NafezlyOnBrush => Color.FromArgb(NafezlyBrands.OnBrand.ToString());

    /// <summary>Which tile is lit: the source the app actually launched with (the harness passes <c>--source-id</c>).
    /// Compared as <see cref="SourceId"/>, never as a string literal — the shared-code gate forbids the latter.</summary>
    private static bool ActiveIsMostaql
    {
        get
        {
            var active = Application.Current?.Handler?.MauiContext?.Services
                .GetService<MostaqlK.Services.GlobalAppStatusService>()?.ActiveSource;
            return active != NafezlySource.Instance.Id;
        }
    }

    private static View SourceTile(string glyph, Color fill, Color onFill, bool isMostaqlTile) => new Border
    {
        WidthRequest = 34,
        HeightRequest = 34,
        // Without this the auto row squashes the tile to the label's height and the toolbar
        // loses 7px the mockup's 34px tiles reserve.
        VerticalOptions = LayoutOptions.Center,
        MinimumHeightRequest = 34,
        StrokeThickness = 0,
        BackgroundColor = fill,
        Opacity = isMostaqlTile == ActiveIsMostaql ? 1 : 0.4,
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 9 },
        Content = new Label
        {
            Text = glyph,
            FontFamily = "TajawalBold",
            LineHeight = 1.5,
            FontSize = 15,
            TextColor = onFill,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        },
    };

    private static View ThemeTile() => new Border
    {
        WidthRequest = 34,
        HeightRequest = 34,
        VerticalOptions = LayoutOptions.Center,
        MinimumHeightRequest = 34,
        StrokeThickness = 1,
        Stroke = Line,
        BackgroundColor = Surface2,
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 9 },
        Content = new Label
        {
            Text = IsDark ? "☀" : "☾",
            FontFamily = "TajawalBold",
            LineHeight = 1.5,
            FontSize = 14,
            TextColor = Ink2,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        },
    };

    /// <summary>The descriptor enum name as a mono eyebrow — the page IS the contract.</summary>
    private static View Eyebrow(string name) => new Border
    {
        StrokeThickness = 0,
        Padding = new Thickness(7, 1),
        BackgroundColor = MostaqlK.UI.DesignSystem.BrandTokens.BrandPalette.BrandSoft,
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
        VerticalOptions = LayoutOptions.Center,
        Content = new Label
        {
            Text = name,
            FontFamily = "Consolas",
            FontSize = 11,
            FontAttributes = FontAttributes.Bold,
            TextColor = MostaqlK.UI.DesignSystem.BrandTokens.BrandPalette.BrandInk,
        },
    };

    private static View SectionHead(ShapeSpec section)
    {
        var head = new HorizontalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Eyebrow(section.EyebrowText),
                new Label
                {
                    Text = section.TitleAr,
                    FontFamily = "TajawalBold",
                    LineHeight = 1.5,
                    FontSize = 16,
                    TextColor = Ink1,
                    VerticalOptions = LayoutOptions.Center,
                },
            },
        };

        var stack = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(32, 18), BackgroundColor = Surface };
        stack.Children.Add(head);
        if (section.HintAr is not null)
        {
            stack.Children.Add(new Label
            {
                Text = section.HintAr,
                FontFamily = "Tajawal",
                LineHeight = 1.5,
                FontSize = 12,
                TextColor = Ink3,
                Margin = new Thickness(0, 4, 0, 0),
                LineBreakMode = LineBreakMode.WordWrap,
            });
        }
        stack.Children.Add(Hairline());
        return stack;
    }

    private View SectionPad(bool useGrid, IReadOnlyList<Cell> cells)
    {
        var pad = new VerticalStackLayout { Spacing = 16, Padding = new Thickness(32, 20) };

        if (!useGrid || cells.Count == 1)
        {
            pad.Spacing = 0;
            foreach (var cell in cells)
            {
                pad.Children.Add(Row(cell));
            }
        }
        else
        {
            for (var i = 0; i < cells.Count; i += 2)
            {
                var grid = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 16 };
                var first = Card(cells[i]);
                Grid.SetColumn(first, 0);
                grid.Children.Add(first);
                if (i + 1 < cells.Count)
                {
                    var second = Card(cells[i + 1]);
                    Grid.SetColumn(second, 1);
                    grid.Children.Add(second);
                }
                pad.Children.Add(grid);
            }
        }

        // The hairline is the pad's bottom edge, not another stacked item: inside the spaced stack
        // it would gain a 16px gap the mockup does not have.
        return new VerticalStackLayout
        {
            Spacing = 0,
            BackgroundColor = Surface,
            Children = { pad, Hairline() },
        };
    }

    /// <summary>Variant card: hairline box, uppercase caption, then the row the renderer builds.</summary>
    private View Card(Cell cell) => new Border
    {
        StrokeThickness = 1,
        Stroke = Line,
        BackgroundColor = Surface,
        Padding = new Thickness(16, 0, 16, 2),
        // .variant { margin-bottom: 1rem } — the mockup's grid pitch is gap + this margin.
        Margin = new Thickness(0, 0, 0, 16),
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
        Content = CardBody(cell),
    };

    private View CardBody(Cell cell)
    {
        var stack = new VerticalStackLayout { Spacing = 0 };
        stack.Children.Add(new Label
        {
            Text = cell.Caption,
            FontFamily = "TajawalBold",
            LineHeight = 1.5,
            FontSize = 10,
            TextColor = Ink3,
            Margin = new Thickness(0, 9, 0, 0),
        });
        stack.Children.Add(Row(cell));
        return stack;
    }

    private View Row(Cell cell)
    {
        var keyText = cell.Descriptor.Key.AsPlain().Value;
        if (cell.Value is not null)
        {
            _store[keyText] = cell.Value;
        }

        var row = new SettingsRowViewModel(
            cell.Descriptor,
            read: () => _store.TryGetValue(keyText, out var v) ? v : cell.Descriptor.DefaultLiteral?.Value,
            write: v => _store[keyText] = v,
            valueText: cell.ValueText)
        {
            ShowTopDivider = false,
            PlatformItems = cell.Platforms ?? [],
        };

        // Inside a variant card the row never draws the page's inter-row hairline: the mockup's
        // `.set-row:first-child { border-top: 0 }` applies to every card, which holds one row.
        var view = new SettingsRow();
        view.SetRow(row);
        if (cell.ErrorText is not null)
        {
            row.ErrorText = cell.ErrorText;
        }

        if (cell.Disabled)
        {
            view.IsEnabled = false;
            view.Opacity = 0.45;
        }

        return view;
    }
}
