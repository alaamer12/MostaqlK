using MostaqlK.Core.Parsing;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Nafezly;

/// <summary>
/// The Nafezly module's parse-text vocabulary as immutable <see cref="ParseProfile"/> data, derived
/// from the A2 capture manifest. The shared <c>Core/Parsing</c> engines consume it unchanged, so a
/// nafezly page is analysed through the exact same structural/label/inference machinery Mostaql
/// uses — only the words differ. The JSON-LD JobPosting block is the primary structured source
/// (parsed directly in <c>NafezlyDetailParser</c>); this profile drives the label-row fallback and
/// inference-last tiers for the meta-panel facts (status / budget / duration / proposals / publish).
/// </summary>
public static class NafezlyParseProfile
{
    private static PlainString P(string value) => PlainString.From(value);
    private static NonEmptyString N(string value) => NonEmptyString.From(PlainString.From(value));
    private static FieldKey F(string value) => FieldKey.From(PlainString.From(value));
    private static NonEmptyString Stem(string word) => N(FieldInferenceEngine.Stem(PlainString.From(word)).Value);
    private static IReadOnlyList<NonEmptyString> NL(params string[] values) => values.Select(N).ToArray();
    private static IReadOnlySet<NonEmptyString> NS(params string[] values) => values.Select(N).ToHashSet();

    /// <summary>Unit hints for duration/publish — built from the engine's own shared Arabic arrays.</summary>
    private static readonly IReadOnlyList<NonEmptyString> RelativeUnitHints =
        FieldInferenceEngine.RelativeDateWords.Concat(FieldInferenceEngine.DurationUnits).Select(N).ToArray();

    // NOTE: static field/property initializers run in textual order, so the tables below MUST
    // be declared before Profile consumes them.

    /// <summary>Arabic label → inference field key. Insertion order preserved (DetailParser derives synonym groups from it).</summary>
    private static readonly Dictionary<NonEmptyString, FieldKey> LabelToFieldMap = new()
    {
        [N("حالة المشروع")] = F("project_status"),
        [N("تاريخ النشر")] = F("published_date"),
        [N("المدة المتاحة")] = F("duration"),
        [N("الميزانية")] = F("budget"),
        [N("عدد المتقدمين")] = F("proposal_count"),
    };

    // -----------------------------------------------------------------
    // Field profiles — the same five nafezly meta-panel facts the label rows carry. Core stems
    // run through FieldInferenceEngine.Stem so the scorer sees the identical canonical forms.
    // -----------------------------------------------------------------
    private static readonly FieldProfileTable FieldProfilesTable = new(
    [
        new FieldProfileEntry(F("project_status"), new FieldProfileData
        {
            CoreStems = [Stem("حالة"), Stem("المشروع")],
            ExpectedTypes = NS("TEXT"),
            UnitHints = [],
            RequiresUnit = PlainBool.False,
        }),
        new FieldProfileEntry(F("published_date"), new FieldProfileData
        {
            CoreStems = [Stem("نشر"), Stem("تاريخ")],
            ExpectedTypes = NS("DATE"),
            ExpectedTypesWeak = NS("NUMBER"),
            UnitHints = FieldInferenceEngine.MonthNames.Select(N).ToArray(),
            RequiresUnit = PlainBool.False,
        }),
        new FieldProfileEntry(F("budget"), new FieldProfileData
        {
            CoreStems = [Stem("ميزانية"), Stem("تكلفة"), Stem("سعر")],
            ExpectedTypes = NS("NUMBER", "FLOAT", "RANGE", "PLACEHOLDER"),
            UnitHints = FieldInferenceEngine.CurrencySyms.Select(N).ToArray(),
            RequiresUnit = PlainBool.True,
        }),
        new FieldProfileEntry(F("duration"), new FieldProfileData
        {
            CoreStems = [Stem("مدة"), Stem("متاحة"), Stem("وقت")],
            ExpectedTypes = NS("NUMBER", "FLOAT"),
            UnitHints = FieldInferenceEngine.DurationUnits.Select(N).ToArray(),
            RequiresUnit = PlainBool.True,
        }),
        new FieldProfileEntry(F("proposal_count"), new FieldProfileData
        {
            CoreStems = [Stem("عدد"), Stem("المتقدمين"), Stem("عروض")],
            ExpectedTypes = NS("NUMBER"),
            UnitHints = NL("عرض", "عروض"),
            RequiresUnit = PlainBool.False,
        }),
    ]);

    /// <summary>The assembled nafezly vocabulary consumed by the shared engines and thin parsers.</summary>
    public static ParseProfile Profile { get; } = new(
        KnownLabels: NL(
            "حالة المشروع",
            "تاريخ النشر",
            "المدة المتاحة",
            "الميزانية",
            "عدد المتقدمين"),
        FieldProfiles: FieldProfilesTable,
        LabelToField: LabelToFieldMap,
        // Nafezly has no "completed-only" numeric stats in the anonymous HTML (executor success
        // count is app-gated, capture-manifest §1.9) — nothing to force null on an unfinished project.
        CompletedOnlyFields: [],
        NumericFields: new HashSet<FieldKey>([F("budget"), F("duration"), F("proposal_count")]),
        CompletedStatusText: P("مكتمل"),
        // Placeholder texts that resolve to null. Deliberately excludes a bare "0": a nafezly
        // budget/number is full of zeros ("10 - 25 $"), and the shared IsPlaceholder test is a
        // substring match, so "0" here would null out every real money figure. The real
        // not-calculated markers are words/dashes, never a digit.
        NotCalculatedMarkers: NL("غير محدد", "N/A", "لا يوجد", "—"),
        TitleSiteKeywords:
        [
            NafezlySource.Instance.DisplayNameAr,
            NafezlySource.Instance.DisplayNameLatin,
        ],
        TitleSuffixSeparators: NL(" - ", " | ", " – "),
        // Attachment bytes live on nafezly's own CDN host (declared via AttachmentContentHosts);
        // these URL shapes still mark auth-gated links should a session ever expose them, and the
        // app-gate stub is the known gating marker on this site.
        AttachmentAuthUrlSubstrings: NL(
            "/register",
            "/login",
            "js-profile-app-gate"),
        // Nafezly attachments are public CDN objects (verified live on 60254); this set gates
        // which filename extensions are accepted as attachments.
        KnownFileExtensions: new string[]
        {
            "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "rtf", "odt", "csv",
            "zip", "rar", "7z", "png", "jpg", "jpeg", "gif", "webp", "svg", "psd", "ai",
            "mp4", "mov", "mp3", "wav",
        }.Select(ext => FileExtension.From(P(ext))).ToHashSet(),
        // Owner is app-gated with no stable server-rendered owner-card shape, so the shared
        // owner-label scan is neutralised and NafezlyDetailParser reads the owner anchor directly.
        OwnerLabel: P("nafezly-owner-label-unused"),
        // Listing proposals render as "{n} عروض" (capture-manifest §2 meta column).
        ProposalCountSuffix: P(" عروض"),
        ProposalWords: NL("عرض", "عروض"),
        // Publish text is relative-only ("منذ ساعة/يوم/أيام"), matching the shared Arabic matcher.
        RelativeTimeWords: NL("منذ", "ساعة", "ساعات", "يوم", "أيام", "أسبوع", "لحظات"),
        // The بطاقة المشروع card + JSON-LD JobPosting contractually carry status, budget and
        // duration (workHours) on every nafezly project — a page missing any of them is gated
        // or drifted, not "enriched with nulls".
        RequiredDetailFields: [F("project_status"), F("budget"), F("duration")]);
}
