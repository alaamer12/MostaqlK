namespace ParserTests;

/// <summary>
/// G1 — ring budget gate (docs/architecture/testing/testing-architecture.md §2/§3).
/// Every <c>*.cs</c> file under the test/tool project directories must be
/// classified in <c>docs/architecture/testing/test-ring-manifest.json</c>; unclassified files
/// fail. Per project directory, the count of files in each budgeted ring
/// (everything except SUPPORT) must stay inside the manifest's declared band.
/// Bands are sized at manifest time ±30% — growth or shrinkage requires a
/// deliberate manifest update, the same ratchet convention as the other gates.
/// </summary>
internal static class RingBudgetGate
{
    public static void Verify(Action<string, bool, string?> check, string root)
    {
        if (!RingManifest.TryLoad(root, out RingManifest.Manifest? manifest, out string loadError) || manifest is null)
        {
            check("ring-budget: manifest loads", false, loadError);
            return;
        }

        var violations = new List<string>();
        var counts = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int scanned = 0;

        foreach ((string projectDir, Dictionary<string, int[]> bands) in manifest.Bands)
        {
            string absoluteDir = Path.Combine(root, projectDir.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(absoluteDir))
            {
                violations.Add($"{projectDir}: project directory missing");
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(absoluteDir, "*.cs", SearchOption.AllDirectories))
            {
                string normalized = file.Replace('\\', '/');
                if (normalized.Contains("/bin/") || normalized.Contains("/obj/"))
                {
                    continue;
                }

                string relative = $"{projectDir}/{Path.GetRelativePath(absoluteDir, file).Replace('\\', '/')}";
                seen.Add(relative);

                if (!manifest.Files.TryGetValue(relative, out string? ring))
                {
                    violations.Add($"{relative}: unclassified test file — add it to {RingManifest.RelativePath}");
                    continue;
                }

                scanned++;
                if (!RingManifest.CountsTowardBands(ring))
                {
                    continue;
                }

                if (!bands.TryGetValue(ring, out int[]? band))
                {
                    violations.Add($"{relative}: ring {ring} has no budget band for {projectDir} — declare one in the manifest");
                    continue;
                }

                if (!counts.TryGetValue(projectDir, out Dictionary<string, int>? projectCounts))
                {
                    projectCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                    counts[projectDir] = projectCounts;
                }

                projectCounts[ring] = projectCounts.GetValueOrDefault(ring) + 1;
            }
        }

        foreach ((string projectDir, Dictionary<string, int[]> bands) in manifest.Bands)
        {
            counts.TryGetValue(projectDir, out Dictionary<string, int>? projectCounts);
            foreach ((string ring, int[] band) in bands)
            {
                int actual = projectCounts?.GetValueOrDefault(ring) ?? 0;
                if (actual < band[0] || actual > band[1])
                {
                    violations.Add($"{projectDir} {ring}: {actual} file(s) outside band [{band[0]}..{band[1]}] — update the manifest deliberately");
                }
            }
        }

        foreach (string classified in manifest.Files.Keys)
        {
            bool underProject = manifest.Bands.Keys.Any(dir => classified.StartsWith(dir + "/", StringComparison.Ordinal));
            if (underProject && !seen.Contains(classified))
            {
                violations.Add($"{classified}: manifest classifies a file that no longer exists — remove or reclassify it");
            }
        }

        check("ring-budget: scanned >= 90 classified test/tool files",
            scanned >= 90,
            $"scanned={scanned}");
        check("ring-budget: every test file is manifest-classified and inside its ring band",
            violations.Count == 0,
            violations.Count == 0 ? "clean" : string.Join(" | ", violations));
    }
}
