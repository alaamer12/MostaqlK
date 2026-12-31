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
    private static NonEmptyString Ne(string raw) => NonEmptyString.From(PlainString.From(raw));
    private static NonNegativeInt Nni(int raw) => NonNegativeInt.From(PlainInt.From(raw));
    private static PositiveDecimal Pd(decimal raw) => PositiveDecimal.From(PlainDecimal.From(raw));

    /// <summary>
    /// Language-neutral universal root pack (<c>"root"</c>) holding cross-locale currency
    /// symbols/ISO tokens and benign uppercase markers.
    /// </summary>
    public static ILanguagePack UniversalRootPack { get; } = new LanguagePack(
        tag: LanguageTag.Root,
        vocabularies: new Dictionary<VocabularyCategory, IReadOnlyList<NonEmptyString>>
        {
            [VocabularyCategory.BenignUppercaseToken] =
            [
                Ne("TBD"),
                Ne("MAX"),
                Ne("MIN"),
                Ne("AVG"),
                Ne("EST"),
                Ne("HRS"),
                Ne("PER"),
                Ne("FOR"),
                Ne("NOT"),
                Ne("ANY"),
            ],
        },
        currencyTokens: new Dictionary<NonEmptyString, CurrencyIso>(NonEmptyStringOrdinalIgnoreCaseComparer.Instance)
        {
            [Ne("$")] = CurrencyIso.Usd,
            [Ne("€")] = CurrencyIso.Eur,
            [Ne("usd")] = CurrencyIso.Usd,
            [Ne("eur")] = CurrencyIso.Eur,
            [Ne("sar")] = CurrencyIso.Sar,
            [Ne("egp")] = CurrencyIso.Egp,
        });

    /// <summary>
    /// English (<c>"en"</c>) language pack covering normalization vocabularies and all standard
    /// field, section, capability, and budget-band labels.
    /// </summary>
    public static ILanguagePack EnglishLanguagePack { get; } = new LanguagePack(
        tag: LanguageTag.English,
        vocabularies: new Dictionary<VocabularyCategory, IReadOnlyList<NonEmptyString>>
        {
            [VocabularyCategory.QualitativeBudget] =
            [
                Ne("negotiable"),
                Ne("tbd"),
                Ne("to be determined"),
                Ne("unspecified"),
                Ne("open"),
                Ne("varies"),
                Ne("upon agreement"),
            ],
            [VocabularyCategory.HourlyMarker] =
            [
                Ne("/hr"),
                Ne("/hour"),
                Ne("per hour"),
                Ne("hourly"),
            ],
            [VocabularyCategory.MonthlyMarker] =
            [
                Ne("/mo"),
                Ne("/month"),
                Ne("monthly"),
            ],
            [VocabularyCategory.RecurringMarker] =
            [
                Ne("recurring"),
                Ne("monthly"),
                Ne("weekly"),
            ],
            [VocabularyCategory.ZeroProposalMarker] =
            [
                Ne("be the first to bid"),
                Ne("first proposal"),
                Ne("no proposals"),
                Ne("no bids"),
            ],
            [VocabularyCategory.QualitativeProposal] =
            [
                Ne("few"),
                Ne("moderate"),
                Ne("many"),
                Ne("high"),
                Ne("low"),
            ],
            [VocabularyCategory.CompletionPlaceholder] =
            [
                Ne("n/a"),
                Ne("not calculated"),
                Ne("unavailable"),
            ],
            [VocabularyCategory.QualitativeCompletion] =
            [
                Ne("excellent"),
                Ne("very good"),
                Ne("good"),
                Ne("fair"),
                Ne("poor"),
                Ne("high"),
                Ne("medium"),
                Ne("low"),
            ],
            [VocabularyCategory.OpenRangeMarker] =
            [
                Ne("more than"),
                Ne("less than"),
            ],
        },
        proposalWordCounts: new Dictionary<NonEmptyString, LexicalNumericRule>(NonEmptyStringOrdinalIgnoreCaseComparer.Instance)
        {
            [Ne("one proposal")] = new(Nni(1)),
            [Ne("two proposals")] = new(Nni(2)),
        },
        durationWordDays: new Dictionary<NonEmptyString, LexicalNumericRule>(NonEmptyStringOrdinalIgnoreCaseComparer.Instance)
        {
            [Ne("one day")] = new(Nni(1)),
            [Ne("two days")] = new(Nni(2)),
            [Ne("one week")] = new(Nni(7)),
            [Ne("two weeks")] = new(Nni(14)),
            [Ne("one month")] = new(Nni(30)),
            [Ne("two months")] = new(Nni(60)),
        },
        durationUnitScales: new Dictionary<NonEmptyString, DurationUnitScale>(NonEmptyStringOrdinalIgnoreCaseComparer.Instance)
        {
            [Ne("hour")] = DurationUnitScale.Hourly,
            [Ne("week")] = DurationUnitScale.FromDays(Pd(7m)),
            [Ne("month")] = DurationUnitScale.FromDays(Pd(30m)),
            [Ne("year")] = DurationUnitScale.FromDays(Pd(365m)),
        },
        labels: new Dictionary<LabelKey, NonEmptyString>
        {
            [LabelKey.From(PlainString.From("field.title"))] = Ne("Title"),
            [LabelKey.From(PlainString.From("field.description"))] = Ne("Description"),
            [LabelKey.From(PlainString.From("field.project_status"))] = Ne("Project Status"),
            [LabelKey.From(PlainString.From("field.published_date"))] = Ne("Published Date"),
            [LabelKey.From(PlainString.From("field.project_type"))] = Ne("Project Type"),
            [LabelKey.From(PlainString.From("field.budget"))] = Ne("Budget"),
            [LabelKey.From(PlainString.From("field.renewal_period"))] = Ne("Renewal Period"),
            [LabelKey.From(PlainString.From("field.duration"))] = Ne("Delivery Duration"),
            [LabelKey.From(PlainString.From("field.proposal_count"))] = Ne("Submitted Proposals"),
            [LabelKey.From(PlainString.From("field.skills"))] = Ne("Skills"),
            [LabelKey.From(PlainString.From("field.attachments"))] = Ne("Attachments"),
            [LabelKey.From(PlainString.From("field.owner_name"))] = Ne("Project Owner"),
            [LabelKey.From(PlainString.From("field.registration_date"))] = Ne("Registration Date"),
            [LabelKey.From(PlainString.From("field.hire_rate"))] = Ne("Hiring Rate"),
            [LabelKey.From(PlainString.From("field.open_projects_count"))] = Ne("Open Projects"),
            [LabelKey.From(PlainString.From("field.in_progress_count"))] = Ne("In Progress"),
            [LabelKey.From(PlainString.From("field.ongoing_conversations"))] = Ne("Ongoing Conversations"),
            [LabelKey.From(PlainString.From("field.executor_name"))] = Ne("Executor"),

            [LabelKey.From(PlainString.From("section.summary"))] = Ne("Description"),
            [LabelKey.From(PlainString.From("section.project"))] = Ne("Project Card"),
            [LabelKey.From(PlainString.From("section.skills"))] = Ne("Required Skills"),
            [LabelKey.From(PlainString.From("section.attachments"))] = Ne("Attachments"),
            [LabelKey.From(PlainString.From("section.owner"))] = Ne("Project Owner"),
            [LabelKey.From(PlainString.From("section.executor"))] = Ne("Executor Info"),

            [LabelKey.From(PlainString.From("attrsection.listing"))] = Ne("Listing Facts"),
            [LabelKey.From(PlainString.From("attrsection.budget"))] = Ne("Budget & Pricing"),
            [LabelKey.From(PlainString.From("attrsection.client"))] = Ne("Client Facts"),
            [LabelKey.From(PlainString.From("attrsection.requirements"))] = Ne("Requirements"),
            [LabelKey.From(PlainString.From("attrsection.meta"))] = Ne("Page Metadata"),
            [LabelKey.From(PlainString.From("attrsection.detail"))] = Ne("Additional Details"),
            [LabelKey.From(PlainString.From("attrsection.other"))] = Ne("Other"),

            [LabelKey.From(PlainString.From("cap.market_pulse"))] = Ne("Market Pulse & Overview"),
            [LabelKey.From(PlainString.From("cap.award_outcomes"))] = Ne("Award & Closure Outcomes"),
            [LabelKey.From(PlainString.From("cap.bid_velocity"))] = Ne("Bid Velocity & Competition"),
            [LabelKey.From(PlainString.From("cap.economics"))] = Ne("Economics & Pricing"),
            [LabelKey.From(PlainString.From("cap.skills"))] = Ne("Skills & Niches"),
            [LabelKey.From(PlainString.From("cap.clients"))] = Ne("Clients & Owners"),
            [LabelKey.From(PlainString.From("cap.bidder_profiles"))] = Ne("Bidder & Performer Profiles"),
            [LabelKey.From(PlainString.From("cap.bidder_profiles.price_and_duration"))] = Ne("Bidder Price & Duration"),
            [LabelKey.From(PlainString.From("cap.timing"))] = Ne("Timing & Heatmaps"),
            [LabelKey.From(PlainString.From("cap.content_briefs"))] = Ne("Content & Briefs"),
            [LabelKey.From(PlainString.From("cap.content_briefs.attachments"))] = Ne("Brief Attachments"),
            [LabelKey.From(PlainString.From("cap.sniper_scoring"))] = Ne("Sniper & Winnability Scoring"),
            [LabelKey.From(PlainString.From("cap.catalog_projects"))] = Ne("Open Projects Catalog"),
            [LabelKey.From(PlainString.From("cap.catalog_services"))] = Ne("Packaged Services Catalog"),
            [LabelKey.From(PlainString.From("cap.award_outcomes.executor_name"))] = Ne("Awarded Executor Name"),
            [LabelKey.From(PlainString.From("cap.catalog_projects.project_type"))] = Ne("Project Type (Fixed / Recurring)"),
            [LabelKey.From(PlainString.From("cap.catalog_projects.renewal_period"))] = Ne("Recurring Renewal Period"),
            [LabelKey.From(PlainString.From("cap.clients.owner_hire_rate"))] = Ne("Owner Hiring Rate"),
            [LabelKey.From(PlainString.From("cap.clients.owner_country"))] = Ne("Owner Country / Meta"),
            [LabelKey.From(PlainString.From("cap.award_outcomes.auto_close_21d"))] = Ne("21-Day Auto-Close Lifecycle"),

            [LabelKey.From(PlainString.From("band.lt_100"))] = Ne("<100"),
            [LabelKey.From(PlainString.From("band.100_499"))] = Ne("100–499"),
            [LabelKey.From(PlainString.From("band.500_999"))] = Ne("500–999"),
            [LabelKey.From(PlainString.From("band.gte_1000"))] = Ne("1000+"),

            [LabelKey.From(PlainString.From("flow.err.invalid_bound"))] = Ne("Invalid flow-control configuration bound."),
            [LabelKey.From(PlainString.From("flow.fix.check_config_range"))] = Ne("Adjust the value inside the allowed range."),
            [LabelKey.From(PlainString.From("flow.err.duplicate_tributary"))] = Ne("Duplicate source or channel registered in flow scheduler."),
            [LabelKey.From(PlainString.From("flow.fix.verify_di_registration"))] = Ne("Ensure each tributary is registered once."),
            [LabelKey.From(PlainString.From("flow.err.credits_exhausted"))] = Ne("Flow credits temporarily exhausted; waiting for capacity."),
            [LabelKey.From(PlainString.From("flow.fix.auto_retry"))] = Ne("Pending work resumes automatically when capacity frees up."),
            [LabelKey.From(PlainString.From("flow.err.codel_shed"))] = Ne("Low-priority refresh deferred due to sustained queue delay."),
            [LabelKey.From(PlainString.From("flow.fix.defer_cold_work"))] = Ne("High-priority items continue normally; cold work retries later."),
            [LabelKey.From(PlainString.From("flow.err.write_barrier_timeout"))] = Ne("Database write queue timed out."),
            [LabelKey.From(PlainString.From("flow.fix.retry_commit"))] = Ne("Retry shortly; existing saved data remains intact."),
            [LabelKey.From(PlainString.From("flow.err.rate_limited_backoff"))] = Ne("Source requested a temporary cooldown."),
            [LabelKey.From(PlainString.From("flow.fix.wait_retry_after"))] = Ne("Requests resume automatically once the cooldown ends."),
            [LabelKey.From(PlainString.From("flow.err.transport_disallowed"))] = Ne("Requested transport tier is not allowed on this surface."),
            [LabelKey.From(PlainString.From("flow.fix.switch_surface_or_mode"))] = Ne("Switch surface or sync mode to use this transport."),
            [LabelKey.From(PlainString.From("flow.err.delay_wheel_full"))] = Ne("In-memory retry queue is full; item saved to durable queue."),
            [LabelKey.From(PlainString.From("flow.fix.db_fallback_active"))] = Ne("No data lost; processing resumes automatically from disk."),
            [LabelKey.From(PlainString.From("flow.err.mobile_quota_exhausted"))] = Ne("OS background time limit reached; progress saved."),
            [LabelKey.From(PlainString.From("flow.fix.enable_cloud_push_or_wait"))] = Ne("Enable Cloud Push mode for 24/7 updates or wait for the next OS window."),
            [LabelKey.From(PlainString.From("flow.err.cloud_push_unavailable"))] = Ne("Cloud Push server is unreachable or token expired."),
            [LabelKey.From(PlainString.From("flow.fix.retry_or_temp_local_scan"))] = Ne("Showing latest cached projects. You can start a temporary local scan."),
            [LabelKey.From(PlainString.From("mobile.sync.local_label"))] = Ne("Local Scan"),
            [LabelKey.From(PlainString.From("mobile.sync.cloud_label"))] = Ne("Cloud 24/7"),
            [LabelKey.From(PlainString.From("mobile.sync.cloud_offline"))] = Ne("Offline from cloud — showing saved projects"),
            [LabelKey.From(PlainString.From("mobile.sync.temp_local_action"))] = Ne("Run temporary local scan"),
            [LabelKey.From(PlainString.From("notification.channel.monitoring"))] = Ne("Project monitoring"),
            [LabelKey.From(PlainString.From("notification.channel.projects"))] = Ne("New projects"),
            [LabelKey.From(PlainString.From("notification.channel.projects_critical"))] = Ne("Priority matches"),
            [LabelKey.From(PlainString.From("notification.monitoring.running"))] = Ne("Background monitoring is active"),
            [LabelKey.From(PlainString.From("notification.monitoring.stop"))] = Ne("Stop"),
        });

    /// <summary>
    /// Arabic (<c>"ar"</c>) language pack covering Arabic orthographic folding, currency tokens,
    /// normalization vocabularies, and all standard Arabic field, section, capability, and band labels.
    /// </summary>
    public static ILanguagePack ArabicLanguagePack { get; } = new LanguagePack(
        tag: LanguageTag.Arabic,
        characterReplacements: new Dictionary<char, PlainString>
        {
            ['أ'] = PlainString.From("ا"),
            ['إ'] = PlainString.From("ا"),
            ['آ'] = PlainString.From("ا"),
            ['ٱ'] = PlainString.From("ا"),
            ['ى'] = PlainString.From("ي"),
            ['ة'] = PlainString.From("ه"),
            ['ؤ'] = PlainString.From("و"),
            ['ئ'] = PlainString.From("ي"),
        },
        stripCharacters: new HashSet<char> { '\u0640' },
        vocabularies: new Dictionary<VocabularyCategory, IReadOnlyList<NonEmptyString>>
        {
            [VocabularyCategory.QualitativeBudget] =
            [
                Ne("غير محدد"),
                Ne("يحدد لاحقا"),
                Ne("حسب الاتفاق"),
                Ne("قابل للتفاوض"),
                Ne("تفاوض"),
                Ne("مفتوح"),
            ],
            [VocabularyCategory.HourlyMarker] =
            [
                Ne("بالساعه"),
                Ne("للساعه"),
                Ne("في الساعه"),
                Ne("ساعه"),
            ],
            [VocabularyCategory.MonthlyMarker] =
            [
                Ne("شهري"),
                Ne("بالشهر"),
            ],
            [VocabularyCategory.RecurringMarker] =
            [
                Ne("متجدد"),
                Ne("شهري"),
                Ne("شهريا"),
                Ne("اسبوعيا"),
            ],
            [VocabularyCategory.ZeroProposalMarker] =
            [
                Ne("اضف اول عرض"),
                Ne("اول عرض"),
                Ne("لا توجد عروض"),
                Ne("بدون عروض"),
            ],
            [VocabularyCategory.QualitativeProposal] =
            [
                Ne("قليله"),
                Ne("متوسطه"),
                Ne("كثيره"),
                Ne("مرتفعه"),
                Ne("منخفضه"),
            ],
            [VocabularyCategory.CompletionPlaceholder] =
            [
                Ne("لم يحسب بعد"),
                Ne("غير محدد"),
                Ne("لا يوجد"),
            ],
            [VocabularyCategory.QualitativeCompletion] =
            [
                Ne("ممتاز"),
                Ne("جيد جدا"),
                Ne("جيد"),
                Ne("مقبول"),
                Ne("ضعيف"),
                Ne("عالي"),
                Ne("مرتفع"),
                Ne("متوسط"),
                Ne("منخفض"),
                Ne("موثوق"),
            ],
            [VocabularyCategory.OpenRangeMarker] =
            [
                Ne("اكثر من"),
                Ne("اقل من"),
            ],
        },
        proposalWordCounts: new Dictionary<NonEmptyString, LexicalNumericRule>(NonEmptyStringOrdinalIgnoreCaseComparer.Instance)
        {
            [Ne("عرض واحد")] = new(Nni(1)),
            [Ne("عرضان")] = new(Nni(2)),
            [Ne("عرضين")] = new(Nni(2)),
            [Ne("عرض")] = new(Nni(1), WholeTextOnly: PlainBool.True),
        },
        durationWordDays: new Dictionary<NonEmptyString, LexicalNumericRule>(NonEmptyStringOrdinalIgnoreCaseComparer.Instance)
        {
            [Ne("يومان")] = new(Nni(2)),
            [Ne("يومين")] = new(Nni(2)),
            [Ne("يوم واحد")] = new(Nni(1)),
            [Ne("يوم")] = new(Nni(1), WholeTextOnly: PlainBool.True),
            [Ne("اسبوعان")] = new(Nni(14)),
            [Ne("اسبوعين")] = new(Nni(14)),
            [Ne("اسبوع واحد")] = new(Nni(7)),
            [Ne("اسبوع")] = new(Nni(7), WholeTextOnly: PlainBool.True),
            [Ne("شهران")] = new(Nni(60)),
            [Ne("شهرين")] = new(Nni(60)),
            [Ne("شهر واحد")] = new(Nni(30)),
            [Ne("شهر")] = new(Nni(30), WholeTextOnly: PlainBool.True),
        },
        durationUnitScales: new Dictionary<NonEmptyString, DurationUnitScale>(NonEmptyStringOrdinalIgnoreCaseComparer.Instance)
        {
            [Ne("ساعه")] = DurationUnitScale.Hourly,
            [Ne("ساعات")] = DurationUnitScale.Hourly,
            [Ne("اسبوع")] = DurationUnitScale.FromDays(Pd(7m)),
            [Ne("اسابيع")] = DurationUnitScale.FromDays(Pd(7m)),
            [Ne("شهر")] = DurationUnitScale.FromDays(Pd(30m)),
            [Ne("اشهر")] = DurationUnitScale.FromDays(Pd(30m)),
            [Ne("شهور")] = DurationUnitScale.FromDays(Pd(30m)),
            [Ne("سنه")] = DurationUnitScale.FromDays(Pd(365m)),
            [Ne("سنوات")] = DurationUnitScale.FromDays(Pd(365m)),
            [Ne("اعوام")] = DurationUnitScale.FromDays(Pd(365m)),
            [Ne("عام")] = DurationUnitScale.FromDays(Pd(365m)),
        },
        currencyTokens: new Dictionary<NonEmptyString, CurrencyIso>(NonEmptyStringOrdinalIgnoreCaseComparer.Instance)
        {
            [Ne("دولار")] = CurrencyIso.Usd,
            [Ne("ر.س")] = CurrencyIso.Sar,
            [Ne("ريال")] = CurrencyIso.Sar,
            [Ne("ج.م")] = CurrencyIso.Egp,
            [Ne("جنيه")] = CurrencyIso.Egp,
            [Ne("يورو")] = CurrencyIso.Eur,
        },
        labels: new Dictionary<LabelKey, NonEmptyString>
        {
            [LabelKey.From(PlainString.From("field.title"))] = Ne("العنوان"),
            [LabelKey.From(PlainString.From("field.description"))] = Ne("الوصف"),
            [LabelKey.From(PlainString.From("field.project_status"))] = Ne("حالة المشروع"),
            [LabelKey.From(PlainString.From("field.published_date"))] = Ne("تاريخ النشر"),
            [LabelKey.From(PlainString.From("field.project_type"))] = Ne("نوع المشروع"),
            [LabelKey.From(PlainString.From("field.budget"))] = Ne("الميزانية"),
            [LabelKey.From(PlainString.From("field.renewal_period"))] = Ne("يتجدد كل"),
            [LabelKey.From(PlainString.From("field.duration"))] = Ne("مدة التنفيذ"),
            [LabelKey.From(PlainString.From("field.proposal_count"))] = Ne("العروض المقدمة"),
            [LabelKey.From(PlainString.From("field.skills"))] = Ne("المهارات"),
            [LabelKey.From(PlainString.From("field.attachments"))] = Ne("المرفقات"),
            [LabelKey.From(PlainString.From("field.owner_name"))] = Ne("صاحب المشروع"),
            [LabelKey.From(PlainString.From("field.registration_date"))] = Ne("تاريخ التسجيل"),
            [LabelKey.From(PlainString.From("field.hire_rate"))] = Ne("معدل التوظيف"),
            [LabelKey.From(PlainString.From("field.open_projects_count"))] = Ne("المشاريع المفتوحة"),
            [LabelKey.From(PlainString.From("field.in_progress_count"))] = Ne("قيد التنفيذ"),
            [LabelKey.From(PlainString.From("field.ongoing_conversations"))] = Ne("التواصلات الجارية"),
            [LabelKey.From(PlainString.From("field.executor_name"))] = Ne("المنفذ"),

            [LabelKey.From(PlainString.From("section.summary"))] = Ne("الوصف"),
            [LabelKey.From(PlainString.From("section.project"))] = Ne("بطاقة المشروع"),
            [LabelKey.From(PlainString.From("section.skills"))] = Ne("المهارات المطلوبة"),
            [LabelKey.From(PlainString.From("section.attachments"))] = Ne("المرفقات"),
            [LabelKey.From(PlainString.From("section.owner"))] = Ne("صاحب المشروع"),
            [LabelKey.From(PlainString.From("section.executor"))] = Ne("معلومات المنفذ"),

            [LabelKey.From(PlainString.From("attrsection.listing"))] = Ne("بيانات بطاقة العرض"),
            [LabelKey.From(PlainString.From("attrsection.budget"))] = Ne("الميزانية والتسعير"),
            [LabelKey.From(PlainString.From("attrsection.client"))] = Ne("بيانات العميل"),
            [LabelKey.From(PlainString.From("attrsection.requirements"))] = Ne("المتطلبات"),
            [LabelKey.From(PlainString.From("attrsection.meta"))] = Ne("بيانات الصفحة"),
            [LabelKey.From(PlainString.From("attrsection.detail"))] = Ne("تفاصيل إضافية"),
            [LabelKey.From(PlainString.From("attrsection.other"))] = Ne("أخرى"),

            [LabelKey.From(PlainString.From("cap.market_pulse"))] = Ne("نبض السوق والملخص"),
            [LabelKey.From(PlainString.From("cap.award_outcomes"))] = Ne("نتائج الترسية والإغلاق"),
            [LabelKey.From(PlainString.From("cap.bid_velocity"))] = Ne("سرعة التقديم والمنافسة"),
            [LabelKey.From(PlainString.From("cap.economics"))] = Ne("الاقتصاد والتسعير"),
            [LabelKey.From(PlainString.From("cap.skills"))] = Ne("المهارات والتخصصات"),
            [LabelKey.From(PlainString.From("cap.clients"))] = Ne("العملاء وأصحاب المشاريع"),
            [LabelKey.From(PlainString.From("cap.bidder_profiles"))] = Ne("ملفات المتقدمين والمنفذين"),
            [LabelKey.From(PlainString.From("cap.bidder_profiles.price_and_duration"))] = Ne("أسعار ومدد عروض المتقدمين"),
            [LabelKey.From(PlainString.From("cap.timing"))] = Ne("التوقيت وخرائط النشاط"),
            [LabelKey.From(PlainString.From("cap.content_briefs"))] = Ne("المحتوى وتفاصيل المشاريع"),
            [LabelKey.From(PlainString.From("cap.content_briefs.attachments"))] = Ne("مرفقات المشروع"),
            [LabelKey.From(PlainString.From("cap.sniper_scoring"))] = Ne("تقييم فرص الفوز"),
            [LabelKey.From(PlainString.From("cap.catalog_projects"))] = Ne("دليل المشاريع المفتوحة"),
            [LabelKey.From(PlainString.From("cap.catalog_services"))] = Ne("دليل الخدمات المصغّرة"),
            [LabelKey.From(PlainString.From("cap.award_outcomes.executor_name"))] = Ne("اسم المنفّذ الفائز"),
            [LabelKey.From(PlainString.From("cap.catalog_projects.project_type"))] = Ne("نوع المشروع"),
            [LabelKey.From(PlainString.From("cap.catalog_projects.renewal_period"))] = Ne("فترة التجدد"),
            [LabelKey.From(PlainString.From("cap.clients.owner_hire_rate"))] = Ne("معدل توظيف العميل"),
            [LabelKey.From(PlainString.From("cap.clients.owner_country"))] = Ne("بلد العميل"),
            [LabelKey.From(PlainString.From("cap.award_outcomes.auto_close_21d"))] = Ne("الإغلاق التلقائي بعد ٢١ يوماً"),

            [LabelKey.From(PlainString.From("band.lt_100"))] = Ne("أقل من 100"),
            [LabelKey.From(PlainString.From("band.100_499"))] = Ne("100 - 499"),
            [LabelKey.From(PlainString.From("band.500_999"))] = Ne("500 - 999"),
            [LabelKey.From(PlainString.From("band.gte_1000"))] = Ne("1000 فأكثر"),

            [LabelKey.From(PlainString.From("flow.err.invalid_bound"))] = Ne("قيمة إعدادات التدفق خارج النطاق المسموح."),
            [LabelKey.From(PlainString.From("flow.fix.check_config_range"))] = Ne("عدّل القيمة لتكون ضمن النطاق المسموح."),
            [LabelKey.From(PlainString.From("flow.err.duplicate_tributary"))] = Ne("تم تسجيل مصدر أو قناة مكررة في مجدول التدفق."),
            [LabelKey.From(PlainString.From("flow.fix.verify_di_registration"))] = Ne("تأكّد من تسجيل كل مسار مرة واحدة فقط."),
            [LabelKey.From(PlainString.From("flow.err.credits_exhausted"))] = Ne("سعة التنفيذ مشغولة مؤقتًا؛ بانتظار تحرير موارد."),
            [LabelKey.From(PlainString.From("flow.fix.auto_retry"))] = Ne("يستأنف العمل تلقائيًا فور توفر سعة."),
            [LabelKey.From(PlainString.From("flow.err.codel_shed"))] = Ne("تم تأجيل التحديث منخفض الأولوية بسبب ازدحام الطابور."),
            [LabelKey.From(PlainString.From("flow.fix.defer_cold_work"))] = Ne("تستمر العناصر المهمة بشكل طبيعي ويُعاد التحديث لاحقًا."),
            [LabelKey.From(PlainString.From("flow.err.write_barrier_timeout"))] = Ne("انتهت مهلة طابور الكتابة في قاعدة البيانات."),
            [LabelKey.From(PlainString.From("flow.fix.retry_commit"))] = Ne("أعد المحاولة بعد قليل؛ البيانات المحفوظة لم تتأثر."),
            [LabelKey.From(PlainString.From("flow.err.rate_limited_backoff"))] = Ne("طلب المصدر تهدئة مؤقتة للطلبات."),
            [LabelKey.From(PlainString.From("flow.fix.wait_retry_after"))] = Ne("تستأنف الطلبات تلقائيًا بعد انتهاء فترة التهدئة."),
            [LabelKey.From(PlainString.From("flow.err.transport_disallowed"))] = Ne("طريقة النقل المطلوبة غير متاحة على هذا الجهاز."),
            [LabelKey.From(PlainString.From("flow.fix.switch_surface_or_mode"))] = Ne("غيّر الوضع أو الجهاز لاستخدام هذه الطريقة."),
            [LabelKey.From(PlainString.From("flow.err.delay_wheel_full"))] = Ne("طابور الإعادة في الذاكرة ممتلئ؛ تم الحفظ على القرص."),
            [LabelKey.From(PlainString.From("flow.fix.db_fallback_active"))] = Ne("لم تُفقد أي بيانات؛ ستتم المعالجة تلقائيًا من القرص."),
            [LabelKey.From(PlainString.From("flow.err.mobile_quota_exhausted"))] = Ne("تم الوصول إلى حد العمل في الخلفية وحُفظ التقدم."),
            [LabelKey.From(PlainString.From("flow.fix.enable_cloud_push_or_wait"))] = Ne("فعّل وضع السحابة لتنبيهات 24/7 أو انتظر نافذة النظام القادمة."),
            [LabelKey.From(PlainString.From("flow.err.cloud_push_unavailable"))] = Ne("تعذر الاتصال بخادم السحابة أو انتهت صلاحية رمز الجهاز."),
            [LabelKey.From(PlainString.From("flow.fix.retry_or_temp_local_scan"))] = Ne("يتم عرض أحدث المشاريع المحفوظة. يمكنك تشغيل فحص محلي مؤقت."),
            [LabelKey.From(PlainString.From("mobile.sync.local_label"))] = Ne("فحص محلي"),
            [LabelKey.From(PlainString.From("mobile.sync.cloud_label"))] = Ne("متصل بالسحابة \u206824/7\u2069"),
            [LabelKey.From(PlainString.From("mobile.sync.cloud_offline"))] = Ne("غير متصل بالسحابة — عرض المحفوظ"),
            [LabelKey.From(PlainString.From("mobile.sync.temp_local_action"))] = Ne("تشغيل فحص محلي مؤقت"),
            [LabelKey.From(PlainString.From("notification.channel.monitoring"))] = Ne("مراقبة المشاريع"),
            [LabelKey.From(PlainString.From("notification.channel.projects"))] = Ne("مشاريع جديدة"),
            [LabelKey.From(PlainString.From("notification.channel.projects_critical"))] = Ne("تطابقات أولوية"),
            [LabelKey.From(PlainString.From("notification.monitoring.running"))] = Ne("الفحص الدوري يعمل في الخلفية"),
            [LabelKey.From(PlainString.From("notification.monitoring.stop"))] = Ne("إيقاف"),
        });

    /// <summary>Ordered collection of all built-in packs shipped by default.</summary>
    public static IReadOnlyList<ILanguagePack> All { get; } =
    [
        UniversalRootPack,
        EnglishLanguagePack,
        ArabicLanguagePack,
    ];
}
