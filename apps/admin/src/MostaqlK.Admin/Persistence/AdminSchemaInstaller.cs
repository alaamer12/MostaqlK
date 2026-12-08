using Microsoft.Data.Sqlite;
using MostaqlK.Infrastructure.Database;

namespace MostaqlK.Admin.Persistence;

public static class AdminSchemaInstaller
{
    public const int Version = 6;

    public static Task InstallAsync(
        SqliteConnectionFactory factory,
        CancellationToken cancellationToken = default) =>
        AdminDatabaseMigrator.InstallAsync(factory, cancellationToken);

    internal const string Migration0001Sql = """
        CREATE TABLE IF NOT EXISTS project_bids (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            bidder_key TEXT NOT NULL,
            bid_amount_text TEXT,
            bid_days INTEGER,
            observed_at TEXT NOT NULL,
            payload_json TEXT,
            UNIQUE(source_id, site_project_id, bidder_key, observed_at)
        );

        CREATE TABLE IF NOT EXISTS telemetry_events (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            source_id TEXT NOT NULL,
            event_type TEXT NOT NULL,
            occurred_at TEXT NOT NULL,
            severity TEXT NOT NULL,
            payload_json TEXT
        );
        CREATE INDEX IF NOT EXISTS ix_telemetry_events_time ON telemetry_events(occurred_at DESC);

        CREATE TABLE IF NOT EXISTS projection_watermarks (
            projection_name TEXT PRIMARY KEY,
            source_id TEXT NOT NULL,
            watermark_utc TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS archive_manifest (
            id TEXT PRIMARY KEY,
            partition_name TEXT NOT NULL,
            file_path TEXT NOT NULL,
            row_count INTEGER NOT NULL,
            byte_count INTEGER NOT NULL,
            checksum TEXT NOT NULL,
            created_at TEXT NOT NULL,
            UNIQUE(partition_name, file_path)
        );

        CREATE TABLE IF NOT EXISTS audit_log (
            id TEXT PRIMARY KEY,
            occurred_at TEXT NOT NULL,
            administrator_id TEXT NOT NULL,
            action TEXT NOT NULL,
            target TEXT NOT NULL,
            correlation_id TEXT NOT NULL,
            payload_json TEXT
        );
        CREATE INDEX IF NOT EXISTS ix_audit_log_time ON audit_log(occurred_at DESC);

        CREATE TABLE IF NOT EXISTS ingestion_outbox (
            id TEXT PRIMARY KEY,
            source_id TEXT NOT NULL,
            event_type TEXT NOT NULL,
            aggregate_key TEXT NOT NULL,
            payload_json TEXT NOT NULL,
            created_at TEXT NOT NULL,
            processed_at TEXT,
            attempts INTEGER NOT NULL DEFAULT 0,
            last_error_code TEXT
        );
        CREATE INDEX IF NOT EXISTS ix_ingestion_outbox_pending ON ingestion_outbox(processed_at, created_at);
        """;
}
