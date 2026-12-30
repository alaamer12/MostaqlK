using Microsoft.Data.Sqlite;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Elharefa.Persistence;

/// <summary>
/// Composable SQLite schema module for the Elharefa Bronze layer
/// (<c>ModuleId = "source.elharefa"</c>, version 1; ADR-0023). Owns the
/// source-native 3NF tables the canonical Silver projection reads from:
/// <c>elharefa_projects</c> (one row per site project carrying every native
/// field the API exposes — including the raw enum codes and the honest
/// <c>budget_state</c> tri-state), plus child tables for skills, attachments,
/// and owner attribute facts. Depends on <c>core</c> for ordering only; no
/// foreign keys into Silver tables so Bronze stays rebuildable evidence.
/// </summary>
public sealed class ElharefaBronzeSchemaModule : ISchemaModule
{
    /// <summary>Module identity shared by migrators, DI, and tests.</summary>
    public static readonly SchemaModuleId ElharefaBronzeModuleId =
        SchemaModuleId.From(PlainString.From("source.elharefa"));

    private const string MigrationV1Sql = """
        -- Bronze project row: canonical fields + every native API fact. The
        -- budget_state CHECK makes the API's 0/0 sentinel a first-class
        -- 'unset' fact; currency_code keeps the raw upstream code intact.
        CREATE TABLE IF NOT EXISTS elharefa_projects (
            site_project_id      INTEGER PRIMARY KEY,
            perma_link           TEXT,
            title                TEXT NOT NULL,
            url                  TEXT NOT NULL,
            description          TEXT,
            budget_state         TEXT NOT NULL DEFAULT 'unknown'
                CHECK (budget_state IN ('exact', 'range', 'unset', 'unknown')),
            budget_from          REAL,
            budget_to            REAL,
            currency_code        INTEGER,
            job_type_code        INTEGER,
            category_code        INTEGER,
            experience_code      INTEGER,
            commitment_code      INTEGER,
            duration_code        INTEGER,
            status_code          INTEGER,
            total_proposals      INTEGER,
            deadline_at_utc      TEXT,
            created_at_utc       TEXT,
            last_modified_at_utc TEXT,
            owner_key            TEXT,
            owner_name           TEXT,
            owner_country        TEXT,
            owner_total_rating   REAL,
            owner_total_reviews  INTEGER,
            owner_completed_projects INTEGER,
            delivery_days        INTEGER,
            project_type         TEXT,
            renewal_period       TEXT,
            project_status       TEXT,
            client_meta          TEXT,
            executor_name        TEXT,
            proposal_count       INTEGER,
            proposal_count_text  TEXT,
            publish_time_number  INTEGER,
            publish_time_text    TEXT,
            client_name          TEXT,
            budget               TEXT,
            enrichment_status    TEXT NOT NULL DEFAULT 'Pending'
                CHECK (enrichment_status IN ('Pending', 'Enriched', 'Failed')),
            discovered_at_utc    TEXT NOT NULL,
            enriched_at_utc      TEXT,
            payload_hash         TEXT
        );

        CREATE INDEX IF NOT EXISTS ix_elharefa_projects_enriched
            ON elharefa_projects(enriched_at_utc);

        -- Verified upstream enum code lookup tables (source-owned; ADR-0023).
        CREATE TABLE IF NOT EXISTS elharefa_currency_codes (
            code INTEGER PRIMARY KEY,
            iso  TEXT NOT NULL
        );
        INSERT OR IGNORE INTO elharefa_currency_codes (code, iso) VALUES
            (1, 'EGP'), (2, 'USD'), (3, 'SAR'), (4, 'AED');

        CREATE TABLE IF NOT EXISTS elharefa_job_type_codes (
            code  INTEGER PRIMARY KEY,
            label TEXT NOT NULL
        );
        INSERT OR IGNORE INTO elharefa_job_type_codes (code, label) VALUES
            (1, 'Not Sure'), (2, 'One-Time Project'), (3, 'Monthly Engagement');

        CREATE TABLE IF NOT EXISTS elharefa_duration_codes (
            code  INTEGER PRIMARY KEY,
            label TEXT NOT NULL
        );
        INSERT OR IGNORE INTO elharefa_duration_codes (code, label) VALUES
            (1, 'Immediately'), (2, 'Less than 1 month'), (3, '1 - 3 months'),
            (4, '3 - 6 months'), (5, 'More than 6 months');

        CREATE TABLE IF NOT EXISTS elharefa_project_skills (
            site_project_id INTEGER NOT NULL,
            ordinal         INTEGER NOT NULL CHECK (ordinal >= 0),
            name            TEXT NOT NULL,
            url             TEXT,
            PRIMARY KEY (site_project_id, ordinal),
            FOREIGN KEY (site_project_id) REFERENCES elharefa_projects(site_project_id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS elharefa_project_attachments (
            site_project_id INTEGER NOT NULL,
            ordinal         INTEGER NOT NULL CHECK (ordinal >= 0),
            file_name       TEXT NOT NULL,
            url             TEXT,
            raw_url         TEXT,
            requires_auth   INTEGER NOT NULL DEFAULT 0 CHECK (requires_auth IN (0, 1)),
            size_text       TEXT,
            PRIMARY KEY (site_project_id, ordinal),
            FOREIGN KEY (site_project_id) REFERENCES elharefa_projects(site_project_id) ON DELETE CASCADE
        );

        -- Source-declared attribute facts (display + drift evidence). Bronze
        -- keeps its own copy so re-projection never depends on Silver state;
        -- the shared 0015 tables remain the Silver-side overflow for fields no
        -- Bronze column models.
        CREATE TABLE IF NOT EXISTS elharefa_project_attributes (
            site_project_id  INTEGER NOT NULL,
            attribute_key    TEXT NOT NULL,
            section          TEXT NOT NULL,
            ordinal          INTEGER NOT NULL DEFAULT 0 CHECK (ordinal >= 0),
            raw_value        TEXT,
            normalized_value TEXT,
            value_kind       TEXT NOT NULL,
            unit             TEXT,
            PRIMARY KEY (site_project_id, attribute_key, ordinal),
            FOREIGN KEY (site_project_id) REFERENCES elharefa_projects(site_project_id) ON DELETE CASCADE
        );

        -- Owner attribute facts captured at detail time (the shared
        -- owner_attributes table is Silver-side; Bronze keeps its own copy so
        -- re-projection never depends on Silver state).
        CREATE TABLE IF NOT EXISTS elharefa_owner_attributes (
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
            NonEmptyString.From(PlainString.From("elharefa_bronze_v1_init")),
            NonEmptyString.From(PlainString.From(MigrationV1Sql)),
            EmbeddedSqlLoader.ComputeChecksum(PlainString.From(MigrationV1Sql))),
    ]);

    /// <inheritdoc />
    public SchemaModuleId ModuleId => ElharefaBronzeModuleId;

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
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'elharefa_projects';";
        return command.ExecuteScalar() is not null ? NonNegativeInt.From(PlainInt.From(1)) : null;
    }
}
