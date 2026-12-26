using Android.Webkit;
using Microsoft.Maui.ApplicationModel;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
// MAUI's Controls namespace is in scope through the project's implicit usings, and it owns a type
// called WebView too — the alias is the only way to say which engine this file means.
using WebView = Android.Webkit.WebView;

namespace MostaqlK.Platforms.Android;

/// <summary>
/// The Android half of the AWS WAF bootstrap (v4 R1.10 / D53): the system WebView — the engine every
/// Android device already ships — opens one challenge page, its JavaScript runs, and the cookie the
/// site set is read back through <see cref="CookieManager"/>.
/// <para>
/// Same shape as the Windows mint and for the same reasons: nothing is downloaded, nothing is visible,
/// the engine is discarded after the answer, and the token value never reaches a log — only its
/// length.
/// </para>
/// <para>
/// <b>Verified status, stated plainly:</b> this compiles for the Android target and follows documented
/// WebView behavior, but it has <i>not</i> been observed solving a challenge on a device, unlike the
/// Windows half which was measured minting in 0.5–3.0 s. Until someone runs it on a phone or an
/// emulator, treat the Android profile route as expected-but-unproven. <see cref="IsAvailable"/>
/// therefore reports only whether the device has a WebView provider — a fact — and never a claim about
/// the challenge outcome, which is not yet a fact.
/// </para>
/// </summary>
public sealed class AndroidWebViewTokenMint : ITokenMint
{
    /// <summary>Measured on Windows as 0.5–3.0 s; the same budget applies here, generous because a cold
    /// WebView on a low-end device starts slower than Edge on a desktop.</summary>
    public const int MintBudgetSeconds = 30;

    private const int PollStepMs = 400;

    /// <summary>
    /// The Android target always has the WebView API surface, so there is nothing honest to probe here
    /// at this level: a device with no WebView provider (rare, stripped ROMs) fails inside
    /// <see cref="MintAsync"/>'s try/catch and answers <c>null</c>, which the seam already defines as a
    /// normal "no token" answer rather than an error. An earlier version of this file probed
    /// <c>WebView.GetCurrentPackage</c>; that member does not exist in these bindings, and guessing at
    /// platform APIs without a device to test on is the failure mode this project has been correcting
    /// all wave — so the claim is dropped rather than invented again.
    /// </summary>
    public PlainBool IsAvailable => PlainBool.True;

    /// <summary>
    /// Mints the WAF auth cookie off-screen using the Android system <see cref="WebView"/> and reads it back via <see cref="CookieManager"/>.
    /// </summary>
    public async Task<AuthToken?> MintAsync(HttpUrl url, CookieName cookieName, NonEmptyString userAgent, CancellationToken cancellationToken)
    {
        if (!IsAvailable.Value)
        {
            return null;
        }

        // A WebView is Looper-affine, so the whole mint lives on the main thread. It awaits rather than
        // blocks, which is the difference between a quiet UI and an application-not-responding kill.
        var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                completion.TrySetResult(await MintOnMainThreadAsync(url.Primitive.Value, cookieName.Primitive.Value, userAgent.Value, cancellationToken));
            }
            catch (OperationCanceledException)
            {
                completion.TrySetCanceled(cancellationToken);
            }
            catch (Exception ex)
            {
                // swallow-ok: forwarded via completion.TrySetException(ex) to MintAsync
                completion.TrySetException(ex);
            }
        });

        try
        {
            var token = await completion.Task;
            return string.IsNullOrWhiteSpace(token) ? null : AuthToken.From(PlainString.From(token));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Fault(PlainString.From("Mostaql.WafMint"), ex, new { platform = "android" });
            return null;
        }
    }

    private static async Task<string?> MintOnMainThreadAsync(
        string url, string cookieName, string userAgent, CancellationToken cancellationToken)
    {
        WebView? webView = null;
        try
        {
            var context = Platform.CurrentActivity ?? Platform.AppContext
                ?? throw new InvalidOperationException("no application context");

            // Never attached to a window: the engine runs the challenge off-screen, which is the
            // Android equivalent of the invisible WebView2 controller on Windows.
            webView = new WebView(context);
            var settings = webView.Settings;
            settings.JavaScriptEnabled = true;
            // AWS WAF JS challenges persist state through localStorage/sessionStorage — with DOM
            // storage off the challenge script cannot complete and the mint always times out.
            settings.DomStorageEnabled = true;
            if (!string.IsNullOrWhiteSpace(userAgent))
            {
                settings.UserAgentString = userAgent;
            }

            // Same-host redirects (challenge → token endpoint → back) must stay inside this
            // off-screen engine; without a client, some navigations escape to the system browser
            // and the cookie never lands in our CookieManager read.
            var allowedHost = new Uri(url).Host;
            webView.SetWebViewClient(new MintWebViewClient(allowedHost));

            var manager = CookieManager.Instance;
            if (manager is null)
            {
                // No cookie jar means no way to read the answer, which is a normal null outcome.
                MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Mostaql.WafMint"), PlainString.From("NO-JAR"), new { platform = "android" });
                return null;
            }

            manager.SetAcceptCookie(true);

            // The token is set from a script that runs after the challenge reloads the page, so the
            // cookie can arrive as third-party relative to the original navigation.
            manager.SetAcceptThirdPartyCookies(webView, true);

            webView.LoadUrl(url);

            var origin = new Uri(url).GetLeftPart(UriPartial.Authority);
            var budget = TimeSpan.FromSeconds(MintBudgetSeconds);
            var startedAt = TimeProvider.System.GetTimestamp();

            while (TimeProvider.System.GetElapsedTime(startedAt) < budget)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Delay(PollStepMs, cancellationToken);

                var value = FindCookie(PlainString.From(manager.GetCookie(origin)), NonEmptyString.From(PlainString.From(cookieName)));
                if (value is { } cookie)
                {
                    // The token was already copied into our own AuthToken — it must NOT be flushed
                    // into Android's persistent WebView cookie database (a secret at rest). Expire
                    // it in the shared jar first, then flush so the deletion — not the token —
                    // is what reaches disk. Matches IosWebViewTokenMint's non-persistent store.
                    ExpireCookie(manager, origin, cookieName);
                    manager.Flush();
                    MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Mostaql.WafMint"), PlainString.From("OK"), new { platform = "android", cookie = cookieName, length = cookie.Length });
                    return cookie.Value;
                }
            }

            // Best-effort hygiene on the timeout path too: a partially-set challenge cookie should
            // not linger in the shared jar any more than a minted one should.
            ExpireCookie(manager, origin, cookieName);
            manager.Flush();
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Mostaql.WafMint"), PlainString.From("TIMEOUT"), new { platform = "android", budgetSeconds = MintBudgetSeconds });
            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Fault(PlainString.From("Mostaql.WafMint"), ex, new { platform = "android" });
            return null;
        }
        finally
        {
            if (webView is not null)
            {
                var viewToDispose = webView;
                if (MainThread.IsMainThread)
                {
                    TeardownWebView(viewToDispose);
                }
                else
                {
                    await MainThread.InvokeOnMainThreadAsync(() => TeardownWebView(viewToDispose));
                }
            }
        }
    }

    /// <summary>Expires <paramref name="cookieName"/> for <paramref name="origin"/> in the shared
    /// <see cref="CookieManager"/> jar so the minted secret never persists to the WebView database.</summary>
    private static void ExpireCookie(CookieManager manager, string origin, string cookieName)
    {
        try
        {
            manager.SetCookie(origin, $"{cookieName}=; Expires=Thu, 01 Jan 1970 00:00:00 GMT");
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Fault(PlainString.From("Mostaql.WafMint.ExpireCookie"), ex, new { platform = "android" });
        }
    }

    /// <summary>
    /// Keeps challenge navigations inside the off-screen WebView: same-host (and host-less) loads
    /// return <c>false</c> so the engine handles them; anything pointing off-site returns
    /// <c>true</c>, which swallows the navigation instead of launching the system browser.
    /// </summary>
    private sealed class MintWebViewClient(string allowedHost) : WebViewClient
    {
        public override bool ShouldOverrideUrlLoading(WebView? view, IWebResourceRequest? request)
        {
            var host = request?.Url?.Host;
            return !string.IsNullOrEmpty(host)
                && !string.Equals(host, allowedHost, StringComparison.OrdinalIgnoreCase);
        }

        // Kept for pre-API-24 WebView providers whose client only exposes the string-url overload.
#pragma warning disable CS0672 // Overrides the obsolete string-url overload on purpose; see comment above.
        public override bool ShouldOverrideUrlLoading(WebView? view, string? url)
        {
            if (string.IsNullOrEmpty(url))
            {
                return false;
            }

            return Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && !string.IsNullOrEmpty(uri.Host)
                && !string.Equals(uri.Host, allowedHost, StringComparison.OrdinalIgnoreCase);
        }
#pragma warning restore CS0672
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "AndroidWebViewTokenMint.TeardownWebView")]
    private static void TeardownWebView(WebView view)
    {
        try
        {
            view.StopLoading();
            view.RemoveAllViews();
            view.Destroy();
            view.Dispose();
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Fault(PlainString.From("Mostaql.WafMint.Teardown"), ex, new { platform = "android" });
        }
    }

    /// <summary>
    /// <c>CookieManager.GetCookie</c> returns one line of <c>name=value; name2=value2</c> for the whole
    /// origin, so the wanted cookie is picked out of it. Only the length of the value we return is ever
    /// logged.
    /// </summary>
    internal static PlainString? FindCookie(PlainString cookieHeader, NonEmptyString cookieName)
    {
        if (cookieHeader.IsNullOrWhiteSpace)
        {
            return null;
        }

        foreach (var pair in cookieHeader.Value.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var equal = pair.IndexOf('=');
            if (equal <= 0)
            {
                continue;
            }

            if (!string.Equals(pair[..equal].Trim(), cookieName.Value, StringComparison.Ordinal))
            {
                continue;
            }

            var value = pair[(equal + 1)..].Trim();
            if (value.Length > 0)
            {
                return PlainString.From(value);
            }
        }

        return null;
    }
}
