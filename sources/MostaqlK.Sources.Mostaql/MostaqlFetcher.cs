using System.Net;
using MostaqlK.Core;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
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
    private static readonly NonNegativeInt MaxRedirects = NonNegativeInt.From(PlainInt.From(3));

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
            AllowAutoRedirect: PlainBool.False,
            RejectPrivateDestinations: PlainBool.True,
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
    private async Task<Result<PlainString>> GetOnceAsync(HttpUrl requestUrl, AuthToken? wafToken, CancellationToken cancellationToken)
    {
        try
        {
            await _readiness.WaitAsync(cancellationToken).ConfigureAwait(false);

            // Validate before touching the cookie jar: an unapproved URL must not even load a secret.
            SourceHttpRequestExecutor.RequireApprovedUri(MostaqlSource.Instance, requestUrl);
            SecretCookie? cookie = _cookieJar.Load();
            // The minted token rides as a cookie pair on the same request, never as a header the
            // shared client would have to know the name of (§3: shared HTTP never learns an origin).
            if (wafToken is { } token)
            {
                var wafPair = $"{MostaqlWafTokenProvider.TokenCookie.Primitive.Value}={token.ExposeTokenForBoundary().Value}";
                cookie = cookie is { } existing
                    ? SecretCookie.From(PlainString.From($"{existing.ExposeSecretForBoundary().Value}; {wafPair}"))
                    : SecretCookie.From(PlainString.From(wafPair));
            }

            var executor = new SourceHttpRequestExecutor(
                _httpClient,
                MostaqlSource.Instance,
                _httpClientPolicyFactory,
                cookie,
                MaxRedirects);

            // The caller token (not a fetch-scoped CTS) reaches the executor so the
            // per-source request gate's spacing wait is never charged against the
            // HTTP timeout — at low RPM that spacing alone can exceed it, which made
            // every redirecting detail URL uncompletable. Each send is still capped
            // by HttpClient.Timeout, and the body read below gets its own CTS.
            using var response = await executor.SendAsync(
                requestUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

            // An AWS WAF JavaScript challenge answers HTTP 202 — a 2xx, so EnsureSuccessStatusCode
            // would wave it through as success and the ~2 KB interstitial would reach the parser as
            // if it were the page (R1.10: "202 is a signal, not a failure"). Catch it before the
            // success check so a blocked fetch becomes a typed error, never a silent empty scrape.
            int status = (int)response.StatusCode;
            var siteName = SiteName();
            if (status == 202)
            {
                return Result<PlainString>.Err(HttpErrors.WafChallenge(
                    requestUrl, HttpStatusCodeValue.From(PlainInt.From(status)), siteName));
            }

            response.EnsureSuccessStatusCode();
            using var bodyCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            bodyCts.CancelAfter(RequestTimeout);
            var html = await HttpContentReader.ReadLimitedHtmlAsync(response, bodyCts.Token).ConfigureAwait(false);

            // Some challenges arrive as 200 carrying the gokuProps interstitial instead of 202.
            if (html.Value.Contains("gokuProps", StringComparison.Ordinal))
            {
                return Result<PlainString>.Err(HttpErrors.WafChallenge(
                    requestUrl, HttpStatusCodeValue.From(PlainInt.From(status)), siteName));
            }
            return Result<PlainString>.Ok(html);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The linked timeout CTS fired, not the caller's own cancellation.
            return Result<PlainString>.Err(HttpErrors.Timeout(
                requestUrl,
                new TimeoutException($"Request to '{requestUrl.Primitive.Value}' exceeded {RequestTimeout.TotalSeconds}s."),
                SiteName()));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            return Result<PlainString>.Err(HttpErrors.RequestFailed(requestUrl, ex, SiteName()));
        }
        catch (Exception ex)
        {
            return Result<PlainString>.Err(HttpErrors.Unexpected(requestUrl, ex, SiteName()));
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
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Non-success/timeout/exception, and a 202/gokuProps WAF challenge, returned as Result<PlainString>.Err")]
    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Caller-initiated cancellation rethrown, not swallowed")]
    public async Task<Result<PlainString>> GetStringAsync(HttpUrl url, CancellationToken cancellationToken)
    {
        var first = await GetOnceAsync(url, wafToken: null, cancellationToken).ConfigureAwait(false);
        if (first.IsOk.Value || _tokens is not { IsEnabled.Value: true })
        {
            return first;
        }

        if (!IsWafChallenge(first.Error).Value)
        {
            return first;
        }

        var token = await _tokens.TryMintAsync(url, cancellationToken).ConfigureAwait(false);
        if (token is not { } mintedToken)
        {
            return first;
        }

        var second = await GetOnceAsync(url, wafToken: mintedToken, cancellationToken).ConfigureAwait(false);
        if (second.IsOk.Value)
        {
            return second;
        }

        // Still challenged with a fresh token: the token is not the answer this time, so drop it
        // rather than carrying a value that just failed and reporting the original challenge.
        if (IsWafChallenge(second.Error).Value)
        {
            _tokens.Invalidate();
            return first;
        }

        return second;
    }

    /// <summary>Identified by the code, never by a message string, so a wording change cannot disable the retry.</summary>
    private static PlainBool IsWafChallenge(MostaqlK.Core.DomainError error) =>
        PlainBool.From(error.Code == HttpErrors.WafChallengeCode);

    private static NonEmptyString SiteName() => MostaqlSource.Instance.DisplayNameAr;

    public void Dispose() => _httpClient.Dispose();
}
