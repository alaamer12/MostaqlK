using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Terminology;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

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

    public string DisplayNameAr => "نفذلي";
    public string DisplayNameLatin => "Nafezly";
    public string? TaglineAr => "خدمات مصغّرة جاهزة للتنفيذ";
    public string DescriptionAr => "خدمات سريعة محددة السعر والنطاق في التصميم والبرمجة.";

    // The site's host, stated once for the whole module: every URL this class builds and every
    // parser absolutization goes through these two constants.
    private const string Host = "nafezly.com";
    private const string SiteRoot = "https://" + Host;

    public string Domain => Host;

    public string RailGlyph => "ن";

    public string RailIconImageName => "icon_nafezly";
    public string ToastBannerImageName => "banner_nafezly";

    // Seeded to the locked nafezly pair-set (mockups README): light #FFA200/#9A6100/#FFF4DE/#3a2a00
    // + links, and the four dark counterparts #FFB84D/#FFB84D/#24FFB84D/#2a1d00 (B1-core, contract §3).
    public BrandTokenSet Brands { get; } = new("#FFA200", "#9A6100", "#FFF4DE", "#3a2a00", "#9A6100", "#FFB84D", "#FFB84D", "#FFB84D", "#24FFB84D", "#2a1d00");

    // Cloudflare rate-limits a burst (> ~6 req/min from one client) with a 429/1015. The scan
    // interval is a system-wide value now, so this floor is what keeps a user who set 15s for
    // Mostaql from polling nafezly.com at that rate too (see ISourceDescriptor
    // .MinSafePollIntervalSeconds); MaxRequestsPerMinute below is the same guard for the rate.
    public int MinSafePollIntervalSeconds => 60;

    // Both numbers are the observed throttle point: the default is what this source starts at, the
    // ceiling is what no operator setting may push it past.
    public int DefaultRequestsPerMinute => 6;

    public int MaxRequestsPerMinute => 6;

    // Nafezly money is USD; the display strings already carry a trailing "$" ("10 - 25 $"), so the
    // BudgetFormatter suffix stays "$" and renders LTR-isolated inside the RTL page (§7).
    public string CurrencySuffix => "$";

    /// <summary>Nafezly prices projects and services in USD.</summary>
    public CurrencyIso Currency => CurrencyIso.Usd;

    /// <summary>Nafezly prices projects and services in USD.</summary>
    public string CurrencyIsoCode => Currency.ToString();

    // Nafezly renders a real owner name + country per project, so unlike Mostaql there is no
    // fabricated fallback card string — leave it null and let the UI use the scraped owner.
    public string? OwnerFallbackMeta => null;

    // Executor name is present in the anonymous HTML (behind the app-gate for the full profile),
    // so the executor UI section is gated on this. The supervised/verified facet is NOT server-
    // rendered for anonymous sessions (capture-manifest §1.10) → false. Full enrichment does not
    // need a session: title/budget/state/skills/offers/owner all arrive anonymously.
    public SourceCapabilities Capabilities { get; } = new(
        HasExecutorInfo: true,
        HasSupervisedFlag: false,
        NeedsSessionForFullEnrichment: false,
        // Claimed only now that NafezlyBidderParser exists and is proven against the real captured
        // pages (dev99). A capability asserted before its extraction lands renders an empty section,
        // which is the failure SourceCapabilities exists to prevent; TestV4CapabilityNeedsExtractor
        // keeps that ordering enforced.
        HasBidderRows: true);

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
        CapabilityCatalog.ForSource(
            CapabilityCatalog.Attachments,
            CapabilityAvailability.Unsupported,
            NonEmptyString.From(PlainString.From("Nafezly hides brief attachments behind authenticated bidder sessions")),
            NonEmptyString.From(PlainString.From("Open the project on Nafezly while signed in to inspect attached files."))),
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
    /// proposals), skills, then the poster and (nafezly-only) executor blocks. Schema-driven
    /// rendering consumes this in Phase B4; nothing rewired yet, so behavior is unchanged.
    /// </summary>
    // Same rule as mostaql (v4 D57): each row states its own label and how its value is read, and the
    // executor row says which capability it needs — the shared renderer no longer knows the key.
    public IReadOnlyList<FieldSpec> SchemaMap { get; } =
    [
        FieldCatalog.Standard(FieldKey.Title, 0),
        FieldCatalog.Standard(FieldKey.Description, 1),
        FieldCatalog.Standard(FieldKey.ProjectStatus, 2),
        FieldCatalog.Standard(FieldKey.PublishedDate, 3),
        FieldCatalog.Standard(FieldKey.Duration, 4),
        FieldCatalog.Standard(FieldKey.Budget, 5),
        FieldCatalog.Standard(FieldKey.ProposalCount, 6),
        FieldCatalog.Standard(FieldKey.Skills, 7),
        FieldCatalog.Standard(FieldKey.OwnerName, 8),
        FieldCatalog.Standard(FieldKey.ExecutorName, 9),
    ];

    public string CookieSecretKey => "cookie_nafezly";

    // Nafezly issues a Laravel session cookie named nfthly_session (confirmed present in the real
    // cookie jar), so Settings auto-wraps a bare pasted value under that name.
    public string? SessionCookieName => "nfthly_session";

    // No pre-namespacing secret key existed (nafezly is a brand-new source, never shipped under a
    // flat key). CookieStore only consults this as a migration input, so an empty value = nothing
    // to migrate.
    public string LegacyCookieSecretKey => string.Empty;

    // No legacy developer alias either: the primary env names are derived generically from the
    // source id (MOSTAQLK_COOKIE_NAFEZLY / _FILE), and those are the names the module uses.
    public string LegacyCookieEnvInlineVar => "MOSTAQLK_COOKIE_NAFEZLY";

    public string LegacyCookieEnvFileVar => "MOSTAQLK_COOKIE_NAFEZLY_FILE";

    public string SettingsContainerId => "nafezly";

    // The A2 capture used exactly this browser UA (+ Accept / Accept-Language) and every request
    // returned HTTP 200; a header-less request trips Cloudflare's bot filter. Identical on every
    // OS by design (it describes what the SCRAPED SITE sees, not the host this app runs on).
    public string UserAgent =>
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36";

    public string AcceptHeader => "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";

    public string AcceptLanguageHeader => "ar,en-US;q=0.9,en;q=0.8";

    // A band high enough that no nafezly site id can ever collide with a mostaql internal id
    // (mostaql keeps band 0). Chosen from the A3 brief.
    public long InternalIdBand => 1_000_000_000_000;

    // Nafezly exposes no numeric owner id, so owners are keyed by a hash folded into this window.
    public long InternalIdCapacity => OwnerIdSpace;

    /// <summary>Width of the id space name-derived owner ids are folded into.</summary>
    internal const long OwnerIdSpace = 1L << 48;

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
    /// root-relative paths get the host, bare paths get host + separator. Nafezly emits absolute
    /// project/skill hrefs today, but this keeps every URL built one way regardless.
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
    /// Nafezly's typed filter vocabulary (contract §8/decision 5): the specialize chips, the
    /// option-less skills choice, and the pricing range — all exposed straight from
    /// <see cref="NafezlyQueryVocabulary"/>, so the shared FilterModal renders this site's facets
    /// from module data without ever naming one (zero duplication of the slugs/labels above).
    /// </summary>
    public IReadOnlyList<FilterFacetSpec> FilterFacets => NafezlyQueryVocabulary.FacetSpecs;

    /// <summary>Module-side serialization of a facet selection into nafezly's query grammar.</summary>
    public string BuildQueryFromFacets(IReadOnlyDictionary<string, IReadOnlyList<string>> selections) =>
        NafezlyQueryVocabulary.BuildQueryFromFacetSelection(selections);

    /// <summary>Module-side parse of a stored query back into the facet selection (prefill + round-trip).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> ParseFacetSelection(string? queryParams) =>
        NafezlyQueryVocabulary.ParseFacetSelection(queryParams);
}
