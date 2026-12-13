using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Persistence;
using MostaqlK.Infrastructure.Database;

namespace MostaqlK.Admin.Ingestion;

internal static class IngestionSchema
{
    public static void Ensure(SqliteConnectionFactory connectionFactory) =>
#pragma warning disable VSTHRD002 // Schema install runs on the synchronous migration path before the host starts.
        AdminDatabaseMigrator.InstallAsync(connectionFactory).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002

    internal const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS admin_source_state (
            source_id TEXT PRIMARY KEY,
            next_discovery_at_utc TEXT NOT NULL,
            discovery_lease_until_utc TEXT,
            discovery_lease_token TEXT,
            last_discovery_at_utc TEXT,
            last_success_at_utc TEXT,
            last_error_code TEXT,
            auth_mode TEXT NOT NULL DEFAULT 'unconfigured',
            effective_rpm REAL NOT NULL DEFAULT 2,
            cold_frozen_until_utc TEXT
        );

        CREATE TABLE IF NOT EXISTS admin_project_state (
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            first_observed_at_utc TEXT NOT NULL,
            reopened_at_utc TEXT,
            current_status TEXT,
            current_proposal_count INTEGER NOT NULL DEFAULT 0,
            tracking_state TEXT NOT NULL DEFAULT 'Active',
            close_reason TEXT,
            lane INTEGER NOT NULL DEFAULT 1,
            scheduled_interval_min REAL NOT NULL DEFAULT 2,
            unchanged_streak INTEGER NOT NULL DEFAULT 0,
            reopened_count INTEGER NOT NULL DEFAULT 0,
            missing_count INTEGER NOT NULL DEFAULT 0,
            next_recheck_at_utc TEXT,
            last_observed_at_utc TEXT,
            last_error_code TEXT,
            PRIMARY KEY (source_id, site_project_id),
            FOREIGN KEY (source_id, site_project_id)
                REFERENCES projects(source_id, site_project_id)
        );

        CREATE INDEX IF NOT EXISTS idx_admin_project_due
            ON admin_project_state (source_id, tracking_state, lane, next_recheck_at_utc);

        CREATE TABLE IF NOT EXISTS project_snapshots (
            snapshot_id INTEGER PRIMARY KEY AUTOINCREMENT,
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            project_id INTEGER NOT NULL,
            observed_at_utc TEXT NOT NULL,
            status TEXT,
            proposal_count INTEGER NOT NULL DEFAULT 0,
            budget_raw TEXT,
            description_hash TEXT,
            content_hash TEXT NOT NULL,
            enrichment_status TEXT NOT NULL,
            auth_mode TEXT NOT NULL,
            fencing_token TEXT NOT NULL,
            UNIQUE (source_id, site_project_id, observed_at_utc, content_hash),
            FOREIGN KEY (project_id) REFERENCES projects(project_id)
        );

        CREATE INDEX IF NOT EXISTS idx_project_snapshots_project_time
            ON project_snapshots (source_id, site_project_id, observed_at_utc DESC);

        CREATE TABLE IF NOT EXISTS lifecycle_events (
            event_id INTEGER PRIMARY KEY AUTOINCREMENT,
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            project_id INTEGER NOT NULL,
            event_type TEXT NOT NULL,
            previous_status TEXT,
            new_status TEXT,
            previous_state TEXT,
            new_state TEXT,
            evidence_token TEXT NOT NULL,
            observed_at_utc TEXT NOT NULL,
            error_code TEXT,
            FOREIGN KEY (project_id) REFERENCES projects(project_id)
        );

        CREATE INDEX IF NOT EXISTS idx_lifecycle_events_project_time
            ON lifecycle_events (source_id, site_project_id, observed_at_utc DESC);

        CREATE TABLE IF NOT EXISTS admin_work_items (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            kind TEXT NOT NULL CHECK (kind IN ('enrichment', 'lifecycle')),
            status TEXT NOT NULL CHECK (
                status IN ('pending', 'retryable', 'processing', 'completed', 'failed')),
            lane INTEGER NOT NULL CHECK (lane BETWEEN 1 AND 3),
            due_at_utc TEXT NOT NULL,
            interval_minutes REAL NOT NULL DEFAULT 2,
            attempt_count INTEGER NOT NULL DEFAULT 0,
            lease_token TEXT,
            lease_until_utc TEXT,
            last_error_code TEXT,
            last_error_at_utc TEXT,
            created_at_utc TEXT NOT NULL,
            completed_at_utc TEXT,
            UNIQUE (source_id, site_project_id, kind),
            FOREIGN KEY (source_id, site_project_id)
                REFERENCES admin_project_state(source_id, site_project_id)
        );

        CREATE INDEX IF NOT EXISTS idx_admin_work_due
            ON admin_work_items (source_id, lane, status, due_at_utc);

        CREATE TABLE IF NOT EXISTS job_runs (
            logical_run_key TEXT PRIMARY KEY,
            kind TEXT NOT NULL,
            source_id TEXT,
            hangfire_job_id TEXT,
            fence_token TEXT,
            status TEXT NOT NULL,
            created_at_utc TEXT NOT NULL,
            started_at_utc TEXT,
            finished_at_utc TEXT,
            error_code TEXT,
            items_processed INTEGER NOT NULL DEFAULT 0
        );

        CREATE INDEX IF NOT EXISTS idx_job_runs_active
            ON job_runs (kind, source_id, status, created_at_utc DESC);
        """;

    internal const string SnapshotFactsMigrationSql = """
        ALTER TABLE project_snapshots ADD COLUMN title TEXT;
        ALTER TABLE project_snapshots ADD COLUMN url TEXT;
        ALTER TABLE project_snapshots ADD COLUMN client_name TEXT;
        ALTER TABLE project_snapshots ADD COLUMN publish_time_number INTEGER;
        ALTER TABLE project_snapshots ADD COLUMN publish_time_text TEXT;
        ALTER TABLE project_snapshots ADD COLUMN proposal_count_text TEXT;
        ALTER TABLE project_snapshots ADD COLUMN description TEXT;
        ALTER TABLE project_snapshots ADD COLUMN delivery_days INTEGER;
        ALTER TABLE project_snapshots ADD COLUMN owner_id INTEGER;
        ALTER TABLE project_snapshots ADD COLUMN enriched_at TEXT;
        ALTER TABLE project_snapshots ADD COLUMN skill_count INTEGER;
        ALTER TABLE project_snapshots ADD COLUMN asset_count INTEGER;
        ALTER TABLE project_snapshots ADD COLUMN skills_text TEXT;
        ALTER TABLE project_snapshots ADD COLUMN assets_text TEXT;
        """;

    internal const string V5MigrationSql = """
        CREATE TABLE IF NOT EXISTS project_bid_observations (
            observation_id INTEGER PRIMARY KEY AUTOINCREMENT,
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            performer_key TEXT NOT NULL,
            display_name TEXT,
            bid_amount REAL,
            bid_amount_text TEXT,
            delivered_days INTEGER,
            state TEXT,
            observed_at_utc TEXT NOT NULL,
            payload_json TEXT,
            UNIQUE(source_id, site_project_id, performer_key, observed_at_utc)
        );
        CREATE INDEX IF NOT EXISTS idx_project_bid_observations_project_time
            ON project_bid_observations (source_id, site_project_id, observed_at_utc DESC);

        ALTER TABLE project_snapshots ADD COLUMN client_meta TEXT;
        ALTER TABLE project_snapshots ADD COLUMN project_type TEXT;
        ALTER TABLE project_snapshots ADD COLUMN renewal_period TEXT;
        ALTER TABLE project_snapshots ADD COLUMN executor_name TEXT;
        ALTER TABLE project_snapshots ADD COLUMN enrichment_error TEXT;
        ALTER TABLE project_snapshots ADD COLUMN enrichment_error_at TEXT;
        """;

    internal const string V6MigrationSql = """
        ALTER TABLE project_snapshots ADD COLUMN budget_shape TEXT;
        ALTER TABLE project_snapshots ADD COLUMN budget_currency_iso TEXT;
        ALTER TABLE project_snapshots ADD COLUMN budget_billing_unit TEXT;
        ALTER TABLE project_snapshots ADD COLUMN budget_quality_status TEXT NOT NULL DEFAULT 'valid';
        ALTER TABLE project_snapshots ADD COLUMN drift_notes_json TEXT;

        CREATE TABLE IF NOT EXISTS field_drift_events (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            field_key TEXT NOT NULL,
            expected_shape TEXT NOT NULL,
            observed_shape TEXT NOT NULL,
            extraction_path TEXT NOT NULL,
            quality_status TEXT NOT NULL,
            failure_code TEXT,
            note TEXT,
            raw_snippet TEXT,
            observed_at_utc TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS idx_field_drift_events_source_time
            ON field_drift_events (source_id, field_key, observed_at_utc DESC);
        """;

    internal const string V7MigrationSql = """
        ALTER TABLE admin_work_items ADD COLUMN priority INTEGER NOT NULL DEFAULT 0;
        """;

    internal const string BootstrapSchemaSql = """
        CREATE TABLE IF NOT EXISTS admin_source_state (
            source_id TEXT PRIMARY KEY,
            next_discovery_at_utc TEXT NOT NULL,
            discovery_lease_until_utc TEXT,
            discovery_lease_token TEXT,
            last_discovery_at_utc TEXT,
            last_success_at_utc TEXT,
            last_error_code TEXT,
            auth_mode TEXT NOT NULL DEFAULT 'unconfigured',
            effective_rpm REAL NOT NULL DEFAULT 2,
            cold_frozen_until_utc TEXT
        );

        CREATE TABLE IF NOT EXISTS admin_project_state (
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            first_observed_at_utc TEXT NOT NULL,
            reopened_at_utc TEXT,
            current_status TEXT,
            current_proposal_count INTEGER NOT NULL DEFAULT 0,
            tracking_state TEXT NOT NULL DEFAULT 'Active',
            close_reason TEXT,
            lane INTEGER NOT NULL DEFAULT 1,
            scheduled_interval_min REAL NOT NULL DEFAULT 2,
            unchanged_streak INTEGER NOT NULL DEFAULT 0,
            reopened_count INTEGER NOT NULL DEFAULT 0,
            missing_count INTEGER NOT NULL DEFAULT 0,
            next_recheck_at_utc TEXT,
            last_observed_at_utc TEXT,
            last_error_code TEXT,
            PRIMARY KEY (source_id, site_project_id),
            FOREIGN KEY (source_id, site_project_id)
                REFERENCES projects(source_id, site_project_id)
        );

        CREATE INDEX IF NOT EXISTS idx_admin_project_due
            ON admin_project_state (source_id, tracking_state, lane, next_recheck_at_utc);

        CREATE TABLE IF NOT EXISTS project_snapshots (
            snapshot_id INTEGER PRIMARY KEY AUTOINCREMENT,
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            project_id INTEGER NOT NULL,
            observed_at_utc TEXT NOT NULL,
            status TEXT,
            proposal_count INTEGER NOT NULL DEFAULT 0,
            budget_raw TEXT,
            description_hash TEXT,
            content_hash TEXT NOT NULL,
            enrichment_status TEXT NOT NULL,
            auth_mode TEXT NOT NULL,
            fencing_token TEXT NOT NULL,
            title TEXT,
            url TEXT,
            client_name TEXT,
            publish_time_number INTEGER,
            publish_time_text TEXT,
            proposal_count_text TEXT,
            description TEXT,
            delivery_days INTEGER,
            owner_id INTEGER,
            enriched_at TEXT,
            skill_count INTEGER,
            asset_count INTEGER,
            skills_text TEXT,
            assets_text TEXT,
            client_meta TEXT,
            project_type TEXT,
            renewal_period TEXT,
            executor_name TEXT,
            enrichment_error TEXT,
            enrichment_error_at TEXT,
            budget_shape TEXT,
            budget_currency_iso TEXT,
            budget_billing_unit TEXT,
            budget_quality_status TEXT NOT NULL DEFAULT 'valid',
            drift_notes_json TEXT,
            UNIQUE (source_id, site_project_id, observed_at_utc, content_hash),
            FOREIGN KEY (project_id) REFERENCES projects(project_id)
        );

        CREATE INDEX IF NOT EXISTS idx_project_snapshots_project_time
            ON project_snapshots (source_id, site_project_id, observed_at_utc DESC);

        CREATE TABLE IF NOT EXISTS field_drift_events (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            field_key TEXT NOT NULL,
            expected_shape TEXT NOT NULL,
            observed_shape TEXT NOT NULL,
            extraction_path TEXT NOT NULL,
            quality_status TEXT NOT NULL,
            failure_code TEXT,
            note TEXT,
            raw_snippet TEXT,
            observed_at_utc TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS idx_field_drift_events_source_time
            ON field_drift_events (source_id, field_key, observed_at_utc DESC);

        CREATE TABLE IF NOT EXISTS lifecycle_events (
            event_id INTEGER PRIMARY KEY AUTOINCREMENT,
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            project_id INTEGER NOT NULL,
            event_type TEXT NOT NULL,
            previous_status TEXT,
            new_status TEXT,
            previous_state TEXT,
            new_state TEXT,
            evidence_token TEXT NOT NULL,
            observed_at_utc TEXT NOT NULL,
            error_code TEXT,
            FOREIGN KEY (project_id) REFERENCES projects(project_id)
        );

        CREATE INDEX IF NOT EXISTS idx_lifecycle_events_project_time
            ON lifecycle_events (source_id, site_project_id, observed_at_utc DESC);

        CREATE TABLE IF NOT EXISTS admin_work_items (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            kind TEXT NOT NULL CHECK (kind IN ('enrichment', 'lifecycle')),
            status TEXT NOT NULL CHECK (
                status IN ('pending', 'retryable', 'processing', 'completed', 'failed')),
            lane INTEGER NOT NULL CHECK (lane BETWEEN 1 AND 3),
            due_at_utc TEXT NOT NULL,
            interval_minutes REAL NOT NULL DEFAULT 2,
            attempt_count INTEGER NOT NULL DEFAULT 0,
            priority INTEGER NOT NULL DEFAULT 0,
            lease_token TEXT,
            lease_until_utc TEXT,
            last_error_code TEXT,
            last_error_at_utc TEXT,
            created_at_utc TEXT NOT NULL,
            completed_at_utc TEXT,
            UNIQUE (source_id, site_project_id, kind),
            FOREIGN KEY (source_id, site_project_id)
                REFERENCES admin_project_state(source_id, site_project_id)
        );

        CREATE INDEX IF NOT EXISTS idx_admin_work_due
            ON admin_work_items (source_id, lane, status, due_at_utc);

        CREATE TABLE IF NOT EXISTS job_runs (
            logical_run_key TEXT PRIMARY KEY,
            kind TEXT NOT NULL,
            source_id TEXT,
            hangfire_job_id TEXT,
            fence_token TEXT,
            status TEXT NOT NULL,
            created_at_utc TEXT NOT NULL,
            started_at_utc TEXT,
            finished_at_utc TEXT,
            error_code TEXT,
            items_processed INTEGER NOT NULL DEFAULT 0
        );

        CREATE INDEX IF NOT EXISTS idx_job_runs_active
            ON job_runs (kind, source_id, status, created_at_utc DESC);

        CREATE TABLE IF NOT EXISTS project_bid_observations (
            observation_id INTEGER PRIMARY KEY AUTOINCREMENT,
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            performer_key TEXT NOT NULL,
            display_name TEXT,
            bid_amount REAL,
            bid_amount_text TEXT,
            delivered_days INTEGER,
            state TEXT,
            observed_at_utc TEXT NOT NULL,
            payload_json TEXT,
            UNIQUE(source_id, site_project_id, performer_key, observed_at_utc)
        );
        CREATE INDEX IF NOT EXISTS idx_project_bid_observations_project_time
            ON project_bid_observations (source_id, site_project_id, observed_at_utc DESC);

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
