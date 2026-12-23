using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace ParserTests;

/// <summary>
/// Drift gate keeping <see cref="FeatureFlags"/>, <c>docs/feature-flags/ff.config.json</c>,
/// <c>docs/feature-flags/index.md</c>, and caller usage aligned without raw string bypasses.
/// </summary>
internal static partial class FeatureFlagGate
{
    [GeneratedRegex(@"\bIsEnabled\s*\(\s*""", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex RawIsEnabledLiteralPattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path strings
    {
        string ffDir = Path.Combine(root, "docs", "feature-flags");
        string configPath = Path.Combine(ffDir, "ff.config.json");
        string readmePath = Path.Combine(ffDir, "index.md");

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
                    configParsed = !string.IsNullOrWhiteSpace(tier);
                }
            }
            catch (JsonException)
            {
                configParsed = false;
            }
        }

        check("feature-flags: ff.config.json parses with a non-blank tier",
            configParsed,
            $"tier={tier ?? "(none)"}");

        check("feature-flags: docs/feature-flags/index.md exists",
            File.Exists(readmePath),
            readmePath);

        string readmeText = File.Exists(readmePath) ? File.ReadAllText(readmePath) : string.Empty;

        List<(string Name, FeatureFlagKey Key)> constants = typeof(FeatureFlags)
            .GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(p => p.PropertyType == typeof(FeatureFlagKey))
            .Select(p => (p.Name, (FeatureFlagKey)p.GetValue(null)!))
            .ToList();

        check("feature-flags: FeatureFlags declares at least 3 flag constants",
            constants.Count >= 3,
            $"count={constants.Count}");

        List<string> missingDefaults = constants
            .Where(c => !FeatureFlags.Defaults.ContainsKey(c.Key))
            .Select(c => c.Key.ToString())
            .ToList();

        check("feature-flags: every FeatureFlags constant is present in FeatureFlags.Defaults (and vice versa)",
            missingDefaults.Count == 0 && FeatureFlags.Defaults.Count == constants.Count,
            $"missingDefaults=[{string.Join(",", missingDefaults)}] defaultsCount={FeatureFlags.Defaults.Count} constantsCount={constants.Count}");

        List<string> missingInReadme = constants
            .Where(c => !readmeText.Contains($"`{c.Key}`", StringComparison.Ordinal)
                || !readmeText.Contains($"FeatureFlags.{c.Name}", StringComparison.Ordinal))
            .Select(c => $"{c.Name} ({c.Key})")
            .ToList();

        check("feature-flags: every FeatureFlags constant and key is documented in docs/feature-flags/index.md",
            missingInReadme.Count == 0,
            string.Join(", ", missingInReadme));

        VerifyNoRawFlagLiteralBypasses(check, root);
    }

    private static void VerifyNoRawFlagLiteralBypasses(Action<string, bool, string?> check, string root)
    {
        string[] scanRoots =
        [
            .. RepoPaths.AllCoreTierRoots.Select(t => RepoPaths.TierPath(root, t)),
            Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin"),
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

        check("feature-flags: scanned core tiers, Admin, and MAUI source trees",
            scanned >= 150,
            $"{scanned} files scanned");

        check("feature-flags: no caller bypasses FeatureFlags.* constants with raw flag/env strings",
            violations.Count == 0,
            string.Join(" | ", violations));
    }
}
