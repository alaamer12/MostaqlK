using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Persistence;
using MostaqlK.Infrastructure.Database;

namespace MostaqlK.Admin.Ingestion;

internal static class IngestionSchema
{
    public static void Ensure(SqliteConnectionFactory connectionFactory) =>
        AdminDatabaseMigrator.InstallAsync(connectionFactory).GetAwaiter().GetResult();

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

        CREATE TRIGGER IF NOT EXISTS trg_project_snapshots_capture_facts
        AFTER INSERT ON project_snapshots
        BEGIN
            UPDATE project_snapshots
            SET title = COALESCE(NEW.title, (SELECT title FROM projects WHERE project_id = NEW.project_id)),
                url = COALESCE(NEW.url, (SELECT url FROM projects WHERE project_id = NEW.project_id)),
                client_name = COALESCE(NEW.client_name, (SELECT client_name FROM projects WHERE project_id = NEW.project_id)),
                publish_time_number = COALESCE(NEW.publish_time_number, (SELECT publish_time_number FROM projects WHERE project_id = NEW.project_id)),
                publish_time_text = COALESCE(NEW.publish_time_text, (SELECT publish_time_text FROM projects WHERE project_id = NEW.project_id)),
                proposal_count_text = COALESCE(NEW.proposal_count_text, (SELECT proposal_count_text FROM projects WHERE project_id = NEW.project_id)),
                description = COALESCE(NEW.description, (SELECT description FROM projects WHERE project_id = NEW.project_id)),
                delivery_days = COALESCE(NEW.delivery_days, (SELECT delivery_days FROM projects WHERE project_id = NEW.project_id)),
                owner_id = COALESCE(NEW.owner_id, (SELECT owner_id FROM projects WHERE project_id = NEW.project_id)),
                enriched_at = COALESCE(NEW.enriched_at, (SELECT enriched_at FROM projects WHERE project_id = NEW.project_id)),
                skill_count = COALESCE(NEW.skill_count, (SELECT COUNT(*) FROM project_skills WHERE project_id = NEW.project_id)),
                asset_count = COALESCE(NEW.asset_count, (SELECT COUNT(*) FROM assets WHERE project_id = NEW.project_id)),
                skills_text = COALESCE(NEW.skills_text, COALESCE((SELECT group_concat(name, '|') FROM (
                    SELECT name FROM project_skills WHERE project_id = NEW.project_id ORDER BY name
                )), '')),
                assets_text = COALESCE(NEW.assets_text, COALESCE((SELECT group_concat(extension || ':' || COALESCE(CAST(size_bytes AS TEXT), '') || ':' || requires_auth, '|') FROM (
                    SELECT extension, size_bytes, requires_auth FROM assets WHERE project_id = NEW.project_id
                    ORDER BY extension, size_bytes, requires_auth
                )), ''))
            WHERE snapshot_id = NEW.snapshot_id;
        END;
        """;
}
