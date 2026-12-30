using Microsoft.Data.Sqlite;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Upwork.Persistence;

/// <summary>
/// Composable SQLite schema module for the Upwork Bronze layer
/// (<c>ModuleId = "source.upwork"</c>, version 1; ADR-0023). Owns the
/// source-native 3NF tables the canonical Silver projection reads from:
/// <c>upwork_jobs</c> (one row per site job carrying every native Nuxt-payload
/// fact — engagement type, budget bounds, buyer key, activity counters), plus
/// child tables for skills and the lossless attribute mirrors. Depends on
/// <c>core</c> for ordering only; no foreign keys into Silver tables so Bronze
/// stays rebuildable evidence.
/// </summary>
public sealed class UpworkBronzeSchemaModule : ISchemaModule
{
    /// <summary>Module identity shared by migrators, DI, and tests.</summary>
    public static readonly SchemaModuleId UpworkBronzeModuleId =
        SchemaModuleId.From(PlainString.From("source.upwork"));

    private const string MigrationV1Sql = """
        -- Bronze job row: canonical fields + every native payload fact the
        -- Nuxt jobDetails payload exposes. Numeric budget facts stay REAL so
        -- hourly_range/exact bounds survive re-projection; currency_code keeps
        -- the raw upstream ISO code.
        CREATE TABLE IF NOT EXISTS upwork_jobs (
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
            -- Native engagement/budget payload facts
            engagement_type_code TEXT,
            contractor_tier      INTEGER,
            positions_to_hire    INTEGER,
            is_contract_to_hire  INTEGER CHECK (is_contract_to_hire IS NULL OR is_contract_to_hire IN (0, 1)),
            was_renewed          INTEGER CHECK (was_renewed IS NULL OR was_renewed IN (0, 1)),
            hiring_now           INTEGER CHECK (hiring_now IS NULL OR hiring_now IN (0, 1)),
            hide_budget          INTEGER CHECK (hide_budget IS NULL OR hide_budget IN (0, 1)),
            duration_label       TEXT,
            workload             TEXT,
            category_name        TEXT,
            category_slug        TEXT,
            category_group       TEXT,
            budget_amount        REAL,
            currency_code        TEXT,
            hourly_budget_min    REAL,
            hourly_budget_max    REAL,
            hourly_budget_type   TEXT,
            weekly_retainer_budget REAL,
            engagement_weeks     REAL,
            engagement_label     TEXT,
            deadline             TEXT,
            start_date           TEXT,
            delivery_date        TEXT,
            posted_on            TEXT,
            publish_time         TEXT,
            duration_id          TEXT,
            job_access           TEXT,
            last_buyer_activity  TEXT,
            total_applicants     INTEGER,
            total_hired          INTEGER,
            total_invited_to_interview INTEGER,
            unanswered_invites   INTEGER,
            invitations_sent     INTEGER,
            buyer_key            TEXT,
            enrichment_status    TEXT NOT NULL DEFAULT 'Pending'
                CHECK (enrichment_status IN ('Pending', 'Enriched', 'Failed')),
            discovered_at_utc    TEXT NOT NULL,
            enriched_at_utc      TEXT,
            payload_hash         TEXT
        );

        CREATE INDEX IF NOT EXISTS ix_upwork_jobs_enriched
            ON upwork_jobs(enriched_at_utc);

        CREATE TABLE IF NOT EXISTS upwork_job_skills (
            site_project_id INTEGER NOT NULL,
            ordinal         INTEGER NOT NULL CHECK (ordinal >= 0),
            name            TEXT NOT NULL,
            url             TEXT,
            PRIMARY KEY (site_project_id, ordinal),
            FOREIGN KEY (site_project_id) REFERENCES upwork_jobs(site_project_id) ON DELETE CASCADE
        );

        -- Source-declared attribute facts (display + drift evidence). Bronze
        -- keeps its own copy so re-projection never depends on Silver state;
        -- the shared 0015 tables remain the Silver-side overflow for fields no
        -- Bronze column models (segmentation, qualifications, meta tags).
        CREATE TABLE IF NOT EXISTS upwork_project_attributes (
            site_project_id  INTEGER NOT NULL,
            attribute_key    TEXT NOT NULL,
            section          TEXT NOT NULL,
            ordinal          INTEGER NOT NULL DEFAULT 0 CHECK (ordinal >= 0),
            raw_value        TEXT,
            normalized_value TEXT,
            value_kind       TEXT NOT NULL,
            unit             TEXT,
            PRIMARY KEY (site_project_id, attribute_key, ordinal),
            FOREIGN KEY (site_project_id) REFERENCES upwork_jobs(site_project_id) ON DELETE CASCADE
        );

        -- Buyer attribute facts captured at detail time, keyed by the buyer
        -- fingerprint (owner_key) so re-projection never depends on Silver.
        CREATE TABLE IF NOT EXISTS upwork_owner_attributes (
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
            NonEmptyString.From(PlainString.From("upwork_bronze_v1_init")),
            NonEmptyString.From(PlainString.From(MigrationV1Sql)),
            EmbeddedSqlLoader.ComputeChecksum(PlainString.From(MigrationV1Sql))),
    ]);

    /// <inheritdoc />
    public SchemaModuleId ModuleId => UpworkBronzeModuleId;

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
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'upwork_jobs';";
        return command.ExecuteScalar() is not null ? NonNegativeInt.From(PlainInt.From(1)) : null;
    }
}
