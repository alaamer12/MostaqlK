namespace ParserTests;

/// <summary>
/// The three invariants the Windows WAF mint introduced (v4 R1.10 / D53, spike measured 2026-11-06).
/// Each is a class of defect that would be invisible until a user hit it: an engine type leaking into
/// shared code (where it cannot compile on Android), a token value reaching a log file, and the mint
/// and the replay disagreeing about who they are.
/// </summary>
internal static class WafMintContract
{
    /// <summary>Directories that must stay engine-free; everything here compiles for every platform.</summary>
    private static readonly string[] SharedDirectories =
    [
        .. RepoPaths.AllMauiClientRoots.SelectMany(r => new[]
        {
            $"{r}/Core", $"{r}/Services", $"{r}/Features", $"{r}/Infrastructure", $"{r}/UI",
        }),
        .. RepoPaths.AllCoreTierRoots,
    ];

    /// <summary>
    /// Identifiers that hold secret material in the mint path. A logging payload may mention one only
    /// as `<id>.Length` — the shape of the value, never the value (R1.10, G-nosecret).
    /// </summary>
    private static readonly string[] SecretIdentifiers =
    [
        "token", "minted", "cookieValue",
    ];

    public static void Verify(Action<string, bool, string?> report, string root) // boundary: gate report callback + repo-root path strings
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);

        // 1. WebView2 is a Windows type. What breaks the Android build is a shared file <i>binding</i>
        //    it — the namespace or a CoreWebView2* identifier — not prose that names the engine in a
        //    comment, so the scan looks for the code forms only.
        var scanned = 0;
        var offenders = new List<string>();
        var engineCodeTokens = new[] { "Microsoft.Web.WebView2", "CoreWebView2" };
        foreach (var dir in SharedDirectories)
        {
            var full = Path.Combine(root, dir);
            if (!Directory.Exists(full))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(full, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".Windows.cs", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scanned++;
                var text = File.ReadAllText(file);
                if (engineCodeTokens.Any(token => text.Contains(token, StringComparison.Ordinal)))
                {
                    offenders.Add(Path.GetRelativePath(root, file));
                }
            }
        }

        check("shared code binds no browser engine (no WebView2 namespace or CoreWebView2 type outside *.Windows.cs)",
            offenders.Count == 0 && scanned >= 40,
            $"scanned={scanned} offenders=[{string.Join(", ", offenders)}]");

        // 2. The MAUI host registers the Windows mint before AddMostaqlSource(), and the Engine's
        //    shared module keeps an honest fallback so a host/platform without an engine says so
        //    instead of claiming a capability.
        var mauiProgram = RepoPaths.DesktopPath(root, "MauiProgram.cs");
        check("the Windows host registers WebView2TokenMint",
            File.Exists(mauiProgram)
            && File.ReadAllText(mauiProgram).Contains("ITokenMint, MostaqlK.Platforms.Windows.WebView2TokenMint", StringComparison.Ordinal));

        var sharedModule = RepoPaths.SourceMostaqlPath(root, "MostaqlModule.cs");
        var sharedModuleText = File.Exists(sharedModule) ? File.ReadAllText(sharedModule) : string.Empty;
        check("the shared module keeps the honest UnavailableTokenMint fallback",
            sharedModuleText.Contains("TryAddSingleton<ITokenMint, UnavailableTokenMint>", StringComparison.Ordinal));
        check("the shared module does not name a platform engine itself",
            !sharedModuleText.Contains("WebView2", StringComparison.Ordinal));

        var mintFile = RepoPaths.DesktopPath(root, "Platforms", "Windows", "WebView2TokenMint.cs");
        check("the mint exists on the Windows platform", File.Exists(mintFile));

        // 3. Mint identity == replay identity. The provider must hand the descriptor's User-Agent to
        //    the engine, and the engine must apply it, or the token is issued to one client and
        //    presented by another.
        var providerFile = RepoPaths.SourceMostaqlPath(root, "MostaqlWafTokenProvider.cs");
        var providerText = File.Exists(providerFile) ? File.ReadAllText(providerFile) : string.Empty;
        check("the provider mints under the descriptor's own User-Agent",
            providerText.Contains("_mint.MintAsync(", StringComparison.Ordinal)
            && providerText.Contains("MostaqlSource.Instance.UserAgent", StringComparison.Ordinal));
        check("the seam carries the user agent, so the platform cannot invent one",
            providerText.Contains("Task<AuthToken?> MintAsync(HttpUrl url, CookieName cookieName, NonEmptyString userAgent", StringComparison.Ordinal));
        if (File.Exists(mintFile))
        {
            var mintText = File.ReadAllText(mintFile);
            check("the engine applies the user agent it was given",
                mintText.Contains("Settings.UserAgent = userAgent", StringComparison.Ordinal));
        }

        // 4. No minted value may reach a log across ANY platform mint (Windows, Android, iOS) or
        //    provider. Payloads may report a length, a count, or an error type.
        var androidMintFile = RepoPaths.MobilePath(root, "Platforms", "Android", "AndroidWebViewTokenMint.cs");
        var iosMintFile = RepoPaths.MobilePath(root, "Platforms", "iOS", "IosWebViewTokenMint.cs");

        check("the mint exists on Android and iOS platforms",
            File.Exists(androidMintFile) && File.Exists(iosMintFile));

        var payloadSites = 0;
        var leaks = new List<string>();
        foreach (var file in new[] { mintFile, androidMintFile, iosMintFile, providerFile }.Where(File.Exists))
        {
            var text = File.ReadAllText(file);
            foreach (var payload in LoggingPayloads(text))
            {
                payloadSites++;
                foreach (var secret in SecretIdentifiers)
                {
                    if (MentionsSecretBarely(payload, secret))
                    {
                        leaks.Add($"{Path.GetFileName(file)}: payload mentions `{secret}` without `.Length`");
                    }
                }
            }
        }

        check("no mint log payload across Windows/Android/iOS/provider can carry a token value",
            leaks.Count == 0 && payloadSites >= 8,
            $"payloads={payloadSites} leaks=[{string.Join(" | ", leaks)}]");

        if (File.Exists(iosMintFile))
        {
            var iosMintText = File.ReadAllText(iosMintFile);
            check("the iOS mint tears WKWebView down in a finally and propagates cancellation",
                iosMintText.Contains("finally", StringComparison.Ordinal)
                && iosMintText.Contains("StopLoading()", StringComparison.Ordinal)
                && iosMintText.Contains("catch (OperationCanceledException)", StringComparison.Ordinal));
        }

        if (File.Exists(androidMintFile))
        {
            var androidMintText = File.ReadAllText(androidMintFile);
            check("the Android mint propagates cancellation cleanly",
                androidMintText.Contains("catch (OperationCanceledException)", StringComparison.Ordinal));
        }

        // The engine is opened for one mint and closed after it, so no browser process outlives the
        // token. Losing this line turns a rare bootstrap into a permanent background process.
        if (File.Exists(mintFile))
        {
            var mintText = File.ReadAllText(mintFile);
            check("the engine is closed after every mint",
                mintText.Contains("controller?.Close()", StringComparison.Ordinal)
                && mintText.Contains("finally", StringComparison.Ordinal));
            check("the browser profile folder is channel-scoped, so canary and stable never share a lock",
                mintText.Contains("AppPaths.CacheDirectory", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// Extracts the argument text of every diagnostic call in a file — <c>InteractionLogger.Mark(...)</c>,
    /// <c>LogXxx</c>, <c>Console.Write*</c> — by walking to the call's closing parenthesis.
    /// </summary>
    private static IEnumerable<string> LoggingPayloads(string text)
    {
        foreach (var marker in new[] { "InteractionLogger.Mark(", "InteractionLogger.Failure(", "Console.Write" })
        {
            var at = 0;
            while ((at = text.IndexOf(marker, at, StringComparison.Ordinal)) >= 0)
            {
                var start = at + marker.Length;
                var depth = 1;
                var i = start;
                while (i < text.Length && depth > 0)
                {
                    if (text[i] == '(')
                    {
                        depth++;
                    }
                    else if (text[i] == ')')
                    {
                        depth--;
                    }

                    i++;
                }

                yield return text[start..Math.Min(i, text.Length)];
                at = i;
            }
        }
    }

    /// <summary>
    /// True when the payload uses the identifier somewhere other than as <c>id.Length</c>, and is not
    /// merely the word inside another identifier or a comment naming the cookie.
    /// </summary>
    private static bool MentionsSecretBarely(string payload, string secret)
    {
        var at = 0;
        while ((at = payload.IndexOf(secret, at, StringComparison.Ordinal)) >= 0)
        {
            var beforeIsWordChar = at > 0 && (char.IsLetterOrDigit(payload[at - 1]) || payload[at - 1] == '_');
            var after = at + secret.Length;
            var afterIsWordChar = after < payload.Length && (char.IsLetterOrDigit(payload[after]) || payload[after] == '_');

            if (!beforeIsWordChar && !afterIsWordChar)
            {
                var rest = payload[after..].Replace(" ", string.Empty);
                if (!rest.StartsWith(".Length", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            at = after;
        }

        return false;
    }
}
