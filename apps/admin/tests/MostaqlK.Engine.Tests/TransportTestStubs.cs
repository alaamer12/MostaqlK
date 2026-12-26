using System.Net;
using MostaqlK.Core;
using MostaqlK.Core.Analysis;
using MostaqlK.Core.Canonical;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Terminology;
using MostaqlK.Core.Transport;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Ring-2 test doubles for the transport ladder: a descriptor that delegates to the real
/// Mostaql source except <see cref="ISourceDescriptor.Transport"/>, a scripted
/// <see cref="ITransportPlugin"/> (queue of canned results, records every request), and a
/// counting <see cref="ISourceRequestGate"/> factory. Registered in the OrphanFake ledger via
/// the <c>Fake</c>/<c>Stub</c> naming convention.
/// </summary>
internal static class TransportTestStubs
{
    /// <summary>Delegates every member to a real source descriptor except the transport requirement.</summary>
    public sealed class DelegatingDescriptor(ISourceDescriptor inner, TransportRequirement transport)
        : ISourceDescriptor
    {
        public SourceId Id => inner.Id;
        public NonEmptyString DisplayNameAr => inner.DisplayNameAr;
        public NonEmptyString? TaglineAr => inner.TaglineAr;
        public PlainString DescriptionAr => inner.DescriptionAr;
        public NonEmptyString DisplayNameLatin => inner.DisplayNameLatin;
        public DomainName Domain => inner.Domain;
        public NonEmptyString RailGlyph => inner.RailGlyph;
        public NonEmptyString RailIconImageName => inner.RailIconImageName;
        public NonEmptyString ToastBannerImageName => inner.ToastBannerImageName;
        public BrandTokenSet Brands => inner.Brands;
        public PollIntervalSeconds MinSafePollIntervalSeconds => inner.MinSafePollIntervalSeconds;
        public RateLimitRpm DefaultRequestsPerMinute => inner.DefaultRequestsPerMinute;
        public RateLimitRpm MaxRequestsPerMinute => inner.MaxRequestsPerMinute;
        public NonEmptyString CurrencySuffix => inner.CurrencySuffix;
        public CurrencyIso Currency => inner.Currency;
        public UppercaseString CurrencyIsoCode => inner.CurrencyIsoCode;
        public LanguageTag PrimaryLanguage => inner.PrimaryLanguage;
        public IReadOnlyList<ILanguagePack> LanguagePacks => inner.LanguagePacks;
        public NonEmptyString ExpectedBudgetShape => inner.ExpectedBudgetShape;
        public ISourceNormalizer Normalizer => inner.Normalizer;
        public SourceCapabilityManifest CapabilityManifest => inner.CapabilityManifest;
        public SourceLexicon Lexicon => inner.Lexicon;
        public CurrencyPlacement CurrencyPlacement => inner.CurrencyPlacement;
        public NonEmptyString? OwnerFallbackMeta => inner.OwnerFallbackMeta;
        public SourceCapabilities Capabilities => inner.Capabilities;
        public TransportRequirement Transport => transport;
        public ParseProfile Profile => inner.Profile;
        public SelectorMap Selectors => inner.Selectors;
        public IReadOnlyList<FieldSpec> SchemaMap => inner.SchemaMap;
        public WinnabilityProfileTable? Winnability => inner.Winnability;
        public ProfileCanon? ProfileCanon => inner.ProfileCanon;
        public NonNegativeInt ProfileReadMinIntervalMinutes => inner.ProfileReadMinIntervalMinutes;
        public SecretKey CookieSecretKey => inner.CookieSecretKey;
        public CookieName? SessionCookieName => inner.SessionCookieName;
        public SecretKey? LegacyCookieSecretKey => inner.LegacyCookieSecretKey;
        public NonEmptyString LegacyCookieEnvInlineVar => inner.LegacyCookieEnvInlineVar;
        public NonEmptyString LegacyCookieEnvFileVar => inner.LegacyCookieEnvFileVar;
        public NonEmptyString SettingsContainerId => inner.SettingsContainerId;
        public NonEmptyString UserAgent => inner.UserAgent;
        public NonEmptyString AcceptHeader => inner.AcceptHeader;
        public NonEmptyString AcceptLanguageHeader => inner.AcceptLanguageHeader;
        public NonNegativeLong InternalIdBand => inner.InternalIdBand;
        public PositiveLong InternalIdCapacity => inner.InternalIdCapacity;
        public IReadOnlyList<FilterFacetSpec> FilterFacets => inner.FilterFacets;
        public QueryString BuildQueryFromFacets(IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> selections) =>
            inner.BuildQueryFromFacets(selections);
        public IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> ParseFacetSelection(QueryString? queryParams) =>
            inner.ParseFacetSelection(queryParams);
        public HttpUrl BuildListingUrl(QueryString? queryParams) => inner.BuildListingUrl(queryParams);
        public ProjectUrl BuildProjectUrl(SiteProjectId siteProjectId) => inner.BuildProjectUrl(siteProjectId);
        public CanonicalProjectUrl BuildCanonicalProjectUrl(SiteProjectId siteProjectId, ProjectTitle title) =>
            inner.BuildCanonicalProjectUrl(siteProjectId, title);
        public HttpUrl BuildAbsoluteUrl(PlainString pathOrUrl) => inner.BuildAbsoluteUrl(pathOrUrl);
        public PlainBool IsSameSiteUrl(HttpUrl url) => inner.IsSameSiteUrl(url);
        public IReadOnlyList<DomainName> AttachmentContentHosts => inner.AttachmentContentHosts;
    }

    /// <summary>A Mostaql descriptor with a caller-chosen transport requirement.</summary>
    public static ISourceDescriptor Descriptor(TransportRequirement? transport = null) =>
        new DelegatingDescriptor(new MostaqlSource(), transport ?? TransportRequirement.Requests);

    /// <summary>Scripted plugin: replays a queue of results and records every request it sees.</summary>
    public sealed class ScriptedPlugin : ITransportPlugin
    {
        private readonly Queue<Result<TransportSendResponse>> _script;

        public ScriptedPlugin(IEnumerable<Result<TransportSendResponse>> script)
        {
            _script = new Queue<Result<TransportSendResponse>>(script);
        }

        public List<TransportSendRequest> Requests { get; } = [];

        public EffectiveTransportTier Tier { get; init; } = EffectiveTransportTier.Requests;

        public TransportCostUnits CostUnits { get; } = TransportCostUnits.From(PlainInt.From(1));

        public PlainBool IsAvailable => PlainBool.True;

        public NonNegativeInt MaxRetries { get; init; } = NonNegativeInt.From(PlainInt.From(2));

        public Task<Result<TransportSendResponse>> SendAsync(
            ISourceDescriptor descriptor,
            TransportSendRequest request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(_script.Count > 0
                ? _script.Dequeue()
                : Result<TransportSendResponse>.Err(HttpErrors.Unexpected(
                    HttpUrl.From(PlainString.From(request.Url.AbsoluteUri)),
                    new InvalidOperationException("Script exhausted."),
                    descriptor.DisplayNameLatin)));
        }
    }

    /// <summary>Scripted wire double: replays queued responses, records every request.</summary>
    public sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _script = new();

        public List<HttpRequestMessage> Requests { get; } = [];

        public int RequestCount => Requests.Count;

        public void Enqueue(HttpResponseMessage response) => _script.Enqueue(response);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(_script.Count > 0
                ? _script.Dequeue()
                : new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
    }

    /// <summary>Scripted Cffi engine double — always available, replays canned results then 200s.</summary>
    public sealed class ScriptedCffiEngine : ICffiHttpEngine
    {
        private readonly Queue<Result<TransportSendResponse>> _script;

        public ScriptedCffiEngine(IEnumerable<Result<TransportSendResponse>>? script = null) =>
            _script = new Queue<Result<TransportSendResponse>>(script ?? []);

        public List<TransportSendRequest> Requests { get; } = [];

        public PlainBool IsAvailable => PlainBool.True;

        public IReadOnlyList<ImpersonationProfile> SupportedProfiles { get; } =
            [ImpersonationProfile.ChromeLatest];

        public Task<Result<TransportSendResponse>> SendAsync(
            ISourceDescriptor descriptor,
            TransportSendRequest request,
            ImpersonationProfile profile,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(_script.Count > 0
                ? _script.Dequeue()
                : Result<TransportSendResponse>.Ok(
                    new TransportSendResponse(
                        HttpStatusCodeValue.From(PlainInt.From(200)), [], [1])));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>WAF-token provider double returning one fixed minted cookie pair.</summary>
    public sealed class FixedWafTokenProvider(string minted)
        : MostaqlK.Infrastructure.Http.Transport.IWafTokenProvider
    {
        public Task<string?> MintAsync(
            ISourceDescriptor descriptor, Uri url, CancellationToken cancellationToken) =>
            Task.FromResult<string?>(minted);
    }

    /// <summary>Counts <see cref="ISourceRequestGate.WaitAsync"/> acquisitions per source.</summary>
    public sealed class CountingGate : ISourceRequestGate
    {
        public int WaitCount;

        public Task WaitAsync(SourceRequestKind kind, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref WaitCount);
            return Task.CompletedTask;
        }
    }

    /// <summary>Policy factory that serves one counting gate and never builds real clients.</summary>
    public sealed class GatePolicyFactory(CountingGate gate) : IHttpClientPolicyFactory
    {
        public HttpClient Create(ISourceDescriptor descriptor, SourceHttpClientOptions options) =>
            throw new NotSupportedException("Contract tests never build a Requests client here.");

        public ISourceRequestGate? GetRequestGate(SourceId source) => gate;
    }

    public static TransportSendResponse Redirect(string location) =>
        new(HttpStatusCodeValue.From(PlainInt.From(302)),
            [new KeyValuePair<string, string>("Location", location)], []);

    public static TransportSendResponse Ok(byte[]? body = null) =>
        new(HttpStatusCodeValue.From(PlainInt.From(200)), [], body ?? [1]);

    public static TransportSendRequest Get(Uri url, TimeSpan? timeout = null) =>
        new(HttpMethod.Get, url, [], null, timeout ?? TimeSpan.FromSeconds(10),
            PositiveLong.From(PlainLong.From(8_388_608)));

    public static TransportSendOptions Options(
        Func<Uri, bool>? approval = null, int budgetMs = 30_000, bool escalation = false) =>
        new(DeadlineBudgetMs.From(PlainInt.From(budgetMs)),
            TransportCostUnits.From(PlainInt.From(1_000)),
            NonNegativeInt.From(PlainInt.From(8)),
            PlainBool.From(escalation),
            approval);
}
