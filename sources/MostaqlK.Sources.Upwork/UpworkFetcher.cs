using System.Globalization;
using System.Net;
using MostaqlK.Core;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using HttpErrors = MostaqlK.Infrastructure.Http.HttpErrors;

namespace MostaqlK.Sources.Upwork;

/// <summary>
/// The upwork module's single HTTP entry point. Mirrors <see cref="Nafezly.NafezlyFetcher"/>:
/// builds its OWN client from the upwork descriptor so its headers never ride on another
/// source's client, disables automatic redirects so every destination is approved first, and
/// treats 403 (DataDome/bot gate) as a surfaced error the enrichment path degrades on — never
/// retried into a harder block. When the host registers <see cref="SourceTransportPipeline"/>,
/// requests ride the transport ladder (<see cref="UpworkSource"/>'s
/// <c>TransportTier.Auto</c> → Cffi escalation on DataDome block signals) instead of the
/// legacy executor — live probes proved upwork.com detail pages 403 on a fresh client but
/// succeed when the WAF session is reused, exactly what the Cffi rung provides.
/// </summary>
public sealed class UpworkFetcher : IDisposable
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    private static readonly PositiveInt Max429Retries = PositiveInt.From(PlainInt.From(3));
    private static readonly NonNegativeInt MaxRedirects = NonNegativeInt.From(PlainInt.From(3));
    private static readonly TimeSpan BackoffCap = TimeSpan.FromSeconds(45);

    private static readonly TransportSendOptions PipelineOptions = new(
        DeadlineBudgetMs.From(PlainInt.From(40_000)),
        TransportCostUnits.From(PlainInt.From(10)),
        NonNegativeInt.From(PlainInt.From(8)),
        PlainBool.True);

    private readonly HttpClient _httpClient;
    private readonly IHttpClientPolicyFactory _httpClientPolicyFactory;
    private readonly ICookieJar _cookieJar;
    private readonly SourceReadiness _readiness;
    private readonly SourceTransportPipeline? _pipeline;

    public UpworkFetcher(
        IHttpClientPolicyFactory httpClientPolicyFactory,
        ICookieJarProvider cookieJarProvider,
        SourceReadiness readiness,
        SourceTransportPipeline? pipeline = null)
    {
        _readiness = readiness;
        _pipeline = pipeline;
        _httpClientPolicyFactory = httpClientPolicyFactory;
        _httpClient = httpClientPolicyFactory.Create(UpworkSource.Instance, new SourceHttpClientOptions(
            AllowAutoRedirect: PlainBool.False,
            RejectPrivateDestinations: PlainBool.True,
            Timeout: RequestTimeout));
        _cookieJar = cookieJarProvider.For(UpworkSource.Instance.Id);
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
    /// DataDome block detection. This method keeps the source-specific contract: the readiness
    /// gate, the session cookie, and the bounded 429 loop that honors <c>Retry-After</c> in BOTH
    /// wire forms — delta-seconds and HTTP-date — capped at <see cref="BackoffCap"/>.
    /// </summary>
    private async Task<Result<PlainString>> GetViaPipelineAsync(HttpUrl url, CancellationToken cancellationToken)
    {
        var siteName = UpworkSource.Instance.DisplayNameAr;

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
                    UpworkSource.Instance,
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

        if (CanonicalTimestamp.TryParseUtc(raw, out var date))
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

    private async Task<Result<PlainString>> GetViaExecutorAsync(HttpUrl url, CancellationToken cancellationToken)
    {
        var siteName = UpworkSource.Instance.DisplayNameAr;

        for (var attempt = 0; attempt <= Max429Retries.Value; attempt++)
        {
            try
            {
                await _readiness.WaitAsync(cancellationToken).ConfigureAwait(false);

                SourceHttpRequestExecutor.RequireApprovedUri(UpworkSource.Instance, url);
                var cookie = _cookieJar.Load();
                var executor = new SourceHttpRequestExecutor(
                    _httpClient,
                    UpworkSource.Instance,
                    _httpClientPolicyFactory,
                    cookie,
                    MaxRedirects);

                using var response = await executor.SendAsync(
                    url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

                if ((int)response.StatusCode == 429 && attempt < Max429Retries.Value)
                {
                    var delay = GetBackoffDelay(response, NonNegativeInt.From(PlainInt.From(attempt)));
                    response.Dispose();
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if ((int)response.StatusCode == 403)
                {
                    // DataDome/bot gate — do NOT retry; the caller degrades to a summary-only row.
                    return Result<PlainString>.Err(HttpErrors.UnexpectedStatusCode(
                        url, HttpStatusCodeValue.From(PlainInt.From(403)), siteName));
                }

                if ((int)response.StatusCode == 429)
                {
                    return Result<PlainString>.Err(HttpErrors.UnexpectedStatusCode(
                        url, HttpStatusCodeValue.From(PlainInt.From(429)), siteName));
                }

                response.EnsureSuccessStatusCode();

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

    private static TimeSpan GetBackoffDelay(NonNegativeInt attempt)
    {
        var seconds = Math.Min(BackoffCap.TotalSeconds, 5 * Math.Pow(2, attempt.Value));
        return TimeSpan.FromSeconds(seconds);
    }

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
