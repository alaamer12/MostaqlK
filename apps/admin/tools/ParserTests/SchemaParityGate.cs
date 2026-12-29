using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Schema;

namespace ParserTests;

/// <summary>
/// Drift gate proving structural parity across <see cref="CoreSchemaModule"/>,
/// <see cref="CoreSchemaCatalog"/>, Admin persistence/projection consumers, and code references.
/// </summary>
internal static class SchemaParityGate
{
    private static readonly HashSet<string> AdminIgnoredCoreColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        // Mapped under different column names in project_snapshots (budget -> budget_raw, project_status -> status).
        "budget",
        "project_status",
        // Local UI read-state (project_read_state since core v14) and first-discovery
        // timestamp; snapshots record observed_at_utc instead.
        "discovered_at",
        // ADR-0023 Silver-current shape columns: snapshots persist their own
        // budget fact columns (budget_shape/budget_currency_iso/billing_unit/
        // quality_status) plus status/observed_at; the canonical bounds,
        // duration/client shapes, and the Bronze sync stamp describe current
        // Silver state, not a historical observation, so they are not mirrored
        // into project_snapshots.
        "budget_min",
        "budget_max",
        "budget_currency",
        "duration_shape",
        "client_identity_state",
        "bronze_synced_at_utc",
    };

    private static readonly HashSet<string> PlannedOrFlaggedTables = new(StringComparer.OrdinalIgnoreCase)
    {
        // Guarded under MostaqlKFlags.OpsAnalyticsBidHistory / OpsPersonalizationModule before repository wiring lands.
        "user_bids",
    };

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path strings
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        SqliteConnectionFactory.EnsureSchema(connection, [new CoreSchemaModule()]);

        List<string> projectsColumns = ReadTableColumns(connection, "projects");
        List<string> ownersColumns = ReadTableColumns(connection, "owners");
        List<string> ownersPrimaryKeys = ReadPrimaryKeyColumns(connection, "owners");
        List<string> coreTables = ReadUserTables(connection);

        check("schema-parity: projects table has at least 24 columns",
            projectsColumns.Count >= 24,
            $"count={projectsColumns.Count}");

        check("schema-parity: owners table has at least 10 columns",
            ownersColumns.Count >= 10,
            $"count={ownersColumns.Count}");

        check("schema-parity: CoreSchemaModule creates at least 13 tables",
            coreTables.Count >= 13,
            $"count={coreTables.Count} ({string.Join(", ", coreTables)})");

        var sqliteProjectsSet = new HashSet<string>(projectsColumns, StringComparer.OrdinalIgnoreCase);
        var catalogProjectsSet = new HashSet<string>(CoreSchemaCatalog.ProjectsColumns.Select(c => c.Primitive.Value), StringComparer.OrdinalIgnoreCase);

        List<string> missingFromCatalog = projectsColumns
            .Where(col => !catalogProjectsSet.Contains(col))
            .ToList();
        List<string> extraInCatalog = CoreSchemaCatalog.ProjectsColumns
            .Select(c => c.Primitive.Value)
            .Where(col => !sqliteProjectsSet.Contains(col))
            .ToList();

        check("schema-parity: CoreSchemaCatalog.ProjectsColumns matches PRAGMA table_info(projects) exactly",
            missingFromCatalog.Count == 0 && extraInCatalog.Count == 0,
            $"missingFromCatalog=[{string.Join(",", missingFromCatalog)}] extraInCatalog=[{string.Join(",", extraInCatalog)}]");

        check("schema-parity: CoreSchemaCatalog.OwnersPrimaryKeyColumns matches PRAGMA table_info(owners) PKs",
            ownersPrimaryKeys.SequenceEqual(CoreSchemaCatalog.OwnersPrimaryKeyColumns.Select(c => c.Primitive.Value), StringComparer.OrdinalIgnoreCase),
            $"sqlite=[{string.Join(",", ownersPrimaryKeys)}] catalog=[{string.Join(",", CoreSchemaCatalog.OwnersPrimaryKeyColumns)}]");

        VerifyAdminProjectColumnCoverage(check, root, projectsColumns, sqliteProjectsSet);
        VerifyCoreTableReferences(check, root, coreTables);
    }

    private static void VerifyAdminProjectColumnCoverage(
        Action<string, bool, string?> check,
        string root,
        IReadOnlyList<string> projectsColumns,
        IReadOnlySet<string> sqliteProjectsSet)
    {
        string persistencePath = Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin", "Analytics", "AnalyticsPersistenceSchema.cs");
        string ingestionPath = Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin", "Ingestion", "IngestionSchema.cs");
        string projectionPath = Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin", "Analytics", "DuckDbAnalyticsProjection.cs");

        string persistenceText = File.ReadAllText(persistencePath);
        string ingestionText = File.ReadAllText(ingestionPath);
        string projectionText = File.ReadAllText(projectionPath);

        string outboxUpdateTrigger = ExtractSlice(
            persistenceText,
            "CREATE TRIGGER trg_projects_outbox_update",
            "CREATE TRIGGER IF NOT EXISTS trg_projects_outbox_delete");
        string currentProjection = ExtractSlice(
            projectionText,
            "CurrentProjectionColumns =",
            "SnapshotProjectionColumns =");
        string ingestionBootstrap = ExtractSlice(
            ingestionText,
            "internal const string BootstrapSchemaSql =",
            "\"\"\";");
        string ingestionSnapshotFacts = ExtractSlice(
            ingestionText,
            "internal const string SnapshotFactsMigrationSql =",
            "internal const string V5MigrationSql =");
        string ingestionV5 = ExtractSlice(
            ingestionText,
            "internal const string V5MigrationSql =",
            "internal const string BootstrapSchemaSql =");

        check("schema-parity: located target slices in AnalyticsPersistenceSchema, IngestionSchema, and DuckDbAnalyticsProjection",
            outboxUpdateTrigger.Length > 0
            && currentProjection.Length > 0
            && ingestionBootstrap.Length > 0
            && ingestionSnapshotFacts.Length > 0
            && ingestionV5.Length > 0,
            $"lengths=({outboxUpdateTrigger.Length},{currentProjection.Length},{ingestionBootstrap.Length},{ingestionSnapshotFacts.Length},{ingestionV5.Length})");

        string combinedIngestionSql = string.Concat(ingestionBootstrap, "\n", ingestionSnapshotFacts, "\n", ingestionV5);

        List<string> staleIgnored = AdminIgnoredCoreColumns
            .Where(col => !sqliteProjectsSet.Contains(col))
            .ToList();
        check("schema-parity: AdminIgnoredCoreColumns contains only valid projects columns",
            staleIgnored.Count == 0,
            string.Join(", ", staleIgnored));

        var missingFromOutbox = new List<string>();
        var missingFromProjection = new List<string>();
        var missingFromIngestion = new List<string>();

        foreach (string column in projectsColumns)
        {
            string pattern = $@"\b{Regex.Escape(column)}\b";
            if (!Regex.IsMatch(outboxUpdateTrigger, pattern, RegexOptions.CultureInvariant))
            {
                missingFromOutbox.Add(column);
            }

            if (!Regex.IsMatch(currentProjection, pattern, RegexOptions.CultureInvariant))
            {
                missingFromProjection.Add(column);
            }

            if (!AdminIgnoredCoreColumns.Contains(column)
                && !Regex.IsMatch(combinedIngestionSql, pattern, RegexOptions.CultureInvariant))
            {
                missingFromIngestion.Add(column);
            }
        }

        check("schema-parity: every projects column is tracked in trg_projects_outbox_update",
            missingFromOutbox.Count == 0,
            string.Join(", ", missingFromOutbox));

        check("schema-parity: every projects column is projected in DuckDbAnalyticsProjection.CurrentProjectionColumns",
            missingFromProjection.Count == 0,
            string.Join(", ", missingFromProjection));

        check("schema-parity: every projects column is in IngestionSchema snapshot SQL or AdminIgnoredCoreColumns",
            missingFromIngestion.Count == 0
            && Regex.IsMatch(combinedIngestionSql, @"\bbudget_raw\b", RegexOptions.CultureInvariant)
            && Regex.IsMatch(combinedIngestionSql, @"\bstatus\b", RegexOptions.CultureInvariant)
            && Regex.IsMatch(combinedIngestionSql, @"\bobserved_at_utc\b", RegexOptions.CultureInvariant),
            string.Join(", ", missingFromIngestion));
    }

    private static void VerifyCoreTableReferences(
        Action<string, bool, string?> check,
        string root,
        IReadOnlyList<string> coreTables)
    {
        string[] searchRoots =
        [
            .. RepoPaths.AllCoreTierRoots.Select(t => RepoPaths.TierPath(root, t)),
            Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin"),
            .. RepoPaths.AllMauiClientRoots.Select(c => RepoPaths.TierPath(root, c)),
        ];

        var sourceTexts = new List<string>();
        foreach (string dir in searchRoots)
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

                sourceTexts.Add(File.ReadAllText(file));
            }
        }

        check("schema-parity: table reference scan covered Engine, Admin, and MAUI trees",
            sourceTexts.Count >= 150,
            $"{sourceTexts.Count} files scanned");

        var tableSet = new HashSet<string>(coreTables, StringComparer.OrdinalIgnoreCase);
        List<string> stalePlanned = PlannedOrFlaggedTables
            .Where(t => !tableSet.Contains(t))
            .ToList();
        check("schema-parity: PlannedOrFlaggedTables contains only existing schema tables",
            stalePlanned.Count == 0,
            string.Join(", ", stalePlanned));

        var unreferenced = new List<string>();
        foreach (string table in coreTables)
        {
            if (PlannedOrFlaggedTables.Contains(table))
            {
                continue;
            }

            string pattern = $@"\b{Regex.Escape(table)}\b";
            bool found = sourceTexts.Any(text => Regex.IsMatch(text, pattern, RegexOptions.CultureInvariant));
            if (!found)
            {
                unreferenced.Add(table);
            }
        }

        check("schema-parity: every CoreSchemaModule table is referenced in code or listed in PlannedOrFlaggedTables",
            unreferenced.Count == 0,
            string.Join(", ", unreferenced));
    }

    private static List<string> ReadTableColumns(SqliteConnection connection, string tableName)
    {
        var columns = new List<string>();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({tableName});";
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            columns.Add(reader.GetString(1));
        }

        return columns;
    }

    private static List<string> ReadPrimaryKeyColumns(SqliteConnection connection, string tableName)
    {
        var pkColumns = new List<(int Order, string Name)>();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({tableName});";
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            int pkOrder = reader.GetInt32(5);
            if (pkOrder > 0)
            {
                pkColumns.Add((pkOrder, reader.GetString(1)));
            }
        }

        return pkColumns
            .OrderBy(item => item.Order)
            .Select(item => item.Name)
            .ToList();
    }

    private static List<string> ReadUserTables(SqliteConnection connection)
    {
        var tables = new List<string>();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name;";
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            string name = reader.GetString(0);
            if (name.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("projects_fts_", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            tables.Add(name);
        }

        return tables;
    }

    private static string ExtractSlice(string source, string startMarker, string endMarker)
    {
        int start = source.IndexOf(startMarker, StringComparison.Ordinal);
        if (start < 0)
        {
            return string.Empty;
        }

        int end = source.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
        return end < 0 ? source[start..] : source[start..end];
    }
}
