using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http.Transport;

/// <summary>
/// The managed-HTTP baseline rung: one pooled <see cref="HttpClient"/> per source built on a
/// hardened <see cref="SocketsHttpHandler"/> — HTTP/2 preferred (ALPN-negotiated, HTTP/1.1
/// fallback), <see cref="DecompressionMethods.All"/>, 5-minute pooled connection lifetime,
/// redirects NEVER followed (the pipeline owns the ≤3-hop approved-redirect ladder), and the
/// source descriptor's browser headers plus <c>Sec-CH-UA*</c>/<c>Sec-Fetch-*</c> hints so the
/// wire shape matches a real navigation. Errors are values (<see cref="Result{T}.Err"/>),
/// never thrown across the plugin boundary except cancellation.
/// </summary>
public sealed class RequestsTransportPlugin : ITransportPlugin
{
    private static readonly Version Http2 = new(2, 0);

    private readonly ISourceDescriptor _descriptor;
    private readonly Lazy<HttpClient> _client;
    private readonly HttpMessageHandler? _handlerOverride;

    public RequestsTransportPlugin(ISourceDescriptor descriptor)
    {
        _descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
        _client = new Lazy<HttpClient>(CreateClient, LazyThreadSafetyMode.ExecutionAndPublication);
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
        _client = new Lazy<HttpClient>(CreateClient, LazyThreadSafetyMode.ExecutionAndPublication);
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

            ApplyHeaders(message, request);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(request.Timeout);
            using var response = await _client.Value
                .SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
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
                    PositiveInt.From(PlainInt.From((int)Math.Min(declared, int.MaxValue)))));
            }

            byte[] payload;
            try
            {
                payload = await ReadBoundedAsync(response, request.MaxBodyBytes, timeoutCts.Token)
                    .ConfigureAwait(false);
            }
            catch (TransportBodyTooLargeException)
            {
                return Result<TransportSendResponse>.Err(TransportErrors.ResponseTooLarge(
                    HttpUrl.From(PlainString.From(request.Url.AbsoluteUri)),
                    PositiveInt.From(PlainInt.From((int)Math.Min(request.MaxBodyBytes.Value, int.MaxValue)))));
            }

            return Result<TransportSendResponse>.Ok(new TransportSendResponse(
                HttpStatusCodeValue.From(PlainInt.From((int)response.StatusCode)),
                headers,
                payload));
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

    private static async Task<byte[]> ReadBoundedAsync(
        HttpResponseMessage response,
        PositiveLong maximumBytes,
        CancellationToken cancellationToken)
    {
        // The stream is owned by the response content — disposed with `using var response` upstream.
        var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > maximumBytes.Value)
            {
                throw new TransportBodyTooLargeException();
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return output.ToArray();
    }

    /// <summary>Internal control-flow signal for the bounded body read — never escapes <see cref="SendAsync"/>.</summary>
    public sealed class TransportBodyTooLargeException : Exception
    {
        /// <summary>Creates the signal.</summary>
        public TransportBodyTooLargeException()
        {
        }

        /// <summary>Creates the signal with a message.</summary>
        public TransportBodyTooLargeException(string? message) : base(message)
        {
        }

        /// <summary>Creates the signal wrapping an inner exception.</summary>
        public TransportBodyTooLargeException(string? message, Exception? innerException)
            : base(message, innerException)
        {
        }
    }

    private HttpClient CreateClient()
    {
        var handler = _handlerOverride ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        var client = new HttpClient(handler);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(_descriptor.UserAgent.Value);
        client.DefaultRequestHeaders.Accept.ParseAdd(_descriptor.AcceptHeader.Value);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(_descriptor.AcceptLanguageHeader.Value);
        return client;
    }

    private static void ApplyHeaders(HttpRequestMessage message, TransportSendRequest request)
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
