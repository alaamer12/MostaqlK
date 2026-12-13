using System.Net;
using System.Net.Http.Headers;
using System.Text;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.TestSupport.Generators;

namespace MostaqlK.Engine.Tests;

public sealed class SourceHttpRequestBoundaryTests
{
    [Theory]
    [InlineData("mostaql")]
    [InlineData("nafezly")]
    public async Task Every_redirect_send_acquires_its_own_request_permit(string source) // boundary: xUnit MemberData supplies raw literals
    {
        var descriptor = Source(source);
        var gate = new RecordingGate();
        var factory = new GateHttpClientFactory(gate, new StubHandler((request, _) =>
        {
            if (string.Equals(request.RequestUri?.AbsolutePath, "/final", StringComparison.Ordinal))
            {
                return Task.FromResult(Ok("safe response"));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)
            {
                Headers = { Location = new Uri("/final", UriKind.Relative) },
            });
        }));
        factory.SetCurrentRequestKind(descriptor.Id, SourceRequestKind.Discovery);
        using var fetcher = CreateFetcher(source, factory, CreateJars(descriptor));

        var result = await fetcher.GetStringAsync(UrlFixtureGenerator.StartUrl(descriptor), CancellationToken.None);

        Assert.True(result.IsOk.Value);
        Assert.Equal("safe response", result.Value);
        Assert.Equal(2, gate.Kinds.Count);
        Assert.All(gate.Kinds, kind => Assert.Equal(SourceRequestKind.Discovery, kind));
    }

    [Fact]
    public async Task Nafezly_429_retry_acquires_a_new_request_permit()
    {
        var descriptor = NafezlySource.Instance;
        var gate = new RecordingGate();
        var requests = 0;
        var factory = new GateHttpClientFactory(gate, new StubHandler((_, _) =>
        {
            requests++;
            if (requests == 1)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMilliseconds(1)) },
                });
            }

            return Task.FromResult(Ok("retried response"));
        }));
        factory.SetCurrentRequestKind(descriptor.Id, SourceRequestKind.Work);
        using var fetcher = new NafezlyFetcher(factory, CreateJars(descriptor), ReadyReadiness());

        var result = await fetcher.GetStringAsync(HttpUrl.From(PlainString.From(UrlFixtureGenerator.StartUrl(descriptor))), CancellationToken.None);

        Assert.True(result.IsOk.Value);
        Assert.Equal("retried response", result.Value.Value);
        Assert.Equal(2, requests);
        Assert.Equal(2, gate.Kinds.Count);
        Assert.All(gate.Kinds, kind => Assert.Equal(SourceRequestKind.Work, kind));
    }

    [Fact]
    public async Task Attachment_redirect_uses_both_canonical_gate_and_explicit_limiter()
    {
        var descriptor = MostaqlSource.Instance;
        var gate = new RecordingGate();
        var handler = new StubHandler((request, _) =>
        {
            if (string.Equals(request.RequestUri?.AbsolutePath, "/file/1", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)
                {
                    Headers = { Location = new Uri(UrlFixtureGenerator.MostaqlFileRedirectUrl) },
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("hello")),
            });
        });
        var factory = new GateHttpClientFactory(gate, handler);
        factory.SetCurrentRequestKind(descriptor.Id, SourceRequestKind.Work);
        var limiter = new TokenBucketRateLimiter(RateLimitRpm.From(PlainInt.From(2)), safeRequests: PlainBool.False)
        {
            RefillPerSecond = PositiveDouble.From(PlainDouble.From(1e-9)),
        };
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-request-boundary-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var service = new AssetDownloadService(
                factory,
                new SourceRegistry([descriptor]),
                CreateJars(descriptor),
                ReadyReadiness(),
                new AssetDownloadOptions { AttachmentDirectory = FilePathBrand.From(PlainString.From(directory)) });
            var asset = new Asset
            {
                FileName = PlainString.From("brief.pdf"),
                RawUrl = NonEmptyString.From(PlainString.From(UrlFixtureGenerator.MostaqlFileUrl)),
            };

            var result = await service.ResolveAsync(descriptor.Id, asset, limiter);

            Assert.Equal(AttachmentStatus.Downloaded, result.Status);
            Assert.Equal(2, handler.RequestCount.Value);
            Assert.Equal(2, gate.Kinds.Count);
            Assert.InRange(limiter.AvailableTokens.Value, 0, 0.0001);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static ISourceDescriptor Source(string source) => source switch
    {
        "mostaql" => MostaqlSource.Instance,
        "nafezly" => NafezlySource.Instance,
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    private static CookieJarProvider CreateJars(ISourceDescriptor descriptor)
    {
        var jars = new CookieJarProvider([descriptor]);
        jars.For(descriptor.Id).SecureProvider = () => SecretCookie.From(PlainString.From("session=secret"));
        return jars;
    }

    private static SourceReadiness ReadyReadiness()
    {
        var readiness = new SourceReadiness();
        readiness.Initialize(() => Task.CompletedTask);
        return readiness;
    }

    private static FetcherHarness CreateFetcher(string source, IHttpClientPolicyFactory factory, ICookieJarProvider jars)
    {
        var readiness = ReadyReadiness();
        if (string.Equals(source, "mostaql", StringComparison.Ordinal))
        {
            var fetcher = new MostaqlFetcher(factory, jars, readiness);
            return new FetcherHarness(async (url, ct) =>
            {
                var r = await fetcher.GetStringAsync(HttpUrl.From(PlainString.From(url)), ct);
                return r.IsOk.Value ? MostaqlK.Core.Result<string>.Ok(r.Value.Value) : MostaqlK.Core.Result<string>.Err(r.Error);
            }, fetcher);
        }

        var nafezly = new NafezlyFetcher(factory, jars, readiness);
        return new FetcherHarness(async (url, ct) =>
        {
            var r = await nafezly.GetStringAsync(HttpUrl.From(PlainString.From(url)), ct);
            return r.IsOk.Value ? MostaqlK.Core.Result<string>.Ok(r.Value.Value) : MostaqlK.Core.Result<string>.Err(r.Error);
        }, nafezly);
    }

    private static HttpResponseMessage Ok(string content) => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(Encoding.UTF8.GetBytes(content)),
    };

    private sealed class RecordingGate : ISourceRequestGate
    {
        public List<SourceRequestKind> Kinds { get; } = [];

        public Task WaitAsync(SourceRequestKind kind, CancellationToken cancellationToken = default)
        {
            Kinds.Add(kind);
            return Task.CompletedTask;
        }
    }

    private sealed class GateHttpClientFactory(ISourceRequestGate gate, HttpMessageHandler handler) : IHttpClientPolicyFactory
    {
        private SourceRequestKind _kind = SourceRequestKind.Work;

        public HttpClient Create(ISourceDescriptor descriptor) => Create(descriptor, new SourceHttpClientOptions());

        public HttpClient Create(ISourceDescriptor descriptor, SourceHttpClientOptions options) => new(handler);

        public ISourceRequestGate GetRequestGate(SourceId source) => gate;

        public void SetCurrentRequestKind(SourceId source, SourceRequestKind kind) => _kind = kind;

        public SourceRequestKind GetCurrentRequestKind(SourceId source) => _kind;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        private int _requestCount;
        public NonNegativeInt RequestCount => NonNegativeInt.From(PlainInt.From(_requestCount));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _requestCount++;
            return send(request, cancellationToken);
        }
    }

    private sealed record FetcherHarness(
        Func<string, CancellationToken, Task<global::MostaqlK.Core.Result<string>>> GetStringAsync,
        IDisposable Owned) : IDisposable
    {
        public void Dispose() => Owned.Dispose();
    }
}
