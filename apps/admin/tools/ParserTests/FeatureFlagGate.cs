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
