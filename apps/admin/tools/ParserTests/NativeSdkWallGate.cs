using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Architecture gate keeping unsealed native OS SDK imports (<c>Microsoft.UI.*</c>,
/// <c>Windows.*</c>, <c>Android.*</c>, <c>UIKit</c>, <c>WinRT</c>) inside <c>Platforms/</c> or
/// single-axis platform partials (<c>*.Windows.cs</c>, <c>*.Android.cs</c>, etc.).
/// </summary>
internal static partial class NativeSdkWallGate
{
    private const int MinScannedFiles = 250;

    [GeneratedRegex(@"^\s*(?:global\s+)?using\s+(?:static\s+)?(?:Microsoft\.UI|Windows|Android|UIKit|WinRT)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex NativeSdkUsingPattern();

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
                if (IsExcludedPath(rel) || IsAllowedPlatformBoundary(rel))
                {
                    continue;
                }

                scanned++;
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (NativeSdkUsingPattern().IsMatch(lines[i]))
                    {
                        violations.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                    }
                }
            }
        }

        check($"native-sdk-wall: scanned >= {MinScannedFiles} non-platform C# files",
            scanned >= MinScannedFiles,
            $"scanned={scanned}");

        check("native-sdk-wall: zero native OS SDK imports outside Platforms/ and single-axis partials",
            violations.Count == 0,
            string.Join(" | ", violations.Take(10)));
    }

    private static bool IsExcludedPath(string rel) =>
        rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/scratch/", StringComparison.OrdinalIgnoreCase)
        || rel.StartsWith("apps/desktop/tools/", StringComparison.OrdinalIgnoreCase)
        || rel.StartsWith("apps/desktop/MostaqlK.UITests/", StringComparison.OrdinalIgnoreCase);

    private static bool IsAllowedPlatformBoundary(string rel) =>
        rel.Contains("/Platforms/", StringComparison.OrdinalIgnoreCase)
        || rel.EndsWith(".Windows.cs", StringComparison.OrdinalIgnoreCase)
        || rel.EndsWith(".Android.cs", StringComparison.OrdinalIgnoreCase)
        || rel.EndsWith(".iOS.cs", StringComparison.OrdinalIgnoreCase)
        || rel.EndsWith(".MacCatalyst.cs", StringComparison.OrdinalIgnoreCase)
        || rel.EndsWith(".MaciOS.cs", StringComparison.OrdinalIgnoreCase);
}
