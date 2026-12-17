using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Test-database isolation gate: test code must never resolve a database or
/// data-root path outside the per-run temp sandbox. Enforced rules over
/// <c>apps/admin/tests</c>, <c>apps/desktop/tools</c>, and
/// <c>apps/admin/tools</c> sources:
///   1. No data-directory literals (the real dev/live DB root).
///   2. Every AdminOptions object initializer sets <c>DataRoot</c> — the
///      production default is a container path that would silently leak
///      writes outside the temp sandbox.
///   3. No relative-path GetFullPath calls — they resolve against the
///      test host's CWD (bin dir), an un-sandboxed location.
/// File-vs-in-memory decision (docs/architecture/testing/testing-architecture.md §4): file-backed
/// temp DBs are deliberate — SQLite in-memory does not survive connection
/// pooling, WAL semantics, or <c>ClearAllPools</c>, so it would test a
/// different database than production uses.
/// </summary>
internal static partial class DatabaseIsolationGate
{
    // boundary: regex over test/tool source text for path literals
    // \x2E keeps this pattern from matching its own source text.
    [GeneratedRegex("""\x2Edata[/\\"]|"\x2Edata"|/\x2Edata""", RegexOptions.CultureInvariant)]
    private static partial Regex DataDirPattern();

    // boundary: regex over test/tool source text for AdminOptions initializers
    [GeneratedRegex(@"new\s+AdminOptions\s*\{(?<body>[^}]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex AdminOptionsPattern();

    // boundary: regex over test/tool source text for relative GetFullPath calls
    [GeneratedRegex(@"GetFullPath\(""", RegexOptions.CultureInvariant)]
    private static partial Regex RelativeFullPathPattern();

    private static readonly string[] ScanRoots =
    [
        "apps/admin/tests",
        $"{RepoPaths.DesktopRoot}/tools",
        "apps/admin/tools",
    ];

    public static void Verify(Action<string, bool, string?> check, string root)
    {
        var violations = new List<string>();
        int scanned = 0;

        foreach (string scanRoot in ScanRoots)
        {
            string absolute = Path.Combine(root, scanRoot.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(absolute))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(absolute, "*.cs", SearchOption.AllDirectories))
            {
                string normalized = file.Replace('\\', '/');
                if (normalized.Contains("/bin/") || normalized.Contains("/obj/"))
                {
                    continue;
                }

                scanned++;
                string text = File.ReadAllText(file);
                string relative = normalized[normalized.IndexOf("apps/", StringComparison.Ordinal)..];

                foreach (Match match in DataDirPattern().Matches(text))
                {
                    violations.Add($"{relative}:{LineOf(text, match.Index)} .data path literal — test DBs live under Path.GetTempPath()");
                }

                foreach (Match match in AdminOptionsPattern().Matches(text))
                {
                    if (!match.Groups["body"].Value.Contains("DataRoot", StringComparison.Ordinal))
                    {
                        violations.Add($"{relative}:{LineOf(text, match.Index)} new AdminOptions without DataRoot — would resolve the container-default data root");
                    }
                }

                foreach (Match match in RelativeFullPathPattern().Matches(text))
                {
                    violations.Add($"{relative}:{LineOf(text, match.Index)} GetFullPath(\"…\") relative path — resolves against CWD, not the temp sandbox");
                }
            }
        }

        check("db-isolation: scanned >= 100 test/tool source files",
            scanned >= 100,
            $"scanned={scanned}");
        check("db-isolation: no test/tool source resolves DB or data-root paths outside the temp sandbox",
            violations.Count == 0,
            violations.Count == 0 ? "clean" : string.Join(" | ", violations));
    }

    private static int LineOf(string text, int index)
    {
        int line = 1;
        for (int i = 0; i < index && i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }
}
