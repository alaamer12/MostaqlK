using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Environment;
using MostaqlK.Core.FlowControl;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Terminology;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Sources.Elharefa;

/// <summary>
/// Every Elharefa-specific fact the shared app is allowed to know. Elharefa is an
/// Angular SPA whose public data lives behind a JSON API
/// (<c>api.elharefa.com</c>) — live-probe verified (ADR-0022) and re-confirmed
/// 2026-12-27: paginated listing <c>GET /jobs?Index={i}&amp;Size={n}</c> returns
/// complete job payloads per item, single-job detail via
/// <c>GET /jobs/find-by-permalink/{slug}</c>. The client profile endpoint is
/// auth-gated (401), so owner display names remain honestly empty with
/// <c>ClientIdentityState.AuthGated</c> (ADR-0023) — nothing is fabricated.
/// </summary>
public sealed class ElharefaSource : ISourceDescriptor
{
    public static ElharefaSource Instance { get; } = new();

    /// <summary>Plugin key for Elharefa's optional Playwright <see cref="TransportTier.Custom"/> contribution.</summary>
    public static readonly TransportPluginKey BrowserFallbackPluginKey =
        TransportPluginKey.From(PlainString.From("elharefa.playwright"));

    public SourceId Id => SourceId.From(PlainString.From("elharefa"));

    public NonEmptyString DisplayNameAr { get; } = NonEmptyString.From(PlainString.From("الحرفة"));
    public NonEmptyString DisplayNameLatin { get; } = NonEmptyString.From(PlainString.From("Elharefa"));
    public NonEmptyString? TaglineAr { get; } = NonEmptyString.From(PlainString.From("منصة العمل الحر والحرفيين"));
    public PlainString DescriptionAr { get; } = PlainString.From("وظائف ومشاريع حرة من عملاء حول مصر.");

    private const string Host = "www.elharefa.com";
    private const string SiteRoot = "https://" + Host;
    internal const string ApiRoot = "https://api.elharefa.com";
    internal const string JobsApiPath = "/jobs";
    internal const string FindByPermalinkTemplate = "/jobs/find-by-permalink/{0}";

    private HttpUrl? _apiBase;

    /// <summary>
    /// Effective JSON-API base: the canonical <see cref="ApiRoot"/> unless the
    /// operator overrides it via <c>MOSTAQLK_ELHAREFA_API_BASE_URL</c> (Environment
    /// SSOT — emulator/proxy seam). Invalid overrides fall back to the canonical
    /// root rather than producing a broken fetch target.
    /// </summary>
    public HttpUrl ApiBase => _apiBase ??= ResolveApiBase();

    private static HttpUrl ResolveApiBase()
    {
        var raw = ProcessEnvironment.GetOrDefault(
            EnvironmentVariableNames.SharedElharefaApiBaseUrl, ApiRoot).Trim().TrimEnd('/');
        return Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal))
            && HttpUrl.TryFrom(PlainString.From(raw), out var url)
                ? url
                : HttpUrl.From(PlainString.From(ApiRoot));
    }

    public DomainName Domain { get; } = DomainName.From(PlainString.From(Host));

    public NonEmptyString RailGlyph { get; } = NonEmptyString.From(PlainString.From("ح"));

    public NonEmptyString RailIconImageName { get; } = NonEmptyString.From(PlainString.From("icon_elharefa"));
    public NonEmptyString ToastBannerImageName { get; } = NonEmptyString.From(PlainString.From("banner_elharefa"));

    // Elharefa brand ramp — warm craft-market orange family.
    public BrandTokenSet Brands { get; } = new(
        HexColor.From(PlainString.From("#e8590c")),
        HexColor.From(PlainString.From("#c2410c")),
        HexColor.From(PlainString.From("#fff4e6")),
        HexColor.From(PlainString.From("#ffffff")),
        HexColor.From(PlainString.From("#c2410c")),
        HexColor.From(PlainString.From("#ffa94d")),
        HexColor.From(PlainString.From("#ffa94d")),
        HexColor.From(PlainString.From("#ffa94d")),
        HexColor.From(PlainString.From("#3d1f0d")),
        HexColor.From(PlainString.From("#ffffff")));

    // The JSON API is public and unpaced probes showed no bot wall; keep a polite floor.
    public PollIntervalSeconds MinSafePollIntervalSeconds { get; } = PollIntervalSeconds.From(PlainInt.From(30));

    public RateLimitRpm DefaultRequestsPerMinute { get; } = RateLimitRpm.From(PlainInt.From(20));
    public RateLimitRpm MaxRequestsPerMinute { get; } = RateLimitRpm.From(PlainInt.From(30));

    /// <summary>
    /// ADR-0024 v2.1 per-source traffic-shaping profile for Elharefa.
    /// </summary>
    public SourceTrafficProfile TrafficProfile { get; } = new(
        defaultConcurrency: ConcurrencyPermitCount.From(PlainInt.From(3)),
        maxConcurrency: ConcurrencyPermitCount.From(PlainInt.From(6)),
        minWireSpacingAdminMs: SpacingMilliseconds.From(PlainInt.From(500)),
        minWireSpacingClientMs: SpacingMilliseconds.From(PlainInt.From(500)),
        burstAllowance: PositiveInt.From(PlainInt.From(4)),
        discoveryReserveRpm: NonNegativeInt.From(PlainInt.From(1)),
        minWorkRpmFloor: NonNegativeDouble.From(PlainDouble.From(2.0)),
        initialWeight: TributaryWeight.From(PlainInt.From(5)),
        retryBudgetPercent: NonNegativeInt.From(PlainInt.From(15)));

    // Elharefa prices in EGP; the API's numeric currency code is preserved verbatim
    // as an attribute so a code-map change can never silently mislabel amounts.
    public NonEmptyString CurrencySuffix { get; } = NonEmptyString.From(PlainString.From("ج.م"));

    public CurrencyIso Currency => CurrencyIso.Egp;

    public UppercaseString CurrencyIsoCode => Currency.Primitive;

    public NonEmptyString? OwnerFallbackMeta => null;

    public SourceCapabilities Capabilities { get; } = new(
        HasExecutorInfo: PlainBool.False,
        HasSupervisedFlag: PlainBool.False,
        NeedsSessionForFullEnrichment: PlainBool.False,
        HasBidderRows: PlainBool.False);

    /// <summary>
    /// Plain managed-HTTP transport: the public JSON API showed no bot wall in live
    /// probes. The ladder still owns escalation if block signals ever appear.
    /// </summary>
    public TransportRequirement Transport { get; } = TransportRequirement.Requests;

    public SourceCapabilityManifest CapabilityManifest { get; } = new(
    [
        CapabilityCatalog.ForSource(CapabilityCatalog.MarketPulse, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.AwardOutcomes, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.BidVelocity, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.Economics, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.Skills, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.Clients,
            CapabilityAvailability.Partial,
            NonEmptyString.From(PlainString.From("Client profiles are auth-gated; only rating/review counters embedded in job payloads are public."))),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.BidderProfiles,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Elharefa never exposes competing proposal identities on public job payloads")),
            NonEmptyString.From(PlainString.From("Only the proposal count is public."))),
        CapabilityCatalog.ForSource(CapabilityCatalog.Timing, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.ContentBriefs, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.Attachments,
            CapabilityAvailability.Public,
            NonEmptyString.From(PlainString.From("Job payloads carry an attachments array (metadata only)."))),
        CapabilityCatalog.ForSource(CapabilityCatalog.SniperScoring, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.CatalogProjects, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.ColumnExecutorName,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Elharefa exposes no executor identity on public payloads."))),
        CapabilityCatalog.ForSource(CapabilityCatalog.ColumnProjectType, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.ColumnRenewalPeriod,
            CapabilityAvailability.Partial,
            NonEmptyString.From(PlainString.From("Populated for monthly engagements (jobType=3) only; one-time projects carry no renewal period."))),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.ColumnOwnerHireRate,
            CapabilityAvailability.AuthenticatedOnly,
            NonEmptyString.From(PlainString.From("Client profiles are auth-gated (401); hire rate is not exposed on public job payloads."))),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.ColumnOwnerCountry,
            CapabilityAvailability.AuthenticatedOnly,
            NonEmptyString.From(PlainString.From("Client profiles are auth-gated (401); client country is not exposed on public job payloads."))),
    ]);

    /// <summary>Platform-native terminology overrides when Elharefa is active alone.</summary>
    public SourceLexicon Lexicon { get; } = new(
        new Dictionary<SemanticTerm, TermForm>
        {
            [SemanticTerm.Performer] = new(PlainString.From("مستقل"), PlainString.From("مستقلون"), PlainString.From("Freelancer"), PlainString.From("Freelancers")),
            [SemanticTerm.WorkItem] = new(PlainString.From("وظيفة"), PlainString.From("وظائف"), PlainString.From("Job"), PlainString.From("Jobs")),
            [SemanticTerm.ServiceItem] = new(PlainString.From("خدمة"), PlainString.From("خدمات"), PlainString.From("Service"), PlainString.From("Services")),
            [SemanticTerm.Offer] = new(PlainString.From("عرض"), PlainString.From("عروض"), PlainString.From("Proposal"), PlainString.From("Proposals")),
            [SemanticTerm.Client] = new(PlainString.From("عميل"), PlainString.From("عملاء"), PlainString.From("Client"), PlainString.From("Clients")),
            [SemanticTerm.Budget] = new(PlainString.From("الميزانية"), PlainString.From("الميزانيات"), PlainString.From("Budget"), PlainString.From("Budgets")),
            [SemanticTerm.Duration] = new(PlainString.From("المدة"), PlainString.From("المدد"), PlainString.From("Duration"), PlainString.From("Durations")),
            [SemanticTerm.AwardedStatus] = new(PlainString.From("نجاح"), PlainString.From("نجاح"), PlainString.From("Awarded"), PlainString.From("Awarded")),
        });

    // JSON-API source: no HTML parse profile or DOM selectors exist. The Empty
    // sentinels are the documented non-parsing-consumer values — parsers consume
    // typed JSON DTOs instead.
    public ParseProfile Profile => ParseProfile.Empty;

    public SelectorMap Selectors => SelectorMap.Empty;

    public ProfileCanon? ProfileCanon => null;

    public IReadOnlyList<FieldSpec> SchemaMap { get; } =
    [
        FieldCatalog.Standard(FieldKey.Title, NonNegativeInt.From(PlainInt.From(0))),
        FieldCatalog.Standard(FieldKey.Description, NonNegativeInt.From(PlainInt.From(1))),
        FieldCatalog.Standard(FieldKey.ProjectStatus, NonNegativeInt.From(PlainInt.From(2))),
        FieldCatalog.Standard(FieldKey.PublishedDate, NonNegativeInt.From(PlainInt.From(3))),
        FieldCatalog.Standard(FieldKey.Budget, NonNegativeInt.From(PlainInt.From(4))),
        FieldCatalog.Standard(FieldKey.ProposalCount, NonNegativeInt.From(PlainInt.From(5))),
        FieldCatalog.Standard(FieldKey.Skills, NonNegativeInt.From(PlainInt.From(6))),
    ];

    public SecretKey CookieSecretKey { get; } = SecretKey.From(PlainString.From("cookie_elharefa"));

    // The public JSON API needs no session cookie; the key exists only to satisfy
    // the per-source settings container contract.
    public CookieName? SessionCookieName { get; } = null;

    public SecretKey? LegacyCookieSecretKey => null;

    public NonEmptyString LegacyCookieEnvInlineVar { get; } = NonEmptyString.From(PlainString.From(
        EnvironmentVariableNames.SharedCookieInline + "ELHAREFA"));

    public NonEmptyString LegacyCookieEnvFileVar { get; } = NonEmptyString.From(PlainString.From(
        EnvironmentVariableNames.SharedCookieInline + "ELHAREFA" + EnvironmentVariableNames.SharedCookieFileSuffix));

    public NonEmptyString SettingsContainerId { get; } = NonEmptyString.From(PlainString.From("elharefa"));

    public NonEmptyString UserAgent { get; } = NonEmptyString.From(PlainString.From(
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"));

    public NonEmptyString AcceptHeader { get; } = NonEmptyString.From(PlainString.From(
        "application/json, text/plain, */*"));

    public NonEmptyString AcceptLanguageHeader { get; } = NonEmptyString.From(PlainString.From("ar,en;q=0.9"));

    // Band above upwork's window (1e15 + 2^48 ≈ 1.28e15) — no site id can collide.
    public NonNegativeLong InternalIdBand { get; } = NonNegativeLong.From(PlainLong.From(2_000_000_000_000_000));

    public PositiveLong InternalIdCapacity { get; } = PositiveLong.From(PlainLong.From(OwnerIdSpace));

    internal const long OwnerIdSpace = 1L << 48;

    /// <summary>
    /// Canonical project path grammar: Elharefa job pages are
    /// <c>/{lang}/jobs/o/{slug}</c> where slug ends in the job's 10-hex prefix.
    /// </summary>
    public CanonicalProjectUrlPattern CanonicalProjectUrlPattern { get; } =
        CanonicalProjectUrlPattern.From(PlainString.From(@"^/(ar|en)/jobs/o/(?<slug>[^/?#]+?)/?$"));

    /// <summary>
    /// Paginated jobs-listing API URL — every item carries the complete job
    /// payload, so discovery needs no per-job detail calls. <paramref name="index"/>
    /// is the zero-based page offset and <paramref name="size"/> the page size.
    /// </summary>
    public HttpUrl BuildApiListUrl(NonNegativeInt index, PositiveInt size) =>
        HttpUrl.From(PlainString.From(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{ApiBase.Primitive.Value}{JobsApiPath}?Index={index.Value}&Size={size.Value}")));

    /// <summary>
    /// Public site listing URL kept for callers that need the human-facing jobs
    /// index (the SPA shell itself carries no data — never parse its HTML).
    /// </summary>
    public HttpUrl BuildListingUrl(QueryString? queryParams)
    {
        var url = SiteRoot + "/en/jobs";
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

    /// <summary>
    /// Canonical stored URL rebuilt from the site-local id alone — the id's
    /// 10-hex prefix IS the permalink suffix the site itself appends to slugs.
    /// </summary>
    public ProjectUrl BuildProjectUrl(SiteProjectId siteProjectId) =>
        ProjectUrl.From(PlainString.From($"{SiteRoot}/ar/jobs/o/job-{PermalinkSuffixFromSiteProjectId(siteProjectId)}"));

    /// <summary>
    /// Builds the stored project URL preserving a valid upstream <paramref name="permaLink"/>
    /// instead of overwriting it with the synthetic <c>job-{hex}</c> fallback.
    /// </summary>
    public ProjectUrl BuildProjectUrl(SiteProjectId siteProjectId, PlainString? permaLink)
    {
        var raw = permaLink?.Value.Trim();
        if (!string.IsNullOrEmpty(raw))
        {
            var candidate = raw.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? raw
                : $"{SiteRoot}/ar/jobs/o/{Uri.EscapeDataString(raw.Trim('/'))}";
            if (CanonicalProjectUrl.TryFrom(PlainString.From(candidate), CanonicalProjectUrlPattern, out var canonical)
                && HttpUrl.TryFrom(canonical.Primitive.AsPlain(), out var httpUrl)
                && IsSameSiteUrl(httpUrl).Value)
            {
                return ProjectUrl.From(canonical.Primitive.AsPlain());
            }
        }

        return BuildProjectUrl(siteProjectId);
    }

    /// <summary>
    /// API detail URL for a permalink segment — always URI-escaped because
    /// permaLinks routinely contain spaces and Arabic text.
    /// </summary>
    public HttpUrl BuildApiDetailUrl(PlainString slug) =>
        HttpUrl.From(PlainString.From(
            ApiBase.Primitive.Value + string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                FindByPermalinkTemplate,
                Uri.EscapeDataString(slug.Value))));

    /// <summary>Site-local numeric id: the job id's first 10 hex chars as a long (40-bit).</summary>
    public static bool TrySiteProjectIdFromJobId(PlainString jobId, out SiteProjectId id)
    {
        id = default;
        if (jobId.Length < 10)
        {
            return false;
        }

        var prefix = jobId.Value[..10];
        if (!ulong.TryParse(prefix, System.Globalization.NumberStyles.HexNumber, null, out var value) || value == 0)
        {
            return false;
        }

        return SiteProjectId.TryFrom(PlainLong.From((long)value), out id);
    }

    /// <summary>Inverse of <see cref="TrySiteProjectIdFromJobId"/> — the API permalink suffix.</summary>
    public static PlainString PermalinkSuffixFromSiteProjectId(SiteProjectId id) =>
        PlainString.From(id.Primitive.Value.ToString("x10"));

    /// <summary>Site-local owner id: same 10-hex-prefix encoding applied to ownerId.</summary>
    public static bool TryOwnerIdFromOwnerKey(PlainString ownerKey, out OwnerId id)
    {
        id = default;
        if (ownerKey.Length < 10
            || !ulong.TryParse(ownerKey.Value[..10], System.Globalization.NumberStyles.HexNumber, null, out var value)
            || value == 0)
        {
            return false;
        }

        return OwnerId.TryFrom(PlainLong.From((long)value), out id);
    }

    public CanonicalProjectUrl BuildCanonicalProjectUrl(SiteProjectId siteProjectId, ProjectTitle title) =>
        CanonicalProjectUrl.From(
            PlainString.From($"{SiteRoot}/ar/jobs/o/{PermalinkSuffixFromSiteProjectId(siteProjectId)}"),
            CanonicalProjectUrlPattern);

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
            && (string.Equals(uri.Host, Host, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Host, "api.elharefa.com", StringComparison.OrdinalIgnoreCase)));

    public IReadOnlyList<DomainName> AttachmentContentHosts { get; } = [];

    public IReadOnlyList<FilterFacetSpec> FilterFacets => [];

    public QueryString BuildQueryFromFacets(IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> selections) =>
        QueryString.From(PlainString.From(string.Empty));

    public IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> ParseFacetSelection(QueryString? queryParams) =>
        new Dictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>>();
}
