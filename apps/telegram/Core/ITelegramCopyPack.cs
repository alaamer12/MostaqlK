namespace MostaqlK.Telegram.Core;

/// <summary>
/// OCP copy contract: every user-visible string the bot emits, keyed by language.
/// Implementations ship per-language packs; the state machine and formatter never
/// contain literals. <see cref="BuiltInTelegramCopyPacks"/> provides ar + en.
/// </summary>
public interface ITelegramCopyPack
{
    /// <summary>BCP-47 tag this pack serves ("ar", "en").</summary>
    string LanguageTag { get; }

    string SourcePickerPrompt(string languageTag, int sourceCount);
    string CategoryPickerPrompt(string languageTag, int categoryCount);
    string NextStep(string languageTag);
    string ConfirmStep(string languageTag);
    string ConfirmPrompt(string languageTag);
    string RestartLabel(string languageTag);
    string WelcomeActive(string languageTag);
    string Paused();
    string Resumed();
    string Stopped();
    string Help(string languageTag);
    string UnknownCommand(string languageTag);
    string LanguagePicker(string languageTag);
    string LanguageSet(string languageTag);

    // --- Alert card labels (formatter consumes these) ---
    string LabelBudget(string languageTag);
    string LabelProposals(string languageTag);
    string LabelDuration(string languageTag);
    string LabelSkills(string languageTag);
    string LabelSource(string languageTag);
    string OpenProject(string languageTag);
    string DigestHeader(string languageTag, int count);
    string NewProjectAlert(string languageTag);
}

/// <summary>Built-in ar + en copy packs with BCP-47 fallback (ar-EG → ar → en).</summary>
public static class BuiltInTelegramCopyPacks
{
    /// <summary>Resolves the best pack for <paramref name="languageTag"/>: exact → primary subtag → en.</summary>
    public static ITelegramCopyPack Resolve(string? languageTag)
    {
        var primary = (languageTag ?? "en").Split('-')[0].ToLowerInvariant();
        return primary switch
        {
            "ar" => Arabic.Instance,
            _ => English.Instance,
        };
    }

    private sealed class Arabic : ITelegramCopyPack
    {
        public static readonly Arabic Instance = new();
        public string LanguageTag => "ar";

        public string SourcePickerPrompt(string languageTag, int sourceCount) =>
            "اختر المنصات التي تريد متابعتها (يمكنك اختيار أكثر من واحدة):";
        public string CategoryPickerPrompt(string languageTag, int categoryCount) =>
            "اختر التصنيفات التي تهمك (اتركها فارغة لتصلك كل المشاريع):";
        public string NextStep(string languageTag) => "التالي ←";
        public string ConfirmStep(string languageTag) => "تأكيد ✓";
        public string ConfirmPrompt(string languageTag) =>
            "هل هذه تفضيلاتك؟ اضغط تأكيد لتفعيل التنبيهات.";
        public string RestartLabel(string languageTag) => "البدء من جديد";
        public string WelcomeActive(string languageTag) =>
            "تم! ستصلك تنبيهات المشاريع الجديدة المطابقة لتفضيلاتك.\n\nالأوامر: /prefs لتعديل التفضيلات · /pause للإيقاف المؤقت · /lang للغة · /stop لإلغاء الاشتراك";
        public string Paused() => "تم إيقاف التنبيهات مؤقتاً. /resume للاستئناف.";
        public string Resumed() => "تم استئناف التنبيهات.";
        public string Stopped() => "تم إيقاف البوت. /start لإعادة التفعيل.";
        public string Help(string languageTag) =>
            "الأوامر:\n/start — بدء أو إعادة الإعداد\n/prefs — تعديل التفضيلات\n/pause — إيقاف مؤقت\n/resume — استئناف\n/lang — تغيير اللغة\n/stop — إيقاف\n/help — هذه الرسالة";
        public string UnknownCommand(string languageTag) => "أمر غير معروف. /help لعرض الأوامر.";
        public string LanguagePicker(string languageTag) => "اختر اللغة / Choose language:";
        public string LanguageSet(string languageTag) => "تم تغيير اللغة.";

        public string LabelBudget(string languageTag) => "الميزانية";
        public string LabelProposals(string languageTag) => "العروض";
        public string LabelDuration(string languageTag) => "المدة";
        public string LabelSkills(string languageTag) => "المهارات";
        public string LabelSource(string languageTag) => "المنصة";
        public string OpenProject(string languageTag) => "فتح المشروع";
        public string DigestHeader(string languageTag, int count) => $"📋 {count} مشاريع جديدة";
        public string NewProjectAlert(string languageTag) => "🔔 مشروع جديد";
    }

    private sealed class English : ITelegramCopyPack
    {
        public static readonly English Instance = new();
        public string LanguageTag => "en";

        public string SourcePickerPrompt(string languageTag, int sourceCount) =>
            "Pick the platforms you want to follow (you can choose more than one):";
        public string CategoryPickerPrompt(string languageTag, int categoryCount) =>
            "Pick the categories you care about (leave empty for all projects):";
        public string NextStep(string languageTag) => "Next →";
        public string ConfirmStep(string languageTag) => "Confirm ✓";
        public string ConfirmPrompt(string languageTag) =>
            "Are these your preferences? Tap confirm to activate alerts.";
        public string RestartLabel(string languageTag) => "Start over";
        public string WelcomeActive(string languageTag) =>
            "Done! You'll get alerts for new projects matching your preferences.\n\nCommands: /prefs to edit · /pause to pause · /lang for language · /stop to unsubscribe";
        public string Paused() => "Alerts paused. /resume to continue.";
        public string Resumed() => "Alerts resumed.";
        public string Stopped() => "Bot stopped. /start to re-enable.";
        public string Help(string languageTag) =>
            "Commands:\n/start — start or reconfigure\n/prefs — edit preferences\n/pause — pause alerts\n/resume — resume\n/lang — change language\n/stop — stop\n/help — this message";
        public string UnknownCommand(string languageTag) => "Unknown command. /help for the list.";
        public string LanguagePicker(string languageTag) => "Choose language / اختر اللغة:";
        public string LanguageSet(string languageTag) => "Language updated.";

        public string LabelBudget(string languageTag) => "Budget";
        public string LabelProposals(string languageTag) => "Proposals";
        public string LabelDuration(string languageTag) => "Duration";
        public string LabelSkills(string languageTag) => "Skills";
        public string LabelSource(string languageTag) => "Source";
        public string OpenProject(string languageTag) => "Open project";
        public string DigestHeader(string languageTag, int count) => $"📋 {count} new projects";
        public string NewProjectAlert(string languageTag) => "🔔 New project";
    }
}
