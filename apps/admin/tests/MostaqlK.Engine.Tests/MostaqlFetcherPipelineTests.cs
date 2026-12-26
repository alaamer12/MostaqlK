using System.Net;
using System.Text;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Mostaql;
using MostaqlK.TestSupport;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Ring 3 — fetcher migration proof: with the pipeline wired, a warm cached WAF token rides
/// the FIRST attempt so the whole fetch costs exactly one HTTP call, and the minted pair
/// merges with (never replaces) the session cookie.
/// </summary>
public sealed class MostaqlFetcherPipelineTests
{
    private static readonly HttpUrl Page = HttpUrl.From(PlainString.From("https://mostaql.com/"));

    [Fact]
    public async Task Cached_waf_token_is_pre_attached_and_fetch_costs_one_http_call()
    {
        var requests = new RecordingHandler(_ => Ok("<html>projects</html>"));
        var fetcher = CreateFetcher(requests, out var tokens);

        // Seed the cache exactly the way a previous challenge round-trip would.
        await tokens.TryMintAsync(Page, CancellationToken.None);

        var result = await fetcher.GetStringAsync(Page, CancellationToken.None);

        Assert.True(result.IsOk.Value);
        Assert.Equal(1, requests.Count);
        var cookie = requests.LastCookie ?? string.Empty;
        Assert.Contains("aws-waf-token=minted-token-123", cookie);
        Assert.Contains("session=keepme", cookie);
    }

    [Fact]
    public async Task Cold_cache_still_costs_one_call_when_page_is_clean()
    {
        var requests = new RecordingHandler(_ => Ok("<html>clean</html>"));
        var fetcher = CreateFetcher(requests, out _);

        var result = await fetcher.GetStringAsync(Page, CancellationToken.None);

        Assert.True(result.IsOk.Value);
        Assert.Equal(1, requests.Count);
        Assert.DoesNotContain("aws-waf-token", requests.LastCookie ?? string.Empty);
    }

    private static MostaqlFetcher CreateFetcher(
        RecordingHandler wire, out MostaqlWafTokenProvider tokens)
    {
        var registry = new TransportPluginRegistry(
            UnavailableCffiHttpEngine.Instance, null, _ => wire);
        var pipeline = new SourceTransportPipeline(
            registry,
            UnavailableCffiHttpEngine.Instance,
            new NullPolicyFactory());

        tokens = new MostaqlWafTokenProvider(
            new MemorySettingsRepository(), new StubTokenMint());
        var readiness = new SourceReadiness();
        readiness.Initialize(() => Task.CompletedTask);
        var jars = new CookieJarProvider([MostaqlSource.Instance]);
        jars.For(MostaqlSource.Instance.Id)
            .SecureProvider = () => SecretCookie.From(PlainString.From("session=keepme"));

        // The legacy client is constructed but never used on the pipeline path.
        var legacyFactory = new NullPolicyFactory();
        return new MostaqlFetcher(legacyFactory, jars, readiness, tokens, pipeline);
    }

    private static HttpResponseMessage Ok(string html) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(html, Encoding.UTF8, "text/html"),
    };

    /// <summary>Counts requests and captures the Cookie header of the last one.</summary>
    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
        : HttpMessageHandler
    {
        public int Count;
        public string? LastCookie;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Count);
            LastCookie = request.Headers.TryGetValues("Cookie", out var values)
                ? string.Join(";", values)
                : null;
            return Task.FromResult(respond(request));
        }
    }

    /// <summary>Always-available mint returning a fixed token — seeds the provider cache.</summary>
    private sealed class StubTokenMint : ITokenMint
    {
        public PlainBool IsAvailable => PlainBool.True;

        public Task<AuthToken?> MintAsync(
            HttpUrl url, CookieName cookieName, NonEmptyString userAgent, CancellationToken cancellationToken) =>
            Task.FromResult<AuthToken?>(AuthToken.From(PlainString.From("minted-token-123")));
    }

    /// <summary>Policy factory whose clients are never used (pipeline path owns the wire).</summary>
    private sealed class NullPolicyFactory : IHttpClientPolicyFactory
    {
        public HttpClient Create(ISourceDescriptor descriptor, SourceHttpClientOptions options) =>
            new(new RecordingHandler(_ => Ok("unused")));
    }
}
