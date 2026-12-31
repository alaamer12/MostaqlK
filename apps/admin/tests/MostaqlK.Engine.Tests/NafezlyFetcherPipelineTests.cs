using System.Globalization;
using System.Net;
using System.Text;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Nafezly;
using MostaqlK.TestSupport;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Ring 3 — Nafezly pipeline migration (ADR-0024 RC-7): fetchers perform zero inline 429
/// sleep/retry loops. A 429 carrying <c>Retry-After</c> propagates immediately after one wire
/// send (<c>HTTP-002</c>) so <c>FlowCoordinator</c> owns backoff and scheduling centrally.
/// </summary>
public sealed class NafezlyFetcherPipelineTests
{
    private static readonly HttpUrl Page = HttpUrl.From(PlainString.From("https://nafezly.com/"));

    [Fact]
    public async Task Single_429_propagates_immediately_without_inline_sleep_loop()
    {
        var retryAt = DateTimeOffset.UtcNow.AddSeconds(1);
        var wire = new QueueHandler(
        [
            RateLimited(retryAt),
            Ok("<html>projects</html>"),
        ]);
        var fetcher = CreateFetcher(wire);

        var result = await fetcher.GetStringAsync(Page, CancellationToken.None);

        Assert.True(result.IsError.Value);
        Assert.Equal("HTTP-002", result.Error.Code.Value);
        Assert.Equal(1, wire.Count);
    }

    [Fact]
    public async Task Persistent_429_surfaces_typed_error_on_first_wire_attempt()
    {
        var wire = new QueueHandler(Enumerable.Range(0, 8).Select(_ => RateLimited(TimeSpan.FromSeconds(1))).ToArray());
        var fetcher = CreateFetcher(wire);

        var result = await fetcher.GetStringAsync(Page, CancellationToken.None);

        Assert.True(result.IsError.Value);
        Assert.Equal("HTTP-002", result.Error.Code.Value);
        Assert.Equal(1, wire.Count); // single wire attempt; FlowCoordinator owns retry/backoff
    }

    private static NafezlyFetcher CreateFetcher(QueueHandler wire)
    {
        var registry = new TransportPluginRegistry(
            UnavailableCffiHttpEngine.Instance, null, _ => wire);
        var pipeline = new SourceTransportPipeline(
            registry, UnavailableCffiHttpEngine.Instance, new NullPolicyFactory());
        var readiness = new SourceReadiness();
        readiness.Initialize(() => Task.CompletedTask);
        var jars = new CookieJarProvider([NafezlySource.Instance]);

        return new NafezlyFetcher(new NullPolicyFactory(), jars, readiness, pipeline);
    }

    private static HttpResponseMessage RateLimited(TimeSpan? delta) =>
        RateLimited(delta is { } d
            ? d.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)
            : null);

    private static HttpResponseMessage RateLimited(DateTimeOffset? retryAt) =>
        RateLimited(retryAt is { } at
            ? at.ToString("R", CultureInfo.InvariantCulture)
            : null);

    private static HttpResponseMessage RateLimited(string? retryAfter)
    {
        var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("slow down", Encoding.UTF8, "text/plain"),
        };
        if (retryAfter is not null)
        {
            response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
        }

        return response;
    }

    private static HttpResponseMessage Ok(string html) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(html, Encoding.UTF8, "text/html"),
    };

    /// <summary>Replays a scripted response queue; records how many sends it served.</summary>
    private sealed class QueueHandler : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _script;

        public QueueHandler(IEnumerable<HttpResponseMessage> script) =>
            _script = new Queue<HttpResponseMessage>(script);

        public int Count { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            return Task.FromResult(_script.Count > 0
                ? _script.Dequeue()
                : new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
    }

    /// <summary>Policy factory whose clients are never used (pipeline path owns the wire).</summary>
    private sealed class NullPolicyFactory : IHttpClientPolicyFactory
    {
        public HttpClient Create(ISourceDescriptor descriptor, SourceHttpClientOptions options) =>
            new(new QueueHandler([]));
    }
}
