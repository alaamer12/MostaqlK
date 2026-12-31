using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using MostaqlK.Core.Sources;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http;

/// <summary>Which reserved request budget an actual HTTP send belongs to.</summary>
public enum SourceRequestKind
{
    Discovery,
    Work,
}

/// <summary>Per-source admission control invoked immediately before every actual HTTP send.</summary>
public interface ISourceRequestGate
{
    public Task WaitAsync(SourceRequestKind kind, CancellationToken cancellationToken = default);
}

/// <summary>
/// Builds a source's <see cref="HttpClient"/> from the values the descriptor supplies, so the
/// per-site request headers (the bot-filter <c>User-Agent</c>, <c>Accept</c>, <c>Accept-Language</c>)
/// live in the source module and never as inline literals in the DI wiring. The mostaql client is
/// seeded with the exact headers the app sends today, so bot-filter behavior is unchanged.
/// </summary>
public interface IHttpClientPolicyFactory
{
    /// <summary>An <see cref="HttpClient"/> carrying <paramref name="descriptor"/>'s default request headers.</summary>
    public HttpClient Create(ISourceDescriptor descriptor) => Create(descriptor, new SourceHttpClientOptions());

    public HttpClient Create(ISourceDescriptor descriptor, SourceHttpClientOptions options);

    /// <summary>
    /// A descriptor-free client for host-level calls. Hosts must use this — never
    /// <c>SourceRegistry.Get(LegacyDefaultSource)</c> — when no concrete source is
    /// guaranteed to be registered, so an unmounted source cannot crash startup.
    /// </summary>
    public HttpClient CreateNeutral() => SharedNeutralClient.Value;

    private static readonly Lazy<HttpClient> SharedNeutralClient = new(
        () => new HttpClient(HttpClientPolicyFactory.CreateHardenedSocketsHandler(
            allowAutoRedirect: true,
            rejectPrivateDestinations: false)),
        LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Registers the Admin runtime's per-source request gate. Desktop hosts leave this unset.</summary>
    public void RegisterRequestGate(SourceId source, ISourceRequestGate gate) { }

    public ISourceRequestGate? GetRequestGate(SourceId source) => null;

    /// <summary>Marks the logical operation whose actual sends must use the given reserved budget.</summary>
    public void SetCurrentRequestKind(SourceId source, SourceRequestKind kind) { }

    public SourceRequestKind GetCurrentRequestKind(SourceId source) => SourceRequestKind.Work;
}

/// <inheritdoc cref="IHttpClientPolicyFactory"/>
public sealed class HttpClientPolicyFactory : IHttpClientPolicyFactory
{
    /// <summary>Default max HTTP connections per server on hardened pooled handlers.</summary>
    public const int DefaultMaxConnectionsPerServer = 16;

    private static readonly TimeSpan DefaultPooledConnectionLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan DefaultPooledConnectionIdleTimeout = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<SourceId, ISourceRequestGate> _requestGates = new();
    private readonly AsyncLocal<RequestScope?> _currentRequest = new();

    /// <summary>
    /// Creates the canonical hardened <see cref="SocketsHttpHandler"/> shared by policy clients
    /// and <c>RequestsTransportPlugin</c>: multiple HTTP/2 connections, bounded connection lifetime
    /// and idle timeout, automatic decompression, and optional socket-level SSRF protection.
    /// </summary>
    public static SocketsHttpHandler CreateHardenedSocketsHandler(
        bool allowAutoRedirect,
        bool rejectPrivateDestinations,
        int maxConnectionsPerServer = DefaultMaxConnectionsPerServer)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = allowAutoRedirect,
            AutomaticDecompression = DecompressionMethods.All,
            EnableMultipleHttp2Connections = true,
            PooledConnectionLifetime = DefaultPooledConnectionLifetime,
            PooledConnectionIdleTimeout = DefaultPooledConnectionIdleTimeout,
            MaxConnectionsPerServer = Math.Max(1, maxConnectionsPerServer),
        };

        if (rejectPrivateDestinations)
        {
            handler.ConnectCallback = async (context, cancellationToken) =>
            {
                var endpoint = context.DnsEndPoint;
                var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, AddressFamily.Unspecified, cancellationToken).ConfigureAwait(false);
                if (addresses.Length == 0 || addresses.Any(address => !PublicNetworkPolicy.IsPublicAddress(address).Value))
                {
                    throw new NonPublicDestinationException();
                }

                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(addresses, endpoint.Port, cancellationToken).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            };
        }

        return handler;
    }

    public HttpClient Create(ISourceDescriptor descriptor) => Create(descriptor, new SourceHttpClientOptions());

    public HttpClient Create(ISourceDescriptor descriptor, SourceHttpClientOptions options)
    {
        var handler = CreateHardenedSocketsHandler(
            options.EffectiveAllowAutoRedirect.Value,
            options.RejectPrivateDestinations.Value);

        var http = new HttpClient(handler);
        if (options.Timeout is { } timeout)
        {
            http.Timeout = timeout;
        }
        http.DefaultRequestHeaders.UserAgent.ParseAdd(descriptor.UserAgent.Value);
        http.DefaultRequestHeaders.Accept.ParseAdd(descriptor.AcceptHeader.Value);
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd(descriptor.AcceptLanguageHeader.Value);
        return http;
    }

    public void RegisterRequestGate(SourceId source, ISourceRequestGate gate)
        => _requestGates[source] = gate ?? throw new ArgumentNullException(nameof(gate));

    public ISourceRequestGate? GetRequestGate(SourceId source)
        => _requestGates.GetValueOrDefault(source);

    public void SetCurrentRequestKind(SourceId source, SourceRequestKind kind)
        => _currentRequest.Value = new RequestScope(source, kind);

    public SourceRequestKind GetCurrentRequestKind(SourceId source)
        => _currentRequest.Value is { } scope && scope.Source == source
            ? scope.Kind
            : SourceRequestKind.Work;

    private sealed record RequestScope(SourceId Source, SourceRequestKind Kind);
}

/// <summary>A rejected source URL/redirect. Security violations become safe attachment outcomes.</summary>
internal sealed class SourceHttpRequestException : HttpRequestException
{
    public SourceHttpRequestException(string message, PlainBool securityViolation, Exception? innerException = null)
        : base(message, innerException)
    {
        IsSecurityViolation = securityViolation;
    }

    public SourceHttpRequestException() : base()
    {
    }

    public SourceHttpRequestException(HttpRequestError httpRequestError, string? message = null, Exception? inner = null, HttpStatusCode? statusCode = null) : base(httpRequestError, message, inner, statusCode)
    {
    }

    public SourceHttpRequestException(string? message) : base(message)
    {
    }

    public SourceHttpRequestException(string? message, Exception? inner) : base(message, inner)
    {
    }

    public SourceHttpRequestException(string? message, Exception? inner, HttpStatusCode? statusCode) : base(message, inner, statusCode)
    {
    }

    public PlainBool IsSecurityViolation { get; }
}

/// <summary>
/// Canonical source HTTP executor: validates the initial URL and every redirect, attaches a source
/// cookie only over HTTPS, and asks the registered request gate for one permit immediately before
/// each actual send. Source fetchers and attachment downloads therefore share one security and
/// rate-boundary implementation instead of maintaining three copies.
/// </summary>
public sealed class SourceHttpRequestExecutor
{
    private readonly HttpClient _client;
    private readonly ISourceDescriptor _descriptor;
    private readonly IHttpClientPolicyFactory _requestPolicies;
    private readonly SecretCookie? _cookieHeader;
    private readonly NonNegativeInt _maxRedirects;
    private readonly Func<CancellationToken, Task>? _beforeSend;
    private readonly Func<Uri, bool>? _additionalUriApproval;
    private readonly Version? _version;
    private readonly HttpVersionPolicy _versionPolicy;

    public SourceHttpRequestExecutor(
        HttpClient client,
        ISourceDescriptor descriptor,
        IHttpClientPolicyFactory requestPolicies,
        SecretCookie? cookieHeader = null,
        NonNegativeInt? maxRedirects = null,
        Func<CancellationToken, Task>? beforeSend = null,
        Version? version = null,
        HttpVersionPolicy versionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        Func<Uri, bool>? additionalUriApproval = null)
    {
        _client = client;
        _descriptor = descriptor;
        _requestPolicies = requestPolicies;
        _cookieHeader = cookieHeader;
        _maxRedirects = maxRedirects ?? NonNegativeInt.From(PlainInt.From(3));
        _beforeSend = beforeSend;
        _version = version;
        _versionPolicy = versionPolicy;
        _additionalUriApproval = additionalUriApproval;
    }

    public static Uri RequireApprovedUri(ISourceDescriptor descriptor, HttpUrl url) =>
        RequireApprovedUri(descriptor, url, additionalUriApproval: null);

    private static Uri RequireApprovedUri(
        ISourceDescriptor descriptor,
        HttpUrl url,
        Func<Uri, bool>? additionalUriApproval)
    {
        if (!Uri.TryCreate(url.Primitive.Value, UriKind.Absolute, out var uri)
            || !(IsApprovedUri(descriptor, uri) || additionalUriApproval?.Invoke(uri) == true))
        {
            throw new SourceHttpRequestException(
                $"The URL is not an approved HTTP(S) URL for {descriptor.DisplayNameAr}.",
                PlainBool.True);
        }

        return uri;
    }

    private bool IsUriAllowed(Uri uri) =>
        IsApprovedUri(_descriptor, uri) || _additionalUriApproval?.Invoke(uri) == true;

    public async Task<HttpResponseMessage> SendAsync(
        HttpUrl url,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken)
    {
        var currentUri = RequireApprovedUri(_descriptor, url, _additionalUriApproval);
        if (_cookieHeader is not null && !IsHttps(currentUri))
        {
            throw new SourceHttpRequestException(
                $"Authenticated {_descriptor.DisplayNameAr} page requests require HTTPS.",
                PlainBool.True);
        }

        for (var redirects = 0; redirects <= _maxRedirects.Value; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
            if (_version is not null)
            {
                request.Version = _version;
                request.VersionPolicy = _versionPolicy;
            }

            if (_cookieHeader is { } secretCookie && IsHttps(currentUri))
            {
                request.Headers.TryAddWithoutValidation("Cookie", secretCookie.ExposeSecretForBoundary().Value);
            }

            if (_beforeSend is not null)
            {
                await _beforeSend(cancellationToken).ConfigureAwait(false);
            }

            if (_requestPolicies.GetRequestGate(_descriptor.Id) is { } gate)
            {
                await gate.WaitAsync(_requestPolicies.GetCurrentRequestKind(_descriptor.Id), cancellationToken).ConfigureAwait(false);
            }

            InteractionLogger.Request(PlainString.From(_descriptor.Id.ToString()), PlainString.From(HttpMethod.Get.Method), PlainString.From(currentUri.ToString()));
            var response = await _client.SendAsync(request, completionOption, cancellationToken).ConfigureAwait(false);
            if (IsRedirect(response.StatusCode))
            {
                using (response)
                {
                    currentUri = RequireApprovedRedirect(currentUri, response, redirects);
                }

                continue;
            }

            return response;
        }

        throw new SourceHttpRequestException(
            "The source redirect was invalid or exceeded the redirect limit.",
            PlainBool.True);
    }

    private Uri RequireApprovedRedirect(Uri currentUri, HttpResponseMessage response, int redirects)
    {
        if (redirects >= _maxRedirects.Value || response.Headers.Location is null
            || !Uri.TryCreate(currentUri, response.Headers.Location, out var nextUri))
        {
            throw new SourceHttpRequestException(
                "The source redirect was invalid or exceeded the redirect limit.",
                PlainBool.True);
        }

        if (IsHttps(currentUri) && IsHttp(nextUri))
        {
            throw new SourceHttpRequestException(
                "The source redirect downgraded from HTTPS to HTTP.",
                PlainBool.True);
        }

        if (!IsUriAllowed(nextUri))
        {
            throw new SourceHttpRequestException(
                "The source redirect was not approved for this source.",
                PlainBool.True);
        }

        return nextUri;
    }

    private static bool IsApprovedUri(ISourceDescriptor descriptor, Uri uri)
        => HttpUrl.TryFrom(PlainString.From(uri.AbsoluteUri), out var httpUrl)
            && descriptor.IsSameSiteUrl(httpUrl).Value;

    private static bool IsHttp(Uri uri)
        => string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);

    private static bool IsHttps(Uri uri)
        => string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static bool IsRedirect(HttpStatusCode statusCode)
        => statusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;
}
