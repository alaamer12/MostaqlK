using Microsoft.Data.Sqlite;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Persistence;

/// <summary>
/// Composable SQLite schema module for the consumer-agnostic Platform API v1
/// (<c>ModuleId = "admin.platform_api"</c>, version 1): the immutable enriched-project feed,
/// the multi-consumer key registry, and the idempotency-key store. Depends on
/// <c>core</c> (projects table) and <c>admin.ingestion</c> (enrichment lifecycle).
/// </summary>
public sealed class AdminPlatformApiSchemaModule : ISchemaModule
{
    public static readonly SchemaModuleId PlatformApiModuleId =
        SchemaModuleId.From(PlainString.From("admin.platform_api"));

    private const string MigrationV1Sql = """
        -- 3NF immutable, strictly monotonic keyset feed for enriched projects.
        -- Decouples API pagination from mutable projects.enriched_at; leaves Core untouched.
        CREATE TABLE IF NOT EXISTS api_enriched_feed (
            seq                   INTEGER PRIMARY KEY AUTOINCREMENT,
            project_id            INTEGER NOT NULL UNIQUE,
            first_enriched_at_utc TEXT NOT NULL,
            budget_min            TEXT NULL,
            budget_max            TEXT NULL,
            FOREIGN KEY (project_id) REFERENCES projects(project_id)
        );

        -- 3NF multi-consumer registry (Telegram #1, Discord, Webhooks, Mobile/Web, AI Agents).
        CREATE TABLE IF NOT EXISTS api_consumers (
            consumer_id        TEXT PRIMARY KEY,
            name               TEXT NOT NULL,
            key_hash           TEXT NOT NULL,
            secondary_key_hash TEXT NULL,
            rate_limit_rpm     INTEGER NOT NULL CHECK (rate_limit_rpm > 0),
            status             TEXT NOT NULL CHECK (status IN ('active', 'revoked')),
            created_at_utc     TEXT NOT NULL,
            revoked_at_utc     TEXT NULL
        );

        -- Eliminates 1NF scopes_json array-column violation.
        CREATE TABLE IF NOT EXISTS api_consumer_scopes (
            consumer_id TEXT NOT NULL,
            scope       TEXT NOT NULL,
            PRIMARY KEY (consumer_id, scope),
            FOREIGN KEY (consumer_id) REFERENCES api_consumers(consumer_id) ON DELETE CASCADE
        );

        -- ACID Idempotency-Key deduplication store for mutating Platform API endpoints.
        CREATE TABLE IF NOT EXISTS api_idempotency_keys (
            caller_id             TEXT NOT NULL,
            endpoint              TEXT NOT NULL,
            idempotency_key       TEXT NOT NULL,
            request_sha256        TEXT NOT NULL,
            status                TEXT NOT NULL CHECK (status IN ('in_progress', 'completed')),
            status_code           INTEGER NULL,
            response_headers_json TEXT NULL,
            response_body_json    TEXT NULL,
            created_at_utc        TEXT NOT NULL,
            expires_at_utc        TEXT NOT NULL,
            PRIMARY KEY (caller_id, endpoint, idempotency_key)
        );

        CREATE INDEX IF NOT EXISTS ix_api_idempotency_expires
            ON api_idempotency_keys (expires_at_utc);

        -- One-time ordered backfill of already-enriched projects into the feed.
        -- budget_min/max stay NULL for backfilled rows: they are derived at enrichment commit
        -- from CanonicalMoney and cannot be reconstructed reliably from budget_raw text.
        INSERT OR IGNORE INTO api_enriched_feed (project_id, first_enriched_at_utc)
        SELECT project_id, COALESCE(enriched_at, discovered_at)
        FROM projects
        WHERE enrichment_status = 'Enriched';
        """;

    private const string MigrationV2Sql = """
        -- Saved-search queries: consumer-pasted listing filters validated once, then polled
        -- on cadence by the query-discovery scheduler (P2). query_hash is SHA-256 over
        -- "source_id + canonical query" so cosmetic variants dedup to one row.
        CREATE TABLE IF NOT EXISTS api_saved_queries (
            query_id              TEXT PRIMARY KEY,
            source_id             TEXT NOT NULL,
            query_text            TEXT NOT NULL,
            query_hash            TEXT NOT NULL,
            status                TEXT NOT NULL CHECK (status IN ('active', 'disabled')),
            project_count         INTEGER NOT NULL DEFAULT 0 CHECK (project_count >= 0),
            subscriber_count      INTEGER NOT NULL DEFAULT 0 CHECK (subscriber_count >= 0),
            last_validated_at_utc TEXT NULL,
            last_polled_at_utc    TEXT NULL,
            consecutive_failures  INTEGER NOT NULL DEFAULT 0 CHECK (consecutive_failures >= 0),
            created_at_utc        TEXT NOT NULL,
            updated_at_utc        TEXT NOT NULL
        );

        CREATE UNIQUE INDEX IF NOT EXISTS ux_api_saved_queries_source_hash
            ON api_saved_queries (source_id, query_hash);
        CREATE INDEX IF NOT EXISTS ix_api_saved_queries_due
            ON api_saved_queries (status, subscriber_count, last_polled_at_utc);
        """;

    private const string MigrationV3Sql = """
        -- Query→project attribution: which saved-search listings surfaced which project.
        -- Written by the query poller for EVERY surfaced project (not only new ones) so the
        -- per-query feed can join hits → projects → api_enriched_feed; last_seen refreshes
        -- each poll, first_seen is immutable. site_project_id mirrors projects.site_project_id
        -- (INTEGER, ux_projects_source_site).
        CREATE TABLE IF NOT EXISTS api_project_query_hits (
            query_id        TEXT    NOT NULL,
            source_id       TEXT    NOT NULL,
            site_project_id INTEGER NOT NULL,
            first_seen_at_utc TEXT  NOT NULL,
            last_seen_at_utc  TEXT  NOT NULL,
            PRIMARY KEY (query_id, source_id, site_project_id),
            FOREIGN KEY (query_id) REFERENCES api_saved_queries(query_id) ON DELETE CASCADE
        );

        CREATE INDEX IF NOT EXISTS ix_api_project_query_hits_feed
            ON api_project_query_hits (query_id, source_id, site_project_id);
        """;

    private const string MigrationV4Sql = """
        -- Unique device push token binding (device_token -> owner_id) for CloudPush (ADR-0024 §4.3).
        -- token_sha256 is the lookup key so raw tokens are never indexed in plaintext.
        CREATE TABLE IF NOT EXISTS api_device_push_tokens (
            token_sha256   TEXT PRIMARY KEY,
            owner_id       TEXT NOT NULL,
            platform       TEXT NOT NULL CHECK (platform IN ('android', 'ios')),
            token_value    TEXT NOT NULL,
            status         TEXT NOT NULL CHECK (status IN ('active', 'pruned_stale')),
            updated_at_utc TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS ix_api_device_push_tokens_owner
            ON api_device_push_tokens (owner_id, platform);
        """;

    private static readonly Lazy<IReadOnlyList<SchemaMigration>> MigrationsLazy = new(() =>
    [
        new SchemaMigration(
            PositiveInt.From(PlainInt.From(1)),
            NonEmptyString.From(PlainString.From("platform_api_v1_init")),
            NonEmptyString.From(PlainString.From(MigrationV1Sql)),
            EmbeddedSqlLoader.ComputeChecksum(PlainString.From(MigrationV1Sql))),
        new SchemaMigration(
            PositiveInt.From(PlainInt.From(2)),
            NonEmptyString.From(PlainString.From("platform_api_saved_queries")),
            NonEmptyString.From(PlainString.From(MigrationV2Sql)),
            EmbeddedSqlLoader.ComputeChecksum(PlainString.From(MigrationV2Sql))),
        new SchemaMigration(
            PositiveInt.From(PlainInt.From(3)),
            NonEmptyString.From(PlainString.From("platform_api_query_hits")),
            NonEmptyString.From(PlainString.From(MigrationV3Sql)),
            EmbeddedSqlLoader.ComputeChecksum(PlainString.From(MigrationV3Sql))),
        new SchemaMigration(
            PositiveInt.From(PlainInt.From(4)),
            NonEmptyString.From(PlainString.From("platform_api_device_push_tokens")),
            NonEmptyString.From(PlainString.From(MigrationV4Sql)),
            EmbeddedSqlLoader.ComputeChecksum(PlainString.From(MigrationV4Sql))),
    ]);

    public SchemaModuleId ModuleId => PlatformApiModuleId;

    public PositiveInt CurrentVersion => PositiveInt.From(PlainInt.From(4));

    public IReadOnlyList<SchemaModuleId> DependsOn { get; } =
    [
        CoreSchemaCatalog.CoreModuleId,
        AdminIngestionSchemaModule.IngestionModuleId,
    ];

    public IReadOnlyList<SchemaMigration> Migrations => MigrationsLazy.Value;

    public NonNegativeInt? DetectLegacyVersion(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'api_enriched_feed';";
        return command.ExecuteScalar() is not null ? NonNegativeInt.From(PlainInt.From(1)) : null;
    }
}
