using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Baseline-and-ratchet gate containing raw <c>&lt;Mud*&gt;</c> component tags in
/// <c>apps/admin</c> outside the sealed <c>Components/UI/</c> and <c>Components/Primitives/</c>
/// wrapper layers.
/// </summary>
internal static partial class MarkupWallGate
{
    private const int AdminMudBaselineMax = 0;

    private static readonly HashSet<string> AdminMudBaseline = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"<Mud[A-Z][A-Za-z0-9]*\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex RawMudTagPattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path
    {
        string adminRoot = Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin");
        int scanned = 0;
        List<string> hits = [];
        List<string> unlisted = [];

        if (Directory.Exists(adminRoot))
        {
            foreach (string file in Directory.EnumerateFiles(adminRoot, "*.razor", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith("apps/admin/src/MostaqlK.Admin/Components/UI/", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith("apps/admin/src/MostaqlK.Admin/Components/Primitives/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scanned++;
                if (File.ReadLines(file).Any(line => RawMudTagPattern().IsMatch(line)))
                {
                    hits.Add(rel);
                    if (!AdminMudBaseline.Contains(rel))
                    {
                        unlisted.Add(rel);
                    }
                }
            }
        }

        check("markup-wall[mud]: scanned >= 5 non-wrapper Admin .razor files",
            scanned >= 5,
            $"scanned={scanned}");

        check($"markup-wall[mud]: zero unlisted raw <Mud*> tags outside Components/UI|Primitives and count <= {AdminMudBaselineMax}",
            unlisted.Count == 0 && hits.Count <= AdminMudBaselineMax,
            $"count={hits.Count} max={AdminMudBaselineMax} unlisted=[{string.Join(", ", unlisted)}]");
    }
}
