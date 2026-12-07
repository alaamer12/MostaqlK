using System.Globalization;
using Microsoft.Data.Sqlite;
using MostaqlK.Core.Primitives;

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
        var byId = new Dictionary<string, ISchemaModule>(StringComparer.Ordinal);
        foreach (ISchemaModule module in modules)
        {
            if (string.IsNullOrWhiteSpace(module.ModuleId))
            {
                throw new InvalidOperationException("Schema module id must not be blank.");
            }

            if (!byId.TryAdd(module.ModuleId, module))
            {
                throw new InvalidOperationException($"Duplicate schema module id '{module.ModuleId}'.");
            }
        }

        var state = new Dictionary<string, int>(StringComparer.Ordinal); // 0=unvisited, 1=visiting, 2=visited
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
            foreach (string depId in module.DependsOn)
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

        if (recordedVersion is { } recorded)
        {
            if (module.IsAuthoritativeExternalVersion && module.DetectLegacyVersion(connection) is { } externalVersion)
            {
                if (externalVersion > module.CurrentVersion)
                {
                    throw DatabaseErrors.SchemaVersionMismatch(externalVersion, module.CurrentVersion);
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
            int legacyVersion = module.DetectLegacyVersion(connection) ?? 0;
            if (legacyVersion > module.CurrentVersion)
            {
                throw DatabaseErrors.SchemaVersionMismatch(legacyVersion, module.CurrentVersion);
            }

            if (legacyVersion == 0 && !string.IsNullOrWhiteSpace(module.BootstrapSql))
            {
                ExecuteBootstrap(connection, module);
                module.OnAfterApply(connection, 0, module.CurrentVersion);
                return;
            }

            if (legacyVersion > 0)
            {
                BackfillLegacyLedger(connection, module, legacyVersion);
            }

            currentVersion = legacyVersion;
        }

        if (currentVersion > module.CurrentVersion)
        {
            throw DatabaseErrors.SchemaVersionMismatch(currentVersion, module.CurrentVersion);
        }

        int startingVersion = currentVersion;
        foreach (SchemaMigration step in module.Migrations.OrderBy(m => m.Version))
        {
            if (step.Version <= currentVersion)
            {
                continue;
            }

            ExecuteStep(connection, module.ModuleId, step);
            currentVersion = step.Version;
        }

        module.OnAfterApply(connection, startingVersion, currentVersion);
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

    private static void DeleteRecordedVersionsAbove(SqliteConnection connection, string moduleId, int maxKeptVersion)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "DELETE FROM schema_module_migrations WHERE module_id = $moduleId AND version > $maxKeptVersion;";
        command.Parameters.AddWithValue("$moduleId", moduleId);
        command.Parameters.AddWithValue("$maxKeptVersion", maxKeptVersion);
        command.ExecuteNonQuery();
    }

    private static int? GetRecordedVersion(SqliteConnection connection, string moduleId)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT MAX(version) FROM schema_module_migrations WHERE module_id = $moduleId;";
        command.Parameters.AddWithValue("$moduleId", moduleId);
        object? scalar = command.ExecuteScalar();
        return scalar is null or DBNull ? null : Convert.ToInt32(scalar, CultureInfo.InvariantCulture);
    }

    private static void ExecuteBootstrap(SqliteConnection connection, ISchemaModule module)
    {
        string nowUtc = CanonicalTimestamp.NowUtcIso();
        using SqliteTransaction transaction = connection.BeginTransaction();
        using (SqliteCommand ddl = connection.CreateCommand())
        {
            ddl.Transaction = transaction;
            ddl.CommandText = module.BootstrapSql!;
            ddl.ExecuteNonQuery();
        }

        foreach (SchemaMigration migration in module.Migrations.OrderBy(m => m.Version))
        {
            RecordVersion(connection, transaction, module.ModuleId, migration, nowUtc);
        }

        if (module.Migrations.Count == 0 && module.CurrentVersion > 0)
        {
            var marker = new SchemaMigration(
                module.CurrentVersion,
                "bootstrap",
                module.BootstrapSql!,
                EmbeddedSqlLoader.ComputeChecksum(module.BootstrapSql!));
            RecordVersion(connection, transaction, module.ModuleId, marker, nowUtc);
        }

        transaction.Commit();
    }

    private static void BackfillLegacyLedger(SqliteConnection connection, ISchemaModule module, int legacyVersion)
    {
        string nowUtc = CanonicalTimestamp.NowUtcIso();
        using SqliteTransaction transaction = connection.BeginTransaction();
        foreach (SchemaMigration migration in module.Migrations.Where(m => m.Version <= legacyVersion).OrderBy(m => m.Version))
        {
            RecordVersion(connection, transaction, module.ModuleId, migration, nowUtc);
        }

        transaction.Commit();
    }

    private static void ExecuteStep(SqliteConnection connection, string moduleId, SchemaMigration step)
    {
        string nowUtc = CanonicalTimestamp.NowUtcIso();
        using SqliteTransaction transaction = connection.BeginTransaction();
        using (SqliteCommand ddl = connection.CreateCommand())
        {
            ddl.Transaction = transaction;
            ddl.CommandText = step.Sql;
            ddl.ExecuteNonQuery();
        }

        RecordVersion(connection, transaction, moduleId, step, nowUtc);
        transaction.Commit();
    }

    private static void RecordVersion(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string moduleId,
        SchemaMigration step,
        string appliedAtUtc)
    {
        using SqliteCommand record = connection.CreateCommand();
        record.Transaction = transaction;
        record.CommandText = """
            INSERT OR IGNORE INTO schema_module_migrations (module_id, version, name, checksum, applied_at_utc)
            VALUES ($moduleId, $version, $name, $checksum, $appliedAtUtc);
            """;
        record.Parameters.AddWithValue("$moduleId", moduleId);
        record.Parameters.AddWithValue("$version", step.Version);
        record.Parameters.AddWithValue("$name", step.Name);
        record.Parameters.AddWithValue("$checksum", step.Checksum);
        record.Parameters.AddWithValue("$appliedAtUtc", appliedAtUtc);
        record.ExecuteNonQuery();
    }
}
