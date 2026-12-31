using System.Buffers;
using System.Net;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Buffers;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http.Transport;

/// <summary>
/// <see cref="ICffiHttpEngine"/> backed by a platform-provided
/// <see cref="HttpMessageHandler"/> factory — the iOS/macOS
/// <c>NSUrlSessionHandler</c> (authentic WebKit TLS &amp; HTTP/2) and Android
/// <c>AndroidMessageHandler</c> (Conscrypt/BoringSSL) strategy from ADR §4.
/// Pools one long-lived <see cref="HttpMessageInvoker"/> per engine instance so TCP/TLS
/// sessions and HTTP/2 connections are reused across requests (<c>FLW-W10</c>).
/// Runtime stays platform-neutral: the handler type never appears here, only
/// the factory the host's <c>Platforms/</c> folder supplies.
/// <para>
/// The engine advertises exactly the profiles the platform TLS stack
/// authentically produces — iOS/macOS serves <see cref="ImpersonationProfile.SafariIos"/>,
/// Android serves <see cref="ImpersonationProfile.ChromeLatest"/> (Android Chrome
/// itself runs on Conscrypt). A request for any other profile is an honest
/// TR-006 rather than a silent fingerprint lie.
/// </para>
/// </summary>
public sealed class HandlerBackedCffiHttpEngine : ICffiHttpEngine
{
    private readonly Func<HttpMessageHandler> _handlerFactory;
    private readonly IReadOnlyList<ImpersonationProfile> _supported;
    private readonly Lazy<HttpMessageInvoker> _invoker;
    private int _disposed;

    /// <param name="handlerFactory">Builds the pooled platform TLS handler once per engine instance.</param>
    /// <param name="supported">The impersonation profiles this platform's TLS stack authentically serves.</param>
    public HandlerBackedCffiHttpEngine(
        Func<HttpMessageHandler> handlerFactory,
        IReadOnlyList<ImpersonationProfile> supported)
    {
        _handlerFactory = handlerFactory ?? throw new ArgumentNullException(nameof(handlerFactory));
        _supported = supported ?? throw new ArgumentNullException(nameof(supported));
        _invoker = new Lazy<HttpMessageInvoker>(CreateInvoker, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <inheritdoc />
    public PlainBool IsAvailable => PlainBool.From(_supported.Count > 0);

    /// <inheritdoc />
    public IReadOnlyList<ImpersonationProfile> SupportedProfiles => _supported;

    /// <inheritdoc />
    public async Task<Result<TransportSendResponse>> SendAsync(
        ISourceDescriptor descriptor,
        TransportSendRequest request,
        ImpersonationProfile profile,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (!_supported.Contains(profile))
        {
            return Result<TransportSendResponse>.Err(TransportErrors.CffiEngineFailure(
                new InvalidOperationException(
                    $"Platform TLS stack cannot serve impersonation profile '{profile}'."),
                descriptor.DisplayNameLatin));
        }

        try
        {
            using var message = new HttpRequestMessage(request.Method, request.Url);
            if (request.Body is { Length: > 0 } body)
            {
                message.Content = new ByteArrayContent(body);
            }

            foreach (var header in request.Headers)
            {
                if (!message.Headers.TryAddWithoutValidation(header.Key, header.Value))
                {
                    message.Content?.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(request.Timeout);
            using var response = await _invoker.Value.SendAsync(message, timeoutCts.Token).ConfigureAwait(false);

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

            var payload = await ReadBoundedAsync(response, request, timeoutCts.Token)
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
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result<TransportSendResponse>.Err(HttpErrors.Timeout(
                HttpUrl.From(PlainString.From(request.Url.AbsoluteUri)),
                new TimeoutException($"Impersonated request to '{request.Url}' exceeded {request.Timeout.TotalSeconds}s."),
                descriptor.DisplayNameLatin));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Result<TransportSendResponse>.Err(TransportErrors.CffiEngineFailure(ex, descriptor.DisplayNameLatin));
        }
    }

    private HttpMessageInvoker CreateInvoker()
    {
        var handler = _handlerFactory();
        // Never let managed handlers silently follow redirects around Ladder-A guards.
        if (handler is HttpClientHandler clientHandler)
        {
            clientHandler.AllowAutoRedirect = false;
            clientHandler.UseCookies = false;
        }
        else if (handler is SocketsHttpHandler socketsHandler)
        {
            socketsHandler.AllowAutoRedirect = false;
            socketsHandler.UseCookies = false;
        }

        return new HttpMessageInvoker(handler, disposeHandler: true);
    }

    private static async Task<Result<byte[]>> ReadBoundedAsync(
        HttpResponseMessage response,
        TransportSendRequest request,
        CancellationToken cancellationToken)
    {
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var buffer = PooledStreamFactory.GetStream("transport.cffi.read");
            var chunk = ArrayPool<byte>.Shared.Rent(64 * 1024);
            try
            {
                long total = 0;
                int read;
                while ((read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > request.MaxBodyBytes.Value)
                    {
                        return Result<byte[]>.Err(TransportErrors.ResponseTooLarge(
                            HttpUrl.From(PlainString.From(request.Url.AbsoluteUri)),
                            ByteSize.From(PlainLong.From(total))));
                    }

                    await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }

                return Result<byte[]>.Ok(buffer.ToArray());
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(chunk);
            }
        }
        finally
        {
            await stream.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0 && _invoker.IsValueCreated)
        {
            _invoker.Value.Dispose();
        }

        return ValueTask.CompletedTask;
    }
}
