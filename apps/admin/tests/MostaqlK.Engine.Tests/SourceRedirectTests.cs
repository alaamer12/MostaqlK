using System.Net;
using System.Text;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class SourceRedirectTests
{
    [Theory]
    [InlineData("mostaql")]
    [InlineData("nafezly")]
    public async Task Cross_host_redirect_is_rejected_before_second_request_and_cookie_is_not_forwarded(string source) // boundary: xUnit MemberData supplies raw literals
    {
        var descriptor = GetDescriptor(source);
        var jars = CreateJars(descriptor);
        var requests = new List<RequestSnapshot>();
        var handler = new StubHandler((request, _) =>
        {
            requests.Add(Snapshot(request));
            if (string.Equals(request.RequestUri?.Host, "attacker.example", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(OkResponse("attacker response"));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)
            {
                Headers = { Location = new Uri(UrlFixtureGenerator.AttackerRedirectUrl) },
            });
        });
        var factory = new StubHttpClientFactory(handler);
        using var fetcher = CreateFetcher(source, factory, jars);

        var result = await fetcher.GetString(GetStartUrl(descriptor), CancellationToken.None);

        Assert.True(result.IsError.Value);
        Assert.Contains("redirect", result.Error.InternalMessage.Value, StringComparison.OrdinalIgnoreCase);
        var request = Assert.Single(requests);
        Assert.Equal(descriptor.Domain.ToString(), request.Uri.Host);
        Assert.Equal("session=secret", request.Cookie);
        Assert.NotNull(factory.LastOptions);
        Assert.Equal(PlainBool.False, factory.LastOptions.AllowAutoRedirect);
        Assert.True(factory.LastOptions.RejectPrivateDestinations.Value);
    }

    [Theory]
    [InlineData("mostaql")]
    [InlineData("nafezly")]
    public async Task Safe_same_host_redirect_is_followed_with_cookie(string source) // boundary: xUnit MemberData supplies raw literals
    {
        var descriptor = GetDescriptor(source);
        var jars = CreateJars(descriptor);
        var requests = new List<RequestSnapshot>();
        var handler = new StubHandler((request, _) =>
        {
            requests.Add(Snapshot(request));
            if (string.Equals(request.RequestUri?.AbsolutePath, "/final", StringComparison.Ordinal))
            {
                return Task.FromResult(OkResponse("safe response"));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)
            {
                Headers = { Location = new Uri("/final", UriKind.Relative) },
            });
        });
        using var fetcher = CreateFetcher(source, new StubHttpClientFactory(handler), jars);

        var result = await fetcher.GetString(GetStartUrl(descriptor), CancellationToken.None);

        Assert.True(result.IsOk.Value);
        Assert.Equal("safe response", result.Value);
        Assert.Equal(2, requests.Count);
        Assert.All(requests, request =>
        {
            Assert.Equal(descriptor.Domain.ToString(), request.Uri.Host);
            Assert.Equal("session=secret", request.Cookie);
        });
        Assert.Equal("/final", requests[^1].Uri.AbsolutePath);
    }

    [Theory]
    [InlineData("mostaql")]
    [InlineData("nafezly")]
    public async Task Https_to_http_redirect_is_rejected_without_second_request(string source) // boundary: xUnit MemberData supplies raw literals
    {
        var descriptor = GetDescriptor(source);
        var jars = CreateJars(descriptor);
        var requests = new List<RequestSnapshot>();
        var handler = new StubHandler((request, _) =>
        {
            requests.Add(Snapshot(request));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)
            {
                Headers = { Location = new Uri(UrlFixtureGenerator.HttpFinalUrl(descriptor)) },
            });
        });
        using var fetcher = CreateFetcher(source, new StubHttpClientFactory(handler), jars);

        var result = await fetcher.GetString(GetStartUrl(descriptor), CancellationToken.None);

        Assert.True(result.IsError.Value);
        Assert.Contains("downgraded", result.Error.InternalMessage.Value, StringComparison.OrdinalIgnoreCase);
        var request = Assert.Single(requests);
        Assert.Equal(Uri.UriSchemeHttps, request.Uri.Scheme);
        Assert.Equal("session=secret", request.Cookie);
    }

    [Theory]
    [InlineData("mostaql")]
    [InlineData("nafezly")]
    public async Task Redirect_with_user_info_is_rejected_without_second_request(string source) // boundary: xUnit MemberData supplies raw literals
    {
        var descriptor = GetDescriptor(source);
        var jars = CreateJars(descriptor);
        var requests = new List<RequestSnapshot>();
        var handler = new StubHandler((request, _) =>
        {
            requests.Add(Snapshot(request));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)
            {
                Headers = { Location = new Uri(UrlFixtureGenerator.UserInfoFinalUrl(descriptor)) },
            });
        });
        using var fetcher = CreateFetcher(source, new StubHttpClientFactory(handler), jars);

        var result = await fetcher.GetString(GetStartUrl(descriptor), CancellationToken.None);

        Assert.True(result.IsError.Value);
        Assert.Contains("redirect", result.Error.InternalMessage.Value, StringComparison.OrdinalIgnoreCase);
        Assert.Single(requests);
    }

    [Theory]
    [InlineData("mostaql")]
    [InlineData("nafezly")]
    public async Task Redirect_chain_is_bounded(string source) // boundary: xUnit MemberData supplies raw literals
    {
        var descriptor = GetDescriptor(source);
        var jars = CreateJars(descriptor);
        var requests = new List<RequestSnapshot>();
        var handler = new StubHandler((request, _) =>
        {
            requests.Add(Snapshot(request));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)
            {
                Headers = { Location = new Uri($"/redirect/{requests.Count}", UriKind.Relative) },
            });
        });
        using var fetcher = CreateFetcher(source, new StubHttpClientFactory(handler), jars);

        var result = await fetcher.GetString(GetStartUrl(descriptor), CancellationToken.None);

        Assert.True(result.IsError.Value);
        Assert.Contains("redirect limit", result.Error.InternalMessage.Value, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(4, requests.Count);
    }

    [Theory]
    [InlineData("mostaql")]
    [InlineData("nafezly")]
    public async Task Unapproved_initial_url_sends_no_request_and_loads_no_cookie(string source) // boundary: xUnit MemberData supplies raw literals
    {
        var descriptor = GetDescriptor(source);
        var jars = new CookieJarProvider([descriptor]);
        var cookieLoads = 0;
        jars.For(descriptor.Id).SecureProvider = () => { cookieLoads++; return SecretCookie.From(PlainString.From("session=secret")); };
        var handler = new StubHandler((_, _) => throw new InvalidOperationException("Network must not be called."));
        using var fetcher = CreateFetcher(source, new StubHttpClientFactory(handler), jars);

        var result = await fetcher.GetString(UrlFixtureGenerator.AttackerSubdomainStartUrl(descriptor), CancellationToken.None);

        Assert.True(result.IsError.Value);
        Assert.Equal(0, handler.RequestCount.Value);
        Assert.Equal(0, cookieLoads);
    }

    private static ISourceDescriptor GetDescriptor(string source) => source switch
    {
        "mostaql" => MostaqlSource.Instance,
        "nafezly" => NafezlySource.Instance,
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    private static string GetStartUrl(ISourceDescriptor descriptor) => UrlFixtureGenerator.StartUrl(descriptor);

    private static CookieJarProvider CreateJars(ISourceDescriptor descriptor)
    {
        var jars = new CookieJarProvider([descriptor]);
        jars.For(descriptor.Id).SecureProvider = () => SecretCookie.From(PlainString.From("session=secret"));
        return jars;
    }

    private static FetcherHarness CreateFetcher(string source, IHttpClientPolicyFactory factory, ICookieJarProvider jars)
    {
        var readiness = new SourceReadiness();
        readiness.Initialize(() => Task.CompletedTask);
        if (string.Equals(source, "mostaql", StringComparison.Ordinal))
        {
            var fetcher = new MostaqlFetcher(factory, jars, readiness);
            return new FetcherHarness(async (url, ct) =>
            {
                var r = await fetcher.GetStringAsync(HttpUrl.From(PlainString.From(url)), ct);
                return r.IsOk.Value ? Result<string>.Ok(r.Value.Value) : Result<string>.Err(r.Error);
            }, fetcher);
        }

        if (string.Equals(source, "nafezly", StringComparison.Ordinal))
        {
            var nafezly = new NafezlyFetcher(factory, jars, readiness);
            return new FetcherHarness(async (url, ct) =>
            {
                var r = await nafezly.GetStringAsync(HttpUrl.From(PlainString.From(url)), ct);
                return r.IsOk.Value ? Result<string>.Ok(r.Value.Value) : Result<string>.Err(r.Error);
            }, nafezly);
        }

        throw new ArgumentOutOfRangeException(nameof(source));
    }

    private static HttpResponseMessage OkResponse(string content) => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(Encoding.UTF8.GetBytes(content)),
    };

    private static RequestSnapshot Snapshot(HttpRequestMessage request)
    {
        var cookie = request.Headers.TryGetValues("Cookie", out var values)
            ? string.Join(";", values)
            : null;
        return new RequestSnapshot(request.RequestUri!, cookie);
    }

    private sealed record RequestSnapshot(Uri Uri, string? Cookie);

    private sealed record FetcherHarness(
        Func<string, CancellationToken, Task<Result<string>>> GetString,
        IDisposable Owned) : IDisposable
    {
        public void Dispose() => Owned.Dispose();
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

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientPolicyFactory
    {
        public SourceHttpClientOptions? LastOptions { get; private set; }

        public HttpClient Create(ISourceDescriptor descriptor) => Create(descriptor, new SourceHttpClientOptions());

        public HttpClient Create(ISourceDescriptor descriptor, SourceHttpClientOptions options)
        {
            LastOptions = options;
            return new HttpClient(handler);
        }
    }
}
