using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Architecture gate forbidding inline platform/channel preprocessor conditionals
/// (<c>#if WINDOWS</c>, <c>ANDROID</c>, <c>IOS</c>, <c>MACCATALYST</c>, <c>CHANNEL_CANARY</c>)
/// outside the single central dispatch seams (<c>PlatformSelect.cs</c> and host
/// <c>MauiProgram.cs</c> bootstraps).
/// </summary>
internal static partial class PreprocessorDirectiveGate
{
    private const int MinScannedFiles = 250;

    private static readonly HashSet<string> AllowedFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "packages/MostaqlK.Maui.Shared/UI/PlatformComponents/PlatformSelect.cs",
        "apps/desktop/MauiProgram.cs",
        "apps/mobile/MauiProgram.cs",
    };

    [GeneratedRegex(@"^\s*#\s*(?:if|elif)\b[^\r\n]*\b(?:WINDOWS|ANDROID|IOS|MACCATALYST|CHANNEL_CANARY)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex PlatformDirectivePattern();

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
                if (AllowedFiles.Contains(rel))
                {
                    continue;
                }

                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (PlatformDirectivePattern().IsMatch(lines[i]))
                    {
                        violations.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                    }
                }
            }
        }

        check($"preprocessor: scanned >= {MinScannedFiles} source files across core + MAUI hosts",
            scanned >= MinScannedFiles,
            $"scanned={scanned}");

        check("preprocessor: zero platform/channel #if blocks outside PlatformSelect and MauiProgram",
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
