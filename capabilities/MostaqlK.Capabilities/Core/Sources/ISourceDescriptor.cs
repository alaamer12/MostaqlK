using MostaqlK.Core.Analysis;
using MostaqlK.Core.Canonical;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.FlowControl;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Terminology;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Core.Sources;

/// <summary>
/// Everything the rest of the app is allowed to know about one monitored website:
/// identity strings, URL construction, defaults, and capability flags. Shared code
/// (pipeline, UI, settings) reads this instead of hardcoding a site; the concrete
/// implementations live inside <c>Sources/&lt;Name&gt;/</c> modules.
/// </summary>
public interface ISourceDescriptor
{
    public SourceId Id { get; }

    /// <summary>Arabic display name used in labels and toasts — the site's own name, never hardcoded by callers.</summary>
    public NonEmptyString DisplayNameAr { get; }

    /// <summary>
    /// One-line Arabic description of what the site is, for surfaces that introduce a source to a
    /// first-time user (onboarding platform cards). Module-owned display metadata; null means the
    /// source ships no tagline and the UI simply omits the line.
    /// </summary>
    public NonEmptyString? TaglineAr => null;

    /// <summary>
    /// One-paragraph Arabic description of what kinds of projects this site carries, for the
    /// first-run onboarding platform cards. Module-owned display metadata.
    /// </summary>
    public PlainString DescriptionAr => PlainString.Empty;

    /// <summary>
    /// Latin-script transliteration of the site's name for bilingual user copy (e.g. a section
    /// header that shows the Arabic name plus "(Xxx Session Cookie)"). UI text composes this
    /// through the descriptor instead of embedding a site name.
    /// </summary>
    public NonEmptyString DisplayNameLatin { get; }

    /// <summary>Host without scheme (e.g. "example.com"); also the cookie domain filter.</summary>
    public DomainName Domain { get; }

    /// <summary>Single-letter rail tile glyph ("م").</summary>
    public NonEmptyString RailGlyph { get; }

    /// <summary>
    /// Base name of the source's icon — <c>Resources/Images/{name}.svg</c> is a REQUIREMENT of every
    /// module, and the same file is the source of both the rail tile (MAUI bakes it to
    /// <c>{name}.scale-200.png</c> at the app's content root) and the toast art, which is composed
    /// from it at runtime over the module's own brand ramp. A module never ships a second, toast-sized
    /// copy of its mark, so there is nothing to keep in sync.
    /// <para>
    /// Required rather than optional: the name is the only way the notification code reaches the art,
    /// and <c>tools/ParserTests</c> fails the build when the vector it names is not on disk.
    /// </para>
    /// </summary>
    public NonEmptyString RailIconImageName { get; }

    /// <summary>
    /// Base name of the source's toast banner — <c>Resources/Images/{name}.png</c>, authored at the
    /// hero box's exact aspect ratio (364x180 at 100%%, per Microsoft's app-notification content spec).
    /// Like <see cref="RailIconImageName"/> this is a requirement of every module, not an optional
    /// extra: the hero area is a fixed region the shell stretches any image to fill, so an artwork at
    /// the wrong ratio is silently distorted and a source with no banner is a data bug the build gate
    /// catches rather than a toast that quietly loses its identity.
    /// </summary>
    public NonEmptyString ToastBannerImageName { get; }

    public BrandTokenSet Brands { get; }

    /// <summary>
    /// The smallest poll interval this site tolerates, whatever the user's system-wide setting says.
    /// <para>
    /// Scan interval is a SYSTEM value (one number for every platform), but a platform's tolerance for
    /// being polled is a fact about that platform, so it stays here: each host clamps the shared value
    /// up to this floor per source instead of letting one platform's setting hammer another's site —
    /// the desktop pipeline through <see cref="SourceCadence.ClampPollInterval"/>, the Admin by
    /// deriving its recurring schedule from it. Mostaql never asked for more than the 10s validation
    /// floor; Nafezly overrides this to 60 because Cloudflare answers a burst from one client with a
    /// 429/1015.
    /// </para>
    /// </summary>
    public PollIntervalSeconds MinSafePollIntervalSeconds => PollIntervalSeconds.From(PlainInt.From(10));

    public RateLimitRpm DefaultRequestsPerMinute { get; }

    /// <summary>
    /// The highest request rate this site tolerates from one client, whatever the operator's setting
    /// says. <see cref="DefaultRequestsPerMinute"/> is where a source starts; this is the wall it can
    /// never be pushed past: <see cref="SourceCadence.ClampRequestsPerMinute"/> applies it on top of
    /// the global band, so raising a system-wide cap cannot out-run what the site itself documents as
    /// safe. <see cref="int.MaxValue"/> means the module declares no ceiling of its own.
    /// </summary>
    public RateLimitRpm MaxRequestsPerMinute => RateLimitRpm.From(PlainInt.From(int.MaxValue));

    /// <summary>
    /// Per-source traffic-shaping profile (concurrency caps, wire spacing, burst allowance,
    /// discovery reserve, non-zero work floor, HTB weight, retry budget percent) consumed by
    /// <see cref="FlowControlPolicyResolver"/>.
    /// </summary>
    public SourceTrafficProfile TrafficProfile => SourceTrafficProfile.ConservativeDefault;

    /// <summary>Suffix appended to parsed budgets; currency is a source fact.</summary>
    public NonEmptyString CurrencySuffix { get; }

    /// <summary>Branded ISO-4217 currency code for monetary figures reported by this source.</summary>
    public CurrencyIso Currency => CurrencyIso.Usd;

    /// <summary>ISO-4217 currency code for monetary figures reported by this source.</summary>
    public UppercaseString CurrencyIsoCode => Currency.Primitive;

    /// <summary>Primary BCP-47 language tag of pages published by this source.</summary>
    public LanguageTag PrimaryLanguage => LanguageTag.Arabic;

    /// <summary>Optional source-contributed language packs merged via <see cref="LanguageDictionaryService.WithPacks(IEnumerable{ILanguagePack})"/>.</summary>
    public IReadOnlyList<ILanguagePack> LanguagePacks => [];

    /// <summary>
    /// Expected canonical budget shape at time T (e.g. <c>"Range"</c> or <c>"Exact"</c>),
    /// used by <see cref="Normalizer"/> to classify T+1 schema evolution cleanly.
    /// </summary>
    public NonEmptyString ExpectedBudgetShape => NonEmptyString.From(PlainString.From(nameof(MoneyShape.Range)));

    /// <summary>
    /// OCP field normalizer converting raw extracted bytes/strings into canonical domain shapes
    /// paired with non-blocking <see cref="FieldLineage"/> provenance.
    /// </summary>
    public ISourceNormalizer Normalizer => CanonicalValueNormalizer.Default;

    /// <summary>
    /// Declarative capability manifest describing what features, micro-capabilities, and schema
    /// columns this source exposes publicly, behind auth, exclusively, or not at all.
    /// </summary>
    public SourceCapabilityManifest CapabilityManifest => SourceCapabilityManifest.Empty;

    /// <summary>
    /// Platform-native terminology overrides used when this source is viewed individually.
    /// Defaults to <see cref="SourceLexicon.Neutral"/>.
    /// </summary>
    public SourceLexicon Lexicon => SourceLexicon.Neutral;

    /// <summary>
    /// Whether this site prints its marker before or after an amount (§4.1 measured both forms on real
    /// pages), consumed by <c>BudgetFormatter</c> so no shared code has to guess. The default is the
    /// shipped suffix form; a site that prints a prefix overrides it, and no formatter branches on a name.
    /// </summary>
    public CurrencyPlacement CurrencyPlacement => CurrencyPlacement.Suffix;

    /// <summary>
    /// Owner meta shown when a source's listing has no scraped owner location/join-year.
    /// A source with no genuine fallback returns null (never an invented country/join-year), so the
    /// card falls back to a neutral placeholder. Real per-source owner fields arrive in v4.
    /// </summary>
    public NonEmptyString? OwnerFallbackMeta { get; }

    public SourceCapabilities Capabilities { get; }

    /// <summary>
    /// This source's declared transport tier (<c>Requests</c>/<c>Cffi</c>/<c>Custom</c>/<c>Auto</c>)
    /// consumed by the transport ladder dispatch matrix. The default is the managed-HTTP baseline;
    /// a source behind a TLS/WAF-sensitive edge (e.g. Cloudflare) declares
    /// <see cref="TransportTier.Auto"/> so the persisted hysteresis ladder can escalate
    /// <c>Requests</c> → <c>Cffi</c> only when block signals justify the cost.
    /// </summary>
    public TransportRequirement Transport => TransportRequirement.Requests;

    /// <summary>
    /// The source's parse-text vocabulary (labels, statuses, currency/proposal words, file
    /// extensions, auth URL shapes, title suffixes) consumed by the shared
    /// <c>Core/Parsing</c> engines. A source's analysis behavior is this data, never
    /// engine-internal constants. (backend-ui-contract §1/§8.1)
    /// </summary>
    public ParseProfile Profile { get; }

    /// <summary>The source's DOM selector vocabulary (class/id/attribute/path fragments) consumed by the shared parsers.</summary>
    public SelectorMap Selectors { get; }

    /// <summary>
    /// Field presence and render order for schema-driven details/card UI: each source seeds
    /// the CURRENT order its UI assumes; UI code consumes this instead of a fixed layout.
    /// </summary>
    public IReadOnlyList<FieldSpec> SchemaMap { get; }

    /// <summary>
    /// The source's own winnability weight table (v4 R4.3 / D17), the analogue of
    /// <see cref="Profile"/>'s FieldProfiles for the shared score engine. Null means the source
    /// ships no winnability model and its cards render no pill (R5.3). Two sources can never
    /// share one table because each returns its own; a new source adds a table, not a branch.
    /// </summary>
    public WinnabilityProfileTable? Winnability => null;

    /// <summary>
    /// This source's reference profile (v4 R2.4 / D4 / D62) — the field set its own site can show for a
    /// freelancer, as module data consumed by the shared <c>ProfileCompletenessEngine</c>. Null means the
    /// source declares no reference file, and the profile page then omits اكتمال entirely rather than
    /// drawing a zero (R6.9). A source adds slots by editing its own list; no engine changes and no
    /// source-name branch appears anywhere.
    /// </summary>
    public ProfileCanon? ProfileCanon => null;

    /// <summary>
    /// The minimum wall-clock gap between reads of the user's own profile from this site (v4 R2.8).
    /// Zero — the default — means never, so a source that says nothing is never crawled.
    /// <para>
    /// <b>Why minutes and not poll cycles.</b> dev116 shipped this as a cycle count on the theory that
    /// a cycle is roughly the poll interval. Measured live on 2026-11-06 (isolated run, 2 s interval,
    /// design data loaded): a cycle took about 35 s, because a cycle ends only when the listing fetch
    /// completes and the rate limiter paces the enrichment backlog behind it — so twenty cycles arrived
    /// in eleven and a half minutes rather than the forty seconds the interval suggests, and would
    /// arrive later still on a heavy backlog. A count is not a freshness guarantee; an interval is. The
    /// read still happens ON a poll tick, never on a timer of its own, so it keeps inheriting the
    /// platform gate, the pause, «check now» and <c>TokenBucketRateLimiter</c>.
    /// </para>
    /// </summary>
    public NonNegativeInt ProfileReadMinIntervalMinutes => NonNegativeInt.Zero;

    /// <summary>Key into <c>app_secrets</c> for this source's session cookie.</summary>
    public SecretKey CookieSecretKey { get; }

    /// <summary>
    /// Name of this site's session cookie (e.g. the Laravel/framework cookie the site issues).
    /// The Settings cookie-upload flow uses it to auto-complete a bare pasted value into a
    /// <c>name=value</c> header; null when the site's session cookie name is unknown, in which
    /// case the user must paste a full <c>Cookie:</c>-style export.
    /// </summary>
    public CookieName? SessionCookieName { get; }

    /// <summary>
    /// The pre-namespacing <c>app_secrets</c> key this source used before sessions became
    /// per-source. <c>CookieStore</c> reads it when the new key is
    /// absent and rewrites the value under <see cref="CookieSecretKey"/>, so an existing user's
    /// uploaded session keeps working with no re-upload. It is only ever a migration input.
    /// </summary>
    public SecretKey? LegacyCookieSecretKey { get; }

    /// <summary>
    /// DEBUG-only inline cookie env var kept working for backward compatibility with the old
    /// developer workflow. The primary env var is derived generically from the
    /// source id (<c>MOSTAQLK_COOKIE_{SOURCE}</c>); this is the legacy alias, so it belongs to the
    /// module rather than the shared HTTP plumbing.
    /// </summary>
    public NonEmptyString LegacyCookieEnvInlineVar { get; }

    /// <summary>
    /// DEBUG-only cookie-file env var kept working as the legacy alias for older dev exports.
    /// The primary env var is <c>MOSTAQLK_COOKIE_{SOURCE}_FILE</c>.
    /// </summary>
    public NonEmptyString LegacyCookieEnvFileVar { get; }

    /// <summary>Preferences container (FilePreferences sharedName) holding this source's settings.</summary>
    public NonEmptyString SettingsContainerId { get; }

    /// <summary>
    /// <c>User-Agent</c> sent to this site. Mostaql sits behind a bot filter that 403s a header-less
    /// request before producing HTML, so this must be a real browser UA; it describes what the
    /// SCRAPED SITE sees and is therefore intentionally identical on every OS the app runs on.
    /// </summary>
    public NonEmptyString UserAgent { get; }

    /// <summary><c>Accept</c> request header for this source's HTML pages.</summary>
    public NonEmptyString AcceptHeader { get; }

    /// <summary><c>Accept-Language</c> request header for this source's HTML pages.</summary>
    public NonEmptyString AcceptLanguageHeader { get; }

    /// <summary>
    /// Offset added to a site-local numeric id to get the app's globally-unique internal
    /// row id (projects/owners/backlog keys). 0 means "internal == site id" — Mostaql keeps
    /// it so every pre-v2 row, child-table reference and FTS rowid stays valid untouched.
    /// Later sources get a band so high that their ids can never collide with a Mostaql id.
    /// </summary>
    public NonNegativeLong InternalIdBand { get; }

    /// <summary>
    /// Number of internal ids reserved for this source, starting at <see cref="InternalIdBand"/>.
    /// A site-local id outside <c>[0, capacity)</c> is a bug, not a wrap-around: it would land in
    /// another source's window and overwrite its rows, so <see cref="SourceRegistry.ToInternalProjectId"/>
    /// refuses it. Sources that mint synthetic ids (hashes of names, for sources with no public
    /// numeric owner id) must fold them into this window.
    /// </summary>
    public PositiveLong InternalIdCapacity => PositiveLong.From(PlainLong.From(long.MaxValue - InternalIdBand.Value));

    /// <summary>
    /// The source's typed filter-facet vocabulary (contract §8, decision 5): what the shared
    /// FilterModal renders for this source, as pure module data — captions, kinds, and the
    /// option slugs/labels the SITE itself prints. A source with no typed filters (Mostaql's
    /// preset-suffix flow) contributes an empty list and the modal shows nothing for it.
    /// Keys are opaque to the UI: they are exactly the keys <see cref="ParseFacetSelection"/>
    /// emits and <see cref="BuildQueryFromFacets"/> consumes.
    /// </summary>
    public IReadOnlyList<FilterFacetSpec> FilterFacets { get; }

    /// <summary>
    /// Serialize a facet selection back into this source's <c>QueryParams</c> string. The module
    /// owns ALL query grammar (parameter order, comma semantics, band syntax); the UI hands values
    /// back and never concatenates a query itself (contract §8 hard rule).
    /// </summary>
    /// <param name="selections">Facet key → chosen raw values, as produced by <see cref="ParseFacetSelection"/>.</param>
    public QueryString BuildQueryFromFacets(IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> selections);

    /// <summary>
    /// Parse a stored <c>QueryParams</c> string into the facet-selection shape, so the modal can
    /// pre-fill exactly what Settings/onboarding wrote. Every parameter the source recognizes
    /// (and, where the module preserves unknown params, every one it does not) must survive a
    /// Parse → Build round-trip unchanged for that source's canonical forms.
    /// </summary>
    public IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> ParseFacetSelection(QueryString? queryParams);

    /// <summary>
    /// The canonical project-page URL grammar this source serves, as a regex source with a
    /// named <c>slug</c> group — the shape <see cref="BuildCanonicalProjectUrl"/> emits and the
    /// only shape allowed into storage for this source. Defaults to the
    /// <c>/project/{id}-{slug}</c> grammar the original sources share; a source whose site
    /// addresses projects differently (e.g. <c>/jobs/{slug}_~{id}</c>) overrides it here and
    /// builds its canonical addresses against the same pattern, so validators holding no
    /// source assemblies can still tell canonical from fetch-shortcut URLs.
    /// </summary>
    public CanonicalProjectUrlPattern CanonicalProjectUrlPattern => CanonicalProjectUrlPattern.Default;

    /// <summary>The projects-listing URL this source polls, with the source-shaped query appended.</summary>
    public HttpUrl BuildListingUrl(QueryString? queryParams);

    /// <summary>Absolute project URL from the site's own numeric id (fetch address; may be slugless).</summary>
    public ProjectUrl BuildProjectUrl(SiteProjectId siteProjectId);

    /// <summary>
    /// The canonical stored project address <c>{host}/project/{id}-{slug}</c> — the only
    /// shape the site itself emits. Slug derived from the title; never slugless.
    /// </summary>
    public CanonicalProjectUrl BuildCanonicalProjectUrl(SiteProjectId siteProjectId, ProjectTitle title);

    /// <summary>Prefixed with this site's scheme+host when the parser found a root-relative href.</summary>
    public HttpUrl BuildAbsoluteUrl(PlainString pathOrUrl);

    /// <summary>True when the URL points at this site (replaces hardcoded host-name <c>Contains</c> sniffs in shared code).</summary>
    public PlainBool IsSameSiteUrl(HttpUrl url);

    /// <summary>
    /// Additional exact hosts allowed to serve this source's attachment bytes — CDN asset
    /// hosts the site itself links to (e.g. nafezly's DigitalOcean Spaces bucket). Same-site
    /// URLs are always allowed; this list only widens ATTACHMENT download approval — page
    /// fetch and redirect approval still require <see cref="IsSameSiteUrl"/>. Exact host
    /// match only; no subdomain wildcards.
    /// </summary>
    public IReadOnlyList<DomainName> AttachmentContentHosts => [];
}
