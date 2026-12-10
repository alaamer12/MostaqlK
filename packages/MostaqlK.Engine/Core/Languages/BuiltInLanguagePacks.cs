using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Languages;

/// <summary>
/// Built-in language packs shipped by the engine: universal language-neutral root,
/// English (<c>en</c>), and Arabic (<c>ar</c>). Additional packs register externally
/// via <see cref="LanguageDictionaryService.WithPacks(ILanguagePack[])"/> under the Open/Closed Principle.
/// </summary>
public static class BuiltInLanguagePacks
{
    /// <summary>
    /// Language-neutral universal root pack (<c>"root"</c>) holding cross-locale currency
    /// symbols/ISO tokens and benign uppercase markers.
    /// </summary>
    public static ILanguagePack UniversalRootPack { get; } = new LanguagePack(
        tag: LanguageTag.Root,
        vocabularies: new Dictionary<VocabularyCategory, IReadOnlyList<string>>
        {
            [VocabularyCategory.BenignUppercaseToken] =
            [
                "TBD",
                "MAX",
                "MIN",
                "AVG",
                "EST",
                "HRS",
                "PER",
                "FOR",
                "NOT",
                "ANY",
            ],
        },
        currencyTokens: new Dictionary<string, CurrencyIso>(StringComparer.OrdinalIgnoreCase)
        {
            ["$"] = CurrencyIso.Usd,
            ["€"] = CurrencyIso.Eur,
            ["usd"] = CurrencyIso.Usd,
            ["eur"] = CurrencyIso.Eur,
            ["sar"] = CurrencyIso.Sar,
            ["egp"] = CurrencyIso.Egp,
        });

    /// <summary>
    /// English (<c>"en"</c>) language pack covering normalization vocabularies and all standard
    /// field, section, capability, and budget-band labels.
    /// </summary>
    public static ILanguagePack EnglishLanguagePack { get; } = new LanguagePack(
        tag: LanguageTag.English,
        vocabularies: new Dictionary<VocabularyCategory, IReadOnlyList<string>>
        {
            [VocabularyCategory.QualitativeBudget] =
            [
                "negotiable",
                "tbd",
                "to be determined",
                "unspecified",
                "open",
                "varies",
                "upon agreement",
            ],
            [VocabularyCategory.HourlyMarker] =
            [
                "/hr",
                "/hour",
                "per hour",
                "hourly",
            ],
            [VocabularyCategory.MonthlyMarker] =
            [
                "/mo",
                "/month",
                "monthly",
            ],
            [VocabularyCategory.RecurringMarker] =
            [
                "recurring",
                "monthly",
                "weekly",
            ],
            [VocabularyCategory.ZeroProposalMarker] =
            [
                "be the first to bid",
                "first proposal",
                "no proposals",
                "no bids",
            ],
            [VocabularyCategory.QualitativeProposal] =
            [
                "few",
                "moderate",
                "many",
                "high",
                "low",
            ],
            [VocabularyCategory.CompletionPlaceholder] =
            [
                "n/a",
                "not calculated",
                "unavailable",
            ],
            [VocabularyCategory.QualitativeCompletion] =
            [
                "excellent",
                "very good",
                "good",
                "fair",
                "poor",
                "high",
                "medium",
                "low",
            ],
            [VocabularyCategory.OpenRangeMarker] =
            [
                "more than",
                "less than",
            ],
        },
        proposalWordCounts: new Dictionary<string, LexicalNumericRule>(StringComparer.OrdinalIgnoreCase)
        {
            ["one proposal"] = new(1),
            ["two proposals"] = new(2),
        },
        durationWordDays: new Dictionary<string, LexicalNumericRule>(StringComparer.OrdinalIgnoreCase)
        {
            ["one day"] = new(1),
            ["two days"] = new(2),
            ["one week"] = new(7),
            ["two weeks"] = new(14),
            ["one month"] = new(30),
            ["two months"] = new(60),
        },
        durationUnitScales: new Dictionary<string, DurationUnitScale>(StringComparer.OrdinalIgnoreCase)
        {
            ["hour"] = DurationUnitScale.Hourly,
            ["week"] = DurationUnitScale.FromDays(7m),
            ["month"] = DurationUnitScale.FromDays(30m),
            ["year"] = DurationUnitScale.FromDays(365m),
        },
        labels: new Dictionary<LabelKey, string>
        {
            [LabelKey.From(PlainString.From("field.title"))] = "Title",
            [LabelKey.From(PlainString.From("field.description"))] = "Description",
            [LabelKey.From(PlainString.From("field.project_status"))] = "Project Status",
            [LabelKey.From(PlainString.From("field.published_date"))] = "Published Date",
            [LabelKey.From(PlainString.From("field.project_type"))] = "Project Type",
            [LabelKey.From(PlainString.From("field.budget"))] = "Budget",
            [LabelKey.From(PlainString.From("field.renewal_period"))] = "Renewal Period",
            [LabelKey.From(PlainString.From("field.duration"))] = "Delivery Duration",
            [LabelKey.From(PlainString.From("field.proposal_count"))] = "Submitted Proposals",
            [LabelKey.From(PlainString.From("field.skills"))] = "Skills",
            [LabelKey.From(PlainString.From("field.attachments"))] = "Attachments",
            [LabelKey.From(PlainString.From("field.owner_name"))] = "Project Owner",
            [LabelKey.From(PlainString.From("field.registration_date"))] = "Registration Date",
            [LabelKey.From(PlainString.From("field.hire_rate"))] = "Hiring Rate",
            [LabelKey.From(PlainString.From("field.open_projects_count"))] = "Open Projects",
            [LabelKey.From(PlainString.From("field.in_progress_count"))] = "In Progress",
            [LabelKey.From(PlainString.From("field.ongoing_conversations"))] = "Ongoing Conversations",
            [LabelKey.From(PlainString.From("field.executor_name"))] = "Executor",

            [LabelKey.From(PlainString.From("section.summary"))] = "Description",
            [LabelKey.From(PlainString.From("section.project"))] = "Project Card",
            [LabelKey.From(PlainString.From("section.skills"))] = "Required Skills",
            [LabelKey.From(PlainString.From("section.attachments"))] = "Attachments",
            [LabelKey.From(PlainString.From("section.owner"))] = "Project Owner",
            [LabelKey.From(PlainString.From("section.executor"))] = "Executor Info",

            [LabelKey.From(PlainString.From("cap.market_pulse"))] = "Market Pulse & Overview",
            [LabelKey.From(PlainString.From("cap.award_outcomes"))] = "Award & Closure Outcomes",
            [LabelKey.From(PlainString.From("cap.bid_velocity"))] = "Bid Velocity & Competition",
            [LabelKey.From(PlainString.From("cap.economics"))] = "Economics & Pricing",
            [LabelKey.From(PlainString.From("cap.skills"))] = "Skills & Niches",
            [LabelKey.From(PlainString.From("cap.clients"))] = "Clients & Owners",
            [LabelKey.From(PlainString.From("cap.bidder_profiles"))] = "Bidder & Performer Profiles",
            [LabelKey.From(PlainString.From("cap.bidder_profiles.price_and_duration"))] = "Bidder Price & Duration",
            [LabelKey.From(PlainString.From("cap.timing"))] = "Timing & Heatmaps",
            [LabelKey.From(PlainString.From("cap.content_briefs"))] = "Content & Briefs",
            [LabelKey.From(PlainString.From("cap.content_briefs.attachments"))] = "Brief Attachments",
            [LabelKey.From(PlainString.From("cap.sniper_scoring"))] = "Sniper & Winnability Scoring",
            [LabelKey.From(PlainString.From("cap.catalog_projects"))] = "Open Projects Catalog",
            [LabelKey.From(PlainString.From("cap.catalog_services"))] = "Packaged Services Catalog",
            [LabelKey.From(PlainString.From("cap.award_outcomes.executor_name"))] = "Awarded Executor Name",
            [LabelKey.From(PlainString.From("cap.catalog_projects.project_type"))] = "Project Type (Fixed / Recurring)",
            [LabelKey.From(PlainString.From("cap.catalog_projects.renewal_period"))] = "Recurring Renewal Period",
            [LabelKey.From(PlainString.From("cap.clients.owner_hire_rate"))] = "Owner Hiring Rate",
            [LabelKey.From(PlainString.From("cap.clients.owner_country"))] = "Owner Country / Meta",
            [LabelKey.From(PlainString.From("cap.award_outcomes.auto_close_21d"))] = "21-Day Auto-Close Lifecycle",

            [LabelKey.From(PlainString.From("band.lt_100"))] = "<100",
            [LabelKey.From(PlainString.From("band.100_499"))] = "100–499",
            [LabelKey.From(PlainString.From("band.500_999"))] = "500–999",
            [LabelKey.From(PlainString.From("band.gte_1000"))] = "1000+",
        });

    /// <summary>
    /// Arabic (<c>"ar"</c>) language pack covering Arabic orthographic folding, currency tokens,
    /// normalization vocabularies, and all standard Arabic field, section, capability, and band labels.
    /// </summary>
    public static ILanguagePack ArabicLanguagePack { get; } = new LanguagePack(
        tag: LanguageTag.Arabic,
        characterReplacements: new Dictionary<char, string>
        {
            ['أ'] = "ا",
            ['إ'] = "ا",
            ['آ'] = "ا",
            ['ٱ'] = "ا",
            ['ى'] = "ي",
            ['ة'] = "ه",
            ['ؤ'] = "و",
            ['ئ'] = "ي",
        },
        stripCharacters: new HashSet<char> { '\u0640' },
        vocabularies: new Dictionary<VocabularyCategory, IReadOnlyList<string>>
        {
            [VocabularyCategory.QualitativeBudget] =
            [
                "غير محدد",
                "يحدد لاحقا",
                "حسب الاتفاق",
                "قابل للتفاوض",
                "تفاوض",
                "مفتوح",
            ],
            [VocabularyCategory.HourlyMarker] =
            [
                "بالساعه",
                "للساعه",
                "في الساعه",
                "ساعه",
            ],
            [VocabularyCategory.MonthlyMarker] =
            [
                "شهري",
                "بالشهر",
            ],
            [VocabularyCategory.RecurringMarker] =
            [
                "متجدد",
                "شهري",
                "شهريا",
                "اسبوعيا",
            ],
            [VocabularyCategory.ZeroProposalMarker] =
            [
                "اضف اول عرض",
                "اول عرض",
                "لا توجد عروض",
                "بدون عروض",
            ],
            [VocabularyCategory.QualitativeProposal] =
            [
                "قليله",
                "متوسطه",
                "كثيره",
                "مرتفعه",
                "منخفضه",
            ],
            [VocabularyCategory.CompletionPlaceholder] =
            [
                "لم يحسب بعد",
                "غير محدد",
                "لا يوجد",
            ],
            [VocabularyCategory.QualitativeCompletion] =
            [
                "ممتاز",
                "جيد جدا",
                "جيد",
                "مقبول",
                "ضعيف",
                "عالي",
                "مرتفع",
                "متوسط",
                "منخفض",
                "موثوق",
            ],
            [VocabularyCategory.OpenRangeMarker] =
            [
                "اكثر من",
                "اقل من",
            ],
        },
        proposalWordCounts: new Dictionary<string, LexicalNumericRule>(StringComparer.OrdinalIgnoreCase)
        {
            ["عرض واحد"] = new(1),
            ["عرضان"] = new(2),
            ["عرضين"] = new(2),
            ["عرض"] = new(1, WholeTextOnly: true),
        },
        durationWordDays: new Dictionary<string, LexicalNumericRule>(StringComparer.OrdinalIgnoreCase)
        {
            ["يومان"] = new(2),
            ["يومين"] = new(2),
            ["يوم واحد"] = new(1),
            ["يوم"] = new(1, WholeTextOnly: true),
            ["اسبوعان"] = new(14),
            ["اسبوعين"] = new(14),
            ["اسبوع واحد"] = new(7),
            ["اسبوع"] = new(7, WholeTextOnly: true),
            ["شهران"] = new(60),
            ["شهرين"] = new(60),
            ["شهر واحد"] = new(30),
            ["شهر"] = new(30, WholeTextOnly: true),
        },
        durationUnitScales: new Dictionary<string, DurationUnitScale>(StringComparer.OrdinalIgnoreCase)
        {
            ["ساعه"] = DurationUnitScale.Hourly,
            ["ساعات"] = DurationUnitScale.Hourly,
            ["اسبوع"] = DurationUnitScale.FromDays(7m),
            ["اسابيع"] = DurationUnitScale.FromDays(7m),
            ["شهر"] = DurationUnitScale.FromDays(30m),
            ["اشهر"] = DurationUnitScale.FromDays(30m),
            ["شهور"] = DurationUnitScale.FromDays(30m),
            ["سنه"] = DurationUnitScale.FromDays(365m),
            ["سنوات"] = DurationUnitScale.FromDays(365m),
            ["اعوام"] = DurationUnitScale.FromDays(365m),
            ["عام"] = DurationUnitScale.FromDays(365m),
        },
        currencyTokens: new Dictionary<string, CurrencyIso>(StringComparer.OrdinalIgnoreCase)
        {
            ["دولار"] = CurrencyIso.Usd,
            ["ر.س"] = CurrencyIso.Sar,
            ["ريال"] = CurrencyIso.Sar,
            ["ج.م"] = CurrencyIso.Egp,
            ["جنيه"] = CurrencyIso.Egp,
            ["يورو"] = CurrencyIso.Eur,
        },
        labels: new Dictionary<LabelKey, string>
        {
            [LabelKey.From(PlainString.From("field.title"))] = "العنوان",
            [LabelKey.From(PlainString.From("field.description"))] = "الوصف",
            [LabelKey.From(PlainString.From("field.project_status"))] = "حالة المشروع",
            [LabelKey.From(PlainString.From("field.published_date"))] = "تاريخ النشر",
            [LabelKey.From(PlainString.From("field.project_type"))] = "نوع المشروع",
            [LabelKey.From(PlainString.From("field.budget"))] = "الميزانية",
            [LabelKey.From(PlainString.From("field.renewal_period"))] = "يتجدد كل",
            [LabelKey.From(PlainString.From("field.duration"))] = "مدة التنفيذ",
            [LabelKey.From(PlainString.From("field.proposal_count"))] = "العروض المقدمة",
            [LabelKey.From(PlainString.From("field.skills"))] = "المهارات",
            [LabelKey.From(PlainString.From("field.attachments"))] = "المرفقات",
            [LabelKey.From(PlainString.From("field.owner_name"))] = "صاحب المشروع",
            [LabelKey.From(PlainString.From("field.registration_date"))] = "تاريخ التسجيل",
            [LabelKey.From(PlainString.From("field.hire_rate"))] = "معدل التوظيف",
            [LabelKey.From(PlainString.From("field.open_projects_count"))] = "المشاريع المفتوحة",
            [LabelKey.From(PlainString.From("field.in_progress_count"))] = "قيد التنفيذ",
            [LabelKey.From(PlainString.From("field.ongoing_conversations"))] = "التواصلات الجارية",
            [LabelKey.From(PlainString.From("field.executor_name"))] = "المنفذ",

            [LabelKey.From(PlainString.From("section.summary"))] = "الوصف",
            [LabelKey.From(PlainString.From("section.project"))] = "بطاقة المشروع",
            [LabelKey.From(PlainString.From("section.skills"))] = "المهارات المطلوبة",
            [LabelKey.From(PlainString.From("section.attachments"))] = "المرفقات",
            [LabelKey.From(PlainString.From("section.owner"))] = "صاحب المشروع",
            [LabelKey.From(PlainString.From("section.executor"))] = "معلومات المنفذ",

            [LabelKey.From(PlainString.From("cap.market_pulse"))] = "نبض السوق والملخص",
            [LabelKey.From(PlainString.From("cap.award_outcomes"))] = "نتائج الترسية والإغلاق",
            [LabelKey.From(PlainString.From("cap.bid_velocity"))] = "سرعة التقديم والمنافسة",
            [LabelKey.From(PlainString.From("cap.economics"))] = "الاقتصاد والتسعير",
            [LabelKey.From(PlainString.From("cap.skills"))] = "المهارات والتخصصات",
            [LabelKey.From(PlainString.From("cap.clients"))] = "العملاء وأصحاب المشاريع",
            [LabelKey.From(PlainString.From("cap.bidder_profiles"))] = "ملفات المتقدمين والمنفذين",
            [LabelKey.From(PlainString.From("cap.bidder_profiles.price_and_duration"))] = "أسعار ومدد عروض المتقدمين",
            [LabelKey.From(PlainString.From("cap.timing"))] = "التوقيت وخرائط النشاط",
            [LabelKey.From(PlainString.From("cap.content_briefs"))] = "المحتوى وتفاصيل المشاريع",
            [LabelKey.From(PlainString.From("cap.content_briefs.attachments"))] = "مرفقات المشروع",
            [LabelKey.From(PlainString.From("cap.sniper_scoring"))] = "تقييم فرص الفوز",
            [LabelKey.From(PlainString.From("cap.catalog_projects"))] = "دليل المشاريع المفتوحة",
            [LabelKey.From(PlainString.From("cap.catalog_services"))] = "دليل الخدمات المصغّرة",
            [LabelKey.From(PlainString.From("cap.award_outcomes.executor_name"))] = "اسم المنفّذ الفائز",
            [LabelKey.From(PlainString.From("cap.catalog_projects.project_type"))] = "نوع المشروع",
            [LabelKey.From(PlainString.From("cap.catalog_projects.renewal_period"))] = "فترة التجدد",
            [LabelKey.From(PlainString.From("cap.clients.owner_hire_rate"))] = "معدل توظيف العميل",
            [LabelKey.From(PlainString.From("cap.clients.owner_country"))] = "بلد العميل",
            [LabelKey.From(PlainString.From("cap.award_outcomes.auto_close_21d"))] = "الإغلاق التلقائي بعد ٢١ يوماً",

            [LabelKey.From(PlainString.From("band.lt_100"))] = "أقل من 100",
            [LabelKey.From(PlainString.From("band.100_499"))] = "100 - 499",
            [LabelKey.From(PlainString.From("band.500_999"))] = "500 - 999",
            [LabelKey.From(PlainString.From("band.gte_1000"))] = "1000 فأكثر",
        });

    /// <summary>Ordered collection of all built-in packs shipped by default.</summary>
    public static IReadOnlyList<ILanguagePack> All { get; } =
    [
        UniversalRootPack,
        EnglishLanguagePack,
        ArabicLanguagePack,
    ];
}
