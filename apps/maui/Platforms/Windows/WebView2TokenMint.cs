using Microsoft.Maui.ApplicationModel;
using Microsoft.Web.WebView2.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Platforms.Windows;

/// <summary>
/// The Windows half of the AWS WAF bootstrap (v4 R1.10 / D53): the operating system's own WebView2
/// engine opens one challenge page, runs the interstitial's JavaScript, and hands back the cookie the
/// site set. No browser is shipped and none is downloaded — this is the engine Windows already has.
/// <para>
/// Measured on 2026-11-06 against <c>/u/</c>, which is where the challenge script actually runs:
/// token minted in 0.5–3.0 s, <c>navigator.webdriver</c> reported <c>undefined</c>, and a plain
/// <see cref="HttpClient"/> replay carrying only that cookie returned HTTP 200 with 75,864 bytes of
/// real profile HTML. The same route without the token answers HTTP 202. That closes the one question
/// D53 left open (whether WebView2 passes where headless Chromium did) and is why this file exists.
/// </para>
/// <para>
/// The engine is parented to the app's own window and kept invisible, and the whole mint runs on the
/// UI thread because a <c>CoreWebView2</c> is apartment-affine: it must be created and used by the same
/// thread, and the WinUI window's dispatcher is that thread. Nothing here blocks it — every step is
/// awaited, so the app stays responsive through the wait.
/// </para>
/// <para>
/// <b>Secret discipline:</b> the minted value is a cookie, so it is never logged, never written to a
/// snapshot row, and never returned anywhere except back to the fetcher that replays it. Only lengths
/// and counters are reported.
/// </para>
/// </summary>
public sealed class WebView2TokenMint : ITokenMint
{
    /// <summary>
    /// The one argument the challenge actually needs: without it Blink publishes
    /// <c>navigator.webdriver = true</c> and the interstitial never finishes solving (the prior art's
    /// stealth finding, reproduced here as a launch argument rather than a patch).
    /// </summary>
    private const string BrowserArguments =
        "--disable-blink-features=AutomationControlled --no-first-run --disable-features=msSmartScreenProtection";

    /// <summary>
    /// Belt-and-braces over the launch argument: some engine builds still expose the property, and the
    /// sites' challenge script reads it.
    /// </summary>
    private const string HideWebdriverScript =
        "Object.defineProperty(Navigator.prototype, 'webdriver', { get: () => undefined });";

    /// <summary>
    /// Wall-clock budget for one mint. Measured cost is 0.5–3.0 s; 30 s is the point where a stalled
    /// challenge is treated as "no token" rather than hanging the pipeline that asked.
    /// </summary>
    public const int MintBudgetSeconds = 30;

    private const int PollStepMs = 250;

    private static readonly Lazy<bool> RuntimePresent = new(DetectRuntime);

    private static bool DetectRuntime()
    {
        try
        {
            return !string.IsNullOrWhiteSpace(CoreWebView2Environment.GetAvailableBrowserVersionString());
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Mostaql.WafMint"), PlainString.From("NO-RUNTIME"), new { error = ex.GetType().Name });
            return false;
        }
    }

    public PlainBool IsAvailable => PlainBool.From(RuntimePresent.Value);

    public async Task<AuthToken?> MintAsync(HttpUrl url, CookieName cookieName, NonEmptyString userAgent, CancellationToken cancellationToken)
    {
        if (!IsAvailable.Value)
        {
            return null;
        }

        var hwnd = ResolveHostWindowHandle();
        if (hwnd == IntPtr.Zero)
        {
            // No window to parent the engine to (still onboarding, or the shell was never created).
            // Honest answer: no token. The caller keeps its typed challenge error.
            return null;
        }

        // A CoreWebView2 is apartment-affine: it must be created and used by one thread, and the WinUI
        // window's dispatcher is that thread. This hands the mint there and awaits the result without
        // blocking the caller — BeginInvokeOnMainThread is the dispatch the rest of the app already
        // uses, and the completion source is explicit rather than relying on a helper overload.
        var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                completion.TrySetResult(await MintOnUIThreadAsync(url.Primitive.Value, cookieName.Primitive.Value, userAgent.Value, hwnd, cancellationToken));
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
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Mostaql.WafMint"), PlainString.From("E"), new { error = ex.GetType().Name });
            return null;
        }
    }

    private static IntPtr ResolveHostWindowHandle()
    {
        try
        {
            var platformWindow = Microsoft.Maui.Controls.Application.Current?.Windows
                .FirstOrDefault(w => w.Handler is not null)
                ?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;

            return platformWindow is null
                ? IntPtr.Zero
                : WinRT.Interop.WindowNative.GetWindowHandle(platformWindow);
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Mostaql.WafMint"), PlainString.From("NO-HWND"), new { error = ex.GetType().Name });
            return IntPtr.Zero;
        }
    }

    private static async Task<string?> MintOnUIThreadAsync(
        string url,
        string cookieName,
        string userAgent,
        IntPtr hostWindowHandle,
        CancellationToken cancellationToken)
    {
        CoreWebView2Controller? controller = null;
        try
        {
            // The projection this app links exposes only the parameterless factory, so the profile
            // folder and the launch flag are handed to the engine the documented way instead: two
            // WEBVIEW2_* environment variables set before the environment is created. Measured
            // 2026-11-06 — the engine reports the folder back verbatim and the challenge still
            // resolves with `navigator.webdriver` undefined.
            ApplyEngineConfiguration();
            var environment = await CoreWebView2Environment.CreateAsync();

            // The C#/WinRT projection this app compiles against does not take a bare HWND: the window
            // handle is wrapped first (CreateFromWindowHandle), and the 3-argument environment factory
            // is published as CreateWithOptionsAsync rather than an overload of CreateAsync. Verified
            // against the projection assembly's own metadata, not from documentation.
            var windowReference = CoreWebView2ControllerWindowReference.CreateFromWindowHandle(
                (ulong)hostWindowHandle.ToInt64());
            controller = await environment.CreateCoreWebView2ControllerAsync(windowReference);
            controller.IsVisible = false;
            var core = controller.CoreWebView2;

            // Mint under the same identity the fetcher will replay with: the token is issued to a
            // client, and minting as Edge then requesting as Chrome/126 makes the two halves of one
            // session disagree for no reason. Both orderings were measured to pass; this one is
            // self-consistent, so it is the one that ships.
            if (!string.IsNullOrWhiteSpace(userAgent))
            {
                core.Settings.UserAgent = userAgent;
            }

            await core.AddScriptToExecuteOnDocumentCreatedAsync(HideWebdriverScript);
            core.Navigate(url);

            var origin = new Uri(url).GetLeftPart(UriPartial.Authority);
            var deadline = DateTime.UtcNow.AddSeconds(MintBudgetSeconds);

            while (DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Delay(PollStepMs, cancellationToken);

                var cookies = await core.CookieManager.GetCookiesAsync(origin);
                foreach (var cookie in cookies)
                {
                    if (!string.Equals(cookie.Name, cookieName, StringComparison.Ordinal) || string.IsNullOrEmpty(cookie.Value))
                    {
                        continue;
                    }

                    // Length only — never the value (R1.10 / G-nosecret).
                    MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Mostaql.WafMint"), PlainString.From("OK"), new { cookie = cookieName, length = cookie.Value.Length });
                    return cookie.Value;
                }
            }

            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Mostaql.WafMint"), PlainString.From("TIMEOUT"), new { budgetSeconds = MintBudgetSeconds });
            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Mostaql.WafMint"), PlainString.From("E"), new { error = ex.GetType().Name });
            return null;
        }
        finally
        {
            // The engine is opened for the mint and closed right after it, exactly as the prior art
            // does: the token outlives the browser, so keeping a browser alive would cost memory to
            // hold nothing.
            controller?.Close();
        }
    }

    /// <summary>
    /// WebView2 needs a writable profile directory. It lives under the channel's own cache root, so a
    /// canary build and a stable build never share a browser profile — the coexistence smoke runs both
    /// at once, and two processes on one <c>EBWebView</c> folder fight over its lock — and it is
    /// disposable like any other cache.
    /// </summary>
    private static string UserDataFolder()
    {
        var folder = Path.Combine(MostaqlK.Core.Platform.AppPaths.CacheDirectory, "webview2");
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>
    /// Published once per process, before the first environment is created, because the engine reads
    /// these at creation time. This app owns no other WebView2 host, so writing them process-wide is
    /// safe; if a second consumer ever appears it inherits the same channel-scoped folder, which is
    /// what it should want anyway.
    /// </summary>
    private static void ApplyEngineConfiguration()
    {
        if (_configured)
        {
            return;
        }

        lock (ConfigGate)
        {
            if (_configured)
            {
                return;
            }

            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", UserDataFolder());
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", BrowserArguments);
            _configured = true;
        }
    }

    private static readonly Lock ConfigGate = new();

    private static volatile bool _configured;
}
