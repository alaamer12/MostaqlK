using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Drift gate for the transport-plugin seam (TP-001/TP-002 in
/// <c>docs/architecture/plugin-architecture.md</c>): every source module declares an
/// explicit <c>TransportRequirement</c>, a <c>Custom</c> declaration is backed by an
/// <see cref="ISourceTransportContribution"/> in the same source root, sources never
/// construct raw HTTP handlers, and the shared transport core stays free of concrete
/// site/vendor names.
/// </summary>
internal static partial class TransportPluginGate
{
    private static readonly string[] TransportCoreDirs =
    [
        "capabilities/MostaqlK.Capabilities/Core/Transport",
        "runtime/MostaqlK.Runtime/Infrastructure/Http",
    ];

    /// <summary>Site/vendor identifiers that must never leak into the shared transport core.</summary>
    private static readonly string[] SiteVendorTokens =
    [
        "nafezly",
        "upwork",
        "elharefa",
        "freelancer",
        "khamsat",
        "mostaql\\.com",
        "SourceId\\.Mostaql\\b",
        "SourceId\\.Nafezly\\b",
        "SourceId\\.Upwork\\b",
        "SourceId\\.Elharefa\\b",
    ];

    [GeneratedRegex(@"\bnew\s+(?:HttpClient|SocketsHttpHandler)\s*\(", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex RawHandlerConstructionPattern();

    [GeneratedRegex(@"\b(?:class|record)\s+\w+[^\n{]*:\s*[^\n{]*\bISourceDescriptor\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex DescriptorImplPattern();

    [GeneratedRegex(@"\bTransportRequirement\s+Transport\b|\bTransport\s*\{\s*get", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex TransportMemberPattern();

    [GeneratedRegex(@"\bTransportTier\.Custom\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex CustomTierPattern();

    [GeneratedRegex(@"\bISourceTransportContribution\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ContributionPattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path
    {
        VerifySourceDescriptors(check, root);
        VerifyCustomContributions(check, root);
        VerifyNoRawHandlersInSources(check, root);
        VerifyTransportCoreIsSiteNeutral(check, root);
        VerifyDetectorSelfTests(check);
    }

    /// <summary>TP-001: every file implementing <c>ISourceDescriptor</c> declares <c>Transport</c> explicitly.</summary>
    private static void VerifySourceDescriptors(Action<string, bool, string?> check, string root)
    {
        string sourcesDir = Path.Combine(root, RepoPaths.SourcesRoot);
        var missing = new List<string>();
        var scanned = 0;

        foreach (string file in Directory.EnumerateFiles(sourcesDir, "*.cs", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (IsBuildArtifact(rel))
            {
                continue;
            }

            var lines = File.ReadAllLines(file);
            if (!lines.Any(line => DescriptorImplPattern().IsMatch(line) && !IsCommentLine(line)))
            {
                continue;
            }

            scanned++;
            if (!lines.Any(line => TransportMemberPattern().IsMatch(line) && !IsCommentLine(line)))
            {
                missing.Add(rel);
            }
        }

        check("tp-gate: every ISourceDescriptor implementation declares Transport explicitly",
            scanned >= 4 && missing.Count == 0,
            $"scanned={scanned} missing=[{string.Join(", ", missing)}]");
    }

    /// <summary>TP-002: a source declaring <c>TransportTier.Custom</c> must ship an <c>ISourceTransportContribution</c>.</summary>
    private static void VerifyCustomContributions(Action<string, bool, string?> check, string root)
    {
        string sourcesDir = Path.Combine(root, RepoPaths.SourcesRoot);
        var violations = new List<string>();

        foreach (string sourceRoot in Directory.EnumerateDirectories(sourcesDir))
        {
            var files = Directory.EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories)
                .Where(file => !IsBuildArtifact(Path.GetRelativePath(root, file).Replace('\\', '/')))
                .ToArray();
            if (files.Length == 0)
            {
                continue;
            }

            bool declaresCustom = files.Any(file =>
                File.ReadLines(file).Any(line =>
                    CustomTierPattern().IsMatch(line) && !IsCommentLine(line)));
            if (!declaresCustom)
            {
                continue;
            }

            bool hasContribution = files.Any(file =>
                File.ReadLines(file).Any(line =>
                    ContributionPattern().IsMatch(line) && !IsCommentLine(line)));
            if (!hasContribution)
            {
                violations.Add(Path.GetRelativePath(root, sourceRoot).Replace('\\', '/'));
            }
        }

        check("tp-gate: Custom transport declarations are backed by ISourceTransportContribution",
            violations.Count == 0,
            $"violations=[{string.Join(", ", violations)}]");
    }

    /// <summary>TP-003: sources go through the policy factory / pipeline — never raw handler construction.</summary>
    private static void VerifyNoRawHandlersInSources(Action<string, bool, string?> check, string root)
    {
        string sourcesDir = Path.Combine(root, RepoPaths.SourcesRoot);
        var violations = new List<string>();
        var scanned = 0;

        foreach (string file in Directory.EnumerateFiles(sourcesDir, "*.cs", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (IsBuildArtifact(rel))
            {
                continue;
            }

            scanned++;
            if (File.ReadLines(file).Any(line =>
                RawHandlerConstructionPattern().IsMatch(line) && !IsCommentLine(line)))
            {
                violations.Add(rel);
            }
        }

        check($"tp-gate: zero new HttpClient(/SocketsHttpHandler( in sources/ (scanned={scanned})",
            scanned >= 20 && violations.Count == 0,
            $"violations=[{string.Join(", ", violations.Take(15))}]");
    }

    /// <summary>TP-004: the shared transport core names no concrete site or vendor.</summary>
    private static void VerifyTransportCoreIsSiteNeutral(Action<string, bool, string?> check, string root)
    {
        var violations = new List<string>();
        var scanned = 0;

        foreach (string dir in TransportCoreDirs.Select(d => Path.Combine(root, d.Replace('/', Path.DirectorySeparatorChar))))
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                scanned++;
                foreach (string line in File.ReadLines(file))
                {
                    if (IsCommentLine(line))
                    {
                        continue;
                    }

                    foreach (string token in SiteVendorTokens)
                    {
                        if (Regex.IsMatch(line, token, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase))
                        {
                            violations.Add($"{rel}: {line.Trim()}");
                            break;
                        }
                    }
                }
            }
        }

        check($"tp-gate: Core/Transport + Infrastructure/Http name zero site/vendor tokens (scanned={scanned})",
            scanned >= 10 && violations.Count == 0,
            $"violations=[{string.Join(" | ", violations.Take(10))}]");
    }

    /// <summary>Planted-violation self-tests: detectors must still fire on synthetic input.</summary>
    private static void VerifyDetectorSelfTests(Action<string, bool, string?> check)
    {
        check("tp-gate self-test: raw-handler detector fires on planted constructions",
            RawHandlerConstructionPattern().IsMatch("var c = new HttpClient();")
            && RawHandlerConstructionPattern().IsMatch("var h = new SocketsHttpHandler();")
            && !RawHandlerConstructionPattern().IsMatch("var f = factory.CreateClient();")
            && IsCommentLine("// new HttpClient() in a comment"),
            "planted handler constructions must match; factory calls and comments must not");

        check("tp-gate self-test: site-token detector fires on planted identifiers",
            Regex.IsMatch("var id = SourceId.Nafezly;", "SourceId\\.Nafezly\\b", RegexOptions.CultureInvariant)
            && Regex.IsMatch("url = \"https://mostaql.com/x\";", "mostaql\\.com", RegexOptions.CultureInvariant)
            && !Regex.IsMatch("namespace MostaqlK.Infrastructure.Http;", "nafezly", RegexOptions.CultureInvariant),
            "planted site identifiers must match; namespace roots must not");

        check("tp-gate self-test: descriptor/transport member detectors fire on planted code",
            DescriptorImplPattern().IsMatch("public sealed class X : ISourceDescriptor")
            && !DescriptorImplPattern().IsMatch("public ISourceDescriptor Descriptor => X.Instance;")
            && TransportMemberPattern().IsMatch("public TransportRequirement Transport => TransportRequirement.Requests;")
            && CustomTierPattern().IsMatch("Tier = TransportTier.Custom,")
            && ContributionPattern().IsMatch("public sealed class X : ISourceTransportContribution"),
            "planted declarations must match");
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
