using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Architecture gate banning ad-hoc runtime OS checks (<c>DeviceInfo.*</c>,
/// <c>OperatingSystem.Is*</c>, <c>RuntimeInformation.IsOSPlatform</c>) in core and MAUI code so
/// host/platform routing stays unified behind <c>CurrentPlatform</c> and single-axis partials.
/// </summary>
internal static partial class RuntimePlatformCheckGate
{
    private const int MinScannedFiles = 250;

    [GeneratedRegex(@"\b(?:DeviceInfo\.(?:Platform|Idiom|Current)|OperatingSystem\.Is(?:Windows|Android|IOS|MacCatalyst)|RuntimeInformation\.IsOSPlatform)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex RuntimePlatformPattern();

    [GeneratedRegex(@"<(?:OnPlatform|OnIdiom)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex XamlPlatformTagPattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path
    {
        string[] scanRoots =
        [
            .. RepoPaths.AllCoreTierRoots.Select(t => RepoPaths.TierPath(root, t)),
            RepoPaths.MauiSharedPath(root),
            RepoPaths.DesktopPath(root),
            RepoPaths.MobilePath(root),
        ];

        int scanned = 0;
        int scannedXaml = 0;
        List<string> violations = [];

        foreach (string dir in scanRoots)
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (IsExcludedPath(rel))
                {
                    continue;
                }

                scanned++;
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    string trimmed = lines[i].TrimStart();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (RuntimePlatformPattern().IsMatch(trimmed))
                    {
                        violations.Add($"{rel}:{i + 1}: {trimmed}");
                    }
                }
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.xaml", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (IsExcludedPath(rel))
                {
                    continue;
                }

                scannedXaml++;
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (XamlPlatformTagPattern().IsMatch(lines[i]))
                    {
                        violations.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                    }
                }
            }
        }

        check($"runtime-platform: scanned >= {MinScannedFiles} source files and >= 15 XAML files across core + MAUI hosts",
            scanned >= MinScannedFiles && scannedXaml >= 15,
            $"scannedCs={scanned}, scannedXaml={scannedXaml}");

        check("runtime-platform: zero DeviceInfo/OperatingSystem.Is*/RuntimeInformation.IsOSPlatform/<OnPlatform>/<OnIdiom> checks in core + MAUI code",
            violations.Count == 0,
            string.Join(" | ", violations.Take(10)));
    }

    private static bool IsExcludedPath(string rel) =>
        rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/scratch/", StringComparison.OrdinalIgnoreCase)
        || rel.StartsWith("apps/desktop/tools/", StringComparison.OrdinalIgnoreCase)
        || rel.StartsWith("apps/desktop/MostaqlK.UITests/", StringComparison.OrdinalIgnoreCase);
}
