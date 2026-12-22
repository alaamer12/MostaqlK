using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.TestSupport.Fixtures;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

/// <summary>
/// Contract suite for the unmanaged source ports (<see cref="ISourceDiscovery"/>,
/// <see cref="ISourceEnrichment"/>). The same assertions run against the canonical
/// TestSupport fakes and against the REAL source wrappers. The real wrappers are
/// exercised fully offline: their fetchers are built on a stub
/// <see cref="IHttpClientPolicyFactory"/> that serves captured fixture HTML, so the
/// fetch → parse → provenance-stamp → canonical-URL path under test is the shipping
/// code, only the socket is fake. Live-network proof lives in the
/// <c>Lane=live</c> tests gated on MOSTAQLK_LIVE_INGESTION=1.
/// </summary>
public sealed class SourcePortContractTests
{
    // Fixture-bound project ids — the ids the captured pages were taken for, so the
    // page-declared canonical link and the requested key agree.
    private static readonly SiteProjectId NafezlyFixtureProjectId = SiteProjectId.From(PlainLong.From(56540));
    private static readonly SiteProjectId MostaqlFixtureProjectId = SiteProjectId.From(PlainLong.From(1271465));

    public static IEnumerable<object[]> Sources()
    {
        yield return [NafezlySource.Instance.Id];
        yield return [MostaqlSource.Instance.Id];
    }

    // ------------------------------------------------------------------
    // Shared contract assertions — the oracle both sides must satisfy.
    // ------------------------------------------------------------------

    private static async Task AssertEnrichmentContractAsync(ISourceEnrichment port, SourceProjectId key)
    {
        var result = await port.EnrichAsync(key, CancellationToken.None);
        Assert.True(
            result.IsOk.Value,
            $"{port.Source} enrichment returned an error for {key.ProjectId}: {(result.IsError.Value ? result.Error.ToString() : "<none>")}");

        var details = result.Value;
        Assert.Equal(key.Source, details.Source);
        Assert.Equal(key.ProjectId, details.ProjectId);
        Assert.Equal(EnrichmentStatus.Enriched, details.EnrichmentStatus);
        Assert.NotNull(details.EnrichedAt);
        Assert.True(
            CanonicalProjectUrl.TryFrom(details.Url.Primitive.AsPlain(), out _),
            $"{port.Source} enrichment produced a non-canonical project URL: {details.Url}");
        Assert.Equal(key.Source, details.Owner.Source);
    }

    private static async Task AssertDiscoveryContractAsync(ISourceDiscovery port, SourceId expectedSource)
    {
        var result = await port.DiscoverAsync(null, CancellationToken.None);
        Assert.True(
            result.IsOk.Value,
            $"{port.Source} discovery returned an error: {(result.IsError.Value ? result.Error.ToString() : "<none>")}");

        var summaries = result.Value;
        Assert.NotEmpty(summaries);
        foreach (var summary in summaries)
        {
            Assert.Equal(expectedSource, summary.Source);
            Assert.True(summary.ProjectId.Primitive.Value > 0, "summary carries no site project id");
            Assert.False(string.IsNullOrWhiteSpace(summary.Title.Primitive.Value), "summary carries an empty title");
            Assert.True(
                CanonicalProjectUrl.TryFrom(summary.Url.Primitive.AsPlain(), out _),
                $"{port.Source} discovery produced a non-canonical project URL: {summary.Url}");
            Assert.Equal(EnrichmentStatus.Pending, summary.EnrichmentStatus);
        }
    }

    // ------------------------------------------------------------------
    // Fake side — the canonical fakes must honor the same contract.
    // ------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task Fake_enrichment_default_handler_satisfies_contract(SourceId source)
    {
        var fake = new FakeSourceEnrichment(source);
        var key = new SourceProjectId(source, ProjectGenerator.NextId());

        await AssertEnrichmentContractAsync(fake, key);

        Assert.Equal(1, fake.CallCount.Value);
        Assert.Equal(source, fake.Source);
    }

    [Fact]
    public async Task Fake_discovery_default_handler_returns_empty_page()
    {
        var fake = new FakeSourceDiscovery(NafezlySource.Instance.Id);

        var result = await fake.DiscoverAsync(null, CancellationToken.None);

        Assert.True(result.IsOk.Value);
        Assert.Empty(result.Value);
        Assert.Equal(1, fake.CallCount.Value);
    }

    [Fact]
    public async Task Fake_discovery_scripted_summaries_satisfy_contract()
    {
        var source = MostaqlSource.Instance.Id;
        var fake = new FakeSourceDiscovery(source);
        fake.ReturnSummaries(3);

        await AssertDiscoveryContractAsync(fake, source);

        Assert.Equal(1, fake.CallCount.Value);
    }

    /// <summary>
    /// Drift guard: the contract checker must FAIL when a fake starts returning
    /// contract-violating data — here a payload that echoes the wrong project id.
    /// </summary>
    [Fact]
    public async Task Contract_checker_rejects_enrichment_with_wrong_project_id_echo()
    {
        var source = NafezlySource.Instance.Id;
        var key = new SourceProjectId(source, ProjectGenerator.NextId());
        var drifting = new FakeSourceEnrichment(source)
        {
            Handler = (requested, _) => Task.FromResult(Result<ProjectDetails>.Ok(
                EnrichmentDetailsGenerator.Enriched(requested.Source, ProjectGenerator.NextId()))),
        };

        await Assert.ThrowsAnyAsync<Exception>(() => AssertEnrichmentContractAsync(drifting, key));
    }

    /// <summary>Drift guard: a fake that forgets the Enriched status must fail the contract.</summary>
    [Fact]
    public async Task Contract_checker_rejects_enrichment_without_enriched_status()
    {
        var source = MostaqlSource.Instance.Id;
        var key = new SourceProjectId(source, ProjectGenerator.NextId());
        var drifting = new FakeSourceEnrichment(source)
        {
            Handler = (requested, _) => Task.FromResult(Result<ProjectDetails>.Ok(
                EnrichmentDetailsGenerator.Pending(requested.Source, requested.ProjectId))),
        };

        await Assert.ThrowsAnyAsync<Exception>(() => AssertEnrichmentContractAsync(drifting, key));
    }

    /// <summary>Drift guard: a fake returning a non-canonical URL must fail the contract.</summary>
    [Fact]
    public async Task Contract_checker_rejects_enrichment_with_noncanonical_url()
    {
        var source = NafezlySource.Instance.Id;
        var key = new SourceProjectId(source, ProjectGenerator.NextId());
        var drifting = new FakeSourceEnrichment(source)
        {
            Handler = (requested, _) =>
            {
                var details = EnrichmentDetailsGenerator.Enriched(requested.Source, requested.ProjectId);
                // The slugless fetch shortcut is a valid absolute URL but NOT canonical shape.
                details.Url = NafezlySource.Instance.BuildProjectUrl(requested.ProjectId);
                return Task.FromResult(Result<ProjectDetails>.Ok(details));
            },
        };

        await Assert.ThrowsAnyAsync<Exception>(() => AssertEnrichmentContractAsync(drifting, key));
    }

    // ------------------------------------------------------------------
    // Real side, offline — the shipping wrappers over fixture HTML.
    // Only the socket is fake; fetch/parse/provenance/URL code is production.
    // ------------------------------------------------------------------

    [Fact]
    public async Task Real_nafezly_enrichment_honors_contract_on_fixture_page()
    {
        using var fetcher = new NafezlyFetcher(
            new FixtureHttpPolicyFactory(SourceFixture.LoadHtml("nafezly/detail-open.html")),
            new CookieJarProvider([NafezlySource.Instance]),
            ReadyReadiness());
        var enrichment = new NafezlyEnrichment(fetcher);

        await AssertEnrichmentContractAsync(
            enrichment,
            new SourceProjectId(NafezlySource.Instance.Id, NafezlyFixtureProjectId));
    }

    [Fact]
    public async Task Real_mostaql_enrichment_honors_contract_on_fixture_page()
    {
        using var fetcher = new MostaqlFetcher(
            new FixtureHttpPolicyFactory(SourceFixture.LoadHtml("mostaql/detail_anon_1271465.html")),
            new CookieJarProvider([MostaqlSource.Instance]),
            ReadyReadiness());
        var enrichment = new MostaqlEnrichment(fetcher);

        await AssertEnrichmentContractAsync(
            enrichment,
            new SourceProjectId(MostaqlSource.Instance.Id, MostaqlFixtureProjectId));
    }

    [Fact]
    public async Task Real_nafezly_discovery_honors_contract_on_fixture_listing()
    {
        using var fetcher = new NafezlyFetcher(
            new FixtureHttpPolicyFactory(SourceFixture.LoadHtml("nafezly/listing-page1.html")),
            new CookieJarProvider([NafezlySource.Instance]),
            ReadyReadiness());
        var discovery = new NafezlyDiscovery(fetcher);

        await AssertDiscoveryContractAsync(discovery, NafezlySource.Instance.Id);
    }

    // MostaqlDiscovery has no captured listing fixture in the ParserTests corpus
    // (only detail/profile/catalog captures), so its real-side contract is covered
    // by the live-lane test below instead of an offline fixture.

    // ------------------------------------------------------------------
    // Live lane — real network, opt-in via MOSTAQLK_LIVE_INGESTION=1.
    // ------------------------------------------------------------------

    [LiveSourcePortFact]
    [Trait("Lane", "live")]
    public async Task Live_nafezly_enrichment_honors_contract()
    {
        using var fetcher = new NafezlyFetcher(
            new HttpClientPolicyFactory(),
            new CookieJarProvider([NafezlySource.Instance]),
            ReadyReadiness());
        var enrichment = new NafezlyEnrichment(fetcher);

        await AssertEnrichmentContractAsync(
            enrichment,
            new SourceProjectId(NafezlySource.Instance.Id, NafezlyFixtureProjectId));
    }

    [LiveSourcePortFact]
    [Trait("Lane", "live")]
    public async Task Live_mostaql_enrichment_honors_contract()
    {
        using var fetcher = new MostaqlFetcher(
            new HttpClientPolicyFactory(),
            new CookieJarProvider([MostaqlSource.Instance]),
            ReadyReadiness());
        var enrichment = new MostaqlEnrichment(fetcher);

        await AssertEnrichmentContractAsync(
            enrichment,
            new SourceProjectId(MostaqlSource.Instance.Id, MostaqlFixtureProjectId));
    }

    [LiveSourcePortFact]
    [Trait("Lane", "live")]
    public async Task Live_mostaql_discovery_honors_contract()
    {
        using var fetcher = new MostaqlFetcher(
            new HttpClientPolicyFactory(),
            new CookieJarProvider([MostaqlSource.Instance]),
            ReadyReadiness());
        var discovery = new MostaqlDiscovery(fetcher);

        await AssertDiscoveryContractAsync(discovery, MostaqlSource.Instance.Id);
    }

    // ------------------------------------------------------------------
    // Shared helpers.
    // ------------------------------------------------------------------

    private static SourceReadiness ReadyReadiness()
    {
        var readiness = new SourceReadiness();
        readiness.Initialize(() => Task.CompletedTask);
        return readiness;
    }

    /// <summary>
    /// <see cref="IHttpClientPolicyFactory"/> whose clients answer every request
    /// with the supplied fixture HTML — the socket is the only fake in the chain.
    /// </summary>
    private sealed class FixtureHttpPolicyFactory(string html) : IHttpClientPolicyFactory
    {
        public HttpClient Create(ISourceDescriptor descriptor, SourceHttpClientOptions options) =>
            new(new FixtureHandler(html));

        private sealed class FixtureHandler(string html) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = new StringContent(html, Encoding.UTF8, "text/html"),
                });
        }
    }
}

/// <summary>
/// Fact gated on MOSTAQLK_LIVE_INGESTION=1 — mirrors the E2E project's
/// LiveMostaqlFact pattern for the source-port live lane.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class LiveSourcePortFactAttribute : FactAttribute
{
    public LiveSourcePortFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("MOSTAQLK_LIVE_INGESTION"), "1", StringComparison.Ordinal))
        {
            Skip = "Set MOSTAQLK_LIVE_INGESTION=1 to run the authorized anonymous source-network contract tests.";
        }
    }
}
