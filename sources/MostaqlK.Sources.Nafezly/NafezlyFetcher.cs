using System.Net;
using MostaqlK.Core;
using MostaqlK.Infrastructure.Http;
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
/// a 429 / error 1015. The fetcher therefore honours <c>Retry-After</c> when present, otherwise
/// backs off exponentially with a cap, and gives up as a surfaced <see cref="DomainError"/> rather
/// than hammering. 403 (session/bot gate) is returned as an error the enrichment path turns into a
/// summary-only row — the queue is never poisoned by retrying here.
/// </remarks>
public sealed class NafezlyFetcher : IDisposable
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    private static readonly PositiveInt Max429Retries = PositiveInt.From(PlainInt.From(3));
    private static readonly NonNegativeInt MaxRedirects = NonNegativeInt.From(PlainInt.From(3));
    private static readonly TimeSpan BackoffCap = TimeSpan.FromSeconds(45);

    private readonly HttpClient _httpClient;
    private readonly IHttpClientPolicyFactory _httpClientPolicyFactory;
    private readonly ICookieJar _cookieJar;
    private readonly SourceReadiness _readiness;

    public NafezlyFetcher(IHttpClientPolicyFactory httpClientPolicyFactory, ICookieJarProvider cookieJarProvider, SourceReadiness readiness)
    {
        _readiness = readiness;
        _httpClientPolicyFactory = httpClientPolicyFactory;
        // The module builds a client from its OWN descriptor's headers …
        _httpClient = httpClientPolicyFactory.Create(NafezlySource.Instance, new SourceHttpClientOptions(
            AllowAutoRedirect: PlainBool.False,
            RejectPrivateDestinations: PlainBool.True,
            Timeout: RequestTimeout));
        // … and reaches only for its OWN source's cookie jar, so no other source's session leaks in.
        _cookieJar = cookieJarProvider.For(NafezlySource.Instance.Id);
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Non-success/timeout/exception responses returned as Result<PlainString>.Err")]
    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Caller-initiated cancellation rethrown, not swallowed")]
    public async Task<Result<PlainString>> GetStringAsync(HttpUrl url, CancellationToken cancellationToken)
    {
        var siteName = NafezlySource.Instance.DisplayNameAr;

        for (var attempt = 0; attempt <= Max429Retries.Value; attempt++)
        {
            try
            {
                await _readiness.WaitAsync(cancellationToken).ConfigureAwait(false);

                // Validate before touching the cookie jar: an unapproved URL must not even load a secret.
                SourceHttpRequestExecutor.RequireApprovedUri(NafezlySource.Instance, url);
                var cookie = _cookieJar.Load();
                var executor = new SourceHttpRequestExecutor(
                    _httpClient,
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

                if ((int)response.StatusCode == 429 && attempt < Max429Retries.Value)
                {
                    // Rate-limited: wait (Retry-After, else exponential) and retry within this call.
                    var delay = GetBackoffDelay(response, NonNegativeInt.From(PlainInt.From(attempt)));
                    response.Dispose();
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if ((int)response.StatusCode == 403)
                {
                    // Session/bot gate — do NOT retry; the caller degrades to a summary-only row.
                    return Result<PlainString>.Err(HttpErrors.UnexpectedStatusCode(
                        url, HttpStatusCodeValue.From(PlainInt.From(403)), siteName));
                }

                if ((int)response.StatusCode == 429)
                {
                    // Rate-limited and retries exhausted — surface, never loop forever.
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

        throw new InvalidOperationException("The retry loop only exits through a return.");
    }

    /// <summary>
    /// Retry delay for a 429: the server's <c>Retry-After</c> (seconds) when present and sane, else an
    /// exponential 5/10/20s ladder capped at <see cref="BackoffCap"/>.
    /// </summary>
    private static TimeSpan GetBackoffDelay(HttpResponseMessage response, NonNegativeInt attempt)
    {
        if (response.Headers.RetryAfter?.Delta is { } retry && retry > TimeSpan.Zero)
        {
            return retry > BackoffCap ? BackoffCap : retry;
        }

        var seconds = Math.Min(BackoffCap.TotalSeconds, 5 * Math.Pow(2, attempt.Value));
        return TimeSpan.FromSeconds(seconds);
    }

    public void Dispose() => _httpClient.Dispose();
}
