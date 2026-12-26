using Microsoft.Data.Sqlite;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Infrastructure.Persistence;

/// <summary>
/// ISchemaModule for the bot's own store (<c>telegram.sv1.db</c>, ModuleId
/// <c>telegram.bot</c>, v2): subscribers + prefs + pending input, saved-search links,
/// cached project facts, the strictly-3NF
/// delivery ledger, and feed cursors. Dumb-store laws: INTEGER 0/1 CHECKs, TEXT UTC ISO-8601,
/// zero datetime('now'), FK cascades, WAL via DbWriteContext write policies.
/// </summary>
public sealed class TelegramBotSchemaModule : ISchemaModule
{
    public static readonly SchemaModuleId BotModuleId =
        SchemaModuleId.From(PlainString.From("telegram.bot"));

    private const string MigrationV1Sql = """
        CREATE TABLE IF NOT EXISTS telegram_subscribers (
            chat_id         INTEGER PRIMARY KEY CHECK (chat_id <> 0),
            display_name    TEXT NOT NULL,
            language_tag    TEXT NOT NULL DEFAULT 'ar',
            state           TEXT NOT NULL CHECK (state IN ('onboarding', 'active', 'paused', 'blocked')),
            onboarding_step TEXT NOT NULL CHECK (onboarding_step IN ('sources', 'categories', 'confirm', 'complete')),
            row_version     INTEGER NOT NULL DEFAULT 1,
            created_at_utc  TEXT NOT NULL,
            updated_at_utc  TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS telegram_subscriber_sources (
            chat_id   INTEGER NOT NULL,
            source_id TEXT NOT NULL,
            PRIMARY KEY (chat_id, source_id),
            FOREIGN KEY (chat_id) REFERENCES telegram_subscribers(chat_id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS telegram_subscriber_categories (
            chat_id       INTEGER NOT NULL,
            category_slug TEXT NOT NULL,
            PRIMARY KEY (chat_id, category_slug),
            FOREIGN KEY (chat_id) REFERENCES telegram_subscribers(chat_id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS telegram_cached_projects (
            source_id        TEXT NOT NULL,
            site_project_id  TEXT NOT NULL,
            title            TEXT NOT NULL,
            description      TEXT NULL,
            category_slug    TEXT NULL,
            budget_text      TEXT NULL,
            budget_min       TEXT NULL,
            budget_max       TEXT NULL,
            currency_iso     TEXT NULL,
            proposal_count   INTEGER NULL,
            duration_text    TEXT NULL,
            owner_rating     TEXT NULL,
            url              TEXT NOT NULL,
            published_at_utc TEXT NULL,
            cached_at_utc    TEXT NOT NULL,
            PRIMARY KEY (source_id, site_project_id)
        );

        CREATE TABLE IF NOT EXISTS telegram_cached_project_skills (
            source_id       TEXT NOT NULL,
            site_project_id TEXT NOT NULL,
            skill_name      TEXT NOT NULL,
            PRIMARY KEY (source_id, site_project_id, skill_name),
            FOREIGN KEY (source_id, site_project_id)
                REFERENCES telegram_cached_projects(source_id, site_project_id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS telegram_delivery_ledger (
            chat_id             INTEGER NOT NULL,
            source_id           TEXT NOT NULL,
            site_project_id     TEXT NOT NULL,
            status              TEXT NOT NULL CHECK (status IN ('pending', 'sent', 'failed_retryable', 'failed_permanent')),
            telegram_message_id INTEGER NULL,
            attempt_count       INTEGER NOT NULL DEFAULT 0,
            next_retry_at_utc   TEXT NULL,
            last_error_code     TEXT NULL,
            created_at_utc      TEXT NOT NULL,
            sent_at_utc         TEXT NULL,
            PRIMARY KEY (chat_id, source_id, site_project_id),
            FOREIGN KEY (chat_id) REFERENCES telegram_subscribers(chat_id) ON DELETE CASCADE,
            FOREIGN KEY (source_id, site_project_id)
                REFERENCES telegram_cached_projects(source_id, site_project_id) ON DELETE CASCADE
        );

        CREATE INDEX IF NOT EXISTS idx_delivery_ledger_due
            ON telegram_delivery_ledger (status, next_retry_at_utc, created_at_utc);

        CREATE TABLE IF NOT EXISTS telegram_feed_cursors (
            feed_name          TEXT PRIMARY KEY,
            opaque_page_token  TEXT NOT NULL,
            last_synced_at_utc TEXT NOT NULL
        );
        """;

    private const string MigrationV2Sql = """
        -- Single-shot pending input (saved-search capture): NULL or 'query'. No CHECK —
        -- SubscriberStateCodec is the single origin that validates stored values.
        ALTER TABLE telegram_subscribers ADD COLUMN pending_input TEXT NULL;

        -- Subscriber↔saved-search links. query_id is the admin api_saved_queries wire id;
        -- query_text is the canonical form shown back to the user for recognition.
        CREATE TABLE IF NOT EXISTS telegram_subscriber_queries (
            chat_id       INTEGER NOT NULL,
            query_id      TEXT NOT NULL,
            source_id     TEXT NOT NULL,
            query_text    TEXT NOT NULL,
            created_at_utc TEXT NOT NULL,
            PRIMARY KEY (chat_id, query_id),
            FOREIGN KEY (chat_id) REFERENCES telegram_subscribers(chat_id) ON DELETE CASCADE
        );

        CREATE INDEX IF NOT EXISTS idx_subscriber_queries_query
            ON telegram_subscriber_queries (query_id, chat_id);
        """;

    private const string MigrationV3Sql = """
        -- Per-source canonical URL grammar (regex source) captured at ingest, so reads
        -- re-validate stored URLs against the SAME pattern the source declared — sources
        -- whose canonical shape is not /project/{id}-{slug} (e.g. /jobs/{slug}_~{id})
        -- would otherwise fail the default-pattern check and be silently dropped.
        -- NULL = the default pattern, matching every pre-v3 row.
        ALTER TABLE telegram_cached_projects ADD COLUMN url_pattern TEXT NULL;
        """;

    private static readonly Lazy<IReadOnlyList<SchemaMigration>> MigrationsLazy = new(() =>
    [
        new SchemaMigration(
            PositiveInt.From(PlainInt.From(1)),
            NonEmptyString.From(PlainString.From("telegram_bot_v1_init")),
            NonEmptyString.From(PlainString.From(MigrationV1Sql)),
            EmbeddedSqlLoader.ComputeChecksum(PlainString.From(MigrationV1Sql))),
        new SchemaMigration(
            PositiveInt.From(PlainInt.From(2)),
            NonEmptyString.From(PlainString.From("telegram_bot_saved_queries")),
            NonEmptyString.From(PlainString.From(MigrationV2Sql)),
            EmbeddedSqlLoader.ComputeChecksum(PlainString.From(MigrationV2Sql))),
        new SchemaMigration(
            PositiveInt.From(PlainInt.From(3)),
            NonEmptyString.From(PlainString.From("telegram_bot_url_pattern")),
            NonEmptyString.From(PlainString.From(MigrationV3Sql)),
            EmbeddedSqlLoader.ComputeChecksum(PlainString.From(MigrationV3Sql))),
    ]);

    public SchemaModuleId ModuleId => BotModuleId;

    public PositiveInt CurrentVersion => PositiveInt.From(PlainInt.From(3));

    public IReadOnlyList<SchemaModuleId> DependsOn { get; } = [];

    public IReadOnlyList<SchemaMigration> Migrations => MigrationsLazy.Value;

    public NonNegativeInt? DetectLegacyVersion(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'telegram_subscribers';";
        return command.ExecuteScalar() is not null ? NonNegativeInt.From(PlainInt.From(1)) : null;
    }
}
