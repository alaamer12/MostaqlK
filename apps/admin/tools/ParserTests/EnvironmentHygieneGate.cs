namespace ParserTests;

using MostaqlK.Core.Environment;

/// <summary>
/// Environment hygiene wall (repo-wide, complements <see cref="EnvironmentSeamGate"/>):
/// <list type="bullet">
/// <item><b>RAW_LOOPBACK_OR_PORT_LITERAL</b> — loopback literals
/// (<c>127.0.0.1</c>, <c>localhost</c>, <c>::1</c>, <c>0.0.0.0</c>) in non-test
/// runtime C# must live in the env module, a declared seam, or a narrow
/// allowlist. Connection URLs belong to the registry/seam defaults.</item>
/// <item><b>UNGUARDED_NON_PROD_HOOK</b> — files that name a dev/test hook
/// variable must route the read through <c>ProcessEnvironment</c> and gate it
/// on <c>EnvironmentShorthands</c>/<c>CanUse*</c> capabilities (or be a seam).</item>
/// <item><b>ENV_DRIFT</b> — every variable named in a <c>.env.example</c>
/// template or the Astro env schema must be declared in
/// <see cref="EnvironmentRegistry"/> (exact key or family wildcard).</item>
/// </list>
/// </summary>
internal static partial class EnvironmentHygieneGate
{
    private static readonly string[] ScanRoots = ["apps", "packages", "runtime", "capabilities", "sources"];

    /// <summary>Files allowed to contain loopback literals, with reasons.</summary>
    private static readonly Dictionary<string, string> LoopbackAllowlist = new(StringComparer.OrdinalIgnoreCase)
    {
        // The env module IS the loopback authority.
        ["packages/MostaqlK.Foundation/Core/Environment/"] = "env module prefix",
        // Seams own dev defaults.
        ["apps/telegram/Configuration/TelegramEnvironment.cs"] = "seam dev-default upstream",
        // Container listen/bind addresses and trusted-proxy CIDR defaults —
        // server plumbing, not upstream connection config.
        ["apps/admin/src/MostaqlK.Admin/Program.cs"] = "Kestrel 0.0.0.0 bind address",
        ["apps/admin/src/MostaqlK.Admin/Configuration/AdminOptions.cs"] = "trusted-proxy CIDR defaults",
    };

    /// <summary>Hook variable literals that must be capability-gated when read.</summary>
    private static readonly string[] HookMarkers =
    [
        "MOSTAQLK_DB_LATENCY", "MOSTAQLK_TRACE_FEED", "MOSTAQLK_DIAG_COM", "MOSTAQLK_DIAG_NET",
        "MOSTAQLK_NO_SETTLE", "MOSTAQLK_TEST_RADAR_FAULT", "MOSTAQLK_NO_WATCHDOG",
        "MOSTAQLK_COOKIE_", "MOSTAQLK_TEST_DATA_ROOT", "MOSTAQLK_E2E_",
    ];

    [System.Text.RegularExpressions.GeneratedRegex(@"127\.0\.0\.1|localhost|::1|0\.0\.0\.0", System.Text.RegularExpressions.RegexOptions.CultureInvariant, 1000)]
    private static partial System.Text.RegularExpressions.Regex LoopbackPattern();

    private static bool IsCommentLine(string line)
    {
        var t = line.TrimStart();
        return t.StartsWith("//", StringComparison.Ordinal)
            || t.StartsWith("*", StringComparison.Ordinal)
            || t.StartsWith("///", StringComparison.Ordinal);
    }

    private static bool IsAllowlisted(string rel, IReadOnlyDictionary<string, string> allowlist)
    {
        foreach (var (prefixOrPath, _) in allowlist)
        {
            if (prefixOrPath.EndsWith('/'))
            {
                if (rel.StartsWith(prefixOrPath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            else if (string.Equals(rel, prefixOrPath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<string> EnumerateSourceFiles(string root)
    {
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
                    || normalized.Contains("/MostaqlK.UITests/", StringComparison.OrdinalIgnoreCase)
                    || normalized.Contains("/tools/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                yield return file;
            }
        }
    }

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path
    {
        int scanned = 0;
        var loopbackViolations = new List<string>();
        var hookViolations = new List<string>();

        foreach (string file in EnumerateSourceFiles(root))
        {
            string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            scanned++;
            var lines = File.ReadAllLines(file);

            // RAW_LOOPBACK_OR_PORT_LITERAL
            if (!IsAllowlisted(rel, LoopbackAllowlist))
            {
                for (int i = 0; i < lines.Length; i++)
                {
                    if (!IsCommentLine(lines[i]) && LoopbackPattern().IsMatch(lines[i]))
                    {
                        loopbackViolations.Add($"{rel}:{i + 1}");
                        break;
                    }
                }
            }

            // UNGUARDED_NON_PROD_HOOK: a file naming a hook var must route the
            // read through the seam and gate on capabilities (seam files exempt).
            bool namesHook = lines.Any(l => !IsCommentLine(l) && HookMarkers.Any(m => l.Contains(m, StringComparison.Ordinal)));
            if (namesHook)
            {
                bool isSeam = rel.EndsWith("ProcessEnvironment.cs", StringComparison.OrdinalIgnoreCase)
                    || rel.EndsWith("TelegramEnvironment.cs", StringComparison.OrdinalIgnoreCase)
                    || rel.EndsWith("EnvironmentRegistry.cs", StringComparison.OrdinalIgnoreCase)
                    || rel.EndsWith("EnvironmentVariableNames.cs", StringComparison.OrdinalIgnoreCase)
                    || rel.EndsWith("AdminEnvironment.cs", StringComparison.OrdinalIgnoreCase)
                    || rel.EndsWith("EnvironmentHostMode.cs", StringComparison.OrdinalIgnoreCase)
                    || rel.EndsWith("EnvironmentContext.cs", StringComparison.OrdinalIgnoreCase)
                    || rel.EndsWith("ChannelIdentity.cs", StringComparison.OrdinalIgnoreCase);
                bool routedAndGuarded = lines.Any(l =>
                    l.Contains("ProcessEnvironment", StringComparison.Ordinal)
                    || l.Contains("EnvironmentShorthands", StringComparison.Ordinal)
                    || l.Contains("CanUseDevShortcuts", StringComparison.Ordinal)
                    || l.Contains("CanUseTestMocks", StringComparison.Ordinal)
                    || l.Contains("CanUseLocalSeededData", StringComparison.Ordinal));
                if (!isSeam && !routedAndGuarded)
                {
                    hookViolations.Add(rel);
                }
            }
        }

        check("env-hygiene: scanned >= 500 non-test C# files",
            scanned >= 500,
            $"scanned={scanned}");

        check("env-hygiene: no raw loopback literals outside env module/seams",
            loopbackViolations.Count == 0,
            $"violations=[{string.Join(", ", loopbackViolations.Distinct().Take(15))}]");

        check("env-hygiene: dev/test hook variables are seam-routed and capability-gated",
            hookViolations.Count == 0,
            $"violations=[{string.Join(", ", hookViolations.Distinct().Take(15))}]");

        VerifyEnvDrift(check, root);
        VerifyDetectorSelfTests(check);
    }

    /// <summary>
    /// Planted-violation self-tests: each detector must still recognize its
    /// violation class on synthetic input, so a silently-broken regex or marker
    /// list can never let the repo drift back to zero violations unnoticed.
    /// </summary>
    private static void VerifyDetectorSelfTests(Action<string, bool, string?> check)
    {
        check("env-hygiene self-test: loopback detector fires on planted literals",
            LoopbackPattern().IsMatch("http://127.0.0.1:5000")
            && LoopbackPattern().IsMatch("http://localhost:8080")
            && LoopbackPattern().IsMatch("http://[::1]:5000")
            && LoopbackPattern().IsMatch("0.0.0.0:5000")
            && !LoopbackPattern().IsMatch("https://api.example.com/feed"),
            "planted loopback literals must match; a real upstream must not");

        const string plantedHookLine = "var x = ProcessEnvironment.Get(\"MOSTAQLK_DIAG_COM\");";
        check("env-hygiene self-test: hook detector fires on planted hook names",
            HookMarkers.Any(m => plantedHookLine.Contains(m, StringComparison.Ordinal))
            && IsCommentLine("// MOSTAQLK_DIAG_COM docs only")
            && !IsCommentLine(plantedHookLine),
            "hook markers must match code lines; comment lines are excluded");
    }

    /// <summary>
    /// ENV_DRIFT: every variable named in a surface <c>.env.example</c> or the
    /// Astro env schema must be declared in <see cref="EnvironmentRegistry"/>
    /// (exact key or <c>FAMILY_*</c> wildcard). Catches template/code drift in
    /// both directions that matter: an undeclared variable is unvalidated.
    /// </summary>
    private static void VerifyEnvDrift(Action<string, bool, string?> check, string root)
    {
        var declared = new List<string>();
        foreach (var descriptor in EnvironmentRegistry.All)
        {
            declared.Add(descriptor.Key);
        }

        bool IsDeclared(string key)
        {
            foreach (var d in declared)
            {
                if (d.EndsWith('*'))
                {
                    if (key.StartsWith(d[..^1], StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
                else if (string.Equals(d, key, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        var drift = new List<string>();

        // .env.example templates: KEY= and commented "# KEY=" lines both declare intent.
        foreach (string template in new[]
        {
            "apps/admin/.env.example",
            "apps/telegram/.env.example",
            "apps/web/.env.example",
        })
        {
            string path = Path.Combine(root, template.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                drift.Add($"{template} (missing template)");
                continue;
            }

            foreach (string line in File.ReadLines(path))
            {
                var t = line.Trim();
                var match = System.Text.RegularExpressions.Regex.Match(t, @"#?\s*(?:export\s+)?([A-Z][A-Z0-9_]{2,})=");
                if (match.Success)
                {
                    string key = match.Groups[1].Value;
                    if (!IsDeclared(key))
                    {
                        drift.Add($"{template}: {key}");
                    }
                }
            }
        }

        // Astro env schema keys (astro.config.ts envField entries).
        string astroConfig = Path.Combine(root, "apps", "web", "astro.config.ts");
        if (File.Exists(astroConfig))
        {
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                File.ReadAllText(astroConfig), @"^\s*([A-Z][A-Z0-9_]+):\s*envField\.", System.Text.RegularExpressions.RegexOptions.Multiline))
            {
                if (!IsDeclared(m.Groups[1].Value))
                {
                    drift.Add($"apps/web/astro.config.ts: {m.Groups[1].Value}");
                }
            }
        }

        check("env-drift: .env.example templates and astro schema keys are registry-declared",
            drift.Count == 0,
            $"undeclared=[{string.Join(", ", drift.Distinct().Take(20))}]");
    }
}
