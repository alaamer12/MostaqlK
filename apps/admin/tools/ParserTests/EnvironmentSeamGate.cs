namespace ParserTests;

/// <summary>
/// Environment SSOT wall (repo-wide): raw environment access
/// (<c>Environment.GetEnvironmentVariable</c>, <c>SetEnvironmentVariable</c>,
/// <c>GetEnvironmentVariables</c>, <c>AddEnvironmentVariables</c>) may appear
/// ONLY in sanctioned seam/boundary files. Everything else routes through the
/// surface's env seam:
/// <list type="bullet">
/// <item>shared .NET tier (packages/, runtime/, capabilities/, sources/):
/// <c>ProcessEnvironment</c> — the single raw-read seam in
/// <c>packages/MostaqlK.Foundation/Core/Environment/</c>.</item>
/// <item>admin host: <c>DotEnvLoader</c> + <c>IConfiguration</c> +
/// <c>AdminEnvironment</c>.</item>
/// <item>telegram host: <c>TelegramEnvironment</c>.</item>
/// <item>flags: <c>RuntimeFeatureFlagEvaluator</c> (reads via ProcessEnvironment).</item>
/// <item>OS/platform boundaries (WebView2, bundle extraction, PATH) stay
/// seams by nature — they manage process-level plumbing, not app config.</item>
/// </list>
/// Tests and dev tools are exempt (they legitimately toggle env for coverage).
/// The ratchet-debt list is empty: every pre-existing scattered read has been
/// migrated to <c>ProcessEnvironment</c> + capability gates. The staleness
/// check remains so a re-added debt file is caught immediately.
/// </summary>
internal static partial class EnvironmentSeamGate
{
    /// <summary>Designated env seams and OS/platform boundaries — may read env freely.</summary>
    private static readonly HashSet<string> AllowedSeams = new(StringComparer.OrdinalIgnoreCase)
    {
        // Shared-tier seam: THE raw env reader for packages/runtime/capabilities/sources.
        "packages/MostaqlK.Foundation/Core/Environment/ProcessEnvironment.cs",
        // Admin surface: .env loader + design-time EF factory + mode seam.
        "apps/admin/src/MostaqlK.Admin/Configuration/DotEnvLoader.cs",
        "apps/admin/src/MostaqlK.Admin/Configuration/AdminEnvironment.cs",
        "apps/admin/src/MostaqlK.Admin/Persistence/AdminIdentityDbContextFactory.cs",
        // Telegram surface: THE env seam.
        "apps/telegram/Configuration/TelegramEnvironment.cs",
        // Desktop Windows platform boundaries — OS plumbing (PATH, WEBVIEW2_*,
        // bundle extraction, watchdog disable), not application configuration.
        "apps/desktop/Platforms/Windows/AppWatchdog.cs",
        "apps/desktop/Platforms/Windows/Program.cs",
        "apps/desktop/Platforms/Windows/WebView2TokenMint.cs",
    };

    /// <summary>
    /// Ratchet debt — env reads that predate the seam discipline. Currently
    /// EMPTY: all seven original debt files now read through
    /// <c>ProcessEnvironment</c> and are capability-gated. The mechanism stays
    /// so any future debt is frozen, never grown.
    /// </summary>
    private static readonly HashSet<string> RatchetDebt = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] ScanRoots =
    [
        "apps", "packages", "runtime", "capabilities", "sources",
    ];

    [System.Text.RegularExpressions.GeneratedRegex(@"Environment\.(Get|Set)EnvironmentVariable", System.Text.RegularExpressions.RegexOptions.CultureInvariant, 1000)]
    private static partial System.Text.RegularExpressions.Regex EnvAccessPattern();

    [System.Text.RegularExpressions.GeneratedRegex(@"GetEnvironmentVariables\s*\(", System.Text.RegularExpressions.RegexOptions.CultureInvariant, 1000)]
    private static partial System.Text.RegularExpressions.Regex EnvVariablesPattern();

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
                    EnvAccessPattern().IsMatch(line) || EnvVariablesPattern().IsMatch(line) || EnvConfigPattern().IsMatch(line));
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
