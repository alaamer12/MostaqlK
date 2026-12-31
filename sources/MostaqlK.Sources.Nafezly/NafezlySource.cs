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

namespace MostaqlK.Sources.Nafezly;

/// <summary>
/// Every Nafezly-specific fact the shared app is allowed to know: identity strings, URLs,
/// defaults, capabilities, and the parse vocabulary the shared <c>Core/Parsing</c> engines
/// consume for this source. Bodies that read these never branch on the source name — they
/// just use what the descriptor says (backend-ui-contract §1). This mirrors
/// <see cref="Mostaql.MostaqlSource"/> exactly: thin data + URL construction, zero logic.
/// </summary>
public sealed class NafezlySource : ISourceDescriptor
{
    public static NafezlySource Instance { get; } = new();

    public SourceId Id => SourceId.From(PlainString.From("nafezly"));

    public NonEmptyString DisplayNameAr { get; } = NonEmptyString.From(PlainString.From("نفذلي"));
    public NonEmptyString DisplayNameLatin { get; } = NonEmptyString.From(PlainString.From("Nafezly"));
    public NonEmptyString? TaglineAr { get; } = NonEmptyString.From(PlainString.From("خدمات مصغّرة جاهزة للتنفيذ"));
    public PlainString DescriptionAr { get; } = PlainString.From("خدمات سريعة محددة السعر والنطاق في التصميم والبرمجة.");

    // The site's host, stated once for the whole module: every URL this class builds and every
    // parser absolutization goes through these two constants.
    private const string Host = "nafezly.com";
    private const string SiteRoot = "https://" + Host;

    public DomainName Domain { get; } = DomainName.From(PlainString.From(Host));

    public NonEmptyString RailGlyph { get; } = NonEmptyString.From(PlainString.From("ن"));

    public NonEmptyString RailIconImageName { get; } = NonEmptyString.From(PlainString.From("icon_nafezly"));
    public NonEmptyString ToastBannerImageName { get; } = NonEmptyString.From(PlainString.From("banner_nafezly"));

    // Seeded to the locked nafezly pair-set (mockups README): light #FFA200/#9A6100/#FFF4DE/#3a2a00
    // + links, and the four dark counterparts #FFB84D/#FFB84D/#24FFB84D/#2a1d00 (B1-core, contract §3).
    public BrandTokenSet Brands { get; } = new(
        HexColor.From(PlainString.From("#FFA200")),
        HexColor.From(PlainString.From("#9A6100")),
        HexColor.From(PlainString.From("#FFF4DE")),
        HexColor.From(PlainString.From("#3a2a00")),
        HexColor.From(PlainString.From("#9A6100")),
        HexColor.From(PlainString.From("#FFB84D")),
        HexColor.From(PlainString.From("#FFB84D")),
        HexColor.From(PlainString.From("#FFB84D")),
        HexColor.From(PlainString.From("#24FFB84D")),
        HexColor.From(PlainString.From("#2a1d00")));

    // Cloudflare rate-limits a burst (> ~6 req/min from one client) with a 429/1015. The scan
    // interval is a system-wide value now, so this floor is what keeps a user who set 15s for
    // Mostaql from polling nafezly.com at that rate too (see ISourceDescriptor
    // .MinSafePollIntervalSeconds); MaxRequestsPerMinute below is the same guard for the rate.
    public PollIntervalSeconds MinSafePollIntervalSeconds { get; } = PollIntervalSeconds.From(PlainInt.From(60));

    // Both numbers are the observed throttle point: the default is what this source starts at, the
    // ceiling is what no operator setting may push it past.
    public RateLimitRpm DefaultRequestsPerMinute { get; } = RateLimitRpm.From(PlainInt.From(6));

    public RateLimitRpm MaxRequestsPerMinute { get; } = RateLimitRpm.From(PlainInt.From(6));

    /// <summary>
    /// ADR-0024 v2.1 per-source traffic-shaping profile for Nafezly.
    /// </summary>
    public SourceTrafficProfile TrafficProfile { get; } = new(
        defaultConcurrency: ConcurrencyPermitCount.From(PlainInt.From(1)),
        maxConcurrency: ConcurrencyPermitCount.From(PlainInt.From(2)),
        minWireSpacingAdminMs: SpacingMilliseconds.From(PlainInt.From(2500)),
        minWireSpacingClientMs: SpacingMilliseconds.From(PlainInt.From(2500)),
        burstAllowance: PositiveInt.From(PlainInt.From(1)),
        discoveryReserveRpm: NonNegativeInt.From(PlainInt.From(1)),
        minWorkRpmFloor: NonNegativeDouble.From(PlainDouble.From(1.0)),
        initialWeight: TributaryWeight.From(PlainInt.From(2)),
        retryBudgetPercent: NonNegativeInt.From(PlainInt.From(10)));

    // Nafezly money is USD; the display strings already carry a trailing "$" ("10 - 25 $"), so the
    // BudgetFormatter suffix stays "$" and renders LTR-isolated inside the RTL page (§7).
    public NonEmptyString CurrencySuffix { get; } = NonEmptyString.From(PlainString.From("$"));

    /// <summary>Nafezly prices projects and services in USD.</summary>
    public CurrencyIso Currency => CurrencyIso.Usd;

    /// <summary>Nafezly prices projects and services in USD.</summary>
    public UppercaseString CurrencyIsoCode => Currency.Primitive;

    // Nafezly renders a real owner name + country per project, so unlike Mostaql there is no
    // fabricated fallback card string — leave it null and let the UI use the scraped owner.
    public NonEmptyString? OwnerFallbackMeta => null;

    // Executor name is present in the anonymous HTML (behind the app-gate for the full profile),
    // so the executor UI section is gated on this. The supervised/verified facet is NOT server-
    // rendered for anonymous sessions (capture-manifest §1.10) → false. Full enrichment does not
    // need a session: title/budget/state/skills/offers/owner all arrive anonymously.
    public SourceCapabilities Capabilities { get; } = new(
        HasExecutorInfo: PlainBool.True,
        HasSupervisedFlag: PlainBool.False,
        NeedsSessionForFullEnrichment: PlainBool.False,
        // Claimed only now that NafezlyBidderParser exists and is proven against the real captured
        // pages (dev99). A capability asserted before its extraction lands renders an empty section,
        // which is the failure SourceCapabilities exists to prevent; TestV4CapabilityNeedsExtractor
        // keeps that ordering enforced.
        HasBidderRows: PlainBool.True);

    /// <summary>
    /// Adaptive transport: nafezly.com sits behind Cloudflare (429/1015 bursts, TLS-fingerprint
    /// blocks), so the persisted hysteresis ladder starts on <c>Requests</c> and escalates to
    /// <c>Cffi</c> only on block signals — never on a plain 429.
    /// </summary>
    public TransportRequirement Transport { get; } = new(
        TransportTier.Auto,
        ImpersonationProfile.ChromeLatest,
        null);

    /// <summary>
    /// Declarative capability manifest for Nafezly across feature, micro, and schema-column levels.
    /// </summary>
    public SourceCapabilityManifest CapabilityManifest { get; } = new(
    [
        CapabilityCatalog.ForSource(CapabilityCatalog.MarketPulse, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.AwardOutcomes, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.BidVelocity, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.Economics, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.Skills, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.Clients, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.BidderProfiles, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.BidderPriceAndDuration,
            CapabilityAvailability.AuthenticatedOnly,
            NonEmptyString.From(PlainString.From("Nafezly bidder offer amounts and durations require an authenticated session")),
            NonEmptyString.From(PlainString.From("Upload a Nafezly session cookie in Settings or rely on public bidder identity and score signals."))),
        CapabilityCatalog.ForSource(CapabilityCatalog.Timing, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.ContentBriefs, CapabilityAvailability.Public),
        // Project attachments are public CDN chips on the detail card (thumbnail-nafezly
        // anchors → /uploads/projects/ objects, live-verified anonymous on 60254) — captured
        // by NafezlyDetailParser.ExtractAttachments. Only offer/bid attachments stay gated.
        CapabilityCatalog.ForSource(CapabilityCatalog.Attachments, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.SniperScoring, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(CapabilityCatalog.CatalogProjects, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.CatalogServices,
            CapabilityAvailability.Exclusive,
            NonEmptyString.From(PlainString.From("Nafezly catalog supports both projects and packaged services."))),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.ColumnExecutorName,
            CapabilityAvailability.Exclusive,
            NonEmptyString.From(PlainString.From("Nafezly exposes the awarded executor name on completed project pages."))),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.ColumnProjectType,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Nafezly does not categorize projects into recurring contracts")),
            NonEmptyString.From(PlainString.From("Treat Nafezly listings as standard fixed-scope projects."))),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.ColumnRenewalPeriod,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Nafezly does not expose recurring renewal periods")),
            NonEmptyString.From(PlainString.From("Renewal cadence applies only to recurring contracts."))),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.ColumnOwnerHireRate,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Nafezly public project pages do not publish client hire rate")),
            NonEmptyString.From(PlainString.From("Evaluate client country and project posting history instead."))),
        CapabilityCatalog.ForSource(CapabilityCatalog.ColumnOwnerCountry, CapabilityAvailability.Public),
        CapabilityCatalog.ForSource(
            CapabilityCatalog.LifecycleAutoClose21d,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Nafezly does not apply a fixed 21-day auto-close lifecycle rule")),
            NonEmptyString.From(PlainString.From("Monitor observed project status changes directly."))),
    ]);

    /// <summary>Platform-native terminology overrides when Nafezly is active alone.</summary>
    public SourceLexicon Lexicon { get; } = new(
        new Dictionary<SemanticTerm, TermForm>
        {
            [SemanticTerm.Performer] = new(PlainString.From("منفّذ"), PlainString.From("منفّذون"), PlainString.From("Executor"), PlainString.From("Executors")),
            [SemanticTerm.WorkItem] = new(PlainString.From("مشروع أو خدمة"), PlainString.From("مشاريع وخدمات"), PlainString.From("Project or Service"), PlainString.From("Projects & Services")),
            [SemanticTerm.ServiceItem] = new(PlainString.From("خدمة"), PlainString.From("خدمات"), PlainString.From("Service"), PlainString.From("Services")),
            [SemanticTerm.Offer] = new(PlainString.From("عرض"), PlainString.From("عروض"), PlainString.From("Offer"), PlainString.From("Offers")),
            [SemanticTerm.Client] = new(PlainString.From("صاحب المشروع"), PlainString.From("أصحاب المشاريع"), PlainString.From("Client"), PlainString.From("Clients")),
            [SemanticTerm.Budget] = new(PlainString.From("الميزانية"), PlainString.From("الميزانيات"), PlainString.From("Budget"), PlainString.From("Budgets")),
            [SemanticTerm.Duration] = new(PlainString.From("المدة المتاحة"), PlainString.From("المدد المتاحة"), PlainString.From("Available Duration"), PlainString.From("Available Durations")),
            [SemanticTerm.AwardedStatus] = new(PlainString.From("مكتمل"), PlainString.From("مكتمل"), PlainString.From("Completed"), PlainString.From("Completed")),
        });

    // Analysis vocabulary and DOM selectors the shared Core/Parsing engines consume for this
    // source — derived from the A2 capture manifest, see the data files for provenance.
    public ParseProfile Profile => NafezlyParseProfile.Profile;

    public SelectorMap Selectors => NafezlySelectors.Selectors;

    /// <summary>
    /// v4 R2.4/D62: this site's reference profile is <see cref="NafezlyProfileCanon"/> — nine slots,
    /// because that is what this site publishes about a freelancer. The shorter list is the reason a
    /// Nafezly اكتمال figure is not comparable with a Mostaql one, and no code anywhere compares them.
    /// </summary>
    public ProfileCanon? ProfileCanon => NafezlyProfileCanon.Build;

    /// <summary>
    /// Seeds the CURRENT field order nafezly's details/card UI will assume: title + description
    /// first, then the بطاقة المشروع meta rows in panel order (status/published/duration/budget/
    /// proposals), skills, attachments, then the poster and (nafezly-only) executor blocks.
    /// Schema-driven
    /// rendering consumes this in Phase B4; nothing rewired yet, so behavior is unchanged.
    /// </summary>
    // Same rule as mostaql (v4 D57): each row states its own label and how its value is read, and the
    // executor row says which capability it needs — the shared renderer no longer knows the key.
    public IReadOnlyList<FieldSpec> SchemaMap { get; } =
    [
        FieldCatalog.Standard(FieldKey.Title, NonNegativeInt.From(PlainInt.From(0))),
        FieldCatalog.Standard(FieldKey.Description, NonNegativeInt.From(PlainInt.From(1))),
        FieldCatalog.Standard(FieldKey.ProjectStatus, NonNegativeInt.From(PlainInt.From(2))),
        FieldCatalog.Standard(FieldKey.PublishedDate, NonNegativeInt.From(PlainInt.From(3))),
        FieldCatalog.Standard(FieldKey.Duration, NonNegativeInt.From(PlainInt.From(4))),
        FieldCatalog.Standard(FieldKey.Budget, NonNegativeInt.From(PlainInt.From(5))),
        FieldCatalog.Standard(FieldKey.ProposalCount, NonNegativeInt.From(PlainInt.From(6))),
        FieldCatalog.Standard(FieldKey.Skills, NonNegativeInt.From(PlainInt.From(7))),
        FieldCatalog.Standard(FieldKey.Attachments, NonNegativeInt.From(PlainInt.From(8))),
        FieldCatalog.Standard(FieldKey.OwnerName, NonNegativeInt.From(PlainInt.From(9))),
        FieldCatalog.Standard(FieldKey.ExecutorName, NonNegativeInt.From(PlainInt.From(10))),
    ];

    public SecretKey CookieSecretKey { get; } = SecretKey.From(PlainString.From("cookie_nafezly"));

    // Nafezly issues a Laravel session cookie named nfthly_session (confirmed present in the real
    // cookie jar), so Settings auto-wraps a bare pasted value under that name.
    public CookieName? SessionCookieName { get; } = CookieName.From(PlainString.From("nfthly_session"));

    // No pre-namespacing secret key existed (nafezly is a brand-new source, never shipped under a
    // flat key). CookieStore only consults this as a migration input, so an empty value = nothing
    // to migrate.
    public SecretKey? LegacyCookieSecretKey => null;

    // No legacy developer alias either: the primary env names are derived generically from the
    // source id (MOSTAQLK_COOKIE_NAFEZLY / _FILE), and those are the names the module uses.
    public NonEmptyString LegacyCookieEnvInlineVar { get; } = NonEmptyString.From(PlainString.From(
        EnvironmentVariableNames.SharedCookieInline + "NAFEZLY"));

    public NonEmptyString LegacyCookieEnvFileVar { get; } = NonEmptyString.From(PlainString.From(
        EnvironmentVariableNames.SharedCookieInline + "NAFEZLY" + EnvironmentVariableNames.SharedCookieFileSuffix));

    public NonEmptyString SettingsContainerId { get; } = NonEmptyString.From(PlainString.From("nafezly"));

    // The A2 capture used exactly this browser UA (+ Accept / Accept-Language) and every request
    // returned HTTP 200; a header-less request trips Cloudflare's bot filter. Identical on every
    // OS by design (it describes what the SCRAPED SITE sees, not the host this app runs on).
    public NonEmptyString UserAgent { get; } = NonEmptyString.From(PlainString.From(
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"));

    public NonEmptyString AcceptHeader { get; } = NonEmptyString.From(PlainString.From(
        "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8"));

    public NonEmptyString AcceptLanguageHeader { get; } = NonEmptyString.From(PlainString.From("ar,en-US;q=0.9,en;q=0.8"));

    // A band high enough that no nafezly site id can ever collide with a mostaql internal id
    // (mostaql keeps band 0). Chosen from the A3 brief.
    public NonNegativeLong InternalIdBand { get; } = NonNegativeLong.From(PlainLong.From(1_000_000_000_000));

    // Nafezly exposes no numeric owner id, so owners are keyed by a hash folded into this window.
    public PositiveLong InternalIdCapacity { get; } = PositiveLong.From(PlainLong.From(OwnerIdSpace));

    /// <summary>Width of the id space name-derived owner ids are folded into.</summary>
    internal const long OwnerIdSpace = 1L << 48;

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
    /// root-relative paths get the host, bare paths get host + separator. Nafezly emits absolute
    /// project/skill hrefs today, but this keeps every URL built one way regardless.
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
    /// Nafezly serves project-attachment bytes from its own DigitalOcean Spaces bucket
    /// (<c>nafezly-production.fra1.cdn.digitaloceanspaces.com/uploads/projects/…</c>) — a host
    /// outside <c>nafezly.com</c> that the site itself links to, so it is declared here as an
    /// attachment-content host rather than widening <see cref="IsSameSiteUrl"/> (which also
    /// gates page fetches and redirect approval).
    /// </summary>
    public IReadOnlyList<DomainName> AttachmentContentHosts { get; } =
    [
        DomainName.From(PlainString.From("nafezly-production.fra1.cdn.digitaloceanspaces.com")),
    ];

    /// <summary>
    /// Nafezly's typed filter vocabulary (contract §8/decision 5): the specialize chips, the
    /// option-less skills choice, and the pricing range — all exposed straight from
    /// <see cref="NafezlyQueryVocabulary"/>, so the shared FilterModal renders this site's facets
    /// from module data without ever naming one (zero duplication of the slugs/labels above).
    /// </summary>
    public IReadOnlyList<FilterFacetSpec> FilterFacets => NafezlyQueryVocabulary.FacetSpecs;

    /// <summary>Module-side serialization of a facet selection into nafezly's query grammar.</summary>
    public QueryString BuildQueryFromFacets(IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> selections) =>
        NafezlyQueryVocabulary.BuildQueryFromFacetSelection(selections);

    /// <summary>Module-side parse of a stored query back into the facet selection (prefill + round-trip).</summary>
    public IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> ParseFacetSelection(QueryString? queryParams) =>
        NafezlyQueryVocabulary.ParseFacetSelection(queryParams);
}
