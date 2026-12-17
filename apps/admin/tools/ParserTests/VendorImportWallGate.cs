using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Baseline-and-ratchet gate containing third-party vendor imports (<c>HtmlAgilityPack</c>,
/// <c>CommunityToolkit.Mvvm</c> outside ViewModels, and <c>pocketbase</c> outside <c>apps/web</c>
/// repository adapters) to prevent unsealed vendor sprawl while burning down existing leaks.
/// </summary>
internal static partial class VendorImportWallGate
{
    private const int HtmlAgilityInRuntimeBaselineMax = 2;
    private const int MvvmOutsideViewModelsBaselineMax = 0;
    private const int WebPocketBaseBaselineMax = 0;

    private static readonly HashSet<string> HtmlAgilityInRuntimeBaseline = new(StringComparer.OrdinalIgnoreCase)
    {
        "runtime/MostaqlK.Runtime/Core/Parsing/FieldInferenceEngine.cs",
        "runtime/MostaqlK.Runtime/Core/Parsing/HtmlStructureEngine.cs",
    };

    private static readonly HashSet<string> MvvmOutsideViewModelsBaseline = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> WebPocketBaseBaseline = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"^\s*using\s+HtmlAgilityPack\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex HtmlAgilityUsingPattern();

    [GeneratedRegex(@"^\s*using\s+CommunityToolkit\.Mvvm\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex MvvmUsingPattern();

    [GeneratedRegex(@"from\s+[""'][^""']*pocketbase|import\([^)]*pocketbase|\b(?:TypedPocketBase|createPocketBaseClient|normalizePocketBaseError)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex WebPocketBasePattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path
    {
        CheckHtmlAgilityWall(check, root);
        CheckMvvmWall(check, root);
        CheckWebPocketBaseWall(check, root);
    }

    private static void CheckHtmlAgilityWall(Action<string, bool, string?> check, string root)
    {
        string[] dirs =
        [
            RepoPaths.TypesPath(root),
            RepoPaths.FoundationPath(root),
            RepoPaths.CapabilitiesPath(root),
            RepoPaths.RuntimePath(root),
        ];

        int scanned = 0;
        List<string> hits = [];
        List<string> unlisted = [];

        foreach (string dir in dirs.Where(Directory.Exists))
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (IsBuildArtifact(rel))
                {
                    continue;
                }

                scanned++;
                if (File.ReadLines(file).Any(line => HtmlAgilityUsingPattern().IsMatch(line)))
                {
                    hits.Add(rel);
                    if (!HtmlAgilityInRuntimeBaseline.Contains(rel))
                    {
                        unlisted.Add(rel);
                    }
                }
            }
        }

        check("vendor-wall[html]: scanned >= 50 shared/runtime C# files",
            scanned >= 50,
            $"scanned={scanned}");

        check($"vendor-wall[html]: zero unlisted HtmlAgilityPack imports and count <= {HtmlAgilityInRuntimeBaselineMax}",
            unlisted.Count == 0 && hits.Count <= HtmlAgilityInRuntimeBaselineMax,
            $"count={hits.Count} max={HtmlAgilityInRuntimeBaselineMax} unlisted=[{string.Join(", ", unlisted)}]");
    }

    private static void CheckMvvmWall(Action<string, bool, string?> check, string root)
    {
        string[] dirs =
        [
            RepoPaths.TypesPath(root),
            RepoPaths.FoundationPath(root),
            RepoPaths.CapabilitiesPath(root),
            RepoPaths.RuntimePath(root),
            RepoPaths.MauiSharedPath(root),
            RepoPaths.DesktopPath(root),
            RepoPaths.MobilePath(root),
        ];

        int scanned = 0;
        List<string> hits = [];
        List<string> unlisted = [];

        foreach (string dir in dirs.Where(Directory.Exists))
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (IsBuildArtifact(rel)
                    || rel.Contains("/ViewModels/", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith("apps/desktop/tools/", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith("apps/desktop/MostaqlK.UITests/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scanned++;
                if (File.ReadLines(file).Any(line => MvvmUsingPattern().IsMatch(line)))
                {
                    hits.Add(rel);
                    if (!MvvmOutsideViewModelsBaseline.Contains(rel))
                    {
                        unlisted.Add(rel);
                    }
                }
            }
        }

        check("vendor-wall[mvvm]: scanned >= 150 non-ViewModel C# files",
            scanned >= 150,
            $"scanned={scanned}");

        check($"vendor-wall[mvvm]: zero unlisted CommunityToolkit.Mvvm imports outside ViewModels and count <= {MvvmOutsideViewModelsBaselineMax}",
            unlisted.Count == 0 && hits.Count <= MvvmOutsideViewModelsBaselineMax,
            $"count={hits.Count} max={MvvmOutsideViewModelsBaselineMax} unlisted=[{string.Join(", ", unlisted)}]");
    }

    private static void CheckWebPocketBaseWall(Action<string, bool, string?> check, string root)
    {
        string[] dirs =
        [
            Path.Combine(root, "apps", "web", "src", "features"),
            Path.Combine(root, "apps", "web", "src", "pages"),
        ];

        int scanned = 0;
        List<string> hits = [];
        List<string> unlisted = [];

        foreach (string dir in dirs.Where(Directory.Exists))
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
            {
                if (!file.EndsWith(".ts", StringComparison.OrdinalIgnoreCase)
                    && !file.EndsWith(".astro", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                scanned++;
                if (File.ReadLines(file).Any(line => WebPocketBasePattern().IsMatch(line)))
                {
                    hits.Add(rel);
                    if (!WebPocketBaseBaseline.Contains(rel))
                    {
                        unlisted.Add(rel);
                    }
                }
            }
        }

        check("vendor-wall[web-pb]: scanned >= 20 apps/web feature/page files",
            scanned >= 20,
            $"scanned={scanned}");

        check($"vendor-wall[web-pb]: zero unlisted PocketBase references in features/pages and count <= {WebPocketBaseBaselineMax}",
            unlisted.Count == 0 && hits.Count <= WebPocketBaseBaselineMax,
            $"count={hits.Count} max={WebPocketBaseBaselineMax} unlisted=[{string.Join(", ", unlisted)}]");
    }

    private static bool IsBuildArtifact(string rel) =>
        rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/scratch/", StringComparison.OrdinalIgnoreCase);
}
