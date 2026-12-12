using MostaqlK.Core.Parsing;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Mostaql;

/// <summary>
/// The Mostaql module's parse-text vocabulary as immutable <see cref="ParseProfile"/> data.
/// Every string/table here is byte-copied from the constants the parsers carried before the
/// A1 generalization (StructuralExtractor.KnownLabels / KnownFileExtensions,
/// InferenceEngine.FieldProfiles, DetailParser.LabelToField / CompletedStatusText /
/// markers / SiteKeywords, ListingParser proposal &amp; relative-time words) — the shared
/// <c>Core/Parsing</c> engines consume it, so Mostaql parsing stays byte-identical while a
/// second source can reuse the same engines with its own profile.
/// </summary>
public static class MostaqlParseProfile
{
    private static PlainString P(string value) => PlainString.From(value);
    private static NonEmptyString N(string value) => NonEmptyString.From(PlainString.From(value));
    private static FieldKey F(string value) => FieldKey.From(PlainString.From(value));
    private static NonEmptyString Stem(string word) => N(FieldInferenceEngine.Stem(PlainString.From(word)).Value);
    private static IReadOnlyList<NonEmptyString> NL(params string[] values) => values.Select(N).ToArray();
    private static IReadOnlySet<NonEmptyString> NS(params string[] values) => values.Select(N).ToHashSet();

    /// <summary>Unit hints for "started_since" — mirrors the old StartedSinceUnitHints computation exactly.</summary>
    private static readonly IReadOnlyList<NonEmptyString> StartedSinceUnitHints =
        FieldInferenceEngine.RelativeDateWords.Concat(FieldInferenceEngine.DurationUnits).Select(N).ToArray();

    // NOTE: static field/property initializers run in textual order, so the tables above MUST
    // be declared before Profile consumes them.

    /// <summary>Arabic label -> inference field key. Byte-copied from DetailParser.LabelToField; insertion order preserved.</summary>
    private static readonly Dictionary<NonEmptyString, FieldKey> LabelToFieldMap = new()
    {
        [N("حالة المشروع")] = F("project_status"),
        [N("تاريخ النشر")] = F("published_date"),
        [N("نوع المشروع")] = F("project_type"),
        [N("الميزانية")] = F("budget"),
        [N("يتجدد كل")] = F("renewal_period"),
        [N("مدة التنفيذ")] = F("duration"),
        [N("تاريخ التسجيل")] = F("registration_date"),
        [N("معدل التوظيف")] = F("hire_rate"),
        [N("نسبة التوظيف")] = F("hire_rate"),
        [N("المشاريع المفتوحة")] = F("open_projects_count"),
        [N("مشاريع مفتوحة")] = F("open_projects_count"),
        [N("مشاريع قيد التنفيذ")] = F("in_progress_count"),
        [N("المشاريع قيد التنفيذ")] = F("in_progress_count"),
        [N("مشاريع منجزة")] = F("completed_projects_count"),
        [N("مشاريع مكتملة")] = F("completed_projects_count"),
        [N("المشاريع المكتملة")] = F("completed_projects_count"),
        [N("المشاريع المنجزة")] = F("completed_projects_count"),
        [N("التواصلات الجارية")] = F("ongoing_conversations"),
        [N("بدأ تنفيذه منذ")] = F("started_since"),
        [N("تاريخ الصفقة")] = F("deal_date"),
        [N("موعد التسليم")] = F("delivery_date"),
        [N("عدد العروض")] = F("proposal_count"),
        [N("عدد المقترحات")] = F("proposal_count"),
    };

    // -----------------------------------------------------------------
    // Field profiles - byte-copied from InferenceEngine.FieldProfiles (same field keys,
    // same core_stems/expected_types/unit_hints/requires_unit per field, same order).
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
            CoreStems = [Stem("مدة"), Stem("تنفيذ"), Stem("وقت"), Stem("لازم")],
            ExpectedTypes = NS("NUMBER", "FLOAT"),
            UnitHints = FieldInferenceEngine.DurationUnits.Select(N).ToArray(),
            RequiresUnit = PlainBool.True,
        }),
        new FieldProfileEntry(F("registration_date"), new FieldProfileData
        {
            CoreStems = [Stem("تسجيل"), Stem("تاريخ")],
            ExpectedTypes = NS("DATE"),
            ExpectedTypesWeak = NS("NUMBER"),
            UnitHints = FieldInferenceEngine.MonthNames.Select(N).ToArray(),
            RequiresUnit = PlainBool.False,
        }),
        new FieldProfileEntry(F("hire_rate"), new FieldProfileData
        {
            CoreStems = [Stem("معدل"), Stem("توظيف")],
            ExpectedTypes = NS("PERCENT", "NUMBER"),
            UnitHints = [N("%")],
            RequiresUnit = PlainBool.True,
        }),
        new FieldProfileEntry(F("open_projects_count"), new FieldProfileData
        {
            CoreStems = [Stem("مشاريع"), Stem("مفتوحة")],
            ExpectedTypes = NS("NUMBER"),
            UnitHints = [],
            RequiresUnit = PlainBool.False,
        }),
        new FieldProfileEntry(F("in_progress_count"), new FieldProfileData
        {
            CoreStems = [Stem("مشاريع"), Stem("تنفيذ")],
            ExpectedTypes = NS("NUMBER"),
            UnitHints = [],
            RequiresUnit = PlainBool.False,
        }),
        new FieldProfileEntry(F("completed_projects_count"), new FieldProfileData
        {
            CoreStems = [Stem("مشاريع"), Stem("منجزة")],
            ExpectedTypes = NS("NUMBER"),
            UnitHints = [],
            RequiresUnit = PlainBool.False,
        }),
        new FieldProfileEntry(F("ongoing_conversations"), new FieldProfileData
        {
            CoreStems = [Stem("تواصلات"), Stem("جارية")],
            ExpectedTypes = NS("NUMBER"),
            UnitHints = [],
            RequiresUnit = PlainBool.False,
        }),
        new FieldProfileEntry(F("started_since"), new FieldProfileData
        {
            CoreStems = [Stem("بدأ"), Stem("تنفيذه"), Stem("منذ")],
            ExpectedTypes = NS("DATE", "NUMBER"),
            UnitHints = StartedSinceUnitHints,
            RequiresUnit = PlainBool.False,
        }),
        new FieldProfileEntry(F("deal_date"), new FieldProfileData
        {
            CoreStems = [Stem("تاريخ"), Stem("الصفقة")],
            ExpectedTypes = NS("DATE"),
            ExpectedTypesWeak = NS("NUMBER"),
            UnitHints = FieldInferenceEngine.MonthNames.Select(N).ToArray(),
            RequiresUnit = PlainBool.False,
        }),
        new FieldProfileEntry(F("delivery_date"), new FieldProfileData
        {
            CoreStems = [Stem("موعد"), Stem("التسليم")],
            ExpectedTypes = NS("DATE"),
            ExpectedTypesWeak = NS("NUMBER"),
            UnitHints = FieldInferenceEngine.MonthNames.Select(N).ToArray(),
            RequiresUnit = PlainBool.False,
        }),
        new FieldProfileEntry(F("proposal_count"), new FieldProfileData
        {
            CoreStems = [Stem("عدد"), Stem("المقترحات"), Stem("عروض"), Stem("مقترحات")],
            ExpectedTypes = NS("NUMBER"),
            UnitHints = NL("عرض", "عروض", "عرضان", "عرضين"),
            RequiresUnit = PlainBool.False,
        }),
    ]);

    /// <summary>
    /// Simplified, hand-picked list of common file extensions used to recognize attachment
    /// links, in lieu of Python's full `mimetypes` DB (which .NET has no equivalent single
    /// source for). Covers the extensions realistically seen on the site's project pages.
    /// Byte-copied from the old StructuralExtractor.KnownFileExtensions.
    /// </summary>
    private static readonly HashSet<FileExtension> KnownFileExtensionsSet = new string[]
    {
        // ==========================================
        // 1. DOCUMENTS & OFFICE SUITES
        // ==========================================
        // Microsoft Office & Standards
        "pdf", "doc", "docx", "docm", "dot", "dotx", "dotm", "rtf", "txt", "odt", "ott", "md", "markdown", "log", "tex", "latex", "wps", "pages",
        // Spreadsheets
        "xls", "xlsx", "xlsm", "xltx", "xltm", "xlsb", "xlam", "csv", "tsv", "ods", "ots", "numbers",
        // Presentations
        "ppt", "pptx", "pptm", "pot", "potx", "potm", "pps", "ppsx", "ppsm", "odp", "otp", "key",

        // ==========================================
        // 2. RASTER GRAPHICS & DIGITAL PHOTOS
        // ==========================================
        // Standard Raster & Web
        "jpg", "jpeg", "png", "gif", "webp", "bmp", "tif", "tiff", "ico", "cur", "avif", "heic", "heif", "jxl", "pbm", "pgm", "ppm", "pnm",
        // Camera RAW Formats
        "raw", "cr2", "cr3", "nef", "nrw", "arw", "srf", "sr2", "dng", "orf", "rw2", "pef", "raf", "kdc", "erf", "mrw",

        // ==========================================
        // 3. VECTOR & BRAND DESIGN
        // ==========================================
        "svg", "svgz", "ai", "eps", "psd", "psb", "sketch", "fig", "xd", "indd", "indt", "idml", "cdr", "cmx", "wmf", "emf",
        // Affinity Suite
        "afdesign", "afphoto", "afpub",

        // ==========================================
        // 4. VIDEO & MOTION GRAPHICS
        // ==========================================
        // Video Containers
        "mp4", "mov", "avi", "mkv", "webm", "flv", "f4v", "wmv", "m4v", "3gp", "3g2", "ogv", "vob", "mts", "m2ts", "ts", "asf", "rm", "rmvb",
        // Video Project Files
        "aep", "aepx", "prproj", "drp", "veg", "vf", // Premiere, After Effects, DaVinci, Vegas

        // ==========================================
        // 5. AUDIO & MUSIC PRODUCTION
        // ==========================================
        // Compressed & Uncompressed Audio
        "mp3", "wav", "aac", "flac", "ogg", "oga", "m4a", "wma", "aiff", "aif", "alac", "opus", "mid", "midi", "amr",
        // DAW Project Files
        "als", "flp", "logicx", "cpr", "ptx", "rg", // Ableton, FL Studio, Logic, Cubase, Pro Tools

        // ==========================================
        // 6. 3D MODELING, ANIMATION & CAD
        // ==========================================
        "dwg", "dxf", "stl", "obj", "fbx", "gltf", "glb", "blend", "c4d", "max", "3ds",
        "step", "stp", "iges", "igs", "ply", "dae", "usdz", "usda", "usdc", "skp", "3dm", "x3d",

        // ==========================================
        // 7. SOURCE CODE, SCRIPTS & WEB DEVELOPMENT
        // ==========================================
        // Web Development
        "html", "htm", "xhtml", "css", "scss", "sass", "less", "js", "mjs", "cjs", "ts", "jsx", "tsx", "vue", "svelte", "php",
        // Programming Languages
        "py", "pyw", "cs", "csx", "cpp", "cxx", "cc", "c", "h", "hpp", "java", "class", "go", "rs", "rb", "swift", "kt", "kts",
        "dart", "lua", "r", "scala", "clj", "ex", "exs", "erl", "hs", "pl", "pm", "sh", "bash", "zsh", "bat", "cmd", "ps1", "psm1", "vbs",

        // ==========================================
        // 8. DATA, CONFIGURATIONS & DATABASES
        // ==========================================
        // Data Formats
        "json", "json5", "jsonl", "xml", "yaml", "yml", "ini", "env", "toml", "conf", "config", "properties",
        // Databases & Dumps
        "sql", "sqlite", "sqlite3", "db", "db3", "mdb", "accdb", "bak", "dump", "mdf", "ldf",

        // ==========================================
        // 9. ARCHIVES, COMPRESSION & DISK IMAGES
        // ==========================================
        "zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "tbz2", "xz", "txz", "z", "iso", "img", "vmdk", "vhd", "vhdx", "cab", "deb", "rpm",

        // ==========================================
        // 10. EXECUTABLES, INSTALLERS & PACKAGES
        // ==========================================
        "exe", "msi", "apk", "aab", "ipa", "dmg", "pkg", "appimage", "flatpak", "snap", "jar", "war", "ear", "dll", "so", "dylib",

        // ==========================================
        // 11. GIS, MAPPING & GEOSPATIAL
        // ==========================================
        "kml", "kmz", "gpx", "geojson", "shp", "shx", "dbf", "prj",

        // ==========================================
        // 12. DIGITAL PUBLISHING, FONTS & MISC
        // ==========================================
        // E-Books & Documents
        "epub", "mobi", "azw", "azw3", "djvu", "cbz", "cbr",
        // Fonts
        "ttf", "otf", "woff", "woff2", "eot", "fon"
    }.Select(ext => FileExtension.From(P(ext))).ToHashSet();

    /// <summary>The assembled Mostaql vocabulary consumed by the shared engines and thin parsers.</summary>
    public static ParseProfile Profile { get; } = new(
        KnownLabels: NL(
            "حالة المشروع",
            "تاريخ النشر",
            "نوع المشروع",
            "الميزانية",
            "يتجدد كل",
            "مدة التنفيذ",
            "المهارات",
            "تاريخ التسجيل",
            "معدل التوظيف",
            "المشاريع المفتوحة",
            "مشاريع قيد التنفيذ",
            "مشاريع منجزة",
            "التواصلات الجارية",
            "بدأ تنفيذه منذ",
            "تاريخ الصفقة",
            "موعد التسليم",
            "صاحب المشروع",
            "عدد العروض",
            "عدد المقترحات"),
        FieldProfiles: FieldProfilesTable,
        LabelToField: LabelToFieldMap,
        CompletedOnlyFields: [F("started_since"), F("deal_date"), F("delivery_date"), F("completed_projects_count")],
        // NOTE: «نوع المشروع»/«يتجدد كل» deliberately have NO FieldProfileEntry. Their values
        // («مبلغ ثابت» / «عقد متجدد» / «شهر» / «3 أشهر») are meta-row cell text resolved by the
        // structural + label-driven passes; adding scorer entries would (a) let inference latch
        // unrelated numbers onto legitimately-absent rows and (b) perturb every other field's
        // softmax share — inference lookup simply finds no profile and yields null.

        NumericFields: new HashSet<FieldKey>(
        [
            F("hire_rate"), F("budget"), F("duration"), F("open_projects_count"), F("in_progress_count"),
            F("completed_projects_count"), F("ongoing_conversations"), F("proposal_count"),
        ]),
        CompletedStatusText: P("مكتمل"),
        NotCalculatedMarkers: NL("لم يحسب بعد", "غير محدد", "N/A", "لا يوجد"),
        TitleSiteKeywords:
        [
            MostaqlSource.Instance.DisplayNameAr,
            MostaqlSource.Instance.DisplayNameLatin,
            N("Mostaqlk"), // the app's OWN display name also shows up in page titles — product identity, not a site fact
        ],
        TitleSuffixSeparators: NL(" - ", " | ", " – "),
        // Was the inline RequiresAuth sniff in StructuralExtractor.AttachmentFromLink; the
        // host-rooted attachments path is built from the descriptor so it follows the domain.
        AttachmentAuthUrlSubstrings: NL(
            "/register",
            "/login",
            "/download/",
            $"{MostaqlSource.Instance.Domain}/attachments/"),
        KnownFileExtensions: KnownFileExtensionsSet,
        OwnerLabel: P("صاحب المشروع"),
        ProposalCountSuffix: P(" عروض"),
        ProposalWords: NL("عرض", "عروض"),
        RelativeTimeWords: NL("منذ", "ساعة", "يوم", "لحظات"),
        // The detail card contractually renders «الميزانية», «حالة المشروع», and «مدة التنفيذ»
        // — the last only on one-off projects (recurring contracts show «يتجدد كل» instead;
        // DetailParser exempts Duration when that label is present).
        RequiredDetailFields: [F("budget"), F("project_status"), F("duration")]);
}
