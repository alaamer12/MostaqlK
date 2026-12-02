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
    private readonly MostaqlWafTokenProvider? _tokens;

    public MostaqlFetcher(
        IHttpClientPolicyFactory httpClientPolicyFactory,
        ICookieJarProvider cookieJarProvider,
        SourceReadiness readiness,
        MostaqlWafTokenProvider? tokens = null)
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
        _tokens = tokens;
    }

    /// <summary>
    /// One GET, with the WAF token attached when a mint has produced one.
    /// <para>
    /// A 202 is not a failure and not a success: it is AWS WAF answering with a JavaScript
    /// challenge instead of the page (R1.10). The old code let <c>EnsureSuccessStatusCode</c> wave
    /// the 2xx through and handed the ~2 KB interstitial to the parser as if it were the page —
    /// which is how a blocked fetch became a silent empty scrape. It now returns a typed error, and
    /// the caller decides whether a mint is worth trying.
    /// </para>
    /// </summary>
    private async Task<Result<string>> GetOnceAsync(string url, string? wafToken, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(RequestTimeout);

        try
        {
            await _readiness.WaitAsync(cancellationToken);
            // Validate before touching the cookie jar: an unapproved URL must not even load a secret.
            SourceHttpRequestExecutor.RequireApprovedUri(MostaqlSource.Instance, url);
            var cookie = _cookieJar.Load();
            // The minted token rides as a cookie pair on the same request, never as a header the
            // shared client would have to know the name of (§3: shared HTTP never learns an origin).
            if (!string.IsNullOrWhiteSpace(wafToken))
            {
                var wafPair = $"{MostaqlWafTokenProvider.TokenCookie}={wafToken}";
                cookie = string.IsNullOrWhiteSpace(cookie) ? wafPair : $"{cookie}; {wafPair}";
            }

            var executor = new SourceHttpRequestExecutor(
                _httpClient,
                MostaqlSource.Instance,
                _httpClientPolicyFactory,
                cookie,
                MaxRedirects);

            using var response = await executor.SendAsync(
                url, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);

            // An AWS WAF JavaScript challenge answers HTTP 202 — a 2xx, so EnsureSuccessStatusCode
            // would wave it through as success and the ~2 KB interstitial would reach the parser as
            // if it were the page (R1.10: "202 is a signal, not a failure"). Catch it before the
            // success check so a blocked fetch becomes a typed error, never a silent empty scrape.
            int status = (int)response.StatusCode;
            if (status == 202)
            {
                return Result<string>.Err(HttpErrors.WafChallenge(url, status, MostaqlSource.Instance.DisplayNameAr));
            }

            response.EnsureSuccessStatusCode();
            var html = await HttpContentReader.ReadLimitedHtmlAsync(response, timeoutCts.Token);

            // Some challenges arrive as 200 carrying the gokuProps interstitial instead of 202.
            if (html.Contains("gokuProps", StringComparison.Ordinal))
            {
                return Result<string>.Err(HttpErrors.WafChallenge(url, status, MostaqlSource.Instance.DisplayNameAr));
            }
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

    /// <summary>
    /// GETs a page, and if the WAF challenges it, makes ONE reactive bootstrap attempt before
    /// reporting the typed error (D53: mint once, carry it, re-mint when a 202 says it aged out).
    /// <para>
    /// One retry, not a loop: a mint that keeps failing must not turn one project's fetch into an
    /// engine-spamming session. With no provider, or the kill switch off (D54), or a platform whose
    /// mint is not wired, this is exactly the old single attempt — the retry path is real code with a
    /// real no-token answer rather than a branch that only exists in a diagram.
    /// </para>
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Non-success/timeout/exception, and a 202/gokuProps WAF challenge, returned as Result<string>.Err")]
    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Caller-initiated cancellation rethrown, not swallowed")]
    public async Task<Result<string>> GetStringAsync(string url, CancellationToken cancellationToken)
    {
        var first = await GetOnceAsync(url, wafToken: null, cancellationToken);
        if (first.IsOk || _tokens is not { IsEnabled: true })
        {
            return first;
        }

        if (!IsWafChallenge(first.Error))
        {
            return first;
        }

        var token = await _tokens.TryMintAsync(url, cancellationToken);
        if (string.IsNullOrWhiteSpace(token))
        {
            return first;
        }

        var second = await GetOnceAsync(url, wafToken: token, cancellationToken);
        if (second.IsOk)
        {
            return second;
        }

        // Still challenged with a fresh token: the token is not the answer this time, so drop it
        // rather than carrying a value that just failed and reporting the original challenge.
        if (IsWafChallenge(second.Error))
        {
            _tokens.Invalidate();
            return first;
        }

        return second;
    }

    /// <summary>Identified by the code, never by a message string, so a wording change cannot disable the retry.</summary>
    private static bool IsWafChallenge(MostaqlK.Core.DomainError error) => error.Code == HttpErrors.WafChallengeCode;

    public void Dispose() => _httpClient.Dispose();
}
