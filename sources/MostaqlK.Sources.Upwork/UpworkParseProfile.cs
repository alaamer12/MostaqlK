using MostaqlK.Core.Parsing;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Upwork;

/// <summary>
/// The Upwork module's parse-text vocabulary as immutable <see cref="ParseProfile"/> data.
/// Unlike the shipped sources there is no capture manifest yet, so every label/stem below is
/// authored best-effort from Upwork's public English UI conventions — the profile drives the
/// same label-row fallback and inference-last tiers, only the words differ.
/// </summary>
public static class UpworkParseProfile
{
    private static PlainString P(string value) => PlainString.From(value);
    private static NonEmptyString N(string value) => NonEmptyString.From(PlainString.From(value));
    private static FieldKey F(string value) => FieldKey.From(PlainString.From(value));
    private static NonEmptyString Stem(string word) => N(FieldInferenceEngine.Stem(PlainString.From(word)).Value);
    private static IReadOnlyList<NonEmptyString> NL(params string[] values) => values.Select(N).ToArray();
    private static IReadOnlySet<NonEmptyString> NS(params string[] values) => values.Select(N).ToHashSet();

    private static readonly Dictionary<NonEmptyString, FieldKey> LabelToFieldMap = new()
    {
        [N("Budget")] = F("budget"),
        [N("Hourly")] = F("budget"),
        [N("Fixed-price")] = F("project_type"),
        [N("Proposals")] = F("proposal_count"),
        [N("Posted")] = F("published_date"),
        [N("Skills")] = F("skills"),
        [N("Client")] = F("owner_name"),
    };

    private static readonly FieldProfileTable FieldProfilesTable = new(
    [
        new FieldProfileEntry(F("budget"), new FieldProfileData
        {
            CoreStems = [Stem("budget"), Stem("hourly"), Stem("fixed"), Stem("price")],
            ExpectedTypes = NS("NUMBER", "FLOAT", "RANGE", "PLACEHOLDER"),
            UnitHints = FieldInferenceEngine.CurrencySyms.Select(N).ToArray(),
            RequiresUnit = PlainBool.True,
        }),
        new FieldProfileEntry(F("project_type"), new FieldProfileData
        {
            CoreStems = [Stem("type"), Stem("hourly"), Stem("fixed")],
            ExpectedTypes = NS("TEXT"),
            UnitHints = [],
            RequiresUnit = PlainBool.False,
        }),
        new FieldProfileEntry(F("proposal_count"), new FieldProfileData
        {
            CoreStems = [Stem("proposal"), Stem("proposals"), Stem("bid")],
            ExpectedTypes = NS("NUMBER"),
            UnitHints = NL("proposal", "proposals", "bid", "bids"),
            RequiresUnit = PlainBool.False,
        }),
        new FieldProfileEntry(F("published_date"), new FieldProfileData
        {
            CoreStems = [Stem("posted"), Stem("date"), Stem("published")],
            ExpectedTypes = NS("DATE"),
            ExpectedTypesWeak = NS("NUMBER"),
            UnitHints = FieldInferenceEngine.MonthNames.Select(N).ToArray(),
            RequiresUnit = PlainBool.False,
        }),
        new FieldProfileEntry(F("skills"), new FieldProfileData
        {
            CoreStems = [Stem("skills"), Stem("skill")],
            ExpectedTypes = NS("TEXT"),
            UnitHints = [],
            RequiresUnit = PlainBool.False,
        }),
    ]);

    public static ParseProfile Profile { get; } = new(
        KnownLabels: NL(
            "Budget",
            "Hourly",
            "Fixed-price",
            "Proposals",
            "Posted",
            "Skills",
            "Client",
            "Payment verified",
            "Member since",
            "Total spent",
            "Hire rate",
            "Country",
            "Job success"),
        FieldProfiles: FieldProfilesTable,
        LabelToField: LabelToFieldMap,
        CompletedOnlyFields: [],
        NumericFields: new HashSet<FieldKey>([F("budget"), F("proposal_count")]),
        CompletedStatusText: P("Hired"),
        NotCalculatedMarkers: NL("N/A", "Not Sure", "-", "—"),
        TitleSiteKeywords:
        [
            UpworkSource.Instance.DisplayNameAr,
            UpworkSource.Instance.DisplayNameLatin,
        ],
        TitleSuffixSeparators: NL(" | ", " - ", " – ", " — ", ": "),
        AttachmentAuthUrlSubstrings: NL(
            "/login",
            "/signin",
            "upwork.com/login"),
        KnownFileExtensions: new string[]
        {
            "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "rtf", "odt", "csv",
            "zip", "rar", "7z", "png", "jpg", "jpeg", "gif", "webp", "svg", "psd", "ai",
            "mp4", "mov", "mp3", "wav",
        }.Select(ext => FileExtension.From(P(ext))).ToHashSet(),
        OwnerLabel: P("Client"),
        // Upwork renders proposal counts as "Proposals: 5 to 10" or "Less than 5" — the raw text
        // is stored verbatim; the count extraction is module-local (UpworkListingParser).
        ProposalCountSuffix: P(""),
        ProposalWords: NL("proposal", "proposals", "bid", "bids"),
        RelativeTimeWords: NL("ago", "hour", "hours", "minute", "minutes", "day", "days", "week", "weeks", "just now", "posted"),
        // No RequiredDetailFields: without a capture manifest there is no contractual field set
        // to enforce — the parser marks what it finds and reports honestly what it does not.
        RequiredDetailFields: []);
}
