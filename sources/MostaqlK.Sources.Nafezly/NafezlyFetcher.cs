using System.Globalization;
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
        SourceTransportPipeline? pipeline = null)
    {
        _readiness = readiness;
        _pipeline = pipeline;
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
        if (_pipeline is not null)
        {
            return await GetViaPipelineAsync(url, cancellationToken).ConfigureAwait(false);
        }

        return await GetViaExecutorAsync(url, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Pipeline path: the transport ladder owns redirects, SSRF guards, signal classification, and
    /// Cloudflare challenge detection (<c>cf-mitigated</c> → TR-005, terminal). This method keeps
    /// the source-specific contract: the readiness gate, the session cookie, and the bounded 429
    /// loop that honors <c>Retry-After</c> in BOTH wire forms — delta-seconds and HTTP-date —
    /// capped at <see cref="BackoffCap"/> (transport plan §4.2).
    /// </summary>
    private async Task<Result<PlainString>> GetViaPipelineAsync(HttpUrl url, CancellationToken cancellationToken)
    {
        var siteName = NafezlySource.Instance.DisplayNameAr;

        for (var attempt = 0; attempt <= Max429Retries.Value; attempt++)
        {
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
                var error = exhausted.LastError;

                // 429 is terminal at the ladder (abort.rate_limited_429 — never escalate, never
                // hammer); the bounded inline retry lives HERE, honoring the server's Retry-After
                // when the response survived into the outcome, else the exponential fallback.
                var is429 = error.HttpStatusCode?.Primitive.Value == 429;
                if (is429 && attempt < Max429Retries.Value)
                {
                    var delay = TryGetRetryAfterDelay(exhausted.LastResponse, out var hinted)
                        ? hinted
                        : GetBackoffDelay(NonNegativeInt.From(PlainInt.From(attempt)));
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                return Result<PlainString>.Err(error);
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

        throw new InvalidOperationException("The retry loop only exits through a return.");
    }

    /// <summary>
    /// Parses <c>Retry-After</c> in both RFC 9110 forms — delta-seconds and HTTP-date — capped at
    /// <see cref="BackoffCap"/>. Returns false when the header is absent or unparseable so the
    /// caller falls back to the exponential ladder.
    /// </summary>
    private static bool TryGetRetryAfterDelay(TransportSendResponse? response, out TimeSpan delay)
    {
        delay = default;
        var raw = response?.Header("Retry-After")?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        if (int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds > 0)
        {
            delay = TimeSpan.FromSeconds(Math.Min(seconds, BackoffCap.TotalSeconds));
            return true;
        }

        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date))
        {
            var remaining = date - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                return false;
            }

            delay = remaining > BackoffCap ? BackoffCap : remaining;
            return true;
        }

        return false;
    }

    /// <summary>Maps a parsed <see cref="RetryConditionHeaderValue"/> (Delta or Date) onto a capped delay.</summary>
    private static TimeSpan RetryAfterToDelay(System.Net.Http.Headers.RetryConditionHeaderValue retryAfter)
    {
        if (retryAfter.Delta is { } delta && delta > TimeSpan.Zero)
        {
            return delta > BackoffCap ? BackoffCap : delta;
        }

        if (retryAfter.Date is { } date)
        {
            var remaining = date - DateTimeOffset.UtcNow;
            if (remaining > TimeSpan.Zero)
            {
                return remaining > BackoffCap ? BackoffCap : remaining;
            }
        }

        return GetBackoffDelay(NonNegativeInt.From(PlainInt.From(0)));
    }

    private async Task<Result<PlainString>> GetViaExecutorAsync(HttpUrl url, CancellationToken cancellationToken)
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
                    // Rate-limited: wait (Retry-After Delta or HTTP-Date, else exponential) and retry.
                    var delay = response.Headers.RetryAfter is { } retryAfter
                        ? RetryAfterToDelay(retryAfter)
                        : GetBackoffDelay(NonNegativeInt.From(PlainInt.From(attempt)));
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
    /// Exponential fallback for a 429 without a usable <c>Retry-After</c>: 5/10/20s ladder capped
    /// at <see cref="BackoffCap"/>. The legacy executor path resolves <c>Retry-After</c> itself
    /// before calling this.
    /// </summary>
    private static TimeSpan GetBackoffDelay(NonNegativeInt attempt)
    {
        var seconds = Math.Min(BackoffCap.TotalSeconds, 5 * Math.Pow(2, attempt.Value));
        return TimeSpan.FromSeconds(seconds);
    }

    public void Dispose() => _httpClient.Dispose();
}
