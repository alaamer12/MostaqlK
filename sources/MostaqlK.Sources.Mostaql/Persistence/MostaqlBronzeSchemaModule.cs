using Microsoft.Data.Sqlite;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Mostaql.Persistence;

/// <summary>
/// Composable SQLite schema module for the Mostaql Bronze layer
/// (<c>ModuleId = "source.mostaql"</c>, version 1; ADR-0023). Owns the
/// source-owned 3NF tables the canonical Silver projection reads from:
/// <c>mostaql_jobs</c> (one row per site project carrying the canonical fields plus
/// discovered/enriched lifecycle and the payload hash), plus child tables for
/// skills, attachments, and the lossless attribute mirrors. Depends on
/// <c>core</c> for ordering only; no foreign keys into Silver tables so Bronze
/// stays rebuildable evidence.
/// </summary>
public sealed class MostaqlBronzeSchemaModule : ISchemaModule
{
    /// <summary>Module identity shared by migrators, DI, and tests.</summary>
    public static readonly SchemaModuleId MostaqlBronzeModuleId =
        SchemaModuleId.From(PlainString.From("source.mostaql"));

    private const string MigrationV1Sql = """
        CREATE TABLE IF NOT EXISTS mostaql_jobs (
            site_project_id      INTEGER PRIMARY KEY,
            title                TEXT NOT NULL,
            url                  TEXT NOT NULL,
            description          TEXT,
            project_type         TEXT,
            project_status       TEXT,
            budget               TEXT,
            delivery_days        INTEGER,
            renewal_period       TEXT,
            client_meta          TEXT,
            executor_name        TEXT,
            proposal_count       INTEGER,
            proposal_count_text  TEXT,
            publish_time_number  INTEGER,
            publish_time_text    TEXT,
            client_name          TEXT,
            enrichment_status    TEXT NOT NULL DEFAULT 'Pending'
                CHECK (enrichment_status IN ('Pending', 'Enriched', 'Failed')),
            discovered_at_utc    TEXT NOT NULL,
            enriched_at_utc      TEXT,
            payload_hash         TEXT
        );

        CREATE INDEX IF NOT EXISTS ix_mostaql_jobs_enriched
            ON mostaql_jobs(enriched_at_utc);

        -- Source-owned canonical URL shape guard (migrated from Core 0012; ADR-0023).
        CREATE TRIGGER IF NOT EXISTS trg_mostaql_jobs_url_shape_ins
        BEFORE INSERT ON mostaql_jobs
        WHEN NEW.url IS NOT NULL AND NEW.url LIKE 'https://mostaql.com/%'
        BEGIN
            SELECT CASE
                WHEN instr(NEW.url, '/project/') <> 20 THEN RAISE(ABORT, 'mostaql_jobs: url violates canonical /project/{id}-{slug} shape')
                WHEN instr(NEW.url, '-') <= 29 THEN RAISE(ABORT, 'mostaql_jobs: url violates canonical /project/{id}-{slug} shape')
                WHEN substr(NEW.url, 29, instr(NEW.url, '-') - 29) GLOB '*[^0-9]*'
                  OR length(substr(NEW.url, 29, instr(NEW.url, '-') - 29)) = 0
                    THEN RAISE(ABORT, 'mostaql_jobs: url violates canonical /project/{id}-{slug} shape')
                WHEN substr(NEW.url, instr(NEW.url, '-') + 1, 1) IN ('', '/', '?', '#')
                    THEN RAISE(ABORT, 'mostaql_jobs: url violates canonical /project/{id}-{slug} shape')
                ELSE 1
            END;
        END;

        CREATE TRIGGER IF NOT EXISTS trg_mostaql_jobs_url_shape_upd
        BEFORE UPDATE ON mostaql_jobs
        WHEN NEW.url IS NOT NULL AND OLD.url IS NOT NEW.url AND NEW.url LIKE 'https://mostaql.com/%'
        BEGIN
            SELECT CASE
                WHEN instr(NEW.url, '/project/') <> 20 THEN RAISE(ABORT, 'mostaql_jobs: url violates canonical /project/{id}-{slug} shape')
                WHEN instr(NEW.url, '-') <= 29 THEN RAISE(ABORT, 'mostaql_jobs: url violates canonical /project/{id}-{slug} shape')
                WHEN substr(NEW.url, 29, instr(NEW.url, '-') - 29) GLOB '*[^0-9]*'
                  OR length(substr(NEW.url, 29, instr(NEW.url, '-') - 29)) = 0
                    THEN RAISE(ABORT, 'mostaql_jobs: url violates canonical /project/{id}-{slug} shape')
                WHEN substr(NEW.url, instr(NEW.url, '-') + 1, 1) IN ('', '/', '?', '#')
                    THEN RAISE(ABORT, 'mostaql_jobs: url violates canonical /project/{id}-{slug} shape')
                ELSE 1
            END;
        END;

        CREATE TABLE IF NOT EXISTS mostaql_project_skills (
            site_project_id INTEGER NOT NULL,
            ordinal         INTEGER NOT NULL CHECK (ordinal >= 0),
            name            TEXT NOT NULL,
            url             TEXT,
            PRIMARY KEY (site_project_id, ordinal),
            FOREIGN KEY (site_project_id) REFERENCES mostaql_jobs(site_project_id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS mostaql_project_attachments (
            site_project_id INTEGER NOT NULL,
            ordinal         INTEGER NOT NULL CHECK (ordinal >= 0),
            file_name       TEXT NOT NULL,
            url             TEXT,
            raw_url         TEXT,
            requires_auth   INTEGER NOT NULL DEFAULT 0 CHECK (requires_auth IN (0, 1)),
            size_text       TEXT,
            PRIMARY KEY (site_project_id, ordinal),
            FOREIGN KEY (site_project_id) REFERENCES mostaql_jobs(site_project_id) ON DELETE CASCADE
        );

        -- Source-declared attribute facts (display + drift evidence). Bronze
        -- keeps its own copy so re-projection never depends on Silver state;
        -- the shared 0015 tables remain the Silver-side overflow for fields no
        -- Bronze column models.
        CREATE TABLE IF NOT EXISTS mostaql_project_attributes (
            site_project_id  INTEGER NOT NULL,
            attribute_key    TEXT NOT NULL,
            section          TEXT NOT NULL,
            ordinal          INTEGER NOT NULL DEFAULT 0 CHECK (ordinal >= 0),
            raw_value        TEXT,
            normalized_value TEXT,
            value_kind       TEXT NOT NULL,
            unit             TEXT,
            PRIMARY KEY (site_project_id, attribute_key, ordinal),
            FOREIGN KEY (site_project_id) REFERENCES mostaql_jobs(site_project_id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS mostaql_owner_attributes (
            owner_key        TEXT NOT NULL,
            attribute_key    TEXT NOT NULL,
            section          TEXT NOT NULL,
            ordinal          INTEGER NOT NULL DEFAULT 0 CHECK (ordinal >= 0),
            raw_value        TEXT,
            normalized_value TEXT,
            value_kind       TEXT NOT NULL,
            unit             TEXT,
            PRIMARY KEY (owner_key, attribute_key, ordinal)
        );
        """;

    private static readonly Lazy<IReadOnlyList<SchemaMigration>> MigrationsLazy = new(() =>
    [
        new SchemaMigration(
            PositiveInt.From(PlainInt.From(1)),
            NonEmptyString.From(PlainString.From("mostaql_bronze_v1_init")),
            NonEmptyString.From(PlainString.From(MigrationV1Sql)),
            EmbeddedSqlLoader.ComputeChecksum(PlainString.From(MigrationV1Sql))),
    ]);

    /// <inheritdoc />
    public SchemaModuleId ModuleId => MostaqlBronzeModuleId;

    /// <inheritdoc />
    public PositiveInt CurrentVersion => PositiveInt.From(PlainInt.From(1));

    /// <inheritdoc />
    public IReadOnlyList<SchemaModuleId> DependsOn { get; } = [CoreSchemaCatalog.CoreModuleId];

    /// <inheritdoc />
    public IReadOnlyList<SchemaMigration> Migrations => MigrationsLazy.Value;

    /// <inheritdoc />
    public NonNegativeInt? DetectLegacyVersion(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'mostaql_jobs';";
        return command.ExecuteScalar() is not null ? NonNegativeInt.From(PlainInt.From(1)) : null;
    }
}
