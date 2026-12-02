using System.Net;
using MostaqlK.Core;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using HttpErrors = MostaqlK.Infrastructure.Http.HttpErrors;

namespace MostaqlK.Sources.Mostaql;

/// <summary>
/// The module's single HTTP entry point: GETs a page with the shared client policy and the
/// Mostaql session cookie attached. Attaching the cookie to the <em>page</em> fetch
/// (not just the file download) is what makes attachments usable at all: Mostaql
/// renders anonymous visitors a "/register?..." stub in place of the real
/// /file/{id}/... URL, so an unauthenticated scrape can only ever produce a
/// manual-download placeholder. Null cookie → behaves exactly as an anonymous visit.
/// </summary>
public sealed class MostaqlFetcher : IDisposable
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    private const int MaxRedirects = 3;

    private readonly HttpClient _httpClient;
    private readonly IHttpClientPolicyFactory _httpClientPolicyFactory;
    private readonly ICookieJar _cookieJar;
    private readonly SourceReadiness _readiness;

    public MostaqlFetcher(IHttpClientPolicyFactory httpClientPolicyFactory, ICookieJarProvider cookieJarProvider, SourceReadiness readiness)
    {
        _readiness = readiness;
        _httpClientPolicyFactory = httpClientPolicyFactory;
        // The module builds its own client from its OWN descriptor so redirects and destination
        // validation cannot be bypassed by a shared client configured for anonymous requests.
        _httpClient = httpClientPolicyFactory.Create(MostaqlSource.Instance, new SourceHttpClientOptions(
            AllowAutoRedirect: false,
            RejectPrivateDestinations: true,
            Timeout: RequestTimeout));
        // The module reaches for its OWN source's jar, never a global one, so a second source's
        // session can never ride along on a Mostaql request.
        _cookieJar = cookieJarProvider.For(MostaqlSource.Instance.Id);
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Non-success/timeout/exception responses returned as Result<string>.Err")]
    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Caller-initiated cancellation rethrown, not swallowed")]
    public async Task<Result<string>> GetStringAsync(string url, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(RequestTimeout);

        try
        {
            await _readiness.WaitAsync(cancellationToken);
            // Validate before touching the cookie jar: an unapproved URL must not even load a secret.
            SourceHttpRequestExecutor.RequireApprovedUri(MostaqlSource.Instance, url);
            var cookie = _cookieJar.Load();
            var executor = new SourceHttpRequestExecutor(
                _httpClient,
                MostaqlSource.Instance,
                _httpClientPolicyFactory,
                cookie,
                MaxRedirects);

            using var response = await executor.SendAsync(
                url, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
            response.EnsureSuccessStatusCode();
            var html = await HttpContentReader.ReadLimitedHtmlAsync(response, timeoutCts.Token);
            return Result<string>.Ok(html);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The linked timeout CTS fired, not the caller's own cancellation.
            return Result<string>.Err(HttpErrors.Timeout(url, new TimeoutException($"Request to '{url}' exceeded {RequestTimeout.TotalSeconds}s."), MostaqlSource.Instance.DisplayNameAr));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            return Result<string>.Err(HttpErrors.RequestFailed(url, ex, MostaqlSource.Instance.DisplayNameAr));
        }
        catch (Exception ex)
        {
            return Result<string>.Err(HttpErrors.Unexpected(url, ex, MostaqlSource.Instance.DisplayNameAr));
        }
    }

    public void Dispose() => _httpClient.Dispose();
}
