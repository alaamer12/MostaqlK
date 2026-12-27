using Microsoft.Data.Sqlite;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database.Schema;

/// <summary>
/// Defines the shared base schema (<c>ModuleId = "core"</c>, schema version 16) loaded directly
/// from embedded <c>Migrations/*.sql</c> scripts.
/// </summary>
public sealed class CoreSchemaModule : ISchemaModule
{
    public const int SchemaVersion = 16;

    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));
    private static PositiveInt Ver(int version) => PositiveInt.From(PlainInt.From(version));

    private static readonly Lazy<NonEmptyString> BootstrapSqlLazy = new(() =>
        EmbeddedSqlLoader.LoadText(typeof(CoreSchemaModule).Assembly, Text("Infrastructure.Database.Migrations.0000_bootstrap_v10.sql")));

    private static readonly Lazy<IReadOnlyList<SchemaMigration>> MigrationsLazy = new(() =>
    [
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(1), Text("initial_schema"), Text("Infrastructure.Database.Migrations.0001_initial_schema.sql")),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(2), Text("add_source_identity"), Text("Infrastructure.Database.Migrations.0002_add_source_identity.sql")),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(3), Text("add_source_unique_keys"), Text("Infrastructure.Database.Migrations.0003_add_source_unique_keys.sql")),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(4), Text("add_executor"), Text("Infrastructure.Database.Migrations.0004_add_executor.sql")),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(5), Text("add_client_meta"), Text("Infrastructure.Database.Migrations.0005_add_client_meta.sql")),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(6), Text("add_backlog_outcome"), Text("Infrastructure.Database.Migrations.0006_add_backlog_outcome.sql")),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(7), Text("owners_composite_key"), Text("Infrastructure.Database.Migrations.0007_owners_composite_key.sql")),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(8), Text("add_competitor_analysis"), Text("Infrastructure.Database.Migrations.0008_add_competitor_analysis.sql")),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(9), Text("add_project_type"), Text("Infrastructure.Database.Migrations.0009_add_project_type.sql")),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(10), Text("add_enrichment_error"), Text("Infrastructure.Database.Migrations.0010_add_enrichment_error.sql")),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(11), Text("add_enriched_contract_triggers"), Text("Infrastructure.Database.Migrations.0011_add_enriched_contract_triggers.sql")),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(12), Text("add_project_url_shape_trigger"), Text("Infrastructure.Database.Migrations.0012_add_project_url_shape_trigger.sql")),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(13), Text("add_saved_projects_and_profile_identity"), Text("Infrastructure.Database.Migrations.0013_add_saved_projects_and_profile_identity.sql")),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(14), Text("core_3nf_normalization"), Text("Infrastructure.Database.Migrations.0014_core_3nf_normalization.sql")),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(15), Text("full_parse_3nf_attributes"), Text("Infrastructure.Database.Migrations.0015_full_parse_3nf_attributes.sql")),
        EmbeddedSqlLoader.LoadMigration(typeof(CoreSchemaModule).Assembly, Ver(16), Text("medallion_canonical_projection"), Text("Infrastructure.Database.Migrations.0016_medallion_canonical_projection.sql")),
    ]);

    public SchemaModuleId ModuleId => CoreSchemaCatalog.CoreModuleId;

    public PositiveInt CurrentVersion { get; } = PositiveInt.From(PlainInt.From(SchemaVersion));

    public IReadOnlyList<SchemaModuleId> DependsOn { get; } = [];

    public PlainString? BootstrapSql => BootstrapSqlLazy.Value;

    public IReadOnlyList<SchemaMigration> Migrations => MigrationsLazy.Value;

    public PlainBool IsAuthoritativeExternalVersion => PlainBool.True;

    public NonNegativeInt? DetectLegacyVersion(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        long raw = (long)command.ExecuteScalar()!;
        return NonNegativeInt.From(PlainInt.From(checked((int)raw)));
    }

    public void OnAfterApply(SqliteConnection connection, NonNegativeInt previousVersion, NonNegativeInt appliedVersion)
    {
        SetUserVersion(connection, appliedVersion);
        RebuildFtsIndex(connection);
        EnsureSecretsTable(connection);
    }

    private static void SetUserVersion(SqliteConnection connection, NonNegativeInt version)
    {
        using SqliteCommand command = connection.CreateCommand();
#pragma warning disable S2077 // PRAGMA does not accept bound parameters; version.Value is a validated non-negative int.
        command.CommandText = $"PRAGMA user_version = {version.Value};";
#pragma warning restore S2077
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Rebuilds <c>projects_fts</c> from the projects/skills tables on every schema pass. A full
    /// rebuild (not a missing-rows backfill) keeps the index honest when the normalization applied
    /// at write time changes — e.g. the fts_normalize diacritic strip — without needing a data
    /// migration. Runs once per factory's first connection, so the O(projects) cost lands on boot.
    /// </summary>
    private static void RebuildFtsIndex(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM projects_fts;
            INSERT INTO projects_fts (project_id, title, description, skills)
            SELECT p.project_id, fts_normalize(p.title), fts_normalize(COALESCE(p.description, '')),
                   fts_normalize(COALESCE((SELECT group_concat(name, ' ') FROM project_skills s WHERE s.project_id = p.project_id), ''))
            FROM projects p;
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
