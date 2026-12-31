using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.Settings;

/// <summary>
/// The base layer (<c>{}</c>): every settings row the app ships with, as data. Labels/hints/errors
/// are the exact Arabic the hardcoded layouts used, so the composed page reads identically;
/// sources override fields (or add rows) through <see cref="ISourceSettingsContribution"/>.
/// Adding a setting = one entry here; removing one = deleting it (stale overrides are dropped).
/// <para>
/// The list is grouped by band in the order the page shows them — النظام (one value shared by every
/// platform, stored flat), then المنصة (a property of one site, stored in that platform's container),
/// then الإجراءات — because band membership is the one thing a reader must be able to check by eye.
/// Rendering order itself comes from the data (a header's <c>Order</c> ranks its band, every other
/// row's <c>Order</c> positions it inside its band), so re-grouping the file changes no behavior.
/// </para>
/// </summary>
public static partial class SettingsCatalog
{
    public static IReadOnlyList<SettingsDescriptor> Builtin { get; } =
    [
        // ── Band: system (النظام) — one value, shared by every platform, flat container ───
        new(K("section-system"), SettingsShape.SectionHeader, SettingsScope.Global,
            NE("النظام"), NE("system"), NN(0))
        {
            HintAr = NE("إعدادات تطبّق على كل المنصات — قيمة واحدة يشترك فيها كل ما هو مفعّل منها."),
            IconName = NE("Sliders"),
        },
        // Which platforms the app works with at all. The row's lines are enumerated from the source
        // registry by the composition, so a new source appears here without this file being touched,
        // and the renderer names no platform. Disabling is network silence: the switch that would
        // leave zero enabled is drawn locked, and the hint states the rule once for the whole row.
        new(K("platform-switches"), SettingsShape.PlatformSwitches, SettingsScope.Global,
            NE("المنصات"), NE("system"), NN(5))
        {
            HintAr = NE("منصة واحدة على الأقل يجب أن تبقى مفعّلة. الإيقاف يوقف الفحص والإثراء والتنبيهات فقط — المشاريع المحفوظة والتنقّل والروابط تبقى كما هي."),
            AutomationId = P("Settings_PlatformSwitches"),
            AutomationIdMobile = NE("Settings_Mobile_PlatformSwitches"),
        },
        // A system row cannot take a per-platform default: the value it falls back to has to be the
        // same number whichever platform the user is on. `ISourceDescriptor.DefaultPollIntervalSeconds`
        // (mostaql 30 / nafezly 60) went out with that line because its only consumers were this row
        // and the pipeline seed that read it; PollService's own default is 30 and
        // TestSettingsDefaultsAgreeWithServices pins the two together. What the per-platform number
        // was really protecting survives as a FLOOR instead
        // (ISourceDescriptor.MinSafePollIntervalSeconds), because a shared cadence must be able to
        // make one site faster without making another site's rate limiter angry.
        new(SettingsKeys.PollIntervalSeconds, SettingsShape.NumericBounded, SettingsScope.Global,
            NE("فاصل الفحص"), NE("system"), NN(10))
        {
            HintAr = NE("كل كم ثانية يُفحص البحث عن مشاريع جديدة"),
            UnitAr = NE("ثانية"),
            Min = NN(10),
            Max = Pos(3600),
            Value = SettingsValueKind.Int,
            Validation = SettingsValidationKind.IntRange,
            ErrorAr = NE("فترة الفحص يجب أن تكون بين {0} و {1} ثانية."),
            DefaultLiteral = P(SourceCadence.DefaultPollIntervalSeconds.ToString()),
            BareEditor = PlainBool.True,
            SecondaryLabelAr = NE("تغيير"),
            AutomationId = P("Settings_PollIntervalInput"),
            AutomationIdMobile = NE("Settings_Mobile_PollIntervalEntry"),
            IsLtr = PlainBool.True,
        },
        // A bool, not a count: `TokenBucketRateLimiter.Reconfigure(rpm, safeRequests)` takes a flag,
        // and the view-model has always read this key as one. The rate ceiling is the platform row
        // below; this switch only chooses how strictly it is spaced, everywhere.
        new(SettingsKeys.SafeRequests, SettingsShape.Toggle, SettingsScope.Global,
            NE("الطلبات الآمنة"), NE("system"), NN(20))
        {
            HintAr = NE("يوزّع الطلبات على مدار الدقيقة مع فاصل ثانية بين كل طلبين — السلوك الموصى به لتجنّب الحجب"),
            Value = SettingsValueKind.Bool,
            DefaultLiteral = P("true"),
            AutomationId = P("Settings_SafeRequestsToggle"),
        },
        new(SettingsKeys.MaxConcurrentDetailFetches, SettingsShape.NumericBounded, SettingsScope.Global,
            NE("تحميل التفاصيل المتوازي"), NE("system"), NN(30))
        {
            HintAr = NE("عدد صفحات التفاصيل التي تُجلب في وقت واحد — لكل منصة من منصاتها العاملة"),
            // ADR-0021: the catalog Max is the SYSTEM safety ceiling (16); the effective ceiling a
            // user actually gets is narrower per surface (Desktop 4, Mobile 2) via
            // EffectiveConfigResolver — the settings UI validates against the system bound and the
            // resolver reports ClampedBySurface/Plan provenance.
            Min = NN(1),
            Max = Pos(16),
            Value = SettingsValueKind.Int,
            Validation = SettingsValidationKind.IntRange,
            ErrorAr = NE("عدد التوازي يجب أن يكون رقمًا بين {0} و {1}."),
            // The untouched-install value is what the view-model has always read; the pool starts at
            // that same count through the shared constant, so an install that never opened Settings
            // keeps the same behavior and the row cannot advertise a number nothing uses.
            DefaultLiteral = P(SourceCadence.DefaultParallelDetailFetches.ToString()),
            BareEditor = PlainBool.True,
            AutomationId = P("Settings_ConcurrentFetchesInput"),
        },
        new(SettingsKeys.NotificationGroupingEnabled, SettingsShape.Toggle, SettingsScope.Global,
            NE("تجميع التنبيهات"), NE("system"), NN(40))
        {
            HintAr = NE("تنبيه واحد لكل دفعة بدل تنبيه لكل مشروع — على كل المنصات"),
            Value = SettingsValueKind.Bool,
            DefaultLiteral = P("true"),
            AutomationId = P("Settings_GroupingToggle"),
            AutomationIdMobile = NE("Settings_Mobile_GroupingToggle"),
        },
        new(SettingsKeys.GroupingMode, SettingsShape.EnumPicker, SettingsScope.Global,
            NE("نمط التجميع"), NE("system"), NN(50))
        {
            // Option values are the enum NAMES as plain strings, because that is what the repository
            // already holds on every existing install (`nameof(NotificationGroupingMode.…)` );
            // indices would silently re-read a stored "AfterCount" as unknown the day this row drove
            // the write. Strings (not `nameof`) also keep this file linkable into the offline test
            // harness, which does not compile Services.
            Options =
            [
                Opt("EndOfMinute", "نهاية الدقيقة"),
                Opt("AfterMinutes", "بعد دقائق"),
                Opt("AfterCount", "بعد عدد"),
            ],
            Value = SettingsValueKind.Enum,
            Validation = SettingsValidationKind.EnumIndex,
            ErrorAr = NE("اختر نمط تجميع معروفًا."),
            DefaultLiteral = P("EndOfMinute"),
            AutomationId = P("Settings_GroupingModePicker"),
        },
        new(SettingsKeys.GroupingThreshold, SettingsShape.NumericBounded, SettingsScope.Global,
            NE("حد التجميع"), NE("system"), NN(60))
        {
            HintAr = NE("عدد المشاريع الذي يُجمَّع عنده التنبيه"),
            Min = NN(1),
            Value = SettingsValueKind.Int,
            Validation = SettingsValidationKind.IntMin,
            ErrorAr = NE("حد التجميع يجب أن يكون رقمًا أكبر من صفر."),
            BareEditor = PlainBool.True,
            SecondaryLabelAr = NE("تغيير"),
            // NotificationGrouper's own AfterCountThreshold default is 5; a settings row advertising
            // anything else would promise a number the grouper never uses.
            DefaultLiteral = P("5"),
            AutomationId = P("Settings_GroupingThresholdInput"),
            AutomationIdMobile = NE("Settings_Mobile_GroupingThresholdEntry"),
            IsLtr = PlainBool.True,
        },
        new(SettingsKeys.StartupEnabled, SettingsShape.Toggle, SettingsScope.Global,
            NE("تشغيل مع النظام"), NE("system"), NN(70))
        {
            HintAr = NE("يبدأ التطبيق في الدرج دون نافذة"),
            Value = SettingsValueKind.Bool,
            DefaultLiteral = P("false"),
            AutomationId = P("Settings_StartupToggle"),
            OnlyForSurface = AppSurface.Desktop,
        },
        new(SettingsKeys.RememberLastSource, SettingsShape.Toggle, SettingsScope.Global,
            NE("تذكر آخر منصة مفتوحة"), NE("system"), NN(80))
        {
            HintAr = NE("عند إعادة تشغيل التطبيق يعود لنفس المنصة التي كنت عليها"),
            Value = SettingsValueKind.Bool,
            DefaultLiteral = P("true"),
            AutomationId = P("Settings_RememberSourceToggle"),
        },
        new(SettingsKeys.IsDarkMode, SettingsShape.Toggle, SettingsScope.Global,
            NE("الوضع الداكن"), NE("system"), NN(90))
        {
            HintAr = NE("تبديل مظهر التطبيق بين الفاتح والداكن"),
            Value = SettingsValueKind.Bool,
            DefaultLiteral = P("false"),
            AutomationId = P("Settings_DarkModeToggle"),
            AutomationIdMobile = NE("Settings_Mobile_DarkModeToggle"),
        },
        // The three choices the close dialog offers, as VALUES rather than indices: "Ask" is not a
        // stored action — it clears the remembered flag — while the other two are the real
        // `CloseAction` names the window-closing path reads. Same labels, same order, so the picker
        // renders identically; what stops existing is a row whose "1" silently disagrees with the
        // service that persists "Exit".
        new(SettingsKeys.CloseBehaviorAction, SettingsShape.EnumPicker, SettingsScope.Global,
            NE("عند الضغط على X"), NE("system"), NN(100))
        {
            HintAr = NE("سلوك التطبيق عند إغلاق النافذة"),
            Options =
            [
                Opt("Ask", "سؤالني كل مرة"),
                Opt("Exit", "إغلاق نهائي"),
                Opt("MinimizeToTray", "الإغلاق إلى الدرج"),
            ],
            Value = SettingsValueKind.Enum,
            Validation = SettingsValidationKind.EnumIndex,
            ErrorAr = NE("اختر سلوكًا معروفًا للإغلاق."),
            DefaultLiteral = P("Ask"),
            AutomationId = P("Settings_CloseBehaviorPicker"),
            OnlyForSurface = AppSurface.Desktop,
        },
        new(SettingsKeys.CloseBehaviorRemembered, SettingsShape.Toggle, SettingsScope.Global,
            NE("تذكر خياري"), NE("system"), NN(110))
        {
            HintAr = NE("لا تسألني مرة أخرى بعد اختيار السلوك"),
            Value = SettingsValueKind.Bool,
            DefaultLiteral = P("false"),
            // Rendered: this is how the user UNDOES a remembered close choice without hunting for
            // the dialog's own checkbox, which only appears when nothing is remembered.
            AutomationId = P("Settings_RememberCloseBehaviorToggle"),
            OnlyForSurface = AppSurface.Desktop,
        },
        new(SettingsKeys.MobileSyncMode, SettingsShape.EnumPicker, SettingsScope.Global,
            NE("نمط مزامنة الجوال"), NE("system"), NN(115))
        {
            HintAr = NE("فحص محلي على الجهاز أو توصيل سحابي متواصل 24/7 — CloudPush يتطلب تفعيل الميزة"),
            Options =
            [
                Opt("LocalStandalone", "فحص محلي"),
                Opt("CloudPush", "توصيل سحابي"),
            ],
            Value = SettingsValueKind.Enum,
            Validation = SettingsValidationKind.EnumIndex,
            ErrorAr = NE("اختر نمط مزامنة معروفًا."),
            DefaultLiteral = P("LocalStandalone"),
            AutomationIdMobile = NE("Settings_Mobile_SyncModePicker"),
            OnlyForSurface = AppSurface.Mobile,
        },
        new(SettingsKeys.AdminIngestionIoConcurrency, SettingsShape.NumericBounded, SettingsScope.Global,
            NE("تزامن جلب الخادم"), NE("system"), NN(120))
        {
            HintAr = NE("عدد طلبات الجلب المتزامنة على الخادم — منفصل عن عمال Hangfire"),
            Min = NN(1),
            Max = Pos(16),
            Value = SettingsValueKind.Int,
            Validation = SettingsValidationKind.IntRange,
            ErrorAr = NE("تزامن جلب الخادم يجب أن يكون بين {0} و {1}."),
            DefaultLiteral = P("8"),
            BareEditor = PlainBool.True,
            AutomationId = P("Settings_AdminIngestionConcurrencyInput"),
            IsLtr = PlainBool.True,
            OnlyForSurface = AppSurface.Admin,
        },

        // ── Band: platform (المنصة) — a property of ONE site, stored in that site's container ─
        // A SectionHeader's Order is its band's RANK in the page (SettingsCatalog reads it; the header
        // itself always renders first inside its band), so a source that contributes a section places
        // it with data instead of inheriting "whichever section appeared last".
        new(K("section-platform"), SettingsShape.SectionHeader, SettingsScope.Global,
            NE("المنصة"), NE("platform"), NN(10))
        {
            HintAr = NE("المصادر يحددها المطوّر — كل منصة تعرض إعداداتها الخاصة بها، وقد تختلف الإعدادات والصفحات وحقول البطاقات من منصة لأخرى."),
            IconName = NE("Plug"),
        },
        // Deliberately the one cadence/rate row that stays PerSource: each pipeline owns a private
        // TokenBucketRateLimiter, so a budget spent on one site has no bearing on another — the
        // number is a property of one site's tolerance, not of app behavior. (Scan interval is the
        // opposite case: one cadence for the app, floored per site by MinSafePollIntervalSeconds.)
        new(SettingsKeys.MaxRequestsPerMinute, SettingsShape.NumericBounded, SettingsScope.PerSource,
            NE("حد الطلبات"), NE("platform"), NN(20))
        {
            HintAr = NE("سقف لبق يحمي الحساب والموقع"),
            UnitAr = NE("طلب/دقيقة"),
            // ADR-0021: catalog Max is the SYSTEM safety ceiling (300 RPM); effective ceilings are
            // narrower per source (Nafezly/Upwork 6) and per surface (Admin 120, Desktop 24,
            // Mobile 10) — resolved by EffectiveConfigResolver with ClampedBySafety provenance.
            Min = NN(1),
            Max = Pos(300),
            Value = SettingsValueKind.Int,
            Validation = SettingsValidationKind.IntRange,
            ErrorAr = NE("الحد الأقصى للطلبات يجب أن يكون رقمًا بين {0} و {1}."),
            DefaultFrom = DefaultFact.RequestsPerMinute,
            BareEditor = PlainBool.True,
            SecondaryLabelAr = NE("تغيير"),
            AutomationId = P("Settings_RequestsPerMinuteInput"),
            AutomationIdMobile = NE("Settings_Mobile_RateLimitEntry"),
            IsLtr = PlainBool.True,
        },
        new(SettingsKeys.QueryParams, SettingsShape.TextEntry, SettingsScope.PerSource,
            NE("معاملات البحث"), NE("platform"), NN(50))
        {
            HintAr = NE("معاملات URL إضافية تُمرَّر لصفحة المشاريع في هذه المنصة (مثل: category=software-dev)"),
            PlaceholderAr = NE("category=software-dev&sort=latest"),
            Value = SettingsValueKind.String,
            IsLtr = PlainBool.True,
            BareEditor = PlainBool.True,
            AutomationId = P("Settings_QueryParamsInput"),
            AutomationIdMobile = NE("Settings_Mobile_QueryParamsEntry"),
        },
        new(SettingsKeys.IncludeAssets, SettingsShape.Toggle, SettingsScope.PerSource,
            NE("تحميل مرفقات المشاريع"), NE("platform"), NN(60))
        {
            HintAr = NE("تنزيل صور وملفات المشروع مع التفاصيل"),
            Value = SettingsValueKind.Bool,
            DefaultLiteral = P("false"),
            AutomationId = P("Settings_IncludeAssetsToggle"),
        },
        new(SettingsKeys.EnableSourceNotifications, SettingsShape.Toggle, SettingsScope.PerSource,
            NE("تنبيهات هذه المنصة"), NE("platform"), NN(70))
        {
            HintAr = NE("لن تصلك تنبيهات من هذه المنصة أثناء الإيقاف"),
            Value = SettingsValueKind.Bool,
            DefaultLiteral = P("true"),
            AutomationId = P("Settings_SourceNotificationsToggle"),
        },
        new(K("supervised-types"), SettingsShape.ReadOnlyStat, SettingsScope.PerSource,
            NE("أنواع المشاريع المتابَعة"), NE("platform"), NN(100))
        {
            HintAr = NE("هذه المنصة تتميز بمشاريع مراقبة وعادية"),
            VisibilityFlag = P("HasSupervisedFlag"),
            CommandName = NE("supervised-types"),
        },
        new(K("session-cookie"), SettingsShape.CookieEditor, SettingsScope.PerSource,
            NE("ارفع ملف ال cookies الخاص بك"), NE("platform"), NN(110))
        {
            HintAr = NE("بدون ملف الجلسة لن يتمكن التطبيق من تنزيل مرفقات المشاريع لبعض المنصات"),
            CommandName = NE("cookie"),
            Validation = SettingsValidationKind.CookieParse,
            ErrorAr = NE("لم يُعثر على أي كوكيز صالحة في الملف. صدّر الملف بصيغة Netscape من متصفحك."),
            ActionLabelAr = NE("ربط كوكيز"),
            SecondaryLabelAr = NE("إلغاء الربط"),
            AutomationId = P("Settings_OpenCookieEditorButton"),
            AutomationIdMobile = NE("Settings_Mobile_SessionCookieEntry"),
            // The revealed editor's own controls, by role: the renderer looks these up instead of
            // hardcoding ids, so the historical names the UI tests assert survive the swap.
            ControlAutomationIds = new Dictionary<NonEmptyString, NonEmptyString>
            {
                [NE("Unlink")] = NE("Settings_ClearCookieButton"),
                [NE("Save")] = NE("Settings_SaveCookieButton"),
                [NE("Clear")] = NE("Settings_ClearCookieButton"),
                [NE("Close")] = NE("Settings_CloseCookieEditorButton"),
                [NE("Upload")] = NE("Settings_UploadCookieButton"),
            },
        },
        new(K("budget-currency"), SettingsShape.ReadOnlyStat, SettingsScope.PerSource,
            NE("عملة الميزانية"), NE("platform"), NN(120))
        {
            HintAr = NE("تُعرض ميزانيات هذه المنصة بالعملة الموضّحة في الموقع"),
            VisibilityFlag = P("HasCurrencySuffix"),
            CommandName = NE("budget-currency"),
        },
        new(K("last-scan"), SettingsShape.ReadOnlyStat, SettingsScope.PerSource,
            NE("آخر فحص"), NE("platform"), NN(130))
        {
            CommandName = NE("last-scan"),
            // The hosted LastScanStatus unit takes this as its label id (the UI tests read it).
            AutomationId = P("Settings_LastScanLabel"),
        },
        new(K("archive"), SettingsShape.ReadOnlyStat, SettingsScope.PerSource,
            NE("الأرشيف"), NE("platform"), NN(140))
        {
            CommandName = NE("open-archive"),
            AutomationId = P("Settings_ViewArchiveButton"),
        },

        // ── Band: actions (الإجراءات) ─────────────────────────────────────────────────────
        new(K("section-actions"), SettingsShape.SectionHeader, SettingsScope.Global,
            NE("الإجراءات"), NE("actions"), NN(90))
        {
            IconName = NE("Save"),
        },
        new(K("save"), SettingsShape.ActionButton, SettingsScope.Global,
            NE("حفظ التغييرات"), NE("actions"), NN(10))
        {
            CommandName = NE("Save"),
            ActionLabelAr = NE("حفظ"),
            AutomationId = P("Settings_SaveButton"),
        },
    ];

    /// <summary>
    /// The base inventory keyed by settings key, for a caller that holds a key and needs that row's
    /// <see cref="SettingsDescriptor.Scope"/> — the scope is what decides which container the value
    /// lives in (see <see cref="ScopedSettings"/>). Declared AFTER <see cref="Builtin"/> because static
    /// initializers run in textual order, and built with <c>TryAdd</c> so a duplicated key can only
    /// ever be reported by <c>TestSettingsCatalogBuiltinIntegrity</c>, never crash the settings page.
    /// </summary>
    public static IReadOnlyDictionary<SettingKey, SettingsDescriptor> BuiltinByKey { get; } = BuildIndex(Builtin);

    // boundary: Try* pattern with out parameter.
    public static bool TryGetBuiltin(
        SettingKey key,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out SettingsDescriptor? descriptor) =>
        BuiltinByKey.TryGetValue(key, out descriptor);

    private static IReadOnlyDictionary<SettingKey, SettingsDescriptor> BuildIndex(IReadOnlyList<SettingsDescriptor> rows)
    {
        var index = new Dictionary<SettingKey, SettingsDescriptor>();
        foreach (var row in rows)
        {
            index.TryAdd(row.Key, row);
        }

        return index;
    }

    private static SettingKey K(string value) => SettingKey.From(PlainString.From(value));
    private static NonEmptyString NE(string value) => NonEmptyString.From(PlainString.From(value));
    private static PlainString P(string value) => PlainString.From(value);
    private static NonNegativeInt NN(int value) => NonNegativeInt.From(PlainInt.From(value));
    private static PositiveInt Pos(int value) => PositiveInt.From(PlainInt.From(value));
    private static FilterFacetOption Opt(string value, string labelAr) =>
        new(FilterFacetValue.From(PlainString.From(value)), NE(labelAr));
}
