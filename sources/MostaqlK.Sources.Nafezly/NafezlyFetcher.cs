using System.Net;
using MostaqlK.Core;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using HttpErrors = MostaqlK.Infrastructure.Http.HttpErrors;

namespace MostaqlK.Sources.Nafezly;

/// <summary>
/// The nafezly module's single HTTP entry point. It builds its OWN client through
/// <see cref="IHttpClientPolicyFactory"/> from the nafezly descriptor, so nafezly's browser UA /
/// Accept / Accept-Language never ride on the mostaql client and vice-versa (the per-source client
/// isolation the v3 contract §5 asks A3 to verify). Automatic redirects are disabled so every
/// destination can be approved before a request is sent.
/// </summary>
/// <remarks>
/// Cloudflare reality (capture-manifest "Rate-limit truth"): an unpaced burst (> ~6 req/min) trips
/// a 429 / error 1015. Both 429 (rate-limit) and 403 (session/bot gate) are returned immediately
/// as surfaced <see cref="DomainError"/> values without inline retry sleeps so the host's
/// <c>FlowCoordinator</c> sees the signal immediately and owns backoff / <c>Retry-After</c> scheduling.
/// </remarks>
public sealed class NafezlyFetcher : IDisposable
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    private static readonly NonNegativeInt MaxRedirects = NonNegativeInt.From(PlainInt.From(3));

    private readonly HttpClient? _httpClient;
    private readonly IHttpClientPolicyFactory _httpClientPolicyFactory;
    private readonly ICookieJar _cookieJar;
    private readonly SourceReadiness _readiness;
    private readonly SourceTransportPipeline? _pipeline;

    private static readonly TransportSendOptions PipelineOptions = new(
        DeadlineBudgetMs.From(PlainInt.From(40_000)),
        TransportCostUnits.From(PlainInt.From(10)),
        NonNegativeInt.From(PlainInt.From(8)),
        PlainBool.True);

    public NafezlyFetcher(
        IHttpClientPolicyFactory httpClientPolicyFactory,
        ICookieJarProvider cookieJarProvider,
        SourceReadiness readiness,
        SourceTransportPipeline? pipeline = null,
        TimeProvider? clock = null)
    {
        _ = clock;
        _readiness = readiness;
        _pipeline = pipeline;
        _httpClientPolicyFactory = httpClientPolicyFactory;
        // When the transport ladder pipeline is injected it owns the wire, so skip constructing
        // an unused legacy HttpClient eagerly.
        _httpClient = pipeline is null
            ? httpClientPolicyFactory.Create(NafezlySource.Instance, new SourceHttpClientOptions(
                AllowAutoRedirect: PlainBool.False,
                RejectPrivateDestinations: PlainBool.True,
                Timeout: RequestTimeout))
            : null;
        // … and reaches only for its OWN source's cookie jar, so no other source's session leaks in.
        _cookieJar = cookieJarProvider.For(NafezlySource.Instance.Id);
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Non-success/timeout/exception responses returned as Result<PlainString>.Err")]
    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Caller-initiated cancellation rethrown, not swallowed")]
    public async Task<Result<PlainString>> GetStringAsync(HttpUrl url, CancellationToken cancellationToken)
    {
        if (_pipeline is not null)
        {
            return await GetViaPipelineAsync(url, cancellationToken).ConfigureAwait(false);
        }

        return await GetViaExecutorAsync(url, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Pipeline path: the transport ladder owns redirects, SSRF guards, signal classification, and
    /// Cloudflare challenge detection (<c>cf-mitigated</c> → TR-005, terminal). 429s propagate
    /// immediately to the caller / <c>FlowCoordinator</c> with no inline retry sleep loop.
    /// </summary>
    private async Task<Result<PlainString>> GetViaPipelineAsync(HttpUrl url, CancellationToken cancellationToken)
    {
        var siteName = NafezlySource.Instance.DisplayNameAr;

        try
        {
            await _readiness.WaitAsync(cancellationToken).ConfigureAwait(false);

            var cookie = _cookieJar.Load();
            var headers = cookie is { } secret
                ? new[] { new KeyValuePair<string, string>("Cookie", secret.ExposeSecretForBoundary().Value) }
                : Array.Empty<KeyValuePair<string, string>>();

            var outcome = await _pipeline!.SendAsync(
                NafezlySource.Instance,
                new TransportSendRequest(
                    HttpMethod.Get,
                    new Uri(url.Primitive.Value),
                    headers,
                    null,
                    RequestTimeout,
                    HttpContentLimits.MaximumHtmlBytes),
                PipelineOptions,
                cancellationToken).ConfigureAwait(false);

            if (outcome is TransportAttemptOutcome.Won won)
            {
                var html = System.Text.Encoding.UTF8.GetString(won.Response.Body);
                return Result<PlainString>.Ok(PlainString.From(html));
            }

            var exhausted = (TransportAttemptOutcome.Exhausted)outcome;
            return Result<PlainString>.Err(exhausted.LastError);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result<PlainString>.Err(HttpErrors.Timeout(
                url,
                new TimeoutException($"Request to '{url}' exceeded {RequestTimeout.TotalSeconds}s."),
                siteName));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Result<PlainString>.Err(HttpErrors.Unexpected(url, ex, siteName));
        }
    }

    private async Task<Result<PlainString>> GetViaExecutorAsync(HttpUrl url, CancellationToken cancellationToken)
    {
        var siteName = NafezlySource.Instance.DisplayNameAr;

        try
        {
            await _readiness.WaitAsync(cancellationToken).ConfigureAwait(false);

            // Validate before touching the cookie jar: an unapproved URL must not even load a secret.
            SourceHttpRequestExecutor.RequireApprovedUri(NafezlySource.Instance, url);
            var cookie = _cookieJar.Load();
            var executor = new SourceHttpRequestExecutor(
                _httpClient!,
                NafezlySource.Instance,
                _httpClientPolicyFactory,
                cookie,
                MaxRedirects);

            // Caller token reaches the executor so the request gate's spacing
            // wait is never charged against the HTTP timeout — redirect hops
            // each acquire a permit whose spacing can otherwise eat the whole
            // budget. Each send stays capped by HttpClient.Timeout.
            using var response = await executor.SendAsync(
                url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

            if ((int)response.StatusCode == 403)
            {
                // Session/bot gate — do NOT retry; the caller degrades to a summary-only row.
                return Result<PlainString>.Err(HttpErrors.UnexpectedStatusCode(
                    url, HttpStatusCodeValue.From(PlainInt.From(403)), siteName));
            }

            if ((int)response.StatusCode == 429)
            {
                // Rate-limited — propagate immediately to FlowCoordinator with no inline sleep.
                return Result<PlainString>.Err(HttpErrors.UnexpectedStatusCode(
                    url, HttpStatusCodeValue.From(PlainInt.From(429)), siteName));
            }

            response.EnsureSuccessStatusCode();

            // Force UTF-8 regardless of any missing charset header (nafezly is a UTF-8 page).
            using var bodyCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            bodyCts.CancelAfter(RequestTimeout);
            var bytes = await HttpContentReader.ReadLimitedBytesAsync(
                response, HttpContentLimits.MaximumHtmlBytes, bodyCts.Token).ConfigureAwait(false);
            var html = System.Text.Encoding.UTF8.GetString(bytes);
            return Result<PlainString>.Ok(PlainString.From(html));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result<PlainString>.Err(HttpErrors.Timeout(
                url,
                new TimeoutException($"Request to '{url}' exceeded {RequestTimeout.TotalSeconds}s."),
                siteName));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            return Result<PlainString>.Err(HttpErrors.RequestFailed(url, ex, siteName));
        }
        catch (Exception ex)
        {
            return Result<PlainString>.Err(HttpErrors.Unexpected(url, ex, siteName));
        }
    }

    public void Dispose() => _httpClient?.Dispose();
}
