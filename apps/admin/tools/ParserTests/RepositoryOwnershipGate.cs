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
        @"\b(?:INSERT\s+(?:OR\s+(?:IGNORE|REPLACE)\s+)?INTO|UPDATE|DELETE\s+FROM)\s+(projects|owners|performers|project_bidders|assets|project_skills|projects_fts|user_profile|user_profile_tags|user_profile_missing_fields|profile_snapshots|saved_projects|project_read_state|project_attributes|owner_attributes|source_attribute_definitions|user_bids)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CoreTableMutationPattern();

    private static readonly (string OwnerPrefix, Regex Pattern)[] BronzeTableOwners =
    [
        ($"{RepoPaths.SourcesMostaqlRoot}/Persistence/",
            new Regex(@"\b(?:INSERT\s+(?:OR\s+(?:IGNORE|REPLACE)\s+)?INTO|UPDATE|DELETE\s+FROM)\s+(mostaql_(?:jobs|project_attributes|owner_attributes|project_skills|project_attachments))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
        ($"{RepoPaths.SourcesNafezlyRoot}/Persistence/",
            new Regex(@"\b(?:INSERT\s+(?:OR\s+(?:IGNORE|REPLACE)\s+)?INTO|UPDATE|DELETE\s+FROM)\s+(nafezly_(?:jobs|project_attributes|owner_attributes|project_skills|project_attachments))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
        ($"{RepoPaths.SourcesUpworkRoot}/Persistence/",
            new Regex(@"\b(?:INSERT\s+(?:OR\s+(?:IGNORE|REPLACE)\s+)?INTO|UPDATE|DELETE\s+FROM)\s+(upwork_(?:jobs|job_skills|project_attributes|owner_attributes))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
        ($"{RepoPaths.SourcesElharefaRoot}/Persistence/",
            new Regex(@"\b(?:INSERT\s+(?:OR\s+(?:IGNORE|REPLACE)\s+)?INTO|UPDATE|DELETE\s+FROM)\s+(elharefa_(?:projects|project_attributes|owner_attributes|project_skills|project_attachments|currency_codes|duration_codes|job_type_codes))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
    ];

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
        var bronzeViolations = new List<string>();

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

                string codeOnly = JoinNonCommentLines(file);
                if (!ExemptSchemaAndTriggerFiles.Contains(rel)
                    && !rel.StartsWith($"{RepoPaths.RuntimeRoot}/Infrastructure/Database/", StringComparison.OrdinalIgnoreCase))
                {
                    Match match = CoreTableMutationPattern().Match(codeOnly);
                    if (match.Success)
                    {
                        violations.Add($"{rel} ({match.Value.Trim()})");
                    }
                }

                if (!ExemptSchemaAndTriggerFiles.Contains(rel))
                {
                    foreach ((string ownerPrefix, Regex pattern) in BronzeTableOwners)
                    {
                        if (rel.StartsWith(ownerPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        Match bronzeMatch = pattern.Match(codeOnly);
                        if (bronzeMatch.Success)
                        {
                            bronzeViolations.Add($"{rel} ({bronzeMatch.Value.Trim()})");
                        }
                    }
                }
            }
        }

        check("repo-ownership: scanned core tiers, Admin, and MAUI source files",
            scanned >= 60,
            $"{scanned} files scanned");

        check("repo-ownership: no raw SQL mutations on core tables outside Runtime Infrastructure/Database",
            violations.Count == 0,
            string.Join(" | ", violations));

        check("repo-ownership: no raw SQL mutations on source Bronze tables outside their owning sources/*/Persistence/",
            bronzeViolations.Count == 0,
            string.Join(" | ", bronzeViolations));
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
