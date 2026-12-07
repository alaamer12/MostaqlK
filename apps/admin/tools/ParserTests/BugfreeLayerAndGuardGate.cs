using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Drift gate enforcing the downward-only Bugfree Core layer dependency chain
/// (<c>Conventions -&gt; Primitives -&gt; Shorthands -&gt; Business</c>) and banning raw
/// unguarded parsing, timestamp formatting, and key-normalization patterns across
/// Engine, Admin, and MAUI production code.
/// </summary>
internal static partial class BugfreeLayerAndGuardGate
{
    [GeneratedRegex(@"\bMostaqlK\.Core\.(Primitives|Shorthands|Business)\b", RegexOptions.CultureInvariant)]
    private static partial Regex ConventionsForbiddenRefs();

    [GeneratedRegex(@"\bMostaqlK\.Core\.(Shorthands|Business)\b", RegexOptions.CultureInvariant)]
    private static partial Regex PrimitivesForbiddenRefs();

    [GeneratedRegex(@"\bMostaqlK\.Core\.Business\b", RegexOptions.CultureInvariant)]
    private static partial Regex ShorthandsForbiddenRefs();

    [GeneratedRegex(@"\bDateTimeOffset\.(?:Try)?Parse\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex BareDateTimeOffsetParsePattern();

    [GeneratedRegex(@"\bDateTime\.(?:Try)?Parse\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex BareDateTimeParsePattern();

    [GeneratedRegex(@"\bEnum\.(?:Try)?Parse\s*[<(]", RegexOptions.CultureInvariant)]
    private static partial Regex BareEnumParsePattern();

    [GeneratedRegex(@"\.ToString\s*\(\s*""[Oo]""\s*(?:,|\))", RegexOptions.CultureInvariant)]
    private static partial Regex RawRoundtripIsoFormatPattern();

    [GeneratedRegex(@"\.Trim\s*\(\s*\)\s*\.ToLower(?:Invariant)?\s*\(\s*\)|\.ToLower(?:Invariant)?\s*\(\s*\)\s*\.Trim\s*\(\s*\)", RegexOptions.CultureInvariant)]
    private static partial Regex InlineTrimLowerPattern();

    public static void Verify(Action<string, bool, string?> check, string root)
    {
        VerifyCoreLayerHierarchy(check, root);
        VerifyBugfreeGuards(check, root);
        VerifyRepositoryUtcTimestamps(check, root);
    }

    private static void VerifyCoreLayerHierarchy(Action<string, bool, string?> check, string root)
    {
        (string Subdir, Func<Regex> ForbiddenPattern)[] layers =
        [
            ("Conventions", ConventionsForbiddenRefs),
            ("Primitives", PrimitivesForbiddenRefs),
            ("Shorthands", ShorthandsForbiddenRefs),
        ];

        int layerFilesScanned = 0;
        var violations = new List<string>();

        foreach ((string subdir, Func<Regex> forbiddenPattern) in layers)
        {
            string dir = RepoPaths.EnginePath(root, "Core", subdir);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                layerFilesScanned++;
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (IsCommentLine(lines[i]))
                    {
                        continue;
                    }

                    Match match = forbiddenPattern().Match(lines[i]);
                    if (match.Success)
                    {
                        violations.Add($"{rel}:{i + 1} references {match.Value}");
                    }
                }
            }
        }

        check("bugfree-layers: scanned Core layer files",
            layerFilesScanned >= 8,
            $"{layerFilesScanned} files scanned");

        check("bugfree-layers: Core Conventions/Primitives/Shorthands only depend downward",
            violations.Count == 0,
            string.Join(" | ", violations));
    }

    private static void VerifyBugfreeGuards(Action<string, bool, string?> check, string root)
    {
        string[] scanRoots =
        [
            RepoPaths.EnginePath(root),
            Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin"),
            Path.Combine(root, "apps", "maui"),
        ];

        int scanned = 0;
        var parseViolations = new List<string>();
        var timestampViolations = new List<string>();
        var normalizationViolations = new List<string>();
        var regexViolations = new List<string>();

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
                    || rel.Contains("/ParserTests/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/MostaqlK.UITests/", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith("apps/maui/tools/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scanned++;

                bool isPrimitives = rel.StartsWith($"{RepoPaths.EngineRoot}/Core/Primitives/", StringComparison.OrdinalIgnoreCase);
                // InteractionLogger intentionally writes local-offset "O" log prefixes pinned by TestFaultDigestFormatMatchesTheSink.
                bool isInteractionLogger = string.Equals(
                    rel,
                    $"{RepoPaths.EngineRoot}/Services/Diagnostics/InteractionLogger.cs",
                    StringComparison.OrdinalIgnoreCase);
                bool isDecimalRangeParser = string.Equals(
                    rel,
                    $"{RepoPaths.EngineRoot}/Core/Primitives/DecimalRangeParser.cs",
                    StringComparison.OrdinalIgnoreCase);

                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (IsCommentLine(lines[i]))
                    {
                        continue;
                    }

                    if (!isPrimitives)
                    {
                        if (BareDateTimeOffsetParsePattern().IsMatch(lines[i]))
                        {
                            parseViolations.Add($"{rel}:{i + 1} DateTimeOffset.(Try)Parse");
                        }

                        if (BareDateTimeParsePattern().IsMatch(lines[i]))
                        {
                            parseViolations.Add($"{rel}:{i + 1} DateTime.(Try)Parse");
                        }

                        if (BareEnumParsePattern().IsMatch(lines[i]))
                        {
                            parseViolations.Add($"{rel}:{i + 1} Enum.(Try)Parse");
                        }

                        if (!isInteractionLogger && RawRoundtripIsoFormatPattern().IsMatch(lines[i]))
                        {
                            timestampViolations.Add($"{rel}:{i + 1} raw ToString(\"O\")");
                        }

                        if (InlineTrimLowerPattern().IsMatch(lines[i]))
                        {
                            normalizationViolations.Add($"{rel}:{i + 1} inline Trim().ToLower()");
                        }
                    }

                    if (!isDecimalRangeParser
                        && lines[i].Contains(@"@""\d[\d,]*(?:\.\d+)?""", StringComparison.Ordinal))
                    {
                        regexViolations.Add($"{rel}:{i + 1} duplicated DecimalRangeParser regex");
                    }
                }
            }
        }

        check("bugfree-guards: scanned Engine, Admin, and MAUI source trees",
            scanned >= 250,
            $"{scanned} files scanned");

        check("bugfree-guards: no bare DateTime/DateTimeOffset/Enum Parse or TryParse outside Core/Primitives",
            parseViolations.Count == 0,
            string.Join(" | ", parseViolations));

        check("bugfree-guards: no raw ToString(\"O\"/\"o\") outside Core/Primitives and InteractionLogger",
            timestampViolations.Count == 0,
            string.Join(" | ", timestampViolations));

        check("bugfree-guards: no inline Trim().ToLower*() key normalization outside Core/Primitives",
            normalizationViolations.Count == 0,
            string.Join(" | ", normalizationViolations));

        check("bugfree-guards: no duplicated DecimalRangeParser amount regex outside DecimalRangeParser.cs",
            regexViolations.Count == 0,
            string.Join(" | ", regexViolations));
    }

    private static void VerifyRepositoryUtcTimestamps(Action<string, bool, string?> check, string root)
    {
        string[] sqlRoots =
        [
            RepoPaths.EnginePath(root, "Infrastructure", "Database"),
            Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin"),
        ];
        int repoFilesScanned = 0;
        var violations = new List<string>();

        foreach (string dir in sqlRoots)
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                repoFilesScanned++;
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (IsCommentLine(lines[i]))
                    {
                        continue;
                    }

                    if (lines[i].Contains("datetime('now')", StringComparison.OrdinalIgnoreCase))
                    {
                        violations.Add($"{rel}:{i + 1} datetime('now')");
                    }
                }
            }
        }

        check("bugfree-guards: scanned Engine Database and Admin source files for SQLite datetime('now')",
            repoFilesScanned >= 30,
            $"{repoFilesScanned} files scanned");

        check("bugfree-guards: C# repositories and stores use CanonicalTimestamp.NowUtcIso() instead of SQLite datetime('now')",
            violations.Count == 0,
            string.Join(" | ", violations));
    }

    private static bool IsCommentLine(string line)
    {
        string trimmed = line.TrimStart();
        return trimmed.StartsWith("//", StringComparison.Ordinal)
            || trimmed.StartsWith("/*", StringComparison.Ordinal)
            || trimmed.StartsWith("*", StringComparison.Ordinal);
    }
}
