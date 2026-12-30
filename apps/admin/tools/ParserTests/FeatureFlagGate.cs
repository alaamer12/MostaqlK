using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace ParserTests;

/// <summary>
/// Drift gate keeping the tier-owned flag catalogs (<see cref="MostaqlKFlags"/>
/// plus the host catalogs discovered by source scan),
/// <c>docs/feature-flags/ff.config.json</c>, <c>docs/feature-flags/README.md</c>
/// registry, and caller usage aligned without raw string bypasses.
/// </summary>
internal static partial class FeatureFlagGate
{
    [GeneratedRegex(@"\bIsEnabled\s*\(\s*""", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex RawIsEnabledLiteralPattern();

    [GeneratedRegex(@"Key\(""([a-z]+(?:\.[a-z0-9_]+){2,4})""\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex CatalogKeyLiteralPattern();

    [GeneratedRegex(@"\b(?:IFeatureFlagEvaluator|FeatureFlagKey|ChannelIdentity|RuntimeFeatureFlagEvaluator)\b|\bIsEnabled\s*\(", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ManifestCouplingPattern();

    // Flag KEYS and MOSTAQLK_FF_* env names only — capability vocabulary like
    // canOverrideFeatureFlags and the stickyBucketHash doc reference are legitimate.
    [GeneratedRegex(@"MOSTAQLK_FF_|\b(?:ops|rel)\.[a-z0-9_]+(?:\.[a-z0-9_]+)+\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex WebFlagLeakPattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path strings
    {
        string ffDir = Path.Combine(root, "docs", "feature-flags");
        string configPath = Path.Combine(ffDir, "ff.config.json");
        string registryPath = Path.Combine(ffDir, "README.md");
        string indexPath = Path.Combine(ffDir, "index.md");

        check("feature-flags: docs/feature-flags/ff.config.json exists",
            File.Exists(configPath),
            configPath);

        bool configParsed = false;
        string? tier = null;
        if (File.Exists(configPath))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(configPath));
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("tier", out JsonElement tierElement)
                    && tierElement.ValueKind == JsonValueKind.String)
                {
                    tier = tierElement.GetString();
                    configParsed = string.Equals(tier, "scale", StringComparison.Ordinal);
                }
            }
            catch (JsonException)
            {
                configParsed = false;
            }
        }

        check("feature-flags: ff.config.json parses with tier=scale",
            configParsed,
            $"tier={tier ?? "(none)"}");

        check("feature-flags: docs/feature-flags/README.md registry exists",
            File.Exists(registryPath),
            registryPath);

        check("feature-flags: docs/feature-flags/index.md exists",
            File.Exists(indexPath),
            indexPath);

        string registryText = File.Exists(registryPath) ? File.ReadAllText(registryPath) : string.Empty;
        string indexText = File.Exists(indexPath) ? File.ReadAllText(indexPath) : string.Empty;

        // 1. Reflect the cross-surface catalog (Capabilities is referenced).
        List<(string Name, FeatureFlagKey Key)> constants = typeof(MostaqlKFlags)
            .GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(p => p.PropertyType == typeof(FeatureFlagKey))
            .Select(p => (p.Name, (FeatureFlagKey)p.GetValue(null)!))
            .ToList();

        check("feature-flags: MostaqlKFlags declares at least 3 flag constants",
            constants.Count >= 3,
            $"count={constants.Count}");

        // 2. Discover host-owned catalog keys by scanning the catalog source files
        //    (app assemblies are not referenced by this gate project).
        var hostKeys = new SortedSet<string>(StringComparer.Ordinal);
        string[] catalogFiles =
        [
            "apps/mobile/Features/Flags/MobileFlags.cs",
            "apps/admin/src/MostaqlK.Admin/FeatureFlags/AdminFlags.cs",
            "apps/telegram/FeatureFlags/TelegramFlags.cs",
        ];
        foreach (string relative in catalogFiles)
        {
            string path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                check($"feature-flags: host catalog exists at {relative}", false, path);
                continue;
            }

            foreach (Match match in CatalogKeyLiteralPattern().Matches(File.ReadAllText(path)))
            {
                hostKeys.Add(match.Groups[1].Value);
            }
        }

        // 3. Every catalog key (reflected + host-scanned) must appear in the
        //    README registry table and be mentioned in index.md.
        var allKeys = constants.Select(c => c.Key.ToString())
            .Concat(hostKeys)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        List<string> missingInRegistry = allKeys
            .Where(k => !registryText.Contains($"| {k} |", StringComparison.Ordinal))
            .ToList();

        check("feature-flags: every catalog key is registered in docs/feature-flags/README.md",
            missingInRegistry.Count == 0,
            string.Join(", ", missingInRegistry));

        List<string> missingInIndex = allKeys
            .Where(k => !indexText.Contains($"`{k}`", StringComparison.Ordinal))
            .ToList();

        check("feature-flags: every catalog key is documented in docs/feature-flags/index.md",
            missingInIndex.Count == 0,
            string.Join(", ", missingInIndex));

        // 4. Host catalog key count sanity: the three host files must yield keys.
        check("feature-flags: host catalogs yielded flag keys",
            hostKeys.Count >= 6,
            $"count={hostKeys.Count}");

        VerifyNoRawFlagLiteralBypasses(check, root);
        VerifyManifestPurity(check, root);
        VerifyWebFlagAbsence(check, root);
        VerifyDossierParity(check, root, allKeys, registryText);
    }

    /// <summary>
    /// G7 — pure manifest check: <c>sources/**</c> modules declare capability structure only.
    /// Feature flags, channel identity, and evaluator calls are host concerns composed via
    /// <c>PlatformEnablement</c>; a source that reads them breaks the /fc × /ff layering.
    /// </summary>
    private static void VerifyManifestPurity(Action<string, bool, string?> check, string root)
    {
        string sourcesDir = Path.Combine(root, "sources");
        var violations = new List<string>();
        int scanned = 0;
        if (Directory.Exists(sourcesDir))
        {
            foreach (string file in Directory.EnumerateFiles(sourcesDir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/obj/", StringComparison.Ordinal) || rel.Contains("/bin/", StringComparison.Ordinal))
                {
                    continue;
                }

                scanned++;
                string text = File.ReadAllText(file);
                foreach (System.Text.RegularExpressions.Match match in ManifestCouplingPattern().Matches(text))
                {
                    violations.Add($"{rel}: '{match.Value}'");
                }
            }
        }

        check("feature-flags: sources/** manifest purity scan covered modules (G7)", scanned >= 10, $"scanned={scanned}");
        check("feature-flags: sources/** carry zero flag/channel/evaluator coupling (G7)",
            violations.Count == 0,
            violations.Count == 0 ? null : string.Join(" | ", violations.Take(8)));
    }

    /// <summary>
    /// G7 — apps/web receives no flag dump: the Astro app may only carry the pure
    /// sticky-bucket hash math. Any flag key, <c>MOSTAQLK_FF_*</c> env name, or evaluator
    /// vocabulary in web sources is a leak.
    /// </summary>
    private static void VerifyWebFlagAbsence(Action<string, bool, string?> check, string root)
    {
        string webDir = Path.Combine(root, "apps", "web");
        var violations = new List<string>();
        int scanned = 0;
        if (Directory.Exists(webDir))
        {
            foreach (string file in Directory.EnumerateFiles(webDir, "*.*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(file);
                if (ext is not (".ts" or ".tsx" or ".astro" or ".js" or ".jsx" or ".mjs"))
                {
                    continue;
                }

                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/node_modules/", StringComparison.Ordinal) || rel.Contains("/dist/", StringComparison.Ordinal))
                {
                    continue;
                }

                scanned++;
                string text = File.ReadAllText(file);
                foreach (System.Text.RegularExpressions.Match match in WebFlagLeakPattern().Matches(text))
                {
                    violations.Add($"{rel}: '{match.Value}'");
                }
            }
        }

        check("feature-flags: apps/web source scan covered web tree (G7)", scanned >= 20, $"scanned={scanned}");
        check("feature-flags: apps/web carries zero flag names/env literals (G7)",
            violations.Count == 0,
            violations.Count == 0 ? null : string.Join(" | ", violations.Take(8)));
    }

    /// <summary>
    /// G7 — registry/dossier parity: every catalog key must have a dossier at
    /// <c>docs/feature-flags/{key}/index.md</c> whose front-matter carries non-blank
    /// <c>owner</c>, <c>review_by</c>, and <c>cleanup_ticket</c> (ff_check fields the
    /// scale tier mandates).
    /// </summary>
    private static void VerifyDossierParity(Action<string, bool, string?> check, string root, IReadOnlyList<string> allKeys, string registryText)
    {
        string ffDir = Path.Combine(root, "docs", "feature-flags");
        var registryStatuses = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in registryText.Split('\n'))
        {
            if (!line.StartsWith("| ", StringComparison.Ordinal))
            {
                continue;
            }

            string[] cols = line.Split('|');
            if (cols.Length >= 7)
            {
                string rowKey = cols[1].Trim();
                string rowStatus = cols[5].Trim();
                if (rowKey.Contains('.', StringComparison.Ordinal) && rowStatus.Length > 0)
                {
                    registryStatuses[rowKey] = rowStatus;
                }
            }
        }

        var missing = new List<string>();
        var incomplete = new List<string>();
        var statusMismatches = new List<string>();
        foreach (string key in allKeys)
        {
            // Dossier dirs are flat: docs/feature-flags/{key}/index.md — the directory
            // name IS the full dotted key.
            string dossierPath = Path.Combine(ffDir, key, "index.md");
            if (!File.Exists(dossierPath))
            {
                missing.Add(key);
                continue;
            }

            string text = File.ReadAllText(dossierPath);
            // owner/review_by/safe_default must carry values; cleanup_ticket must exist as a
            // field (empty is the incumbent precedent for ops kill-switches awaiting a ticket).
            foreach (string field in new[] { "owner:", "review_by:", "safe_default:" })
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(text, $@"^{field}[^\S\r\n]*\S+", System.Text.RegularExpressions.RegexOptions.Multiline))
                {
                    incomplete.Add($"{key} missing {field}");
                }
            }

            if (!System.Text.RegularExpressions.Regex.IsMatch(text, @"^cleanup_ticket:", System.Text.RegularExpressions.RegexOptions.Multiline))
            {
                incomplete.Add($"{key} missing cleanup_ticket field");
            }

            Match statusMatch = Regex.Match(text, @"^status:[^\S\r\n]*(\S+)", RegexOptions.Multiline);
            if (registryStatuses.TryGetValue(key, out string? registryStatus))
            {
                string dossierStatus = statusMatch.Success ? statusMatch.Groups[1].Value.Trim() : "(missing)";
                if (!string.Equals(dossierStatus, registryStatus, StringComparison.Ordinal))
                {
                    statusMismatches.Add($"{key}: dossier={dossierStatus}, registry={registryStatus}");
                }
            }
        }

        check("feature-flags: every catalog key has a dossier directory (G7)",
            missing.Count == 0,
            missing.Count == 0 ? null : string.Join(", ", missing));
        check("feature-flags: every dossier carries owner/review_by/cleanup_ticket (G7)",
            incomplete.Count == 0,
            incomplete.Count == 0 ? null : string.Join(" | ", incomplete.Take(8)));
        check("feature-flags: every dossier status matches docs/feature-flags/README.md (G7)",
            statusMismatches.Count == 0,
            statusMismatches.Count == 0 ? null : string.Join(" | ", statusMismatches));
    }

    private static void VerifyNoRawFlagLiteralBypasses(Action<string, bool, string?> check, string root)
    {
        string[] scanRoots =
        [
            .. RepoPaths.AllCoreTierRoots.Select(t => RepoPaths.TierPath(root, t)),
            Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin"),
            Path.Combine(root, "apps", "telegram"),
            .. RepoPaths.AllMauiClientRoots.Select(c => RepoPaths.TierPath(root, c)),
        ];

        int scanned = 0;
        var violations = new List<string>();

        foreach (string dir in scanRoots)
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scanned++;

                string fileName = Path.GetFileName(file);
                if (string.Equals(fileName, "FeatureFlags.cs", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fileName, "FeatureFlagEvaluator.cs", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fileName, "FeatureFlagsTests.cs", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fileName, "MobileFlags.cs", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fileName, "AdminFlags.cs", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fileName, "TelegramFlags.cs", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fileName, "MostaqlKFlags.cs", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fileName, "LegacyAliases.cs", StringComparison.OrdinalIgnoreCase)
                    // EnvironmentVariableNames is the env-name SSOT: declaring the
                    // MOSTAQLK_FF_ prefix literal is its job, not a caller bypass.
                    || string.Equals(fileName, "EnvironmentVariableNames.cs", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    string trimmed = lines[i].TrimStart();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal)
                        || trimmed.StartsWith("/*", StringComparison.Ordinal)
                        || trimmed.StartsWith("*", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (lines[i].Contains("\"MOSTAQLK_FF_", StringComparison.Ordinal))
                    {
                        violations.Add($"{rel}:{i + 1} raw MOSTAQLK_FF_ literal");
                    }

                    if (RawIsEnabledLiteralPattern().IsMatch(lines[i]))
                    {
                        violations.Add($"{rel}:{i + 1} IsEnabled(\"...\") literal bypass");
                    }
                }
            }
        }

        check("feature-flags: scanned core tiers, Admin, Telegram, and MAUI source trees",
            scanned >= 150,
            $"{scanned} files scanned");

        check("feature-flags: no caller bypasses flag catalogs with raw flag/env strings",
            violations.Count == 0,
            string.Join(" | ", violations));
    }
}
