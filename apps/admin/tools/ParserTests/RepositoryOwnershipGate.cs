using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Drift gate ensuring core SQLite tables are mutated only inside
/// <c>runtime/MostaqlK.Runtime/Infrastructure/Database/</c> repositories (or explicit
/// Admin schema/trigger owners). <c>SELECT</c> reads remain unrestricted.
/// </summary>
internal static partial class RepositoryOwnershipGate
{
    private static readonly HashSet<string> ExemptSchemaAndTriggerFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "apps/admin/src/MostaqlK.Admin/Analytics/AnalyticsPersistenceSchema.cs",
        "apps/admin/src/MostaqlK.Admin/Ingestion/IngestionSchema.cs",
        "apps/admin/src/MostaqlK.Admin/Persistence/AdminIngestionSchemaModule.cs",
        "apps/admin/src/MostaqlK.Admin/Persistence/AdminDatabaseMigrator.cs",
        "apps/admin/src/MostaqlK.Admin/Persistence/AdminSchemaInstaller.cs",
    };

    [GeneratedRegex(
        @"\b(?:INSERT\s+(?:OR\s+(?:IGNORE|REPLACE)\s+)?INTO|UPDATE|DELETE\s+FROM)\s+(projects|owners|performers|project_bidders|assets|project_skills|projects_fts|user_profile|user_profile_tags|user_profile_missing_fields|profile_snapshots|saved_projects|project_read_state)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CoreTableMutationPattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path strings
    {
        string[] scanRoots =
        [
            .. RepoPaths.AllCoreTierRoots.Select(t => RepoPaths.TierPath(root, t)),
            Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin"),
            .. RepoPaths.AllMauiClientRoots.Select(c => RepoPaths.TierPath(root, c)),
        ];

        int scanned = 0;
        var violations = new List<string>();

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
                    || rel.StartsWith($"{RepoPaths.DesktopRoot}/tools/", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith($"{RepoPaths.MobileRoot}/tools/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scanned++;

                if (ExemptSchemaAndTriggerFiles.Contains(rel)
                    || rel.StartsWith($"{RepoPaths.RuntimeRoot}/Infrastructure/Database/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string codeOnly = JoinNonCommentLines(file);
                Match match = CoreTableMutationPattern().Match(codeOnly);
                if (match.Success)
                {
                    violations.Add($"{rel} ({match.Value.Trim()})");
                }
            }
        }

        check("repo-ownership: scanned core tiers, Admin, and MAUI source files",
            scanned >= 60,
            $"{scanned} files scanned");

        check("repo-ownership: no raw SQL mutations on core tables outside Runtime Infrastructure/Database",
            violations.Count == 0,
            string.Join(" | ", violations));
    }

    private static string JoinNonCommentLines(string filePath)
    {
        string[] lines = File.ReadAllLines(filePath);
        var activeLines = new List<string>(lines.Length);
        foreach (string line in lines)
        {
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith("//", StringComparison.Ordinal)
                || trimmed.StartsWith("/*", StringComparison.Ordinal)
                || trimmed.StartsWith("*", StringComparison.Ordinal))
            {
                continue;
            }

            activeLines.Add(line);
        }

        return string.Join('\n', activeLines);
    }
}
