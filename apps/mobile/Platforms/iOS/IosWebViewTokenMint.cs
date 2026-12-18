using CoreGraphics;
using Foundation;
using Microsoft.Maui.ApplicationModel;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using WebKit;

namespace MostaqlK.Platforms.iOS;

/// <summary>
/// The iOS half of the AWS WAF bootstrap (v4 R1.10 / D53): <see cref="WKWebView"/> — the engine every
/// iOS device already ships — opens one challenge page off-screen, its JavaScript runs in the
/// separate WebContent process, and the cookie the site set is read back through
/// <see cref="WKHttpCookieStore.GetAllCookiesAsync"/>.
/// <para>
/// Same shape as the Windows and Android mints and for the same reasons: nothing is downloaded,
/// nothing is visible, the engine is discarded after the answer, and the token value never reaches
/// a log — only its length.
/// </para>
/// <para>
/// <b>Verified status, stated plainly:</b> this compiles for the iOS target and follows documented
/// WebKit behavior, but it has <i>not</i> been observed solving a challenge on a device, unlike the
/// Windows half which was measured minting in 0.5–3.0 s. Until someone runs it on a device or
/// simulator, treat the iOS profile route as expected-but-unproven — the same honest posture the
/// Android half ships with.
/// </para>
/// </summary>
public sealed class IosWebViewTokenMint : ITokenMint
{
    /// <summary>Same budget as the Android mint: measured 0.5–3.0 s on Windows, generous because a
    /// cold WebContent process on an older device starts slower than Edge on a desktop.</summary>
    public const int MintBudgetSeconds = 30;

    private const int PollStepMs = 400;

    /// <summary>
    /// The iOS target always ships WebKit, so there is nothing honest to probe at this level: a
    /// device where WebKit is somehow unusable fails inside <see cref="MintAsync"/>'s try/catch and
    /// answers <c>null</c>, which the seam already defines as a normal "no token" answer rather than
    /// an error. Same reasoning the Android half records — a capability claim is only made for facts.
    /// </summary>
    public PlainBool IsAvailable => PlainBool.True;

    public async Task<AuthToken?> MintAsync(HttpUrl url, CookieName cookieName, NonEmptyString userAgent, CancellationToken cancellationToken)
    {
        if (!IsAvailable.Value)
        {
            return null;
        }

        // WKWebView is main-thread-affine, so the whole mint lives on the main thread. It awaits
        // rather than blocks, which is the difference between a quiet UI and a watchdog kill.
        var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                completion.TrySetResult(await MintOnMainThreadAsync(url.Primitive.Value, cookieName.Primitive.Value, userAgent.Value, cancellationToken));
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        });

        try
        {
            var token = await completion.Task;
            return string.IsNullOrWhiteSpace(token) ? null : AuthToken.From(PlainString.From(token));
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Mostaql.WafMint"), PlainString.From("E"), new { platform = "ios", error = ex.GetType().Name });
            return null;
        }
    }

    private static async Task<string?> MintOnMainThreadAsync(
        string url, string cookieName, string userAgent, CancellationToken cancellationToken)
    {
        WKWebView? webView = null;
        try
        {
            // Never attached to a window: the WebContent process runs the challenge off-screen,
            // which is the iOS equivalent of the invisible WebView2 controller on Windows. A
            // non-zero frame avoids any zero-size layout throttling.
            var configuration = new WKWebViewConfiguration
            {
                // Non-persistent store: the minted token is session secret material and must never
                // be written to the app's on-disk cookie jar (stricter than Android's persisted
                // CookieManager — same "token is secret" contract, better posture).
                WebsiteDataStore = WKWebsiteDataStore.NonPersistentDataStore
            };

            webView = new WKWebView(new CGRect(0, 0, 320, 568), configuration);
            if (!string.IsNullOrWhiteSpace(userAgent))
            {
                webView.CustomUserAgent = userAgent;
            }

            webView.LoadRequest(new NSMutableUrlRequest(new NSUrl(url)));

            var cookieStore = configuration.WebsiteDataStore.HttpCookieStore
                ?? throw new InvalidOperationException("no http cookie store");

            var deadline = DateTime.UtcNow.AddSeconds(MintBudgetSeconds);

            while (DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Delay(PollStepMs, cancellationToken);

                var cookies = await cookieStore.GetAllCookiesAsync();
                var value = FindCookie(cookies, cookieName);
                if (value is { } cookie)
                {
                    MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Mostaql.WafMint"), PlainString.From("OK"), new { platform = "ios", cookie = cookieName, length = cookie.Length });
                    return cookie;
                }
            }

            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Mostaql.WafMint"), PlainString.From("TIMEOUT"), new { platform = "ios", budgetSeconds = MintBudgetSeconds });
            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Mostaql.WafMint"), PlainString.From("E"), new { platform = "ios", error = ex.GetType().Name });
            return null;
        }
        finally
        {
            if (webView is not null)
            {
                try
                {
                    webView.StopLoading();
                    webView.Dispose();
                }
                catch (Exception ex)
                {
                    MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Mostaql.WafMint"), PlainString.From("TEARDOWN"), new { error = ex.GetType().Name });
                }
            }
        }
    }

    /// <summary>
    /// WKHTTPCookieStore returns structured <see cref="NSHttpCookie"/> objects (unlike Android's
    /// flattened <c>name=value; …</c> header line), so the wanted cookie is picked out by name.
    /// Only the length of the value we return is ever logged.
    /// </summary>
    internal static string? FindCookie(NSHttpCookie[]? cookies, string cookieName)
    {
        if (cookies is null)
        {
            return null;
        }

        foreach (var cookie in cookies)
        {
            if (cookie is null
                || !string.Equals(cookie.Name, cookieName, StringComparison.Ordinal))
            {
                continue;
            }

            var value = cookie.Value;
            if (!string.IsNullOrEmpty(value))
            {
                return value;
            }
        }

        return null;
    }
}
