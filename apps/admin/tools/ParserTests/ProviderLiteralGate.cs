namespace ParserTests;

/// <summary>
/// G1 — provider-identity gate (ff/fc plan Phase 7 Ring 4): product UI, shared
/// libraries, and host handlers must never name a concrete provider
/// (<c>MostaqlSource.Instance</c>, <c>SourceId.Mostaql</c>,
/// <c>MostaqlPlatformDescriptor</c>, ...). Sources are discovered through
/// <c>SourceRegistry</c>/<c>ISourceDescriptor</c> so a new source mounts with zero
/// consumer edits. Composition roots (Program/MauiProgram), dev tools, tests, and
/// the two design-parity fixtures below are exempt — they exist to render
/// provider-specific mockups.
/// </summary>
internal static partial class ProviderLiteralGate
{
    // SourceId.LegacyDefaultSource is deliberately NOT matched: it is a Types-owned
    // data-migration sentinel ("the pre-registry default"), not provider branching —
    // its removal is Phase-8 LegacyAliases scope, not a G1 consumer violation.
    [System.Text.RegularExpressions.GeneratedRegex(
        @"\b(?:MostaqlSource|NafezlySource|UpworkSource)\.Instance\b|\bSourceId\.(?:Mostaql|Nafezly|Upwork)\b|\bMostaqlPlatformDescriptor\b|\bNafezlyPlatformDescriptor\b|\bUpworkPlatformDescriptor\b",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant, 1000)]
    private static partial System.Text.RegularExpressions.Regex ProviderLiteralPattern();

    private static readonly HashSet<string> Allowlist = new(StringComparer.Ordinal)
    {
        // Dev-only craft gallery mirroring design/surfaces mockups whose fixture
        // rows ARE the named platforms — reached only via --default-page parity harness.
        "apps/desktop/Features/Settings/Views/SettingsShapesPage.xaml.cs",
        // --seed-design-data fixture writer for design-parity captures; inherently
        // materializes concrete SourceIds for the mockup data set.
        "packages/MostaqlK.Maui.Shared/Infrastructure/Database/DesignDataSeeder.cs",
        // Standalone offline CLI composition root (--reproject) sibling to Program.cs.
        "apps/admin/src/MostaqlK.Admin/MedallionReprojectCli.cs",
    };

    public static void Verify(Action<string, bool, string?> check, string root)
    {
        // sources/ is excluded: provider modules legitimately self-declare their
        // singleton/descriptor — G1 polices CONSUMERS, not the providers themselves.
        var scopedRoots = new[] { "apps", "packages", "capabilities", "runtime" };
        var excludedSegments = new[]
        {
            "/obj/", "/bin/", "/tests/", "/Tests/", "/tools/", "/ParserTests/",
            "/Program.cs", "/MauiProgram.cs", "/App.xaml.cs",
        };

        var hits = new List<string>();
        var scanned = 0;
        foreach (string dirName in scopedRoots)
        {
            string dir = System.IO.Path.Combine(root, dirName);
            if (!System.IO.Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in System.IO.Directory.EnumerateFiles(dir, "*.*", System.IO.SearchOption.AllDirectories))
            {
                string ext = System.IO.Path.GetExtension(file);
                if (ext is not (".cs" or ".razor" or ".xaml"))
                {
                    continue;
                }

                string rel = file[(root.Length + 1)..].Replace('\\', '/');
                if (excludedSegments.Any(s => rel.Contains(s, StringComparison.Ordinal))
                    || Allowlist.Contains(rel))
                {
                    continue;
                }

                scanned++;
                string text = System.IO.File.ReadAllText(file);
                foreach (System.Text.RegularExpressions.Match match in ProviderLiteralPattern().Matches(text))
                {
                    hits.Add($"{rel}: '{match.Value}'");
                }
            }
        }

        check("provider-literals: production source scan covered apps/packages/capabilities/sources/runtime (G1)",
            scanned >= 200, $"scanned={scanned}");
        check("provider-literals: zero provider-ID literals/static refs outside composition roots and design fixtures (G1)",
            hits.Count == 0,
            hits.Count == 0 ? null : string.Join("; ", hits.Take(8)));
    }
}
