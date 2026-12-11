using System.Xml.Linq;

namespace ParserTests;

/// <summary>
/// Drift gate enforcing the 5-tier repository topology and acyclic project/package dependency
/// boundaries across <c>MostaqlK.Types</c>, <c>MostaqlK.Foundation</c>, <c>MostaqlK.Capabilities</c>,
/// <c>MostaqlK.Runtime</c>, <c>MostaqlK.Sources.*</c>, <c>apps/maui</c>, and <c>apps/admin</c>.
/// </summary>
internal static class TopologyBoundaryGate
{
    private const int MinScannedCsprojCount = 7;

    private static readonly string[] FoundationForbiddenPackages =
    [
        "Microsoft.Data.Sqlite",
        "Dapper",
        "DuckDB.NET",
        "HtmlAgilityPack",
        "Hangfire",
        "Microsoft.Maui",
        "Microsoft.AspNetCore",
    ];

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path strings
    {
        int scannedCsproj = 0;

        // Check 1: Legacy packages/MostaqlK.Engine directory does not exist.
        string legacyEngineDir = Path.Combine(root, "packages", "MostaqlK.Engine");
        check("topology: legacy packages/MostaqlK.Engine directory does not exist",
            !Directory.Exists(legacyEngineDir),
            legacyEngineDir);

        // Check 2: packages/MostaqlK.Types/MostaqlK.Types.csproj has 0 <ProjectReference> and 0 <PackageReference> items.
        string typesCsproj = RepoPaths.TypesPath(root, "MostaqlK.Types.csproj");
        if (File.Exists(typesCsproj))
        {
            scannedCsproj++;
            (List<string> projRefs, List<string> pkgRefs) = ReadReferences(root, typesCsproj);
            check("topology: MostaqlK.Types has 0 ProjectReferences and 0 PackageReferences",
                projRefs.Count == 0 && pkgRefs.Count == 0,
                $"projectRefs=[{string.Join(", ", projRefs)}] packageRefs=[{string.Join(", ", pkgRefs)}]");
        }
        else
        {
            check("topology: MostaqlK.Types.csproj exists", false, typesCsproj);
        }

        // Check 3: packages/MostaqlK.Foundation/MostaqlK.Foundation.csproj references ONLY MostaqlK.Types.csproj
        // and zero forbidden packages.
        string foundationCsproj = RepoPaths.FoundationPath(root, "MostaqlK.Foundation.csproj");
        if (File.Exists(foundationCsproj))
        {
            scannedCsproj++;
            (List<string> projRefs, List<string> pkgRefs) = ReadReferences(root, foundationCsproj);
            string expectedTypesRef = $"{RepoPaths.TypesRoot}/MostaqlK.Types.csproj";
            bool exactProjectRef = projRefs.Count == 1
                && string.Equals(projRefs[0], expectedTypesRef, StringComparison.OrdinalIgnoreCase);
            List<string> forbiddenHits = pkgRefs
                .Where(pkg => FoundationForbiddenPackages.Any(forbidden =>
                    pkg.Equals(forbidden, StringComparison.OrdinalIgnoreCase)
                    || pkg.StartsWith(forbidden + ".", StringComparison.OrdinalIgnoreCase)))
                .ToList();

            check("topology: MostaqlK.Foundation references ONLY MostaqlK.Types and zero forbidden packages",
                exactProjectRef && forbiddenHits.Count == 0,
                $"projectRefs=[{string.Join(", ", projRefs)}] forbiddenPackages=[{string.Join(", ", forbiddenHits)}]");
        }
        else
        {
            check("topology: MostaqlK.Foundation.csproj exists", false, foundationCsproj);
        }

        // Check 4: capabilities/MostaqlK.Capabilities/MostaqlK.Capabilities.csproj references ONLY
        // MostaqlK.Types.csproj and MostaqlK.Foundation.csproj, and has 0 <PackageReference> items.
        string capabilitiesCsproj = RepoPaths.CapabilitiesPath(root, "MostaqlK.Capabilities.csproj");
        if (File.Exists(capabilitiesCsproj))
        {
            scannedCsproj++;
            (List<string> projRefs, List<string> pkgRefs) = ReadReferences(root, capabilitiesCsproj);
            var expectedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                $"{RepoPaths.TypesRoot}/MostaqlK.Types.csproj",
                $"{RepoPaths.FoundationRoot}/MostaqlK.Foundation.csproj",
            };
            bool exactCapabilitiesRefs = projRefs.Count == 2 && projRefs.All(expectedSet.Contains);

            check("topology: MostaqlK.Capabilities references ONLY MostaqlK.Types and MostaqlK.Foundation with 0 PackageReferences",
                exactCapabilitiesRefs && pkgRefs.Count == 0,
                $"projectRefs=[{string.Join(", ", projRefs)}] packageRefs=[{string.Join(", ", pkgRefs)}]");
        }
        else
        {
            check("topology: MostaqlK.Capabilities.csproj exists", false, capabilitiesCsproj);
        }

        // Check 5: runtime/MostaqlK.Runtime/MostaqlK.Runtime.csproj never references sources/* or apps/*.
        string runtimeCsproj = RepoPaths.RuntimePath(root, "MostaqlK.Runtime.csproj");
        if (File.Exists(runtimeCsproj))
        {
            scannedCsproj++;
            (List<string> projRefs, _) = ReadReferences(root, runtimeCsproj);
            List<string> runtimeViolations = projRefs
                .Where(r => r.StartsWith("sources/", StringComparison.OrdinalIgnoreCase)
                    || r.StartsWith("apps/", StringComparison.OrdinalIgnoreCase))
                .ToList();

            check("topology: MostaqlK.Runtime never references sources/* or apps/*",
                runtimeViolations.Count == 0,
                string.Join(", ", runtimeViolations));
        }
        else
        {
            check("topology: MostaqlK.Runtime.csproj exists", false, runtimeCsproj);
        }

        // Check 6: Every sources/MostaqlK.Sources.*/MostaqlK.Sources.*.csproj never references any sibling
        // MostaqlK.Sources.* or apps/*.
        string sourcesDir = Path.Combine(root, RepoPaths.SourcesRoot);
        List<string> sourceCsprojFiles = Directory.Exists(sourcesDir)
            ? Directory.EnumerateDirectories(sourcesDir, "MostaqlK.Sources.*", SearchOption.TopDirectoryOnly)
                .SelectMany(dir => Directory.EnumerateFiles(dir, "MostaqlK.Sources.*.csproj", SearchOption.TopDirectoryOnly))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList()
            : [];

        var sourceViolations = new List<string>();
        foreach (string sourceCsproj in sourceCsprojFiles)
        {
            scannedCsproj++;
            string relSelf = Path.GetRelativePath(root, sourceCsproj).Replace('\\', '/');
            (List<string> projRefs, _) = ReadReferences(root, sourceCsproj);
            foreach (string projRef in projRefs)
            {
                if (projRef.StartsWith("apps/", StringComparison.OrdinalIgnoreCase)
                    || (projRef.Contains("MostaqlK.Sources.", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(projRef, relSelf, StringComparison.OrdinalIgnoreCase)))
                {
                    sourceViolations.Add($"{relSelf} -> {projRef}");
                }
            }
        }

        check("topology: every MostaqlK.Sources.* csproj never references sibling MostaqlK.Sources.* or apps/*",
            sourceCsprojFiles.Count >= 2 && sourceViolations.Count == 0,
            $"sourceProjects={sourceCsprojFiles.Count}, violations=[{string.Join(", ", sourceViolations)}]");

        // Check 7: apps/maui/MostaqlK.csproj never references apps/admin/* and
        // apps/admin/src/MostaqlK.Admin/MostaqlK.Admin.csproj never references apps/maui/*.
        string mauiCsproj = Path.Combine(root, "apps", "maui", "MostaqlK.csproj");
        string adminCsproj = Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin", "MostaqlK.Admin.csproj");
        var appViolations = new List<string>();

        if (File.Exists(mauiCsproj))
        {
            scannedCsproj++;
            (List<string> projRefs, _) = ReadReferences(root, mauiCsproj);
            foreach (string projRef in projRefs)
            {
                if (projRef.StartsWith("apps/admin/", StringComparison.OrdinalIgnoreCase))
                {
                    appViolations.Add($"apps/maui/MostaqlK.csproj -> {projRef}");
                }
            }
        }
        else
        {
            appViolations.Add($"missing {mauiCsproj}");
        }

        if (File.Exists(adminCsproj))
        {
            scannedCsproj++;
            (List<string> projRefs, _) = ReadReferences(root, adminCsproj);
            foreach (string projRef in projRefs)
            {
                if (projRef.StartsWith("apps/maui/", StringComparison.OrdinalIgnoreCase))
                {
                    appViolations.Add($"apps/admin/src/MostaqlK.Admin/MostaqlK.Admin.csproj -> {projRef}");
                }
            }
        }
        else
        {
            appViolations.Add($"missing {adminCsproj}");
        }

        check("topology: apps/maui and apps/admin never reference each other",
            appViolations.Count == 0,
            string.Join(", ", appViolations));

        // Check 8: Enforce scannedCsproj >= 7 floor.
        check($"topology: scanned >= {MinScannedCsprojCount} csproj manifests across 5 tiers and apps",
            scannedCsproj >= MinScannedCsprojCount,
            $"{scannedCsproj} csproj files scanned");
    }

    private static (List<string> ProjectRefs, List<string> PackageRefs) ReadReferences(string root, string csprojPath)
    {
        XDocument doc = XDocument.Load(csprojPath);
        string csprojDir = Path.GetDirectoryName(csprojPath)!;

        List<string> projectRefs = doc.Descendants()
            .Where(e => e.Name.LocalName == "ProjectReference")
            .Select(e => e.Attribute("Include")?.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v =>
            {
                string full = Path.GetFullPath(Path.Combine(csprojDir, v!.Replace('\\', Path.DirectorySeparatorChar)));
                return Path.GetRelativePath(root, full).Replace('\\', '/');
            })
            .ToList();

        List<string> packageRefs = doc.Descendants()
            .Where(e => e.Name.LocalName == "PackageReference")
            .Select(e => e.Attribute("Include")?.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!)
            .ToList();

        return (projectRefs, packageRefs);
    }
}
