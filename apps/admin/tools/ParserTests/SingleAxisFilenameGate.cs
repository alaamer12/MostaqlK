namespace ParserTests;

/// <summary>
/// Architecture gate enforcing single-axis conditional filenames (e.g. <c>Foo.Windows.cs</c> or
/// <c>Foo.Canary.cs</c>, never combining multiple axes like <c>Foo.Canary.Windows.cs</c>).
/// </summary>
internal static class SingleAxisFilenameGate
{
    private const int MinScannedFiles = 250;

    private static readonly HashSet<string> AxisTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows",
        "Android",
        "iOS",
        "MacCatalyst",
        "MaciOS",
        "Canary",
        "Stable",
    };

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path
    {
        string[] scanRoots =
        [
            .. RepoPaths.AllCoreTierRoots.Select(t => RepoPaths.TierPath(root, t)),
            RepoPaths.MauiSharedPath(root),
            RepoPaths.DesktopPath(root),
            RepoPaths.MobilePath(root),
            Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin"),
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
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/scratch/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scanned++;
                string fileName = Path.GetFileNameWithoutExtension(file);
                string[] segments = fileName.Split('.');
                if (segments.Length <= 1)
                {
                    continue;
                }

                // Skip the base type name (segment 0); count axis tokens in trailing qualifiers.
                List<string> matchedAxes = segments
                    .Skip(1)
                    .Where(seg => AxisTokens.Contains(seg))
                    .ToList();

                if (matchedAxes.Count > 1)
                {
                    violations.Add($"{rel} (axes={string.Join(",", matchedAxes)})");
                }
            }
        }

        check($"single-axis-filename: scanned >= {MinScannedFiles} C# files",
            scanned >= MinScannedFiles,
            $"scanned={scanned}");

        check("single-axis-filename: every C# filename encodes at most one conditional axis",
            violations.Count == 0,
            string.Join(" | ", violations.Take(10)));
    }
}
