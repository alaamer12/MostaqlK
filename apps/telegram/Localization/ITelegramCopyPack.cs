using MostaqlK.Telegram.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Localization;

/// <summary>
/// OCP copy contract: every user-visible string the bot emits, keyed by language.
/// Implementations ship per-language packs; the state machine and formatter never
/// contain literals. <see cref="BuiltInTelegramCopyPacks"/> provides ar + en.
/// </summary>
public interface ITelegramCopyPack
{
    /// <summary>BCP-47 tag this pack serves.</summary>
    public LanguageTag LanguageTag { get; }

    public string SourcePickerPrompt(LanguageTag languageTag, int sourceCount);
    public string CategoryPickerPrompt(LanguageTag languageTag, int categoryCount);
    public string NextStep(LanguageTag languageTag);
    public string PrevPage(LanguageTag languageTag);
    public string NextPage(LanguageTag languageTag);
    public string ConfirmStep(LanguageTag languageTag);
    public string ConfirmPrompt(LanguageTag languageTag);
    public string ConfirmSummary(LanguageTag languageTag, string sources, string categories);
    public string AllOption(LanguageTag languageTag);
    public string RestartLabel(LanguageTag languageTag);
    public string WelcomeActive(LanguageTag languageTag);
    public string Paused();
    public string Resumed();
    public string Stopped();
    public string Help(LanguageTag languageTag);
    public string UnknownCommand(LanguageTag languageTag);
    public string LanguagePicker(LanguageTag languageTag);
    public string LanguageSet(LanguageTag languageTag);
    public string LanguageName(LanguageTag languageTag);
    public string SignupsPaused();

    // --- Saved-search queries (/filter flow; the application service owns these sends) ---
    public string FilterPrompt(LanguageTag languageTag);
    public string CancelLabel(LanguageTag languageTag);
    public string QueryCancelled();
    public string QuerySaved(LanguageTag languageTag, string query, int projectCount);
    public string QueryValidating(LanguageTag languageTag);
    public string QueryRejected(LanguageTag languageTag);
    public string QueryInvalid(LanguageTag languageTag);
    public string QueryUnavailable(LanguageTag languageTag);
    public string QueryLimitReached(LanguageTag languageTag, int maxQueries);

    /// <summary>Localized description shown in the client's /-command menu for <paramref name="command"/>.</summary>
    public string CommandDescription(TelegramBotCommand command);

    // --- Alert card labels (formatter consumes these) ---
    public string LabelBudget(LanguageTag languageTag);
    public string LabelProposals(LanguageTag languageTag);
    public string LabelDuration(LanguageTag languageTag);
    public string LabelSkills(LanguageTag languageTag);
    public string LabelSource(LanguageTag languageTag);
    public string LabelClient(LanguageTag languageTag);
    public string OpenProject(LanguageTag languageTag);
    public string DigestHeader(LanguageTag languageTag, int count);
    public string NewProjectAlert(LanguageTag languageTag);

    // --- Medallion v16 honest shape labels ---
    public string BudgetUnset(LanguageTag languageTag);
    public string BudgetQualitative(LanguageTag languageTag);
    public string DurationUnset(LanguageTag languageTag);
    public string DurationBucket(LanguageTag languageTag);
    public string ClientAnonymous(LanguageTag languageTag);
    public string ClientAuthGated(LanguageTag languageTag);

    // --- Access-vessel verdicts (ADR-0021; renderer owns the verdict→copy mapping) ---
    public string AccessUpgradePrompt(LanguageTag languageTag, string requiredPlan);
    public string AccessUpgradeLabel(LanguageTag languageTag);
    public string AccessUpgradeRecorded(LanguageTag languageTag);
    public string AccessQuotaPrompt(LanguageTag languageTag, string metric, int used, int limit);
    public string AccessQuotaLabel(LanguageTag languageTag);
    public string AccessUnavailableSource(LanguageTag languageTag, string reason);
    public string AccessForbidden(LanguageTag languageTag);
    public string AccessUnsupportedHost(LanguageTag languageTag, string requirement);
}

/// <summary>Built-in ar + en copy packs with BCP-47 fallback (ar-EG → ar → en).</summary>
public static class BuiltInTelegramCopyPacks
{
    /// <summary>
    /// Resolves the best pack for <paramref name="languageTag"/>: walks the
    /// <see cref="LanguageTag.Parent"/> chain (ar-EG → ar) and falls back to English.
    /// </summary>
    public static ITelegramCopyPack Resolve(LanguageTag? languageTag)
    {
        for (var tag = languageTag; tag is { } current; tag = current.Parent)
        {
            if (current == LanguageTag.Arabic)
            {
                return Arabic.Instance;
            }

            if (current == LanguageTag.English)
            {
                return English.Instance;
            }
        }

        return English.Instance;
    }

    private static string Esc(string? value) =>
        TelegramHtmlEscaper.Escape(PlainString.From(value)).Value;

    private sealed class Arabic : ITelegramCopyPack
    {
        public static readonly Arabic Instance = new();
        public LanguageTag LanguageTag => MostaqlK.Types.Brands.LanguageTag.Arabic;

        public string SourcePickerPrompt(LanguageTag languageTag, int sourceCount) =>
            "اختر المنصات التي تريد متابعتها (يمكنك اختيار أكثر من واحدة):";
        public string CategoryPickerPrompt(LanguageTag languageTag, int categoryCount) =>
            "اختر التصنيفات التي تهمك (اتركها فارغة لتصلك كل المشاريع):";
        public string NextStep(LanguageTag languageTag) => "التالي ←";
        public string PrevPage(LanguageTag languageTag) => "→ السابق";
        public string NextPage(LanguageTag languageTag) => "المزيد ←";
        public string ConfirmStep(LanguageTag languageTag) => "تأكيد ✓";
        public string ConfirmPrompt(LanguageTag languageTag) =>
            "هل هذه تفضيلاتك؟ اضغط تأكيد لتفعيل التنبيهات.";
        public string ConfirmSummary(LanguageTag languageTag, string sources, string categories) =>
            $"هل هذه تفضيلاتك؟ اضغط تأكيد لتفعيل التنبيهات.\n\nالمنصات: {Esc(sources)}\nالتصنيفات: {Esc(categories)}";
        public string AllOption(LanguageTag languageTag) => "الكل";
        public string RestartLabel(LanguageTag languageTag) => "البدء من جديد";
        public string WelcomeActive(LanguageTag languageTag) =>
            "تم! ستصلك تنبيهات المشاريع الجديدة المطابقة لتفضيلاتك.\n\nالأوامر: /prefs لتعديل التفضيلات · /pause للإيقاف المؤقت · /lang للغة · /stop لإلغاء الاشتراك";
        public string Paused() => "تم إيقاف التنبيهات مؤقتاً. /resume للاستئناف.";
        public string Resumed() => "تم استئناف التنبيهات.";
        public string Stopped() => "تم إيقاف البوت. /start لإعادة التفعيل.";
        public string Help(LanguageTag languageTag) =>
            "الأوامر:\n/start — بدء أو إعادة الإعداد\n/prefs — تعديل التفضيلات\n/filter — حفظ بحث مخصص\n/pause — إيقاف مؤقت\n/resume — استئناف\n/lang — تغيير اللغة\n/stop — إيقاف\n/help — هذه الرسالة";
        public string UnknownCommand(LanguageTag languageTag) => "أمر غير معروف. /help لعرض الأوامر.";
        public string LanguagePicker(LanguageTag languageTag) => "اختر اللغة / Choose language:";
        public string LanguageSet(LanguageTag languageTag) => "تم تغيير اللغة.";
        public string LanguageName(LanguageTag languageTag) => TelegramLanguages.DisplayName(languageTag).Value;
        public string SignupsPaused() => "التسجيلات الجديدة متوقفة مؤقتاً. حاول مرة أخرى لاحقاً.";
        public string FilterPrompt(LanguageTag languageTag) =>
            "ألصق رابط صفحة المشاريع أو معاملات البحث (مثال: category=development&amp;sort=latest) وسأتحقق منها ثم أفعّل التنبيهات المطابقة.";
        public string CancelLabel(LanguageTag languageTag) => "إلغاء";
        public string QueryCancelled() => "تم إلغاء إدخال البحث.";
        public string QuerySaved(LanguageTag languageTag, string query, int projectCount) =>
            $"✅ تم حفظ البحث بنجاح. وجدته يطابق {projectCount} مشروعاً حالياً — ستصلك تنبيهات المشاريع الجديدة المطابقة له.";
        public string QueryValidating(LanguageTag languageTag) =>
            "⏳ جارٍ التحقق من البحث على الموقع — قد يستغرق دقيقة أو أكثر في أوقات الذروة.";
        public string QueryRejected(LanguageTag languageTag) =>
            "تعذّر على المنصة تنفيذ هذا البحث. تأكد من صحة الرابط أو المعاملات وحاول مرة أخرى.";
        public string QueryInvalid(LanguageTag languageTag) =>
            "صيغة البحث غير صالحة. ألصق رابط صفحة المشاريع كاملاً أو معاملات الاستعلام مباشرة.";
        public string QueryUnavailable(LanguageTag languageTag) =>
            "الخدمة غير متاحة مؤقتاً. حاول مرة أخرى بعد قليل.";
        public string QueryLimitReached(LanguageTag languageTag, int maxQueries) =>
            $"بلغت الحد الأقصى ({maxQueries}) من عمليات البحث المحفوظة. احذف بعضها أولاً.";
        public string CommandDescription(TelegramBotCommand command) => command switch
        {
            TelegramBotCommand.Start => "بدء الإعداد أو إعادة ضبط التفضيلات",
            TelegramBotCommand.Prefs => "تعديل المنصات والتصنيفات",
            TelegramBotCommand.Lang => "تغيير لغة البوت",
            TelegramBotCommand.Pause => "إيقاف التنبيهات مؤقتاً",
            TelegramBotCommand.Resume => "استئناف التنبيهات",
            TelegramBotCommand.Stop => "إلغاء الاشتراك",
            TelegramBotCommand.Filter => "حفظ بحث مخصص من رابط أو معاملات",
            _ => "عرض الأوامر",
        };

        public string LabelBudget(LanguageTag languageTag) => "الميزانية";
        public string LabelProposals(LanguageTag languageTag) => "العروض";
        public string LabelDuration(LanguageTag languageTag) => "المدة";
        public string LabelSkills(LanguageTag languageTag) => "المهارات";
        public string LabelSource(LanguageTag languageTag) => "المنصة";
        public string LabelClient(LanguageTag languageTag) => "العميل";
        public string OpenProject(LanguageTag languageTag) => "فتح المشروع";
        public string DigestHeader(LanguageTag languageTag, int count) => $"📋 {count} مشاريع جديدة";
        public string NewProjectAlert(LanguageTag languageTag) => "🔔 مشروع جديد";

        public string BudgetUnset(LanguageTag languageTag) => "غير محددة";
        public string BudgetQualitative(LanguageTag languageTag) => "حسب الاتفاق";
        public string DurationUnset(LanguageTag languageTag) => "غير محددة";
        public string DurationBucket(LanguageTag languageTag) => "نطاق زمني";
        public string ClientAnonymous(LanguageTag languageTag) => "غير معلن";
        public string ClientAuthGated(LanguageTag languageTag) => "يتطلب تسجيل الدخول";

        public string AccessUpgradePrompt(LanguageTag languageTag, string requiredPlan) =>
            $"هذه الميزة تتطلب الباقة {Esc(requiredPlan)}.";
        public string AccessUpgradeLabel(LanguageTag languageTag) => "ترقية الباقة";
        public string AccessUpgradeRecorded(LanguageTag languageTag) =>
            "تم تسجيل طلب الترقية بنجاح. سيتواصل معك الفريق لإكمال التفعيل.";
        public string AccessQuotaPrompt(LanguageTag languageTag, string metric, int used, int limit) =>
            $"استنفدت حد {Esc(metric)} ({used}/{limit}) لهذه الفترة.";
        public string AccessQuotaLabel(LanguageTag languageTag) => "ترقية أو شحن";
        public string AccessUnavailableSource(LanguageTag languageTag, string reason) =>
            $"الميزة غير متاحة على المصدر الحالي. {Esc(reason)}";
        public string AccessForbidden(LanguageTag languageTag) => "ليس لديك صلاحية الوصول إلى هذه الميزة.";
        public string AccessUnsupportedHost(LanguageTag languageTag, string requirement) =>
            $"لا يمكن استخدام هذه الميزة هنا: {Esc(requirement)}";
    }

    private sealed class English : ITelegramCopyPack
    {
        public static readonly English Instance = new();
        public LanguageTag LanguageTag => MostaqlK.Types.Brands.LanguageTag.English;

        public string SourcePickerPrompt(LanguageTag languageTag, int sourceCount) =>
            "Pick the platforms you want to follow (you can choose more than one):";
        public string CategoryPickerPrompt(LanguageTag languageTag, int categoryCount) =>
            "Pick the categories you care about (leave empty for all projects):";
        public string NextStep(LanguageTag languageTag) => "Next →";
        public string PrevPage(LanguageTag languageTag) => "← Prev";
        public string NextPage(LanguageTag languageTag) => "More →";
        public string ConfirmStep(LanguageTag languageTag) => "Confirm ✓";
        public string ConfirmPrompt(LanguageTag languageTag) =>
            "Are these your preferences? Tap confirm to activate alerts.";
        public string ConfirmSummary(LanguageTag languageTag, string sources, string categories) =>
            $"Are these your preferences? Tap confirm to activate alerts.\n\nSources: {Esc(sources)}\nCategories: {Esc(categories)}";
        public string AllOption(LanguageTag languageTag) => "All";
        public string RestartLabel(LanguageTag languageTag) => "Start over";
        public string WelcomeActive(LanguageTag languageTag) =>
            "Done! You'll get alerts for new projects matching your preferences.\n\nCommands: /prefs to edit · /pause to pause · /lang for language · /stop to unsubscribe";
        public string Paused() => "Alerts paused. /resume to continue.";
        public string Resumed() => "Alerts resumed.";
        public string Stopped() => "Bot stopped. /start to re-enable.";
        public string Help(LanguageTag languageTag) =>
            "Commands:\n/start — start or reconfigure\n/prefs — edit preferences\n/filter — save a custom search\n/pause — pause alerts\n/resume — resume\n/lang — change language\n/stop — stop\n/help — this message";
        public string UnknownCommand(LanguageTag languageTag) => "Unknown command. /help for the list.";
        public string LanguagePicker(LanguageTag languageTag) => "Choose language / اختر اللغة:";
        public string LanguageSet(LanguageTag languageTag) => "Language updated.";
        public string LanguageName(LanguageTag languageTag) => TelegramLanguages.DisplayName(languageTag).Value;
        public string SignupsPaused() => "New sign-ups are paused right now. Please try again later.";
        public string FilterPrompt(LanguageTag languageTag) =>
            "Paste a projects-page URL or query parameters (e.g. category=development&amp;sort=latest) — I'll validate it, then alert you on matching projects.";
        public string CancelLabel(LanguageTag languageTag) => "Cancel";
        public string QueryCancelled() => "Query input cancelled.";
        public string QuerySaved(LanguageTag languageTag, string query, int projectCount) =>
            $"✅ Search saved. It currently matches {projectCount} projects — you'll be alerted on new matches.";
        public string QueryValidating(LanguageTag languageTag) =>
            "⏳ Verifying your search on the site — this can take a minute or more at peak times.";
        public string QueryRejected(LanguageTag languageTag) =>
            "The platform couldn't run this search. Check the URL or parameters and try again.";
        public string QueryInvalid(LanguageTag languageTag) =>
            "That doesn't look like a valid search. Paste the full projects URL or raw query parameters.";
        public string QueryUnavailable(LanguageTag languageTag) =>
            "The service is temporarily unavailable. Please try again shortly.";
        public string QueryLimitReached(LanguageTag languageTag, int maxQueries) =>
            $"You've reached the saved-search limit ({maxQueries}). Remove some first.";
        public string CommandDescription(TelegramBotCommand command) => command switch
        {
            TelegramBotCommand.Start => "Start or reconfigure alerts",
            TelegramBotCommand.Prefs => "Edit platforms and categories",
            TelegramBotCommand.Lang => "Change bot language",
            TelegramBotCommand.Pause => "Pause alerts",
            TelegramBotCommand.Resume => "Resume alerts",
            TelegramBotCommand.Stop => "Unsubscribe",
            TelegramBotCommand.Filter => "Save a custom search from a URL or params",
            _ => "Show commands",
        };

        public string LabelBudget(LanguageTag languageTag) => "Budget";
        public string LabelProposals(LanguageTag languageTag) => "Proposals";
        public string LabelDuration(LanguageTag languageTag) => "Duration";
        public string LabelSkills(LanguageTag languageTag) => "Skills";
        public string LabelSource(LanguageTag languageTag) => "Source";
        public string LabelClient(LanguageTag languageTag) => "Client";
        public string OpenProject(LanguageTag languageTag) => "Open project";
        public string DigestHeader(LanguageTag languageTag, int count) => $"📋 {count} new projects";
        public string NewProjectAlert(LanguageTag languageTag) => "🔔 New project";

        public string BudgetUnset(LanguageTag languageTag) => "Not specified";
        public string BudgetQualitative(LanguageTag languageTag) => "Negotiable";
        public string DurationUnset(LanguageTag languageTag) => "Not specified";
        public string DurationBucket(LanguageTag languageTag) => "Estimated range";
        public string ClientAnonymous(LanguageTag languageTag) => "Anonymous";
        public string ClientAuthGated(LanguageTag languageTag) => "Sign-in required";

        public string AccessUpgradePrompt(LanguageTag languageTag, string requiredPlan) =>
            $"This feature requires the {Esc(requiredPlan)} plan.";
        public string AccessUpgradeLabel(LanguageTag languageTag) => "Upgrade plan";
        public string AccessUpgradeRecorded(LanguageTag languageTag) =>
            "Your upgrade request has been recorded. Our team will follow up shortly.";
        public string AccessQuotaPrompt(LanguageTag languageTag, string metric, int used, int limit) =>
            $"You've used all {Esc(metric)} quota ({used}/{limit}) for this window.";
        public string AccessQuotaLabel(LanguageTag languageTag) => "Upgrade or top up";
        public string AccessUnavailableSource(LanguageTag languageTag, string reason) =>
            $"This feature isn't available on the current source. {Esc(reason)}";
        public string AccessForbidden(LanguageTag languageTag) => "You don't have access to this feature.";
        public string AccessUnsupportedHost(LanguageTag languageTag, string requirement) =>
            $"This feature can't run here: {Esc(requirement)}";
    }
}
