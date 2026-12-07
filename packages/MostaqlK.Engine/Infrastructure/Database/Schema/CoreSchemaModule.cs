using Microsoft.Data.Sqlite;

namespace MostaqlK.Infrastructure.Database.Schema;

/// <summary>
/// Defines the shared base schema (<c>ModuleId = "core"</c>, schema version 10) loaded directly
/// from embedded <c>Migrations/*.sql</c> scripts.
/// </summary>
public sealed class CoreSchemaModule : ISchemaModule
{
    public const int SchemaVersion = 10;

    private static readonly Lazy<string> BootstrapSqlLazy = new(() =>
        EmbeddedSqlLoader.LoadText(typeof(CoreSchemaModule).Assembly, "Infrastructure.Database.Migrations.0000_bootstrap_v10.sql"));

    private static readonly Lazy<IReadOnlyList<SchemaMigration>> MigrationsLazy = new(() =>
    [
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, 1, "initial_schema", "Infrastructure.Database.Migrations.0001_initial_schema.sql"),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, 2, "add_source_identity", "Infrastructure.Database.Migrations.0002_add_source_identity.sql"),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, 3, "add_source_unique_keys", "Infrastructure.Database.Migrations.0003_add_source_unique_keys.sql"),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, 4, "add_executor", "Infrastructure.Database.Migrations.0004_add_executor.sql"),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, 5, "add_client_meta", "Infrastructure.Database.Migrations.0005_add_client_meta.sql"),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, 6, "add_backlog_outcome", "Infrastructure.Database.Migrations.0006_add_backlog_outcome.sql"),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, 7, "owners_composite_key", "Infrastructure.Database.Migrations.0007_owners_composite_key.sql"),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, 8, "add_competitor_analysis", "Infrastructure.Database.Migrations.0008_add_competitor_analysis.sql"),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, 9, "add_project_type", "Infrastructure.Database.Migrations.0009_add_project_type.sql"),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, 10, "add_enrichment_error", "Infrastructure.Database.Migrations.0010_add_enrichment_error.sql"),
    ]);

    public string ModuleId => CoreSchemaCatalog.CoreModuleId;

    public int CurrentVersion => SchemaVersion;

    public IReadOnlyList<string> DependsOn { get; } = [];

    public string BootstrapSql => BootstrapSqlLazy.Value;

    public IReadOnlyList<SchemaMigration> Migrations => MigrationsLazy.Value;

    public bool IsAuthoritativeExternalVersion => true;

    public int? DetectLegacyVersion(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        long raw = (long)command.ExecuteScalar()!;
        return checked((int)raw);
    }

    public void OnAfterApply(SqliteConnection connection, int previousVersion, int appliedVersion)
    {
        SetUserVersion(connection, appliedVersion);
        BackfillMissingFtsRows(connection);
        EnsureSecretsTable(connection);
    }

    private static void SetUserVersion(SqliteConnection connection, int version)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"PRAGMA user_version = {version};";
        command.ExecuteNonQuery();
    }

    private static void BackfillMissingFtsRows(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO projects_fts (project_id, title, description, skills)
            SELECT p.project_id, p.title, COALESCE(p.description, ''),
                   COALESCE((SELECT group_concat(name, ' ') FROM project_skills s WHERE s.project_id = p.project_id), '')
            FROM projects p
            WHERE p.project_id NOT IN (SELECT project_id FROM projects_fts);
            """;
        command.ExecuteNonQuery();
    }

    private static void EnsureSecretsTable(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS app_secrets (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }
}
