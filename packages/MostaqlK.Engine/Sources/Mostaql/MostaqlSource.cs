using MostaqlK.Core.Formatting;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Sources;

namespace MostaqlK.Sources.Mostaql;

/// <summary>
/// Every Mostaql-specific fact the shared app is allowed to know: identity strings,
/// URLs, defaults, capabilities. Bodies that read these never branch on the source
/// name — they just use what the descriptor says.
/// </summary>
public sealed class MostaqlSource : ISourceDescriptor
{
    public static MostaqlSource Instance { get; } = new();

    public SourceId Id => SourceId.Mostaql;

    public string DisplayNameAr => "مستقل";
    public string DisplayNameLatin => "Mostaql";
    public string? TaglineAr => "أكبر سوق للمشروعات العربية";
    public string DescriptionAr => "مشروعات بالتحرير والمزايدة في التصميم والبرمجة والكتابة.";

    // The site's host, stated once for the whole module: every URL this class builds and every
    // parser absolutization goes through these two constants.
    private const string Host = "mostaql.com";
    private const string SiteRoot = "https://" + Host;

    public string Domain => Host;

    public string RailGlyph => "م";

    public string RailIconImageName => "icon_mostaql";
    public string ToastBannerImageName => "banner_mostaql";

    // Seeded to the exact colors the app renders today (DesignTokens/inline hexes);
    // the UI phase will swap in the real per-source brand palette.
    public BrandTokenSet Brands { get; } = new("#2386C8", "#1A6DA6", "#EFF6FB", "#ffffff", "#2563EB", "#60A5FA", "#5CA8DE", "#5CA8DE", "#245CA8DE", "#0b1c2a");

    public int DefaultRequestsPerMinute => 2;

    public string CurrencySuffix => "$";

    /// <summary>
    /// §4.1 measured this site printing <c>الميزانية $100.00 - $250.00</c> on real pages — marker first —
    /// while Nafezly prints <c>10 - 25 $</c>. The shared formatter takes the placement from here, so the
    /// dollars this site shows are labelled the way this site labels them, with no branch anywhere.
    /// </summary>
    public CurrencyPlacement CurrencyPlacement => CurrencyPlacement.Prefix;

    public string? OwnerFallbackMeta => null;

    public SourceCapabilities Capabilities { get; } = new(
        HasExecutorInfo: false,
        HasSupervisedFlag: false,
        NeedsSessionForFullEnrichment: true);

    // Analysis vocabulary and DOM selectors the shared Core/Parsing engines consume for this
    // source (byte-copied from the pre-A1 parser constants; see the data files for provenance).
    public ParseProfile Profile => MostaqlParseProfile.Profile;

    public SelectorMap Selectors => MostaqlSelectors.Selectors;

    /// <summary>
    /// v4 R2.4/D62: this site's reference profile is <see cref="MostaqlProfileCanon"/> — the field set
    /// the owner's own Mostaql extractor defines, and nothing else. The shared completeness engine reads
    /// it; this module is the only place these Arabic labels and slugs appear.
    /// </summary>
    public ProfileCanon? ProfileCanon => MostaqlProfileCanon.Build;

    /// <summary>
    /// v4 R2.8: the own-profile read is attempted at most ten minutes apart, on a poll tick. Ten
    /// minutes is the freshness the profile page implies («لقطة #14» with an age) at one request per
    /// ~180 poll cycles' worth of quota — a profile read is one page, so its share of the site's rate
    /// ceiling is negligible, and Mostaql's ceiling is still unproven (§3), which is exactly why the
    /// read rides the limiter instead of racing it.
    /// </summary>
    public int ProfileReadMinIntervalMinutes => 10;

    /// <summary>
    /// Seeds the CURRENT field order the desktop details/card UI assumes (title + description
    /// first, then the "بطاقة المشروع" meta rows in panel order, skills, attachments, and the
    /// owner card rows top-to-bottom). Schema-driven rendering consumes this in Phase B4;
    /// nothing rewired yet, so behavior is unchanged.
    /// </summary>
    // Every row carries its own Arabic label and its own way of reading the value (v4 D57): the
    // shared renderer walks this list and knows nothing about any of these fields, so mostaql
    // growing a new one changes this array and nothing else.
    public IReadOnlyList<FieldSpec> SchemaMap { get; } =
    [
        new("title", "summary", 0),
        new("description", "summary", 1),
        new("project_status", "project", 2, "حالة المشروع", d => FieldValueText.NonEmpty(d.ProjectStatus)),
        new("published_date", "project", 3, "تاريخ النشر", d => FieldValueText.NonEmpty(d.PublishTimeText)),
        new("project_type", "project", 4, "نوع المشروع", d => FieldValueText.NonEmpty(d.ProjectType)),
        new("budget", "project", 5, "الميزانية", d => FieldValueText.NonEmpty(d.Budget), IsMoney: true),
        new("renewal_period", "project", 6, "يتجدد كل", d => FieldValueText.NonEmpty(d.RenewalPeriod)),
        new("duration", "project", 7, "مدة التنفيذ", d => FieldValueText.Days(d.DeliveryDays)),
        new("proposal_count", "project", 8, "العروض المقدمة", d => FieldValueText.Proposals(d.ProposalCount)),
        new("skills", "skills", 9),
        new("attachments", "attachments", 10),
        new("owner_name", "owner", 11, "صاحب المشروع", d => FieldValueText.NonEmpty(d.Owner?.Name)),
        new("registration_date", "owner", 12, "تاريخ التسجيل", d => FieldValueText.NonEmpty(d.Owner?.RegisteredAt)),
        new("hire_rate", "owner", 13, "معدل التوظيف", d => FieldValueText.Percent(d.Owner?.HiringRatePercent)),
        new("open_projects_count", "owner", 14, "المشاريع المفتوحة", d => FieldValueText.Count(d.Owner?.OpenProjectsCount)),
        new("in_progress_count", "owner", 15, "قيد التنفيذ", d => FieldValueText.Count(d.Owner?.InProgressProjectsCount)),
        new("ongoing_conversations", "owner", 16, "التواصلات الجارية", d => FieldValueText.Count(d.Owner?.OngoingCommunicationsCount)),
    ];

    public string CookieSecretKey => "cookie_mostaql";

    // Name of the site's own session cookie (Laravel default wiring); lets Settings wrap a bare
    // pasted value into a valid header. Source fact, so it lives here, not in shared UI.
    public string? SessionCookieName => "mostaqlweb";

    // Pre-namespacing secret key (see ISourceDescriptor.LegacyCookieSecretKey): the row an older
    // build wrote. CookieStore rewrites it under CookieSecretKey on first load, then stops using it.
    public string LegacyCookieSecretKey => "mostaql_cookie";

    // Legacy DEBUG env aliases for the developer cookie workflow; the primary names are derived
    // generically from the source id (MOSTAQLK_COOKIE_MOSTAQL / _FILE).
    public string LegacyCookieEnvInlineVar => "MOSTAQL_COOKIE";

    public string LegacyCookieEnvFileVar => "MOSTAQL_COOKIE_FILE";

    public string SettingsContainerId => "mostaql";

    // mostaql.com sits behind a bot filter that answers a *header-less* request with HTTP 403
    // before any HTML is produced. A bare HttpClient sends no User-Agent at all, so every poll
    // cycle failed at the listing fetch - verified directly against the endpoint: no User-Agent
    // => 403 (118 bytes), a normal browser User-Agent => 200 (~165 KB). This UA impersonates a
    // Windows desktop Chrome to satisfy that filter; it describes what the SCRAPED SITE sees, not
    // the OS this app runs on, so it is intentionally identical on every target (Android included)
    // and does not need per-platform extraction.
    public string UserAgent =>
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36";

    public string AcceptHeader => "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";

    public string AcceptLanguageHeader => "ar,en-US;q=0.9,en;q=0.8";

    // Internal row ids stay equal to mostaql.com's own project/owner ids, so every
    // pre-v2 DB row, child-table reference and FTS rowid remains valid without rewriting.
    public long InternalIdBand => 0;

    // Site ids are ordinary auto-increment integers; the window stops where Nafezly's band starts.
    public long InternalIdCapacity => 1_000_000_000_000;

    public string BuildListingUrl(string? queryParams)
    {
        var url = SiteRoot + "/projects";
        if (!string.IsNullOrWhiteSpace(queryParams))
        {
            var normalized = queryParams.Trim();
            if (!normalized.StartsWith('?'))
            {
                normalized = "?" + normalized;
            }

            url += normalized;
        }

        return url;
    }

    public string BuildProjectUrl(long siteProjectId) => $"{SiteRoot}/project/{siteProjectId}";

    /// <summary>
    /// Scheme-rooted absolutization for hrefs the parsers found: absolute URLs pass through,
    /// root-relative paths get the host, bare paths get host + separator. Shared between the
    /// module's own static parsers (via <see cref="Instance"/>) and any consumer holding the
    /// descriptor, so every URL this site emits is built one way.
    /// </summary>
    public string BuildAbsoluteUrl(string pathOrUrl) =>
        pathOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? pathOrUrl
            : SiteRoot + (pathOrUrl.StartsWith('/') ? "" : "/") + pathOrUrl;

    public bool IsSameSiteUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.UserInfo.Length == 0
        && string.Equals(uri.Host, Host, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Mostaql's typed category vocabulary (the nine site slugs). The shared FilterModal renders it
    /// like nafezly's; the byte-identical legacy passthrough below still owns every string that is
    /// not this module's canonical typed shape (contract §8: mostaql's today-behavior IS the spec).
    /// </summary>
    public IReadOnlyList<FilterFacetSpec> FilterFacets => MostaqlQueryVocabulary.FacetSpecs;

    /// <summary>
    /// Canonical typed selections build the module's own grammar (<c>category=a,b&amp;sort=latest</c>);
    /// anything else — the legacy suffix forms the app actually stores today, unknown slugs,
    /// duplicates, a leading <c>?</c> — re-emits the echoed segments byte-identically, exactly as
    /// before (verified in ParserTests).
    /// </summary>
    public string BuildQueryFromFacets(IReadOnlyDictionary<string, IReadOnlyList<string>> selections) =>
        MostaqlQueryVocabulary.TryBuildTyped(selections, out var typed)
            ? typed
            : string.Join("&", selections.SelectMany(kv => kv.Value.Select(_ => kv.Key)));

    /// <summary>
    /// Parses the canonical typed shape into facet keys; every other stored string keeps the legacy
    /// echo parse — each '&amp;' segment becomes an opaque key — so Parse → Build survives byte-for-byte
    /// for free-text Settings values and old presets (see <see cref="BuildQueryFromFacets"/>).
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> ParseFacetSelection(string? queryParams) =>
        MostaqlQueryVocabulary.TryParseTyped(queryParams) ?? EchoParse(queryParams);

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> EchoParse(string? queryParams)
    {
        var segments = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var raw = queryParams?.Trim() ?? string.Empty;
        if (raw.Length == 0)
        {
            return segments;
        }

        // Split WITHOUT removing empties, so "a&&b" and "a=1&" echo back byte-identically too.
        foreach (var segment in raw.Split('&'))
        {
            segments[segment] = segments.TryGetValue(segment, out var seen)
                ? [.. seen, string.Empty]
                : [string.Empty];
        }

        return segments;
    }
}
