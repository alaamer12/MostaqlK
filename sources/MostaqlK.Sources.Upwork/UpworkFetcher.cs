using System.Net;
using MostaqlK.Core;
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
    private static readonly NonNegativeInt MaxRedirects = NonNegativeInt.From(PlainInt.From(3));

    private static readonly TransportSendOptions PipelineOptions = new(
        DeadlineBudgetMs.From(PlainInt.From(40_000)),
        TransportCostUnits.From(PlainInt.From(10)),
        NonNegativeInt.From(PlainInt.From(8)),
        PlainBool.True);

    private readonly HttpClient? _httpClient;
    private readonly IHttpClientPolicyFactory _httpClientPolicyFactory;
    private readonly ICookieJar _cookieJar;
    private readonly SourceReadiness _readiness;
    private readonly SourceTransportPipeline? _pipeline;

    public UpworkFetcher(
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
            ? httpClientPolicyFactory.Create(UpworkSource.Instance, new SourceHttpClientOptions(
                AllowAutoRedirect: PlainBool.False,
                RejectPrivateDestinations: PlainBool.True,
                Timeout: RequestTimeout))
            : null;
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
    /// DataDome block detection. 429s propagate immediately to the caller / <c>FlowCoordinator</c>
    /// with no inline retry sleep loop.
    /// </summary>
    private async Task<Result<PlainString>> GetViaPipelineAsync(HttpUrl url, CancellationToken cancellationToken)
    {
        var siteName = UpworkSource.Instance.DisplayNameAr;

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
        var siteName = UpworkSource.Instance.DisplayNameAr;

        try
        {
            await _readiness.WaitAsync(cancellationToken).ConfigureAwait(false);

            SourceHttpRequestExecutor.RequireApprovedUri(UpworkSource.Instance, url);
            var cookie = _cookieJar.Load();
            var executor = new SourceHttpRequestExecutor(
                _httpClient!,
                UpworkSource.Instance,
                _httpClientPolicyFactory,
                cookie,
                MaxRedirects);

            using var response = await executor.SendAsync(
                url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

            if ((int)response.StatusCode == 403)
            {
                // DataDome/bot gate — do NOT retry; the caller degrades to a summary-only row.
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
