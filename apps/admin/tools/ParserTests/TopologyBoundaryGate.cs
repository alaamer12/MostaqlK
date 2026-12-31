using System.Xml.Linq;

namespace ParserTests;

/// <summary>
/// Drift gate enforcing the 5-tier repository topology and acyclic project/package dependency
/// boundaries across <c>MostaqlK.Types</c>, <c>MostaqlK.Foundation</c>, <c>MostaqlK.Capabilities</c>,
/// <c>MostaqlK.Runtime</c>, <c>MostaqlK.Sources.*</c>, <c>MostaqlK.Maui.Shared</c>,
/// <c>apps/desktop</c>, <c>apps/mobile</c>, <c>apps/admin</c>, and <c>apps/telegram</c>.
/// </summary>
internal static class TopologyBoundaryGate
{
    private const int MinScannedCsprojCount = 10;

    private static readonly string[] FoundationForbiddenPackages =
    [
        "Microsoft.Data.Sqlite",
        "Dapper",
        "DuckDB.NET",
        "HtmlAgilityPack",
        "Hangfire",
        "Microsoft.Maui",
        "Microsoft.AspNetCore",
        "Microsoft.IO.RecyclableMemoryStream",
        "Microsoft.Extensions.Http.Resilience",
        "Polly",
        "Meziantou.Framework.Http.Caching",
    ];

    private static readonly string[] MobileForbiddenWindowsPackages =
    [
        "Microsoft.WindowsAppSDK",
        "Microsoft.Web.WebView2",
        "System.Security.Cryptography.ProtectedData",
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

        // Check 5: runtime/MostaqlK.Runtime/MostaqlK.Runtime.csproj never references sources/*, MostaqlK.Maui.Shared, or apps/*.
        string runtimeCsproj = RepoPaths.RuntimePath(root, "MostaqlK.Runtime.csproj");
        if (File.Exists(runtimeCsproj))
        {
            scannedCsproj++;
            (List<string> projRefs, _) = ReadReferences(root, runtimeCsproj);
            List<string> runtimeViolations = projRefs
                .Where(r => r.StartsWith("sources/", StringComparison.OrdinalIgnoreCase)
                    || r.StartsWith($"{RepoPaths.MauiSharedRoot}/", StringComparison.OrdinalIgnoreCase)
                    || r.StartsWith("apps/", StringComparison.OrdinalIgnoreCase))
                .ToList();

            check("topology: MostaqlK.Runtime never references sources/*, MostaqlK.Maui.Shared, or apps/*",
                runtimeViolations.Count == 0,
                string.Join(", ", runtimeViolations));
        }
        else
        {
            check("topology: MostaqlK.Runtime.csproj exists", false, runtimeCsproj);
        }

        // Check 6: Every sources/MostaqlK.Sources.*/MostaqlK.Sources.*.csproj never references any sibling
        // MostaqlK.Sources.*, MostaqlK.Maui.Shared, or apps/*.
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
                    || projRef.StartsWith($"{RepoPaths.MauiSharedRoot}/", StringComparison.OrdinalIgnoreCase)
                    || (projRef.Contains("MostaqlK.Sources.", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(projRef, relSelf, StringComparison.OrdinalIgnoreCase)))
                {
                    sourceViolations.Add($"{relSelf} -> {projRef}");
                }
            }
        }

        check("topology: every MostaqlK.Sources.* csproj never references sibling MostaqlK.Sources.*, MostaqlK.Maui.Shared, or apps/*",
            sourceCsprojFiles.Count >= 2 && sourceViolations.Count == 0,
            $"sourceProjects={sourceCsprojFiles.Count}, violations=[{string.Join(", ", sourceViolations)}]");

        // Check 7: Legacy apps/maui/MostaqlK.csproj must not exist after the 3-project MAUI host split.
        string legacyMauiCsproj = Path.Combine(root, "apps", "maui", "MostaqlK.csproj");
        check("topology: legacy apps/maui/MostaqlK.csproj does not exist",
            !File.Exists(legacyMauiCsproj),
            legacyMauiCsproj);

        // Check 8: packages/MostaqlK.Maui.Shared/MostaqlK.Maui.Shared.csproj exists and never references apps/* or sources/*.
        string mauiSharedCsproj = RepoPaths.MauiSharedPath(root, "MostaqlK.Maui.Shared.csproj");
        if (File.Exists(mauiSharedCsproj))
        {
            scannedCsproj++;
            (List<string> projRefs, _) = ReadReferences(root, mauiSharedCsproj);
            List<string> mauiSharedViolations = projRefs
                .Where(r => r.StartsWith("apps/", StringComparison.OrdinalIgnoreCase)
                    || r.StartsWith("sources/", StringComparison.OrdinalIgnoreCase))
                .ToList();

            check("topology: MostaqlK.Maui.Shared exists and never references apps/* or sources/*",
                mauiSharedViolations.Count == 0,
                string.Join(", ", mauiSharedViolations));
        }
        else
        {
            check("topology: MostaqlK.Maui.Shared.csproj exists", false, mauiSharedCsproj);
        }

        // Check 9: apps/desktop, apps/mobile, apps/admin, and apps/telegram never reference each
        // other or the MAUI clients (no cross-app refs). Like admin, telegram may consume the
        // shared tiers plus sources/* descriptors for /fc capability evaluation — but never
        // MostaqlK.Maui.Shared.
        string desktopCsproj = RepoPaths.DesktopPath(root, "MostaqlK.Desktop.csproj");
        string mobileCsproj = RepoPaths.MobilePath(root, "MostaqlK.Mobile.csproj");
        string adminCsproj = Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin", "MostaqlK.Admin.csproj");
        string telegramCsproj = RepoPaths.TelegramPath(root, "MostaqlK.Telegram.csproj");
        var appViolations = new List<string>();

        if (File.Exists(desktopCsproj))
        {
            scannedCsproj++;
            (List<string> projRefs, _) = ReadReferences(root, desktopCsproj);
            foreach (string projRef in projRefs)
            {
                if (projRef.StartsWith($"{RepoPaths.MobileRoot}/", StringComparison.OrdinalIgnoreCase)
                    || projRef.StartsWith("apps/admin/", StringComparison.OrdinalIgnoreCase)
                    || projRef.StartsWith("apps/web/", StringComparison.OrdinalIgnoreCase))
                {
                    appViolations.Add($"{RepoPaths.DesktopRoot}/MostaqlK.Desktop.csproj -> {projRef}");
                }
            }
        }
        else
        {
            appViolations.Add($"missing {desktopCsproj}");
        }

        if (File.Exists(mobileCsproj))
        {
            scannedCsproj++;
            (List<string> projRefs, List<string> mobilePkgRefs) = ReadReferences(root, mobileCsproj);
            foreach (string projRef in projRefs)
            {
                if (projRef.StartsWith($"{RepoPaths.DesktopRoot}/", StringComparison.OrdinalIgnoreCase)
                    || projRef.StartsWith("apps/admin/", StringComparison.OrdinalIgnoreCase)
                    || projRef.StartsWith("apps/web/", StringComparison.OrdinalIgnoreCase))
                {
                    appViolations.Add($"{RepoPaths.MobileRoot}/MostaqlK.Mobile.csproj -> {projRef}");
                }
            }

            // Check 10: apps/mobile/MostaqlK.Mobile.csproj has zero Windows SDK packages and targets ONLY Android/iOS.
            List<string> mobileWinPackages = mobilePkgRefs
                .Where(pkg => MobileForbiddenWindowsPackages.Any(forbidden =>
                    pkg.Equals(forbidden, StringComparison.OrdinalIgnoreCase)
                    || pkg.StartsWith(forbidden + ".", StringComparison.OrdinalIgnoreCase)))
                .ToList();
            check("topology: MostaqlK.Mobile has zero Windows SDK packages",
                mobileWinPackages.Count == 0,
                $"forbiddenPackages=[{string.Join(", ", mobileWinPackages)}]");

            List<string> mobileTfms = ReadTargetFrameworks(mobileCsproj);
            string joinedTfms = string.Join(";", mobileTfms);
            bool hasAndroidOrIos = joinedTfms.Contains("android", StringComparison.OrdinalIgnoreCase)
                || joinedTfms.Contains("ios", StringComparison.OrdinalIgnoreCase);
            bool hasDesktopTfm = joinedTfms.Contains("windows", StringComparison.OrdinalIgnoreCase)
                || joinedTfms.Contains("maccatalyst", StringComparison.OrdinalIgnoreCase);
            check("topology: MostaqlK.Mobile targets ONLY Android/iOS (no windows/maccatalyst)",
                hasAndroidOrIos && !hasDesktopTfm,
                $"TargetFrameworks=[{joinedTfms}]");
        }
        else
        {
            appViolations.Add($"missing {mobileCsproj}");
            check("topology: MostaqlK.Mobile.csproj exists for Windows/TFM checks", false, mobileCsproj);
        }

        if (File.Exists(adminCsproj))
        {
            scannedCsproj++;
            (List<string> projRefs, _) = ReadReferences(root, adminCsproj);
            foreach (string projRef in projRefs)
            {
                if (projRef.StartsWith($"{RepoPaths.DesktopRoot}/", StringComparison.OrdinalIgnoreCase)
                    || projRef.StartsWith($"{RepoPaths.MobileRoot}/", StringComparison.OrdinalIgnoreCase)
                    || projRef.StartsWith("apps/web/", StringComparison.OrdinalIgnoreCase)
                    || projRef.StartsWith("apps/maui/", StringComparison.OrdinalIgnoreCase)
                    || projRef.StartsWith($"{RepoPaths.MauiSharedRoot}/", StringComparison.OrdinalIgnoreCase))
                {
                    appViolations.Add($"apps/admin/src/MostaqlK.Admin/MostaqlK.Admin.csproj -> {projRef}");
                }
            }
        }
        else
        {
            appViolations.Add($"missing {adminCsproj}");
        }

        if (File.Exists(telegramCsproj))
        {
            scannedCsproj++;
            (List<string> projRefs, _) = ReadReferences(root, telegramCsproj);
            List<string> telegramForbidden = projRefs
                .Where(r => r.StartsWith("apps/", StringComparison.OrdinalIgnoreCase)
                    || r.StartsWith($"{RepoPaths.MauiSharedRoot}/", StringComparison.OrdinalIgnoreCase))
                .ToList();
            appViolations.AddRange(telegramForbidden.Select(r => $"{RepoPaths.TelegramRoot}/MostaqlK.Telegram.csproj -> {r}"));
        }
        else
        {
            appViolations.Add($"missing {telegramCsproj}");
        }

        check("topology: apps/* hosts never reference each other or sources/*/Maui.Shared",
            appViolations.Count == 0,
            string.Join(", ", appViolations));

        // Check 11: Enforce scannedCsproj >= MinScannedCsprojCount floor.
        check($"topology: scanned >= {MinScannedCsprojCount} csproj manifests across 5 tiers and apps",
            scannedCsproj >= MinScannedCsprojCount,
            $"{scannedCsproj} csproj files scanned");
    }

    private static List<string> ReadTargetFrameworks(string csprojPath)
    {
        XDocument doc = XDocument.Load(csprojPath);
        return doc.Descendants()
            .Where(e => e.Name.LocalName is "TargetFrameworks" or "TargetFramework")
            .Select(e => e.Value.Trim())
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .ToList();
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
