using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Drift gate containing browser-impersonation / stealth vendor imports
/// (<c>Loxifi.CurlImpersonate</c>, <c>Texnomic.Curl</c>, <c>TlsClient</c>,
/// <c>Microsoft.Playwright</c>) to their single declared seam file per host
/// (TW-001 in <c>docs/architecture/plugin-architecture.md</c>). Any other
/// production file importing a vendor namespace fails; test/tooling seams that
/// legitimately drive a real browser are allow-listed by prefix.
/// </summary>
internal static partial class TransportVendorImportWallGate
{
    /// <summary>Vendor namespace → repo-relative files/prefixes allowed to import it.</summary>
    private static readonly (string Vendor, string[] Files, string[] Prefixes)[] Walls =
    [
        ("Loxifi.CurlImpersonate",
        [
            "apps/admin/src/MostaqlK.Admin/Infrastructure/LoxifiCffiHttpEngine.cs",
            "apps/desktop/Platforms/Windows/LoxifiCffiHttpEngine.cs",
        ],
        []),
        ("Texnomic.Curl", [], []),
        ("TlsClient", [], []),
        ("Microsoft.Playwright",
        [
            "apps/admin/src/MostaqlK.Admin/Infrastructure/PlaywrightElharefaBrowserFallback.cs",
        ],
        [
            "apps/admin/tests/MostaqlK.E2E/",
            "apps/desktop/tools/MockupBaselines/",
        ]),
    ];

    [GeneratedRegex(@"^\s*(?:global\s+)?using\s+(?<vendor>Loxifi\.CurlImpersonate|Texnomic\.Curl|TlsClient|Microsoft\.Playwright)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex VendorUsingPattern();

    [GeneratedRegex(@"\b(?:Loxifi\.CurlImpersonate|Texnomic\.Curl|TlsClient|Microsoft\.Playwright)\.", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex VendorQualifiedPattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path
    {
        var violations = new List<string>();
        var scanned = 0;

        foreach (string file in EnumerateRepoCsFiles(root))
        {
            string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            scanned++;
            foreach (string line in File.ReadLines(file))
            {
                if (IsCommentLine(line))
                {
                    continue;
                }

                string? vendor = MatchVendor(line);
                if (vendor is null)
                {
                    continue;
                }

                var wall = Walls.First(w => string.Equals(w.Vendor, vendor, StringComparison.Ordinal));
                bool allowed = wall.Files.Contains(rel, StringComparer.OrdinalIgnoreCase)
                    || wall.Prefixes.Any(p => rel.StartsWith(p, StringComparison.OrdinalIgnoreCase));
                if (!allowed)
                {
                    violations.Add($"{rel}: {line.Trim()}");
                }
            }
        }

        check($"tw-gate: vendor imports confined to declared seam files (scanned={scanned})",
            scanned >= 500 && violations.Count == 0,
            $"violations=[{string.Join(" | ", violations.Take(15))}]");

        string playwrightFallback = Path.Combine(
            root, "apps", "admin", "src", "MostaqlK.Admin", "Infrastructure", "PlaywrightElharefaBrowserFallback.cs");
        string playwrightText = File.Exists(playwrightFallback) ? File.ReadAllText(playwrightFallback) : string.Empty;
        check("tw-gate: PlaywrightElharefaBrowserFallback routes through ISourceTransportContribution / TransportTier.Custom (D3)",
            File.Exists(playwrightFallback)
            && playwrightText.Contains("ISourceTransportContribution", StringComparison.Ordinal)
            && playwrightText.Contains("TransportTier.Custom", StringComparison.Ordinal)
            && playwrightText.Contains("SourceTransportPipeline", StringComparison.Ordinal),
            playwrightFallback);

        VerifyDetectorSelfTests(check);
    }

    private static string? MatchVendor(string line)
    {
        var usingMatch = VendorUsingPattern().Match(line);
        if (usingMatch.Success)
        {
            return usingMatch.Groups["vendor"].Value;
        }

        var qualified = VendorQualifiedPattern().Match(line);
        if (!qualified.Success)
        {
            return null;
        }

        var text = qualified.Value.TrimEnd('.');
        return Walls.FirstOrDefault(w =>
            text.StartsWith(w.Vendor, StringComparison.Ordinal)).Vendor;
    }

    private static IEnumerable<string> EnumerateRepoCsFiles(string root)
    {
        foreach (string top in new[] { "apps", "packages", "capabilities", "runtime", "sources" })
        {
            string dir = Path.Combine(root, top);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (!IsBuildArtifact(rel))
                {
                    yield return file;
                }
            }
        }
    }

    /// <summary>Planted-violation self-tests: detectors must still fire on synthetic input.</summary>
    private static void VerifyDetectorSelfTests(Action<string, bool, string?> check)
    {
        check("tw-gate self-test: using-directive detector fires on planted vendor imports",
            MatchVendor("using Loxifi.CurlImpersonate;") == "Loxifi.CurlImpersonate"
            && MatchVendor("using Microsoft.Playwright;") == "Microsoft.Playwright"
            && MatchVendor("global using Texnomic.Curl;") == "Texnomic.Curl"
            && MatchVendor("using TlsClient;") == "TlsClient",
            "planted vendor usings must match");

        check("tw-gate self-test: qualified-usage detector fires and clean lines do not",
            MatchVendor("var p = await Microsoft.Play" + "wright.Playwright.CreateAsync();") == "Microsoft.Playwright"
            && MatchVendor("var e = new LoxifiCffiHttpEngine();") is null
            && MatchVendor("// using Microsoft.Playwright; in a comment") is null
            && MatchVendor("using MostaqlK.Infrastructure.Http;") is null,
            "qualified vendor usage must match; adapter types, comments, and clean usings must not");
    }

    private static bool IsCommentLine(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed.StartsWith("//", StringComparison.Ordinal)
            || trimmed.StartsWith("*", StringComparison.Ordinal)
            || trimmed.StartsWith("/*", StringComparison.Ordinal);
    }

    private static bool IsBuildArtifact(string rel) =>
        rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/scratch/", StringComparison.OrdinalIgnoreCase);
}
