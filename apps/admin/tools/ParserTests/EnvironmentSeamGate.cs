namespace ParserTests;

/// <summary>
/// Environment SSOT wall (repo-wide): raw environment access
/// (<c>Environment.GetEnvironmentVariable</c>, <c>SetEnvironmentVariable</c>,
/// <c>AddEnvironmentVariables</c>) may appear ONLY in sanctioned seam/boundary
/// files. Everything else must route through the surface's env seam
/// (admin: <c>DotEnvLoader</c>+<c>IConfiguration</c>, telegram:
/// <c>TelegramEnvironment</c>, flags: <c>FeatureFlagEvaluator</c>).
///
/// Two allowlist classes:
/// <list type="bullet">
/// <item><b>Seams</b> — the designated single point of env access per surface.</item>
/// <item><b>Ratchet debt</b> — pre-existing scattered reads frozen at today's file
/// set so the count can only shrink, never grow. Each entry is burn-down
/// candidates for a future capability/mode migration (test hooks and diag flags
/// compiled into shipping binaries).</item>
/// </list>
/// Tests and dev tools are exempt (they legitimately toggle env for coverage).
/// </summary>
internal static partial class EnvironmentSeamGate
{
    /// <summary>Designated env seams and OS/platform boundaries — may read env freely.</summary>
    private static readonly HashSet<string> AllowedSeams = new(StringComparer.OrdinalIgnoreCase)
    {
        // Admin surface: .env loader + design-time EF factory.
        "apps/admin/src/MostaqlK.Admin/Configuration/DotEnvLoader.cs",
        "apps/admin/src/MostaqlK.Admin/Persistence/AdminIdentityDbContextFactory.cs",
        // Telegram surface: THE env seam.
        "apps/telegram/Configuration/TelegramEnvironment.cs",
        // Shared flag evaluator owns MOSTAQLK_FF_* for every surface.
        "packages/MostaqlK.Foundation/Core/FeatureFlags/FeatureFlagEvaluator.cs",
        // Channel-identity boundary (test data-root override).
        "packages/MostaqlK.Foundation/Core/Platform/ChannelIdentity.cs",
        // Container boundary (cgroup detection is OS-owned).
        "apps/admin/src/MostaqlK.Admin/Infrastructure/Memory/CgroupMemoryReader.cs",
        // Desktop Windows platform partials — OS boundary (PATH, WEBVIEW2_*, watchdog).
        "apps/desktop/Platforms/Windows/AppWatchdog.cs",
        "apps/desktop/Platforms/Windows/Program.cs",
        "apps/desktop/Platforms/Windows/WebView2TokenMint.cs",
    };

    /// <summary>
    /// Ratchet debt — env reads that predate the seam discipline. Frozen: these
    /// files may keep their current reads but NO new file may join this list, and
    /// migrating a read out of one is always welcome. Burn-down order: test/diag
    /// hooks first (MOSTAQLK_TEST_*, MOSTAQLK_DIAG_*, MOSTAQLK_NO_SETTLE,
    /// MOSTAQLK_DB_LATENCY, MOSTAQLK_COOKIE_*), then container/diag toggles.
    /// </summary>
    private static readonly HashSet<string> RatchetDebt = new(StringComparer.OrdinalIgnoreCase)
    {
        "runtime/MostaqlK.Runtime/Infrastructure/Database/SqliteConnectionFactory.cs",   // MOSTAQLK_DB_LATENCY debug poison
        "runtime/MostaqlK.Runtime/Infrastructure/Http/CookieJar.cs",                    // MOSTAQLK_COOKIE_* injection
        "runtime/MostaqlK.Runtime/Services/Diagnostics/FeedTrace.cs",                   // MOSTAQLK_TRACE_FEED
        "runtime/MostaqlK.Runtime/Services/Diagnostics/InteractionLogger.cs",           // MOSTAQLK_DIAG_NET
        "packages/MostaqlK.Maui.Shared/Services/Diagnostics/CrashReporter.cs",          // MOSTAQLK_DIAG_COM
        "packages/MostaqlK.Maui.Shared/UI/PlatformComponents/ContentSettle/ContentSettle.cs", // MOSTAQLK_NO_SETTLE test hook
        "packages/MostaqlK.Maui.Shared/UI/PlatformComponents/PipelineRadar/PipelineRadar.Windows.cs", // MOSTAQLK_TEST_RADAR_FAULT test hook
    };

    private static readonly string[] ScanRoots =
    [
        "apps", "packages", "runtime", "capabilities", "sources",
    ];

    [System.Text.RegularExpressions.GeneratedRegex(@"Environment\.(Get|Set)EnvironmentVariable", System.Text.RegularExpressions.RegexOptions.CultureInvariant, 1000)]
    private static partial System.Text.RegularExpressions.Regex EnvAccessPattern();

    [System.Text.RegularExpressions.GeneratedRegex(@"AddEnvironmentVariables\s*\(", System.Text.RegularExpressions.RegexOptions.CultureInvariant, 1000)]
    private static partial System.Text.RegularExpressions.Regex EnvConfigPattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path
    {
        int scanned = 0;
        var violations = new List<string>();
        var ratchetUsed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string scanRoot in ScanRoots)
        {
            string absoluteRoot = Path.Combine(root, scanRoot);
            if (!Directory.Exists(absoluteRoot))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(absoluteRoot, "*.cs", SearchOption.AllDirectories))
            {
                string normalized = file.Replace('\\', '/');
                if (normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    || normalized.Contains("/tests/", StringComparison.OrdinalIgnoreCase)
                    || normalized.Contains("/tools/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                scanned++;

                bool hasAccess = File.ReadLines(file).Any(line =>
                    EnvAccessPattern().IsMatch(line) || EnvConfigPattern().IsMatch(line));
                if (!hasAccess)
                {
                    continue;
                }

                if (AllowedSeams.Contains(rel))
                {
                    continue;
                }

                if (RatchetDebt.Contains(rel))
                {
                    ratchetUsed.Add(rel);
                    continue;
                }

                violations.Add(rel);
            }
        }

        check("env-seam: scanned >= 500 non-test C# files",
            scanned >= 500,
            $"scanned={scanned}");

        check("env-seam: raw env access confined to sanctioned seams/boundaries",
            violations.Count == 0,
            $"violations=[{string.Join(", ", violations.Distinct().Take(15))}]");

        // Ratchet integrity: every debt file must still exist and still read env —
        // a migrated file must leave the list (same-change duty), a deleted file
        // must not linger as phantom debt.
        var staleDebt = RatchetDebt.Where(d => !ratchetUsed.Contains(d)).ToList();
        check("env-seam: ratchet-debt list contains no stale entries",
            staleDebt.Count == 0,
            $"stale=[{string.Join(", ", staleDebt)}]");
    }
}
