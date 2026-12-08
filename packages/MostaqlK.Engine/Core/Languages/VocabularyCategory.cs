namespace MostaqlK.Core.Languages;

/// <summary>
/// Semantic vocabulary categories evaluated by <see cref="LanguageDictionaryService"/>
/// across the Open/Closed <see cref="ILanguagePack"/> fallback tree.
/// </summary>
public enum VocabularyCategory
{
    /// <summary>Qualitative or unpriced budget expressions (e.g. negotiable, TBD, غير محدد).</summary>
    QualitativeBudget = 0,

    /// <summary>Hourly billing markers (e.g. hourly, /hr, بالساعة).</summary>
    HourlyMarker = 1,

    /// <summary>Monthly billing markers (e.g. monthly, /mo, شهري).</summary>
    MonthlyMarker = 2,

    /// <summary>Recurring contract or cadence markers (e.g. recurring, متجدد).</summary>
    RecurringMarker = 3,

    /// <summary>Phrases signifying zero submitted proposals (e.g. أضف أول عرض).</summary>
    ZeroProposalMarker = 4,

    /// <summary>Qualitative proposal volume labels (e.g. few, high, قليلة).</summary>
    QualitativeProposal = 5,

    /// <summary>Placeholder markers indicating uncalculated completion (e.g. n/a, لم يحسب بعد).</summary>
    CompletionPlaceholder = 6,

    /// <summary>Qualitative completion or reliability descriptors (e.g. excellent, ممتاز).</summary>
    QualitativeCompletion = 7,

    /// <summary>Benign 3-letter uppercase non-currency tokens (e.g. TBD, MAX, MIN).</summary>
    BenignUppercaseToken = 8,

    /// <summary>Open-ended comparative range markers (e.g. more than, less than, أكثر من, أقل من).</summary>
    OpenRangeMarker = 9,
}
