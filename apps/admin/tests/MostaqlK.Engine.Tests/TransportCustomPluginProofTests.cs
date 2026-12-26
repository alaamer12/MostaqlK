using System.Net;
using MostaqlK.Core;
using MostaqlK.Core.Analysis;
using MostaqlK.Core.Canonical;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Terminology;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Phase-5 proof: a synthetic <see cref="ISourceTransportContribution"/> runs inside the
/// pipeline's un-overridable Ladder-A guards with zero edits to runtime/ or host code.
/// The descriptor is a thin delegate over the real Mostaql source that only overrides
/// <see cref="ISourceDescriptor.Transport"/>.
/// </summary>
public sealed class TransportCustomPluginProofTests
{
    private static readonly TransportPluginKey ProofKey =
        TransportPluginKey.From(PlainString.From("proof.custom-plugin"));

    private static readonly Uri ApprovedUrl = new("https://mostaql.com/project/1");

    [Fact]
    public async Task Custom_contribution_runs_inside_ladder_and_wins()
    {
        var descriptor = new ProofDescriptor(new MostaqlSource(), CustomRequirement());
        var plugin = new ProofPlugin(OkResponse());
        var registry = new TransportPluginRegistry(
            UnavailableCffiHttpEngine.Instance, [new ProofContribution(plugin)]);
        var pipeline = new SourceTransportPipeline(
            registry, UnavailableCffiHttpEngine.Instance, new ThrowingPolicyFactory());

        var outcome = await pipeline.SendAsync(
            descriptor, Request(ApprovedUrl), Options(), CancellationToken.None);

        var won = Assert.IsType<TransportAttemptOutcome.Won>(outcome);
        Assert.Equal(1, plugin.Calls);
        Assert.Equal(200, won.Response.Status.Primitive.Value);
    }

    [Fact]
    public async Task Ladder_A_guards_run_before_custom_plugin_and_cannot_be_overridden()
    {
        var descriptor = new ProofDescriptor(new MostaqlSource(), CustomRequirement());
        var plugin = new ProofPlugin(OkResponse());
        var registry = new TransportPluginRegistry(
            UnavailableCffiHttpEngine.Instance, [new ProofContribution(plugin)]);
        var pipeline = new SourceTransportPipeline(
            registry, UnavailableCffiHttpEngine.Instance, new ThrowingPolicyFactory());

        // Private/loopback destination: even with explicit URI approval, the SSRF guard must
        // deny before the custom plugin is ever invoked.
        var outcome = await pipeline.SendAsync(
            descriptor,
            Request(new Uri("https://127.0.0.1/internal")),
            Options(uri => true),
            CancellationToken.None);

        var exhausted = Assert.IsType<TransportAttemptOutcome.Exhausted>(outcome);
        Assert.Equal(0, plugin.Calls);
        Assert.NotNull(exhausted.LastError);
    }

    [Fact]
    public void Custom_requirement_without_plugin_key_fails_loud_TR001()
    {
        var descriptor = new ProofDescriptor(new MostaqlSource(),
            new TransportRequirement(TransportTier.Custom, null, null));
        var registry = new TransportPluginRegistry(UnavailableCffiHttpEngine.Instance);

        var ex = Assert.Throws<TransportContractException>(
            () => registry.Resolve(descriptor, descriptor.Transport));
        Assert.Equal("TR-001", ex.Error?.Code.Value);
    }

    [Fact]
    public void Duplicate_custom_plugin_keys_fail_loud_TR002()
    {
        var first = new ProofContribution(new ProofPlugin(OkResponse()));
        var second = new ProofContribution(new ProofPlugin(OkResponse()));

        var ex = Assert.Throws<TransportContractException>(
            () => new TransportPluginRegistry(
                UnavailableCffiHttpEngine.Instance, [first, second]));
        Assert.Equal("TR-002", ex.Error?.Code.Value);
    }

    private static TransportRequirement CustomRequirement() =>
        new(TransportTier.Custom, null, ProofKey);

    private static TransportSendRequest Request(Uri url) =>
        new(HttpMethod.Get, url, [], null, TimeSpan.FromSeconds(10),
            PositiveLong.From(PlainLong.From(1_048_576)));

    private static TransportSendOptions Options(Func<Uri, bool>? approval = null) =>
        new(DeadlineBudgetMs.From(PlainInt.From(30_000)),
            TransportCostUnits.From(PlainInt.From(100)),
            NonNegativeInt.From(PlainInt.From(4)),
            PlainBool.False,
            approval);

    private static TransportSendResponse OkResponse() =>
        new(HttpStatusCodeValue.From(PlainInt.From(200)), [], [1, 2, 3]);

    private sealed class ProofContribution(ITransportPlugin plugin) : ISourceTransportContribution
    {
        public TransportPluginKey Key => ProofKey;

        public ITransportPlugin CreatePlugin(ISourceDescriptor descriptor) => plugin;
    }

    private sealed class ProofPlugin(TransportSendResponse response) : ITransportPlugin
    {
        public int Calls { get; private set; }

        public EffectiveTransportTier Tier => EffectiveTransportTier.Custom;

        public TransportCostUnits CostUnits { get; } =
            TransportCostUnits.From(PlainInt.From(1));

        public PlainBool IsAvailable => PlainBool.True;

        public NonNegativeInt MaxRetries { get; } = NonNegativeInt.From(PlainInt.From(0));

        public Task<Result<TransportSendResponse>> SendAsync(
            ISourceDescriptor descriptor,
            TransportSendRequest request,
            CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Result<TransportSendResponse>.Ok(response));
        }
    }

    private sealed class ThrowingPolicyFactory : IHttpClientPolicyFactory
    {
        public HttpClient Create(ISourceDescriptor descriptor, SourceHttpClientOptions options) =>
            throw new NotSupportedException("The Custom rung never uses the Requests policy factory.");
    }

    /// <summary>Delegates every member to the real Mostaql source except <see cref="Transport"/>.</summary>
    private sealed class ProofDescriptor(ISourceDescriptor inner, TransportRequirement transport)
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
}
