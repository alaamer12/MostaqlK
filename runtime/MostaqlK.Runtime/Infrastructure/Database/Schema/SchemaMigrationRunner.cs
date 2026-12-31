using System.Globalization;
using Microsoft.Data.Sqlite;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database.Schema;

/// <summary>
/// Dependency-ordered SQLite migration runner for <see cref="ISchemaModule"/> graphs.
/// Records applied module versions in <c>schema_module_migrations</c>, imports legacy version
/// stamps seamlessly, and refuses downgrades or cyclic module dependencies fail-fast.
/// </summary>
public static class SchemaMigrationRunner
{
    public static void ApplyAll(SqliteConnection connection, IReadOnlyList<ISchemaModule> modules)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(modules);

        if (modules.Count == 0)
        {
            return;
        }

        IReadOnlyList<ISchemaModule> ordered = TopologicalSort(modules);
        EnsureMigrationLedgerTable(connection);

        foreach (ISchemaModule module in ordered)
        {
            ApplyModule(connection, module);
        }
    }

    public static IReadOnlyList<ISchemaModule> TopologicalSort(IReadOnlyList<ISchemaModule> modules)
    {
        var byId = new Dictionary<SchemaModuleId, ISchemaModule>();
        foreach (ISchemaModule module in modules)
        {
            if (module.ModuleId == default)
            {
                throw new InvalidOperationException("Schema module id must not be blank.");
            }

            if (!byId.TryAdd(module.ModuleId, module))
            {
                throw new InvalidOperationException($"Duplicate schema module id '{module.ModuleId}'.");
            }
        }

        var state = new Dictionary<SchemaModuleId, int>(); // 0=unvisited, 1=visiting, 2=visited
        var ordered = new List<ISchemaModule>(modules.Count);

        void Visit(ISchemaModule module)
        {
            if (state.TryGetValue(module.ModuleId, out int currentState))
            {
                if (currentState == 1)
                {
                    throw new InvalidOperationException(
                        $"Cyclic dependency detected in schema modules involving '{module.ModuleId}'.");
                }

                return;
            }

            state[module.ModuleId] = 1;
            foreach (SchemaModuleId depId in module.DependsOn)
            {
                if (!byId.TryGetValue(depId, out ISchemaModule? dependency))
                {
                    throw new InvalidOperationException(
                        $"Schema module '{module.ModuleId}' depends on missing module '{depId}'.");
                }

                Visit(dependency);
            }

            state[module.ModuleId] = 2;
            ordered.Add(module);
        }

        foreach (ISchemaModule module in modules)
        {
            Visit(module);
        }

        return ordered;
    }

    private static void ApplyModule(SqliteConnection connection, ISchemaModule module)
    {
        int? recordedVersion = GetRecordedVersion(connection, module.ModuleId);
        int currentVersion;
        int targetVersion = module.CurrentVersion.Value;

        if (recordedVersion is { } recorded)
        {
            if (module.IsAuthoritativeExternalVersion.Value && module.DetectLegacyVersion(connection) is { } external)
            {
                int externalVersion = external.Value;
                if (externalVersion > targetVersion)
                {
                    throw DatabaseErrors.SchemaVersionMismatch(PlainLong.From(externalVersion), PlainInt.From(targetVersion));
                }

                if (externalVersion < recorded)
                {
                    DeleteRecordedVersionsAbove(connection, module.ModuleId, externalVersion);
                    currentVersion = externalVersion;
                }
                else
                {
                    currentVersion = recorded;
                }
            }
            else
            {
                currentVersion = recorded;
            }
        }
        else
        {
            int legacyVersion = module.DetectLegacyVersion(connection)?.Value ?? 0;
            if (legacyVersion > targetVersion)
            {
                throw DatabaseErrors.SchemaVersionMismatch(PlainLong.From(legacyVersion), PlainInt.From(targetVersion));
            }

            if (legacyVersion == 0 && module.BootstrapSql is { } bootstrapSql && !bootstrapSql.IsNullOrWhiteSpace)
            {
                ExecuteBootstrap(connection, module, bootstrapSql);
                module.OnAfterApply(connection, NonNegativeInt.Zero, module.CurrentVersion);
                return;
            }

            if (legacyVersion > 0)
            {
                BackfillLegacyLedger(connection, module, legacyVersion);
            }

            currentVersion = legacyVersion;
        }

        if (currentVersion > targetVersion)
        {
            throw DatabaseErrors.SchemaVersionMismatch(PlainLong.From(currentVersion), PlainInt.From(targetVersion));
        }

        int startingVersion = currentVersion;
        foreach (SchemaMigration step in module.Migrations.OrderBy(m => m.Version.Value))
        {
            if (step.Version.Value <= currentVersion)
            {
                continue;
            }

            ExecuteStep(connection, module.ModuleId, step);
            currentVersion = step.Version.Value;
        }

        module.OnAfterApply(
            connection,
            NonNegativeInt.From(PlainInt.From(startingVersion)),
            NonNegativeInt.From(PlainInt.From(currentVersion)));
    }

    private static void EnsureMigrationLedgerTable(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS schema_module_migrations (
                module_id TEXT NOT NULL,
                version INTEGER NOT NULL,
                name TEXT NOT NULL,
                checksum TEXT NOT NULL,
                applied_at_utc TEXT NOT NULL,
                PRIMARY KEY (module_id, version)
            );
            """;
        command.ExecuteNonQuery();
    }

    private static void DeleteRecordedVersionsAbove(SqliteConnection connection, SchemaModuleId moduleId, int maxKeptVersion)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "DELETE FROM schema_module_migrations WHERE module_id = $moduleId AND version > $maxKeptVersion;";
        command.Parameters.AddWithValue("$moduleId", moduleId.ToString());
        command.Parameters.AddWithValue("$maxKeptVersion", maxKeptVersion);
        command.ExecuteNonQuery();
    }

    private static int? GetRecordedVersion(SqliteConnection connection, SchemaModuleId moduleId)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT MAX(version) FROM schema_module_migrations WHERE module_id = $moduleId;";
        command.Parameters.AddWithValue("$moduleId", moduleId.ToString());
        object? scalar = command.ExecuteScalar();
        return scalar is null or DBNull ? null : Convert.ToInt32(scalar, CultureInfo.InvariantCulture);
    }

    private static void ExecuteBootstrap(SqliteConnection connection, ISchemaModule module, PlainString bootstrapSql)
    {
        string nowUtc = CanonicalTimestamp.NowUtcIso();
        using SqliteTransaction transaction = connection.BeginTransaction(deferred: false);
        using (SqliteCommand ddl = connection.CreateCommand())
        {
            ddl.Transaction = transaction;
            ddl.CommandText = bootstrapSql.Value;
            ddl.ExecuteNonQuery();
        }

        foreach (SchemaMigration migration in module.Migrations.OrderBy(m => m.Version.Value))
        {
            RecordVersion(connection, transaction, module.ModuleId, migration, nowUtc);
        }

        if (module.Migrations.Count == 0)
        {
            var marker = new SchemaMigration(
                module.CurrentVersion,
                NonEmptyString.From(PlainString.From("bootstrap")),
                NonEmptyString.From(bootstrapSql),
                EmbeddedSqlLoader.ComputeChecksum(bootstrapSql));
            RecordVersion(connection, transaction, module.ModuleId, marker, nowUtc);
        }

        transaction.Commit();
    }

    private static void BackfillLegacyLedger(SqliteConnection connection, ISchemaModule module, int legacyVersion)
    {
        string nowUtc = CanonicalTimestamp.NowUtcIso();
        using SqliteTransaction transaction = connection.BeginTransaction(deferred: false);
        foreach (SchemaMigration migration in module.Migrations.Where(m => m.Version.Value <= legacyVersion).OrderBy(m => m.Version.Value))
        {
            RecordVersion(connection, transaction, module.ModuleId, migration, nowUtc);
        }

        transaction.Commit();
    }

    private static void ExecuteStep(SqliteConnection connection, SchemaModuleId moduleId, SchemaMigration step)
    {
        string nowUtc = CanonicalTimestamp.NowUtcIso();

        // Table-rebuild migrations (DROP TABLE + RENAME, e.g. core v14 3NF) cannot run with
        // PRAGMA foreign_keys = ON: dropping a parent table fails while child rows exist, and
        // the pragma is a no-op inside a transaction, so it must be toggled here, outside the
        // step's transaction. foreign_key_check runs inside the transaction before commit so a
        // violated rebuild rolls back instead of committing an inconsistent schema.
        ExecutePragma(connection, "PRAGMA foreign_keys = OFF;");
        try
        {
            using SqliteTransaction transaction = connection.BeginTransaction(deferred: false);
            using (SqliteCommand ddl = connection.CreateCommand())
            {
                ddl.Transaction = transaction;
                ddl.CommandText = step.Sql.Value;
                ddl.ExecuteNonQuery();
            }

            RecordVersion(connection, transaction, moduleId, step, nowUtc);
            AssertNoForeignKeyViolations(connection, transaction);
            transaction.Commit();
        }
        finally
        {
            ExecutePragma(connection, "PRAGMA foreign_keys = ON;");
        }
    }

    private static void AssertNoForeignKeyViolations(SqliteConnection connection, SqliteTransaction transaction)
    {
        using SqliteCommand check = connection.CreateCommand();
        check.Transaction = transaction;
        check.CommandText = "PRAGMA foreign_key_check;";
        using SqliteDataReader reader = check.ExecuteReader();
        if (reader.HasRows)
        {
            throw new InvalidOperationException(
                "Schema migration left foreign key violations (PRAGMA foreign_key_check returned rows); the step was rolled back.");
        }
    }

    private static void ExecutePragma(SqliteConnection connection, string pragma)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = pragma;
        command.ExecuteNonQuery();
    }

    private static void RecordVersion(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SchemaModuleId moduleId,
        SchemaMigration step,
        string appliedAtUtc)
    {
        using SqliteCommand record = connection.CreateCommand();
        record.Transaction = transaction;
        record.CommandText = """
            INSERT OR IGNORE INTO schema_module_migrations (module_id, version, name, checksum, applied_at_utc)
            VALUES ($moduleId, $version, $name, $checksum, $appliedAtUtc);
            """;
        record.Parameters.AddWithValue("$moduleId", moduleId.ToString());
        record.Parameters.AddWithValue("$version", step.Version.Value);
        record.Parameters.AddWithValue("$name", step.Name.Value);
        record.Parameters.AddWithValue("$checksum", step.Checksum.ToString());
        record.Parameters.AddWithValue("$appliedAtUtc", appliedAtUtc);
        record.ExecuteNonQuery();
    }
}
