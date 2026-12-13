using System.Globalization;
using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Persistence;

/// <summary>
/// Composable SQLite schema module for Admin ingestion, snapshots, operational tables,
/// and bid observation history (<c>ModuleId = "admin.ingestion"</c>, version 6).
/// </summary>
public sealed class AdminIngestionSchemaModule : ISchemaModule
{
    public static readonly SchemaModuleId IngestionModuleId = SchemaModuleId.From(PlainString.From("admin.ingestion"));

    private static readonly Lazy<IReadOnlyList<SchemaMigration>> MigrationsLazy = new(() =>
    [
        CreateMigration(1, "admin_ingestion_init", "SELECT 1;"),
        CreateMigration(2, "admin_ingestion_core_tables", IngestionSchema.SchemaSql),
        CreateMigration(3, "admin_operational_tables", AdminSchemaInstaller.Migration0001Sql),
        CreateMigration(4, "snapshot_facts_columns", IngestionSchema.SnapshotFactsMigrationSql),
        CreateMigration(5, "bid_observations_and_snapshot_v5_columns", IngestionSchema.V5MigrationSql),
        CreateMigration(6, "canonical_shapes_and_field_drift_events", IngestionSchema.V6MigrationSql),
        CreateMigration(7, "work_item_priority", IngestionSchema.V7MigrationSql),
    ]);

    public SchemaModuleId ModuleId => IngestionModuleId;

    public PositiveInt CurrentVersion => PositiveInt.From(PlainInt.From(AdminSchemaInstaller.Version));

    public IReadOnlyList<SchemaModuleId> DependsOn { get; } = [CoreSchemaCatalog.CoreModuleId];

    public PlainString? BootstrapSql => PlainString.From(IngestionSchema.BootstrapSchemaSql);

    public IReadOnlyList<SchemaMigration> Migrations => MigrationsLazy.Value;

    public NonNegativeInt? DetectLegacyVersion(SqliteConnection connection)
    {
        if (!TableExists(connection, "admin_schema_migrations"))
        {
            return null;
        }

        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT MAX(version) FROM admin_schema_migrations;";
        object? scalar = command.ExecuteScalar();
        return scalar is null or DBNull
            ? null
            : NonNegativeInt.From(PlainInt.From(Convert.ToInt32(scalar, CultureInfo.InvariantCulture)));
    }

    public void OnAfterApply(SqliteConnection connection, NonNegativeInt previousVersion, NonNegativeInt appliedVersion)
    {
        MigrateLegacyProjectBidsIfPresent(connection);
        SyncLegacyMigrationsTable(connection, appliedVersion.Value);
    }

    private static SchemaMigration CreateMigration(int version, string name, string sql) =>
        new(
            PositiveInt.From(PlainInt.From(version)),
            NonEmptyString.From(PlainString.From(name)),
            NonEmptyString.From(PlainString.From(sql)),
            EmbeddedSqlLoader.ComputeChecksum(PlainString.From(sql)));

    private static void MigrateLegacyProjectBidsIfPresent(SqliteConnection connection)
    {
        if (!TableExists(connection, "project_bids"))
        {
            return;
        }

        using SqliteTransaction transaction = connection.BeginTransaction();
        using (SqliteCommand command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT OR IGNORE INTO project_bid_observations
                    (source_id, site_project_id, performer_key, bid_amount, bid_amount_text, delivered_days, observed_at_utc, payload_json)
                SELECT source_id,
                       site_project_id,
                       bidder_key,
                       CASE
                           WHEN trim(bid_amount_text) GLOB '[0-9]*' THEN CAST(trim(bid_amount_text) AS REAL)
                           ELSE NULL
                       END,
                       bid_amount_text,
                       bid_days,
                       observed_at,
                       payload_json
                FROM project_bids;
                DROP TABLE project_bids;
                """;
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static void SyncLegacyMigrationsTable(SqliteConnection connection, int appliedVersion)
    {
        string nowUtc = CanonicalTimestamp.NowUtcIso();
        using SqliteTransaction transaction = connection.BeginTransaction();
        using (SqliteCommand createTable = connection.CreateCommand())
        {
            createTable.Transaction = transaction;
            createTable.CommandText = """
                CREATE TABLE IF NOT EXISTS admin_schema_migrations (
                    version INTEGER PRIMARY KEY,
                    applied_at_utc TEXT NOT NULL
                );
                """;
            createTable.ExecuteNonQuery();
        }

        for (int version = 1; version <= appliedVersion; version++)
        {
            using SqliteCommand insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT OR IGNORE INTO admin_schema_migrations (version, applied_at_utc)
                VALUES ($version, $appliedAt);
                """;
            insert.Parameters.AddWithValue("$version", version);
            insert.Parameters.AddWithValue("$appliedAt", nowUtc);
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static bool TableExists(SqliteConnection connection, string tableName)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", tableName);
        return command.ExecuteScalar() is not null;
    }
}
