using MostaqlK.Core.Capabilities;
using MostaqlK.Core.FlowControl;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Terminology;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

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

    public NonEmptyString DisplayNameAr { get; } = NonEmptyString.From(PlainString.From("مستقل"));
    public NonEmptyString DisplayNameLatin { get; } = NonEmptyString.From(PlainString.From("Mostaql"));
    public NonEmptyString? TaglineAr { get; } = NonEmptyString.From(PlainString.From("أكبر سوق للمشروعات العربية"));
    public PlainString DescriptionAr { get; } = PlainString.From("مشروعات بالتحرير والمزايدة في التصميم والبرمجة والكتابة.");

    // The site's host, stated once for the whole module: every URL this class builds and every
    // parser absolutization goes through these two constants.
    private const string Host = "mostaql.com";
    private const string SiteRoot = "https://" + Host;

    public DomainName Domain { get; } = DomainName.From(PlainString.From(Host));

    public NonEmptyString RailGlyph { get; } = NonEmptyString.From(PlainString.From("م"));

    public NonEmptyString RailIconImageName { get; } = NonEmptyString.From(PlainString.From("icon_mostaql"));
    public NonEmptyString ToastBannerImageName { get; } = NonEmptyString.From(PlainString.From("banner_mostaql"));

    // Seeded to the exact colors the app renders today (DesignTokens/inline hexes);
    // the UI phase will swap in the real per-source brand palette.
    public BrandTokenSet Brands { get; } = new(
        HexColor.From(PlainString.From("#2386C8")),
        HexColor.From(PlainString.From("#1A6DA6")),
        HexColor.From(PlainString.From("#EFF6FB")),
        HexColor.From(PlainString.From("#ffffff")),
        HexColor.From(PlainString.From("#2563EB")),
        HexColor.From(PlainString.From("#60A5FA")),
        HexColor.From(PlainString.From("#5CA8DE")),
        HexColor.From(PlainString.From("#5CA8DE")),
        HexColor.From(PlainString.From("#245CA8DE")),
        HexColor.From(PlainString.From("#0b1c2a")));

    public RateLimitRpm DefaultRequestsPerMinute { get; } = RateLimitRpm.From(PlainInt.From(2));

    /// <summary>
    /// ADR-0021 source-tolerance ceiling: Mostaql tolerates a faster cadence than the
    /// Cloudflare/DataDome-fronted sources but still gets an explicit cap instead of the
    /// interface's <c>int.MaxValue</c> fallback — the bounds resolver intersects this with
    /// the surface envelope and plan layer.
    /// </summary>
    public RateLimitRpm MaxRequestsPerMinute { get; } = RateLimitRpm.From(PlainInt.From(60));

    /// <summary>
    /// ADR-0024 v2.1 per-source traffic-shaping profile for Mostaql.
    /// </summary>
    public SourceTrafficProfile TrafficProfile { get; } = new(
        defaultConcurrency: ConcurrencyPermitCount.From(PlainInt.From(2)),
        maxConcurrency: ConcurrencyPermitCount.From(PlainInt.From(4)),
        minWireSpacingAdminMs: SpacingMilliseconds.From(PlainInt.From(1500)),
        minWireSpacingClientMs: SpacingMilliseconds.From(PlainInt.From(1000)),
        burstAllowance: PositiveInt.From(PlainInt.From(2)),
        discoveryReserveRpm: NonNegativeInt.From(PlainInt.From(1)),
        minWorkRpmFloor: NonNegativeDouble.From(PlainDouble.From(0.5)),
        initialWeight: TributaryWeight.From(PlainInt.From(3)),
        retryBudgetPercent: NonNegativeInt.From(PlainInt.From(10)));

    public NonEmptyString CurrencySuffix { get; } = NonEmptyString.From(PlainString.From("$"));

    /// <summary>Mostaql prices projects in USD.</summary>
    public CurrencyIso Currency => CurrencyIso.Usd;

    /// <summary>Mostaql prices projects in USD.</summary>
    public UppercaseString CurrencyIsoCode => Currency.Primitive;

    /// <summary>
    /// §4.1 measured this site printing <c>الميزانية $100.00 - $250.00</c> on real pages — marker first —
    /// while Nafezly prints <c>10 - 25 $</c>. The shared formatter takes the placement from here, so the
    /// dollars this site shows are labelled the way this site labels them, with no branch anywhere.
    /// </summary>
    public CurrencyPlacement CurrencyPlacement => CurrencyPlacement.Prefix;

    public NonEmptyString? OwnerFallbackMeta => null;

    public SourceCapabilities Capabilities { get; } = new(
        HasExecutorInfo: PlainBool.False,
        HasSupervisedFlag: PlainBool.False,
        NeedsSessionForFullEnrichment: PlainBool.True);

    /// <summary>Managed-HTTP baseline — Mostaql's bot filter is satisfied by the session cookie + browser UA.</summary>
    public TransportRequirement Transport => TransportRequirement.Requests;

    /// <summary>
    /// Declarative capability manifest for Mostaql across feature, micro, and schema-column levels.
    /// </summary>
    public SourceCapabilityManifest CapabilityManifest { get; } = new(
    [
        CapabilityCatalog.ForSource(CapabilityCatalog.MarketPulse, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.AwardOutcomes, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.BidVelocity, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.Economics, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.Skills, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.Clients, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.BidderProfiles,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Mostaql public project pages do not expose individual bidder lists")),
            NonEmptyString.From(PlainString.From("Use aggregate proposal counts and bid velocity, or browse the freelancer directory separately."))),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.BidderPriceAndDuration,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Mostaql does not expose other bidders' bid amounts or delivery durations")),
            NonEmptyString.From(PlainString.From("Inspect only your own committed bids under /dashboard/bids."))),
        CapabilityCatalog.ForSource(CapabilityCatalog.Timing, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.ContentBriefs, CapabilityAvailability.Public),
        // Attachment download links sit behind the authenticated session
        // (NeedsSessionForFullEnrichment); declaring Public here contradicted the session gate.
        CapabilityCatalog.ForSource(
            CapabilityCatalog.Attachments,
            CapabilityAvailability.AuthenticatedOnly,
            NonEmptyString.From(PlainString.From("Mostaql attachment links require an authenticated session")),
            NonEmptyString.From(PlainString.From("Sign in with a Mostaql session cookie to fetch brief attachments."))),
        CapabilityCatalog.ForSource(CapabilityCatalog.SniperScoring, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.CatalogProjects, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.CatalogServices,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Mostaql lists freelance projects only")),
            NonEmptyString.From(PlainString.From("Include Nafezly in scope to compare packaged services alongside projects."))),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.ColumnExecutorName,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Mostaql does not publish the awarded freelancer name on project pages")),
            NonEmptyString.From(PlainString.From("Track project status transitions and closure timing instead."))),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.ColumnProjectType,
            CapabilityAvailability.Exclusive,
            NonEmptyString.From(PlainString.From("Mostaql distinguishes fixed-price projects from recurring contracts."))),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.ColumnRenewalPeriod,
            CapabilityAvailability.Exclusive,
            NonEmptyString.From(PlainString.From("Mostaql reports renewal cadence on recurring-contract projects."))),
        CapabilityCatalog.ForSource(CapabilityCatalog.ColumnOwnerHireRate, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.ColumnOwnerCountry,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Mostaql project pages do not display client country")),
            NonEmptyString.From(PlainString.From("Use owner hiring rate and activity counters for client evaluation."))),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.LifecycleAutoClose21d,
            CapabilityAvailability.Exclusive,
            NonEmptyString.From(PlainString.From("Mostaql enforces a 21-day automatic closure lifecycle."))),
    ]);

    /// <summary>Platform-native terminology overrides when Mostaql is active alone.</summary>
    public SourceLexicon Lexicon { get; } = new(
        new Dictionary<SemanticTerm, TermForm>
        {
            [SemanticTerm.Performer] = new(PlainString.From("مستقل"), PlainString.From("مستقلون"), PlainString.From("Freelancer"), PlainString.From("Freelancers")),
            [SemanticTerm.WorkItem] = new(PlainString.From("مشروع"), PlainString.From("مشاريع"), PlainString.From("Project"), PlainString.From("Projects")),
            [SemanticTerm.ServiceItem] = new(PlainString.From("خدمة"), PlainString.From("خدمات"), PlainString.From("Service"), PlainString.From("Services")),
            [SemanticTerm.Offer] = new(PlainString.From("عرض"), PlainString.From("عروض"), PlainString.From("Bid"), PlainString.From("Bids")),
            [SemanticTerm.Client] = new(PlainString.From("صاحب مشروع"), PlainString.From("أصحاب مشاريع"), PlainString.From("Project Owner"), PlainString.From("Project Owners")),
            [SemanticTerm.Budget] = new(PlainString.From("الميزانية"), PlainString.From("الميزانيات"), PlainString.From("Budget"), PlainString.From("Budgets")),
            [SemanticTerm.Duration] = new(PlainString.From("مدة التنفيذ"), PlainString.From("مدد التنفيذ"), PlainString.From("Delivery Duration"), PlainString.From("Delivery Durations")),
            [SemanticTerm.AwardedStatus] = new(PlainString.From("تم التوظيف"), PlainString.From("تم التوظيف"), PlainString.From("Hired"), PlainString.From("Hired")),
        });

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
    public NonNegativeInt ProfileReadMinIntervalMinutes { get; } = NonNegativeInt.From(PlainInt.From(10));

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
        FieldCatalog.Standard(FieldKey.Title, NonNegativeInt.From(PlainInt.From(0))),
        FieldCatalog.Standard(FieldKey.Description, NonNegativeInt.From(PlainInt.From(1))),
        FieldCatalog.Standard(FieldKey.ProjectStatus, NonNegativeInt.From(PlainInt.From(2))),
        FieldCatalog.Standard(FieldKey.PublishedDate, NonNegativeInt.From(PlainInt.From(3))),
        FieldCatalog.Standard(FieldKey.ProjectType, NonNegativeInt.From(PlainInt.From(4))),
        FieldCatalog.Standard(FieldKey.Budget, NonNegativeInt.From(PlainInt.From(5))),
        FieldCatalog.Standard(FieldKey.RenewalPeriod, NonNegativeInt.From(PlainInt.From(6))),
        FieldCatalog.Standard(FieldKey.Duration, NonNegativeInt.From(PlainInt.From(7))),
        FieldCatalog.Standard(FieldKey.ProposalCount, NonNegativeInt.From(PlainInt.From(8))),
        FieldCatalog.Standard(FieldKey.Skills, NonNegativeInt.From(PlainInt.From(9))),
        FieldCatalog.Standard(FieldKey.Attachments, NonNegativeInt.From(PlainInt.From(10))),
        FieldCatalog.Standard(FieldKey.OwnerName, NonNegativeInt.From(PlainInt.From(11))),
        FieldCatalog.Standard(FieldKey.RegistrationDate, NonNegativeInt.From(PlainInt.From(12))),
        FieldCatalog.Standard(FieldKey.HireRate, NonNegativeInt.From(PlainInt.From(13))),
        FieldCatalog.Standard(FieldKey.OpenProjectsCount, NonNegativeInt.From(PlainInt.From(14))),
        FieldCatalog.Standard(FieldKey.InProgressCount, NonNegativeInt.From(PlainInt.From(15))),
        FieldCatalog.Standard(FieldKey.OngoingConversations, NonNegativeInt.From(PlainInt.From(16))),
    ];

    public SecretKey CookieSecretKey { get; } = SecretKey.From(PlainString.From("cookie_mostaql"));

    // Name of the site's own session cookie (Laravel default wiring); lets Settings wrap a bare
    // pasted value into a valid header. Source fact, so it lives here, not in shared UI.
    public CookieName? SessionCookieName { get; } = CookieName.From(PlainString.From("mostaqlweb"));

    // Pre-namespacing secret key (see ISourceDescriptor.LegacyCookieSecretKey): the row an older
    // build wrote. CookieStore rewrites it under CookieSecretKey on first load, then stops using it.
    public SecretKey? LegacyCookieSecretKey { get; } = SecretKey.From(PlainString.From("mostaql_cookie"));

    // Legacy DEBUG env aliases for the developer cookie workflow; the primary names are derived
    // generically from the source id (MOSTAQLK_COOKIE_MOSTAQL / _FILE).
    public NonEmptyString LegacyCookieEnvInlineVar { get; } = NonEmptyString.From(PlainString.From("MOSTAQL_COOKIE"));

    public NonEmptyString LegacyCookieEnvFileVar { get; } = NonEmptyString.From(PlainString.From("MOSTAQL_COOKIE_FILE"));

    public NonEmptyString SettingsContainerId { get; } = NonEmptyString.From(PlainString.From("mostaql"));

    // mostaql.com sits behind a bot filter that answers a *header-less* request with HTTP 403
    // before any HTML is produced. A bare HttpClient sends no User-Agent at all, so every poll
    // cycle failed at the listing fetch - verified directly against the endpoint: no User-Agent
    // => 403 (118 bytes), a normal browser User-Agent => 200 (~165 KB). This UA impersonates a
    // Windows desktop Chrome to satisfy that filter; it describes what the SCRAPED SITE sees, not
    // the OS this app runs on, so it is intentionally identical on every target (Android included)
    // and does not need per-platform extraction.
    public NonEmptyString UserAgent { get; } = NonEmptyString.From(PlainString.From(
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"));

    public NonEmptyString AcceptHeader { get; } = NonEmptyString.From(PlainString.From(
        "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8"));

    public NonEmptyString AcceptLanguageHeader { get; } = NonEmptyString.From(PlainString.From("ar,en-US;q=0.9,en;q=0.8"));

    // Internal row ids stay equal to mostaql.com's own project/owner ids, so every
    // pre-v2 DB row, child-table reference and FTS rowid remains valid without rewriting.
    public NonNegativeLong InternalIdBand { get; } = NonNegativeLong.From(PlainLong.From(0));

    // Site ids are ordinary auto-increment integers; the window stops where Nafezly's band starts.
    public PositiveLong InternalIdCapacity { get; } = PositiveLong.From(PlainLong.From(1_000_000_000_000));

    public HttpUrl BuildListingUrl(QueryString? queryParams)
    {
        var url = SiteRoot + "/projects";
        if (queryParams is { } qp && !qp.Primitive.IsNullOrWhiteSpace)
        {
            var normalized = qp.Primitive.Value.Trim();
            if (!normalized.StartsWith('?'))
            {
                normalized = "?" + normalized;
            }

            url += normalized;
        }

        return HttpUrl.From(PlainString.From(url));
    }

    public ProjectUrl BuildProjectUrl(SiteProjectId siteProjectId) =>
        ProjectUrl.From(PlainString.From($"{SiteRoot}/project/{siteProjectId.Primitive.Value}"));

    /// <summary>
    /// The canonical project address <c>{host}/project/{id}-{slug}</c> — the only shape the
    /// site itself emits and the only shape allowed into storage. The slug is derived from
    /// the project title through <see cref="SlugGenerator"/>; a title with no slug-able
    /// content falls back to a constant segment so the URL stays canonical.
    /// </summary>
    public CanonicalProjectUrl BuildCanonicalProjectUrl(SiteProjectId siteProjectId, ProjectTitle title)
    {
        var slug = SlugGenerator.TryFromTitle(title, out var generated)
            ? generated
            : UrlSlug.From(PlainString.From("project"));
        return CanonicalProjectUrl.FromParts(PlainString.From(SiteRoot), siteProjectId, slug);
    }

    /// <summary>
    /// Scheme-rooted absolutization for hrefs the parsers found: absolute URLs pass through,
    /// root-relative paths get the host, bare paths get host + separator. Shared between the
    /// module's own static parsers (via <see cref="Instance"/>) and any consumer holding the
    /// descriptor, so every URL this site emits is built one way.
    /// </summary>
    public HttpUrl BuildAbsoluteUrl(PlainString pathOrUrl)
    {
        var raw = pathOrUrl.Value;
        var resolved = raw.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? raw
            : SiteRoot + (raw.StartsWith('/') ? "" : "/") + raw;
        return HttpUrl.From(PlainString.From(resolved));
    }

    public PlainBool IsSameSiteUrl(HttpUrl url) =>
        PlainBool.From(
            Uri.TryCreate(url.Primitive.Value, UriKind.Absolute, out var uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal) || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal))
            && uri.UserInfo.Length == 0
            && string.Equals(uri.Host, Host, StringComparison.OrdinalIgnoreCase));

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
    public QueryString BuildQueryFromFacets(IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> selections)
    {
        if (MostaqlQueryVocabulary.TryBuildTyped(selections, out var typed))
        {
            return typed;
        }

        var built = string.Join("&", selections.SelectMany(kv => kv.Value.Select(_ => kv.Key.AsPlain().Value)));
        return QueryString.From(PlainString.From(built));
    }

    /// <summary>
    /// Parses the canonical typed shape into facet keys; every other stored string keeps the legacy
    /// echo parse — each '&amp;' segment becomes an opaque key — so Parse → Build survives byte-for-byte
    /// for free-text Settings values and old presets (see <see cref="BuildQueryFromFacets"/>).
    /// </summary>
    public IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> ParseFacetSelection(QueryString? queryParams) =>
        MostaqlQueryVocabulary.TryParseTyped(queryParams) ?? EchoParse(queryParams);

    private static IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> EchoParse(QueryString? queryParams)
    {
        var segments = new Dictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>>();
        var raw = queryParams?.Primitive.Value.Trim() ?? string.Empty;
        if (raw.Length == 0)
        {
            return segments;
        }

        // Split WITHOUT removing empties, so "a&&b" and "a=1&" echo back byte-identically too.
        foreach (var segment in raw.Split('&'))
        {
            var key = FilterFacetKey.TryFrom(PlainString.From(segment), out var parsedKey)
                ? parsedKey
                : default;
            segments[key] = segments.TryGetValue(key, out var seen)
                ? [.. seen, default]
                : [default];
        }

        return segments;
    }
}
