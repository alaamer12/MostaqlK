using System.Buffers;
using System.Net;
using System.Net.Sockets;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Buffers;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http.Transport;

/// <summary>
/// The managed-HTTP baseline rung: one pooled <see cref="HttpMessageInvoker"/> per source built on a
/// hardened <see cref="SocketsHttpHandler"/> — HTTP/2 preferred (ALPN-negotiated, HTTP/1.1
/// fallback, multiple HTTP/2 connections), <see cref="DecompressionMethods.All"/>, 5-minute pooled
/// connection lifetime, 2-minute idle timeout, max 16 connections per server, socket-level SSRF
/// <c>ConnectCallback</c>, redirects NEVER followed (the pipeline owns the ≤3-hop approved-redirect
/// ladder), and the source descriptor's browser headers plus <c>Sec-CH-UA*</c>/<c>Sec-Fetch-*</c>
/// hints so the wire shape matches a real navigation. Errors are values (<see cref="Result{T}.Err"/>),
/// never thrown across the plugin boundary except cancellation.
/// </summary>
public sealed class RequestsTransportPlugin : ITransportPlugin, IDisposable
{
    private const int DefaultMaxConnectionsPerServer = 16;
    private static readonly Version Http2 = new(2, 0);

    private readonly ISourceDescriptor _descriptor;
    private readonly Lazy<HttpMessageInvoker> _invoker;
    private readonly HttpMessageHandler? _handlerOverride;
    private readonly bool _rejectPrivateDestinations = true;

    public RequestsTransportPlugin(ISourceDescriptor descriptor)
    {
        _descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
        _invoker = new Lazy<HttpMessageInvoker>(CreateInvoker, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>
    /// Test seam (InternalsVisibleTo): allows loopback contract tests to exercise the real
    /// <see cref="SocketsHttpHandler"/> while production always enforces SSRF rejection.
    /// </summary>
    internal RequestsTransportPlugin(ISourceDescriptor descriptor, PlainBool rejectPrivateDestinations)
    {
        _descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
        _rejectPrivateDestinations = rejectPrivateDestinations.Value;
        _invoker = new Lazy<HttpMessageInvoker>(CreateInvoker, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>
    /// Test seam (InternalsVisibleTo): injects a stub <see cref="HttpMessageHandler"/> so contract
    /// tests can script wire responses without loopback sockets. Production always uses the
    /// public ctor and the hardened <see cref="SocketsHttpHandler"/> below.
    /// </summary>
    internal RequestsTransportPlugin(ISourceDescriptor descriptor, HttpMessageHandler handler)
    {
        _descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
        _handlerOverride = handler ?? throw new ArgumentNullException(nameof(handler));
        _invoker = new Lazy<HttpMessageInvoker>(CreateInvoker, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <inheritdoc />
    public EffectiveTransportTier Tier => EffectiveTransportTier.Requests;

    /// <inheritdoc />
    public TransportCostUnits CostUnits { get; } = TransportCostUnits.From(PlainInt.From(1));

    /// <inheritdoc />
    public PlainBool IsAvailable => PlainBool.True;

    /// <inheritdoc />
    public NonNegativeInt MaxRetries { get; } = NonNegativeInt.From(PlainInt.From(2));

    /// <inheritdoc />
    public async Task<Result<TransportSendResponse>> SendAsync(
        ISourceDescriptor descriptor,
        TransportSendRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            using var message = new HttpRequestMessage(request.Method, request.Url)
            {
                Version = Http2,
                VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            };

            if (request.Body is { Length: > 0 } body)
            {
                message.Content = new ByteArrayContent(body);
            }

            ApplyHeaders(message, request, _descriptor);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(request.Timeout);
            using var response = await _invoker.Value
                .SendAsync(message, timeoutCts.Token)
                .ConfigureAwait(false);

            var headers = response.Headers
                .SelectMany(pair => pair.Value.Select(value => new KeyValuePair<string, string>(pair.Key, value)))
                .Concat(response.Content.Headers
                    .SelectMany(pair => pair.Value.Select(value => new KeyValuePair<string, string>(pair.Key, value))))
                .ToArray();

            if (response.Content.Headers.ContentLength is { } declared && declared > request.MaxBodyBytes.Value)
            {
                return Result<TransportSendResponse>.Err(TransportErrors.ResponseTooLarge(
                    HttpUrl.From(PlainString.From(request.Url.AbsoluteUri)),
                    ByteSize.From(PlainLong.From(declared))));
            }

            var payload = await ReadBoundedAsync(response, request.Url, request.MaxBodyBytes, timeoutCts.Token)
                .ConfigureAwait(false);
            if (payload.IsError.Value)
            {
                return Result<TransportSendResponse>.Err(payload.Error);
            }

            return Result<TransportSendResponse>.Ok(new TransportSendResponse(
                HttpStatusCodeValue.From(PlainInt.From((int)response.StatusCode)),
                headers,
                payload.Value));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            return Result<TransportSendResponse>.Err(HttpErrors.Timeout(
                HttpUrl.From(PlainString.From(request.Url.AbsoluteUri)), ex, _descriptor.DisplayNameLatin));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or SocketException)
        {
            return Result<TransportSendResponse>.Err(HttpErrors.RequestFailed(
                HttpUrl.From(PlainString.From(request.Url.AbsoluteUri)), ex, _descriptor.DisplayNameLatin));
        }
    }

    private static async Task<Result<byte[]>> ReadBoundedAsync(
        HttpResponseMessage response,
        Uri requestUrl,
        PositiveLong maximumBytes,
        CancellationToken cancellationToken)
    {
        // The stream is owned by the response content — disposed with `using var response` upstream.
        var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var output = PooledStreamFactory.GetStream("transport.requests.read");
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            long total = 0;
            int read;
            while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > maximumBytes.Value)
                {
                    return Result<byte[]>.Err(TransportErrors.ResponseTooLarge(
                        HttpUrl.From(PlainString.From(requestUrl.AbsoluteUri)),
                        ByteSize.From(PlainLong.From(total))));
                }

                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            return Result<byte[]>.Ok(output.ToArray());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_invoker.IsValueCreated)
        {
            _invoker.Value.Dispose();
        }
    }

    private HttpMessageInvoker CreateInvoker()
    {
        var handler = _handlerOverride ?? HttpClientPolicyFactory.CreateHardenedSocketsHandler(
            allowAutoRedirect: false,
            rejectPrivateDestinations: _rejectPrivateDestinations,
            maxConnectionsPerServer: DefaultMaxConnectionsPerServer);
        return new HttpMessageInvoker(handler, disposeHandler: true);
    }

    private static void ApplyHeaders(HttpRequestMessage message, TransportSendRequest request, ISourceDescriptor descriptor)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in request.Headers)
        {
            if (message.Headers.TryAddWithoutValidation(pair.Key, pair.Value))
            {
                seen.Add(pair.Key);
            }
            else
            {
                message.Content?.Headers.TryAddWithoutValidation(pair.Key, pair.Value);
            }
        }

        AddIfAbsent(message, seen, "User-Agent", descriptor.UserAgent.Value);
        AddIfAbsent(message, seen, "Accept", descriptor.AcceptHeader.Value);
        AddIfAbsent(message, seen, "Accept-Language", descriptor.AcceptLanguageHeader.Value);

        // Browser navigation hints — added only when the caller did not supply them, so fetchers
        // keep full control while bare pipeline sends still look like a real document request.
        if (request.Method == HttpMethod.Get)
        {
            AddIfAbsent(message, seen, "Sec-Fetch-Dest", "document");
            AddIfAbsent(message, seen, "Sec-Fetch-Mode", "navigate");
            AddIfAbsent(message, seen, "Sec-Fetch-Site", "same-origin");
            AddIfAbsent(message, seen, "Sec-Fetch-User", "?1");
            AddIfAbsent(message, seen, "sec-ch-ua", "\"Chromium\";v=\"131\", \"Not_A Brand\";v=\"24\"");
            AddIfAbsent(message, seen, "sec-ch-ua-mobile", "?0");
            AddIfAbsent(message, seen, "sec-ch-ua-platform", "\"Windows\"");
            AddIfAbsent(message, seen, "Upgrade-Insecure-Requests", "1");
        }
    }

    private static void AddIfAbsent(HttpRequestMessage message, HashSet<string> seen, string name, string value)
    {
        if (seen.Add(name))
        {
            message.Headers.TryAddWithoutValidation(name, value);
        }
    }
}
