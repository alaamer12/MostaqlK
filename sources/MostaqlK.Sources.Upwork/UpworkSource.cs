using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Environment;
using MostaqlK.Core.FlowControl;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Terminology;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Sources.Upwork;

/// <summary>
/// Every Upwork-specific fact the shared app is allowed to know: identity strings, URLs,
/// defaults, capabilities, and the parse vocabulary the shared <c>Core/Parsing</c> engines
/// consume for this source. Bodies that read these never branch on the source name — they
/// just use what the descriptor says (backend-ui-contract §1). This mirrors
/// <see cref="Nafezly.NafezlySource"/> exactly: thin data + URL construction, zero logic.
/// </summary>
/// <remarks>
/// Authored as the OCP proof source for <c>rel.sources.upwork.enabled</c> (Desktop-Canary
/// walkthrough, docs/feature-flags/rel.sources.upwork.enabled). There is no live capture
/// manifest for Upwork yet, so every selector/vocabulary value below is best-effort from the
/// site's public DOM conventions and marked as such — the module mounts and parses, but its
/// parser fidelity is unverified against real pages until a capture lands.
/// </remarks>
public sealed class UpworkSource : ISourceDescriptor
{
    public static UpworkSource Instance { get; } = new();

    public SourceId Id => SourceId.From(PlainString.From("upwork"));

    public NonEmptyString DisplayNameAr { get; } = NonEmptyString.From(PlainString.From("أب وورك"));
    public NonEmptyString DisplayNameLatin { get; } = NonEmptyString.From(PlainString.From("Upwork"));
    public NonEmptyString? TaglineAr { get; } = NonEmptyString.From(PlainString.From("منصة العمل الحر الأولى"));
    public PlainString DescriptionAr { get; } = PlainString.From("وظائف ومشاريع ومهام حرة من عملاء حول العالم.");

    private const string Host = "www.upwork.com";
    private const string SiteRoot = "https://" + Host;

    public DomainName Domain { get; } = DomainName.From(PlainString.From(Host));

    public NonEmptyString RailGlyph { get; } = NonEmptyString.From(PlainString.From("U"));

    public NonEmptyString RailIconImageName { get; } = NonEmptyString.From(PlainString.From("icon_upwork"));
    public NonEmptyString ToastBannerImageName { get; } = NonEmptyString.From(PlainString.From("banner_upwork"));

    // Upwork brand green (#14a800) family, light + dark counterparts in the same shape as the
    // existing pair-sets (contract §3). Values are the site's own public palette.
    public BrandTokenSet Brands { get; } = new(
        HexColor.From(PlainString.From("#14a800")),
        HexColor.From(PlainString.From("#0d7a00")),
        HexColor.From(PlainString.From("#e6f7e6")),
        HexColor.From(PlainString.From("#ffffff")),
        HexColor.From(PlainString.From("#0d7a00")),
        HexColor.From(PlainString.From("#5fd35f")),
        HexColor.From(PlainString.From("#5fd35f")),
        HexColor.From(PlainString.From("#5fd35f")),
        HexColor.From(PlainString.From("#1f3d1f")),
        HexColor.From(PlainString.From("#ffffff")));

    // Upwork sits behind DataDome; an unpaced burst gets a 403/captcha wall rather than a 429.
    // The floor keeps a user who set a fast interval for Mostaql from hammering Upwork too.
    public PollIntervalSeconds MinSafePollIntervalSeconds { get; } = PollIntervalSeconds.From(PlainInt.From(60));

    public RateLimitRpm DefaultRequestsPerMinute { get; } = RateLimitRpm.From(PlainInt.From(6));

    public RateLimitRpm MaxRequestsPerMinute { get; } = RateLimitRpm.From(PlainInt.From(6));

    /// <summary>
    /// ADR-0024 v2.1 per-source traffic-shaping profile for Upwork.
    /// </summary>
    public SourceTrafficProfile TrafficProfile { get; } = new(
        defaultConcurrency: ConcurrencyPermitCount.From(PlainInt.From(1)),
        maxConcurrency: ConcurrencyPermitCount.From(PlainInt.From(2)),
        minWireSpacingAdminMs: SpacingMilliseconds.From(PlainInt.From(3000)),
        minWireSpacingClientMs: SpacingMilliseconds.From(PlainInt.From(3000)),
        burstAllowance: PositiveInt.From(PlainInt.From(1)),
        discoveryReserveRpm: NonNegativeInt.From(PlainInt.From(1)),
        minWorkRpmFloor: NonNegativeDouble.From(PlainDouble.From(1.0)),
        initialWeight: TributaryWeight.From(PlainInt.From(2)),
        retryBudgetPercent: NonNegativeInt.From(PlainInt.From(10)));

    // Upwork prices in USD and renders "$15.00 - $35.00/hr" or "$500" — the symbol is placed
    // before the amount via CurrencyPlacement.Prefix (CurrencySuffix is NonEmptyString).
    public NonEmptyString CurrencySuffix { get; } = NonEmptyString.From(PlainString.From("$"));

    public CurrencyIso Currency => CurrencyIso.Usd;

    public UppercaseString CurrencyIsoCode => Currency.Primitive;

    public CurrencyPlacement CurrencyPlacement => CurrencyPlacement.Prefix;

    public LanguageTag PrimaryLanguage => LanguageTag.English;

    // Upwork's client card publishes the client name + country + hire-rate stats on public pages.
    public NonEmptyString? OwnerFallbackMeta => null;

    // Executor name IS rendered on awarded/closed jobs ("Freelancer" block), but no extractor
    // exists yet for this canary module — claiming the capability before its parser lands would
    // render an empty section (the rule TestV4CapabilityNeedsExtractor enforces).
    public SourceCapabilities Capabilities { get; } = new(
        HasExecutorInfo: PlainBool.False,
        HasSupervisedFlag: PlainBool.False,
        NeedsSessionForFullEnrichment: PlainBool.False,
        // Upwork never exposes competing proposal rows publicly — only the count. This is the
        // honest structural difference from Mostaql/Nafezly, not a gap to paper over.
        HasBidderRows: PlainBool.False);

    /// <summary>
    /// Adaptive transport: upwork.com sits behind DataDome (403/captcha walls on unpaced bursts),
    /// so the persisted hysteresis ladder starts on <c>Requests</c> and escalates to
    /// <c>Cffi</c> only on block signals — never on a plain 429.
    /// </summary>
    public TransportRequirement Transport { get; } = new(
        TransportTier.Auto,
        ImpersonationProfile.ChromeLatest,
        null);

    /// <summary>
    /// Declarative capability manifest for Upwork. Bidder surfaces are Unsupported because
    /// Upwork's public pages never list competing proposals; attachments are Unsupported
    /// because job posts do not carry file attachments; connects-cost is declared as a
    /// source-exclusive micro capability (the dossier's proof point for the manifest seam).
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
            NonEmptyString.From(PlainString.From("Upwork never exposes competing proposal identities on public job pages")),
            NonEmptyString.From(PlainString.From("Only the proposal count is public; bidder-level analysis is not available for this source."))),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.BidderPriceAndDuration,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Upwork never exposes competing proposal amounts or durations publicly")),
            NonEmptyString.From(PlainString.From("Bid economics apply only to sources that publish bidder rows."))),
        CapabilityCatalog.ForSource(CapabilityCatalog.Timing, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.ContentBriefs, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.Attachments,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Upwork job posts do not carry file attachments")),
            NonEmptyString.From(PlainString.From("Attachment surfaces apply only to sources that publish them."))),
        CapabilityCatalog.ForSource(CapabilityCatalog.SniperScoring, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.CatalogProjects, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.CatalogServices,
            CapabilityAvailability.Exclusive,
            NonEmptyString.From(PlainString.From("Upwork Project Catalog is a fixed-price service product unique to this source."))),
        // Upwork-exclusive micro capability: the connects fee a proposal costs to submit.
        new CapabilityDeclaration(
            CapabilityId.From(PlainString.From("connects_cost")),
            NonEmptyString.From(PlainString.From("Connects cost")),
            NonEmptyString.From(PlainString.From("تكلفة الكونكتس")),
            CapabilityGranularity.Micro,
            CapabilityAvailability.Exclusive,
            reason: NonEmptyString.From(PlainString.From("Upwork charges Connects per proposal; no other source has an equivalent submission fee."))),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.ColumnExecutorName,
            CapabilityAvailability.Public,
            NonEmptyString.From(PlainString.From("Upwork awarded jobs name the hired freelancer publicly."))),
        CapabilityCatalog.ForSource(CapabilityCatalog.ColumnProjectType, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.ColumnRenewalPeriod,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Upwork has no recurring-renewal contract concept")),
            NonEmptyString.From(PlainString.From("Renewal cadence applies only to recurring contracts."))),
        CapabilityCatalog.ForSource(CapabilityCatalog.ColumnOwnerHireRate, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.ColumnOwnerCountry, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.LifecycleAutoClose21d,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Upwork jobs close when filled or expired, with no fixed 21-day rule")),
            NonEmptyString.From(PlainString.From("Monitor observed job status changes directly."))),
    ]);

    /// <summary>Platform-native terminology overrides when Upwork is active alone.</summary>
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
            [SemanticTerm.AwardedStatus] = new(PlainString.From("تم التوظيف"), PlainString.From("تم التوظيف"), PlainString.From("Hired"), PlainString.From("Hired")),
        });

    public ParseProfile Profile => UpworkParseProfile.Profile;

    public SelectorMap Selectors => UpworkSelectors.Selectors;

    /// <summary>Upwork has no reference freelancer profile page in scope for this canary.</summary>
    public ProfileCanon? ProfileCanon => null;

    public IReadOnlyList<FieldSpec> SchemaMap { get; } =
    [
        FieldCatalog.Standard(FieldKey.Title, NonNegativeInt.From(PlainInt.From(0))),
        FieldCatalog.Standard(FieldKey.Description, NonNegativeInt.From(PlainInt.From(1))),
        FieldCatalog.Standard(FieldKey.ProjectStatus, NonNegativeInt.From(PlainInt.From(2))),
        FieldCatalog.Standard(FieldKey.PublishedDate, NonNegativeInt.From(PlainInt.From(3))),
        FieldCatalog.Standard(FieldKey.ProjectType, NonNegativeInt.From(PlainInt.From(4))),
        FieldCatalog.Standard(FieldKey.Budget, NonNegativeInt.From(PlainInt.From(5))),
        FieldCatalog.Standard(FieldKey.ProposalCount, NonNegativeInt.From(PlainInt.From(6))),
        FieldCatalog.Standard(FieldKey.Skills, NonNegativeInt.From(PlainInt.From(7))),
        FieldCatalog.Standard(FieldKey.OwnerName, NonNegativeInt.From(PlainInt.From(8))),
        FieldCatalog.Standard(FieldKey.HireRate, NonNegativeInt.From(PlainInt.From(9))),
        FieldCatalog.Standard(FieldKey.RegistrationDate, NonNegativeInt.From(PlainInt.From(10))),
    ];

    public SecretKey CookieSecretKey { get; } = SecretKey.From(PlainString.From("cookie_upwork"));

    // Upwork's session cookie is oauth2/upwork_session depending on flow; the settings UI wraps a
    // bare pasted value under this name. Best-effort — no capture manifest exists yet.
    public CookieName? SessionCookieName { get; } = CookieName.From(PlainString.From("upwork_session"));

    public SecretKey? LegacyCookieSecretKey => null;

    public NonEmptyString LegacyCookieEnvInlineVar { get; } = NonEmptyString.From(PlainString.From(
        EnvironmentVariableNames.SharedCookieInline + "UPWORK"));

    public NonEmptyString LegacyCookieEnvFileVar { get; } = NonEmptyString.From(PlainString.From(
        EnvironmentVariableNames.SharedCookieInline + "UPWORK" + EnvironmentVariableNames.SharedCookieFileSuffix));

    public NonEmptyString SettingsContainerId { get; } = NonEmptyString.From(PlainString.From("upwork"));

    public NonEmptyString UserAgent { get; } = NonEmptyString.From(PlainString.From(
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"));

    public NonEmptyString AcceptHeader { get; } = NonEmptyString.From(PlainString.From(
        "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8"));

    public NonEmptyString AcceptLanguageHeader { get; } = NonEmptyString.From(PlainString.From("en-US,en;q=0.9"));

    // A band above elharefa's window (2e15 + 2^48 ≈ 2.0003e15) so no upwork site id can
    // collide with either existing source's internal ids. Live captures (2026-12) show Upwork
    // job uids are 19-digit snowflake-scale values (~2.1e18): the site-local id IS the uid
    // (the last 19 digits of the `_~02{uid}` wire form), so the capacity must cover the full
    // uid range — 2^62 keeps every observed and foreseeable uid inside the window while
    // band + capacity stays far below long.MaxValue.
    public NonNegativeLong InternalIdBand { get; } = NonNegativeLong.From(PlainLong.From(3_000_000_000_000_000_000));

    public PositiveLong InternalIdCapacity { get; } = PositiveLong.From(PlainLong.From(ProjectIdSpace));

    internal const long ProjectIdSpace = 1L << 62;

    /// <summary>
    /// The two-digit shard/version tag Upwork prepends to every job uid in the
    /// <c>_~{wire}</c> path segment and the <c>/jobs/~{wire}</c> fetch shortcut
    /// (live-verified 2026-12-26: <c>_~021975843305003900513</c> = "02" + uid
    /// <c>1975843305003900513</c>). Stored <see cref="SiteProjectId"/> values are the
    /// bare uid; URL builders re-attach this prefix.
    /// </summary>
    internal const string JobIdWirePrefix = "02";

    /// <summary>
    /// Probe-verified default search query (live-probes/upwork, 2026-12-26): the bare
    /// <c>/nx/search/jobs/</c> path returns only ~10 tiles, while
    /// <c>?sort=recency&amp;page=1&amp;per_page=50</c> yields a full 50-job first page.
    /// Applied only when the caller supplies no facet query; explicit selections keep
    /// full control of the parameter string.
    /// </summary>
    internal const string DefaultSearchQuery = "sort=recency&page=1&per_page=50";

    /// <summary>
    /// The canonical-project path grammar for this source: Upwork job URLs are
    /// <c>/jobs/{slug}_~{id}</c>. The named <c>slug</c> group is what
    /// <see cref="CanonicalProjectUrl.TryFrom(string, CanonicalProjectUrlPattern, out CanonicalProjectUrl)"/>
    /// validates and what <see cref="UrlSlugRules"/> checks on rebuild.
    /// </summary>
    public CanonicalProjectUrlPattern CanonicalProjectUrlPattern { get; } =
        CanonicalProjectUrlPattern.From(PlainString.From(@"^/jobs/(?<slug>[^/?#]+?)_~\d+/?$"));

    public HttpUrl BuildListingUrl(QueryString? queryParams)
    {
        var url = SiteRoot + "/nx/search/jobs/";
        var rawQuery = queryParams is { } qp && !qp.Primitive.IsNullOrWhiteSpace
            ? qp.Primitive.Value.Trim()
            : DefaultSearchQuery;
        if (rawQuery.Length > 0)
        {
            url += rawQuery.StartsWith('?') ? rawQuery : "?" + rawQuery;
        }

        return HttpUrl.From(PlainString.From(url));
    }

    /// <summary>
    /// Fetch shortcut: <c>/jobs/~{id}</c> redirects to the canonical slugged URL on the site.
    /// Used only for enrichment fetches; stored URLs always go through
    /// <see cref="BuildCanonicalProjectUrl"/>.
    /// </summary>
    public ProjectUrl BuildProjectUrl(SiteProjectId siteProjectId) =>
        ProjectUrl.From(PlainString.From($"{SiteRoot}/jobs/~{JobIdWirePrefix}{siteProjectId.Primitive.Value}"));

    /// <summary>
    /// The canonical project address <c>{host}/jobs/{slug}_~{id}</c> — the shape Upwork itself
    /// emits and the only shape allowed into storage. The slug is derived from the project
    /// title through <see cref="SlugGenerator"/>; a title with no slug-able content falls back
    /// to a constant segment so the URL stays canonical.
    /// </summary>
    public CanonicalProjectUrl BuildCanonicalProjectUrl(SiteProjectId siteProjectId, ProjectTitle title)
    {
        var slug = SlugGenerator.TryFromTitle(title, out var generated)
            ? generated
            : UrlSlug.From(PlainString.From("job"));
        var wire = $"{SiteRoot}/jobs/{slug.Primitive.Value}_~{JobIdWirePrefix}{siteProjectId.Primitive.Value}";
        return CanonicalProjectUrl.From(PlainString.From(wire), CanonicalProjectUrlPattern);
    }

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

    // Upwork serves all content from upwork.com itself (no separate CDN attachment host in the
    // job-posting surface), so the attachment-content host list is empty.
    public IReadOnlyList<DomainName> AttachmentContentHosts { get; } = [];

    public IReadOnlyList<FilterFacetSpec> FilterFacets => UpworkQueryVocabulary.FacetSpecs;

    public QueryString BuildQueryFromFacets(IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> selections) =>
        UpworkQueryVocabulary.BuildQueryFromFacetSelection(selections);

    public IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> ParseFacetSelection(QueryString? queryParams) =>
        UpworkQueryVocabulary.ParseFacetSelection(queryParams);
}
