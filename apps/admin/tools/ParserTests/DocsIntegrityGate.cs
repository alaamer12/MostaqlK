using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Drift gate enforcing the unified map-first <c>docs/</c> and <c>design/</c> layout:
/// <c>.repertoire/</c> documentation/design trees remain retired, every directory inside
/// <c>docs/</c> contains an <c>index.md</c> router, and relative Markdown links inside
/// <c>docs/</c> and <c>design/</c> resolve to existing files or directories.
/// </summary>
internal static partial class DocsIntegrityGate
{
    [GeneratedRegex(@"\[[^\]]+\]\(([^)#\s]+)(?:#[^)\s]*)?\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex MarkdownLinkPattern();

    private static readonly string[] RequiredFiles =
    [
        "docs/index.md",
        "docs/releases.md",
        "docs/toc.yml",
        "docs/UNITS.md",
        "docs/TYPES_CATALOG.md",
        "docs/architecture/index.md",
        "docs/architecture/testing/index.md",
        "docs/contract/index.md",
        "docs/steering/index.md",
        "docs/steering/perception/idea.md",
        "docs/pages/index.md",
        "docs/features/index.md",
        "docs/feature-flags/index.md",
        "docs/decisions/index.md",
        "docs/postmortems/index.md",
        "docs/reference/index.md",
        "docs/reference/sync-blocks.md",
        "design/index.md",
        "design/index.html",
        "design/serve.mjs",
        "design/brand/index.md",
        "design/shared/index.md",
        "design/surfaces/desktop/index.md",
        "design/surfaces/mobile/index.md",
        "design/surfaces/admin/index.md",
        "design/surfaces/web/index.md",
    ];

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path strings
    {
        string legacySteering = Path.Combine(root, ".repertoire", ".steering");
        string legacyDesign = Path.Combine(root, ".repertoire", "design");
        check("docs-integrity: legacy .repertoire steering and design dirs are retired",
            !Directory.Exists(legacySteering) && !Directory.Exists(legacyDesign),
            $"steeringExists={Directory.Exists(legacySteering)} designExists={Directory.Exists(legacyDesign)}");

        List<string> missingRequired = RequiredFiles
            .Where(rel => !File.Exists(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))))
            .ToList();
        check("docs-integrity: all required docs/ and design/ entrypoints exist",
            missingRequired.Count == 0,
            $"missing=[{string.Join(", ", missingRequired)}]");

        string docsRoot = Path.Combine(root, "docs");
        string designRoot = Path.Combine(root, "design");

        List<string> docsDirs = Directory.Exists(docsRoot)
            ? [docsRoot, .. Directory.EnumerateDirectories(docsRoot, "*", SearchOption.AllDirectories)]
            : [];
        List<string> missingIndexes = docsDirs
            .Where(dir => !File.Exists(Path.Combine(dir, "index.md")))
            .Select(dir => Path.GetRelativePath(root, dir).Replace('\\', '/'))
            .ToList();

        check("docs-integrity: anti-vacuity directory scan floor (>= 20 docs dirs)",
            docsDirs.Count >= 20,
            $"dirs={docsDirs.Count}");

        check("docs-integrity: every directory under docs/ has an index.md map",
            missingIndexes.Count == 0,
            $"missing=[{string.Join(", ", missingIndexes)}]");

        List<string> mdFiles = [];
        if (Directory.Exists(docsRoot))
        {
            mdFiles.AddRange(Directory.EnumerateFiles(docsRoot, "*.md", SearchOption.AllDirectories));
        }

        if (Directory.Exists(designRoot))
        {
            mdFiles.AddRange(Directory.EnumerateFiles(designRoot, "*.md", SearchOption.AllDirectories));
        }

        int linksChecked = 0;
        List<string> brokenLinks = [];
        foreach (string file in mdFiles)
        {
            string? dir = Path.GetDirectoryName(file);
            if (dir is null)
            {
                continue;
            }

            string relFile = Path.GetRelativePath(root, file).Replace('\\', '/');
            string[] lines = File.ReadAllLines(file);
            bool inFence = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                string trimmed = line.TrimStart();
                if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
                {
                    inFence = !inFence;
                    continue;
                }

                if (inFence)
                {
                    continue;
                }

                foreach (Match match in MarkdownLinkPattern().Matches(line))
                {
                    string target = match.Groups[1].Value;
                    if (ShouldSkipTarget(target))
                    {
                        continue;
                    }

                    linksChecked++;
                    string candidate = Path.GetFullPath(Path.Combine(dir, target.Replace('/', Path.DirectorySeparatorChar)));
                    if (!File.Exists(candidate) && !Directory.Exists(candidate))
                    {
                        brokenLinks.Add($"{relFile}:{i + 1} -> {target}");
                    }
                }
            }
        }

        check("docs-integrity: anti-vacuity Markdown link scan floor (>= 200 files, >= 150 links)",
            mdFiles.Count >= 200 && linksChecked >= 150,
            $"files={mdFiles.Count} links={linksChecked}");

        string preview = string.Join("; ", brokenLinks.Take(10));
        check("docs-integrity: all relative Markdown links inside docs/ and design/ resolve",
            brokenLinks.Count == 0,
            $"brokenCount={brokenLinks.Count}{(preview.Length > 0 ? $" sample=[{preview}]" : string.Empty)}");

        HashSet<string> allowedRootFiles = new(StringComparer.Ordinal)
        {
            "index.md",
            "releases.md",
            "toc.yml",
            "TYPES_CATALOG.md",
            "UNITS.md",
        };
        List<string> unexpectedRootFiles = Directory.Exists(docsRoot)
            ? Directory.EnumerateFiles(docsRoot, "*", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .Where(name => name is not null && !allowedRootFiles.Contains(name))
                .Cast<string>()
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList()
            : [];
        check("docs-integrity: docs/ root contains only approved entry files",
            unexpectedRootFiles.Count == 0,
            $"unexpected=[{string.Join(", ", unexpectedRootFiles)}]");

        VerifyContractsDirectory(check, Path.Combine(docsRoot, "contract"));
    }

    private static void VerifyContractsDirectory(Action<string, bool, string?> check, string contractDir)
    {
        string indexPath = Path.Combine(contractDir, "index.md");
        string indexText = File.Exists(indexPath) ? File.ReadAllText(indexPath) : string.Empty;
        List<string> contractFiles = Directory.Exists(contractDir)
            ? Directory.EnumerateFiles(contractDir, "*.md", SearchOption.TopDirectoryOnly)
                .Where(p => !string.Equals(Path.GetFileName(p), "index.md", StringComparison.Ordinal))
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList()
            : [];

        check("docs-integrity[contract]: anti-vacuity contract file floor (>= 20 contracts)",
            contractFiles.Count >= 20,
            $"count={contractFiles.Count}");

        List<string> missingFromIndex = [];
        List<string> malformed = [];
        foreach (string file in contractFiles)
        {
            string fileName = Path.GetFileName(file);
            if (!indexText.Contains($"({fileName})", StringComparison.Ordinal))
            {
                missingFromIndex.Add(fileName);
            }

            string text = File.ReadAllText(file);
            bool hasDescription = text.Contains("- **Description:**", StringComparison.Ordinal);
            bool hasOwnership = text.Contains("- **Ownership:** OoU", StringComparison.Ordinal)
                ^ text.Contains("- **Ownership:** AoU", StringComparison.Ordinal);
            bool hasReason = text.Contains("- **Reason:**", StringComparison.Ordinal);
            if (!hasDescription || !hasOwnership || !hasReason)
            {
                malformed.Add(fileName);
            }
        }

        check("docs-integrity[contract]: every contract file is indexed in docs/contract/index.md",
            missingFromIndex.Count == 0,
            $"missing=[{string.Join(", ", missingFromIndex)}]");

        check("docs-integrity[contract]: every contract declares Description, single OoU|AoU Ownership, and Reason",
            malformed.Count == 0,
            $"malformed=[{string.Join(", ", malformed)}]");
    }

    private static bool ShouldSkipTarget(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return true;
        }

        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith('#'))
        {
            return true;
        }

        return target.IndexOfAny(['{', '}', '*', '<', '>']) >= 0;
    }
}
