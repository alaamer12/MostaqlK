using Microsoft.Data.Sqlite;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Analytics;

internal static class AnalyticsPersistenceSchema
{
    public static async Task EnsureAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        await EnsureOutboxAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        await EnsureWatermarksAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        await EnsureArchiveManifestColumnsAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, """
            CREATE TABLE IF NOT EXISTS analytics_outbox_backfill (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                completed_at_utc TEXT NOT NULL
            );
            """, cancellationToken).ConfigureAwait(false);

        var backfilled = await ExecuteScalarAsync(connection, transaction,
            "SELECT 1 FROM analytics_outbox_backfill WHERE id = 1;", cancellationToken).ConfigureAwait(false) is not null;
        if (!backfilled)
        {
            await BackfillSnapshotFactsOnceAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        }

        await CreateTriggersAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        if (!backfilled)
        {
            await BackfillOutboxOnceAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task EnsureOutboxAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        var columns = await GetColumnsAsync(connection, transaction, "ingestion_outbox", cancellationToken).ConfigureAwait(false);
        if (columns.Count == 0)
        {
            await CreateOutboxAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (columns.Contains("sequence"))
        {
            return;
        }

        await ExecuteAsync(connection, transaction, "ALTER TABLE ingestion_outbox RENAME TO ingestion_outbox_legacy;", cancellationToken).ConfigureAwait(false);
        await CreateOutboxAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, """
            INSERT INTO ingestion_outbox
                (event_id, source_id, event_type, aggregate_key, payload_json, created_at,
                 processed_at, attempts, last_error_code)
            SELECT id, source_id, event_type, COALESCE(aggregate_key, ''), COALESCE(payload_json, '{}'),
                   created_at, processed_at, COALESCE(attempts, 0), last_error_code
            FROM ingestion_outbox_legacy;
            DROP TABLE ingestion_outbox_legacy;
            """, cancellationToken).ConfigureAwait(false);
    }

    private static async Task CreateOutboxAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        await ExecuteAsync(connection, transaction, """
            CREATE TABLE ingestion_outbox (
                sequence INTEGER PRIMARY KEY AUTOINCREMENT,
                event_id TEXT NOT NULL UNIQUE,
                source_id TEXT NOT NULL,
                event_type TEXT NOT NULL,
                aggregate_key TEXT NOT NULL,
                payload_json TEXT NOT NULL,
                created_at TEXT NOT NULL,
                processed_at TEXT,
                attempts INTEGER NOT NULL DEFAULT 0,
                last_error_code TEXT
            );
            CREATE INDEX ix_ingestion_outbox_pending_v2 ON ingestion_outbox(processed_at, sequence);
            CREATE INDEX ix_ingestion_outbox_source_sequence_v2 ON ingestion_outbox(source_id, sequence);
            """, cancellationToken).ConfigureAwait(false);
    }

    private static async Task EnsureWatermarksAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        var columns = await GetColumnsAsync(connection, transaction, "projection_watermarks", cancellationToken).ConfigureAwait(false);
        if (columns.Count == 0)
        {
            await CreateWatermarksAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (columns.Contains("last_sequence"))
        {
            return;
        }

        await ExecuteAsync(connection, transaction, "ALTER TABLE projection_watermarks RENAME TO projection_watermarks_legacy;", cancellationToken).ConfigureAwait(false);
        await CreateWatermarksAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, """
            INSERT INTO projection_watermarks
                (source_id, last_sequence, source_sequence, source_watermark_utc, updated_at_utc)
            SELECT source_id, 0, 0, watermark_utc, updated_at
            FROM projection_watermarks_legacy;
            DROP TABLE projection_watermarks_legacy;
            """, cancellationToken).ConfigureAwait(false);
    }

    private static async Task CreateWatermarksAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        await ExecuteAsync(connection, transaction, """
            CREATE TABLE projection_watermarks (
                source_id TEXT PRIMARY KEY,
                last_sequence INTEGER NOT NULL DEFAULT 0,
                source_sequence INTEGER NOT NULL DEFAULT 0,
                source_watermark_utc TEXT,
                updated_at_utc TEXT NOT NULL
            );
            """, cancellationToken).ConfigureAwait(false);
    }

    private static async Task EnsureArchiveManifestColumnsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        var columns = await GetColumnsAsync(connection, transaction, "archive_manifest", cancellationToken).ConfigureAwait(false);
        if (columns.Count == 0)
        {
            await ExecuteAsync(connection, transaction, """
                CREATE TABLE archive_manifest (
                    id TEXT PRIMARY KEY,
                    partition_name TEXT NOT NULL,
                    file_path TEXT NOT NULL,
                    row_count INTEGER NOT NULL,
                    byte_count INTEGER NOT NULL,
                    checksum TEXT NOT NULL,
                    created_at TEXT NOT NULL,
                    schema_version INTEGER NOT NULL DEFAULT 2,
                    from_utc TEXT,
                    to_utc TEXT,
                    source_count INTEGER NOT NULL DEFAULT 0,
                    project_count INTEGER NOT NULL DEFAULT 0,
                    high_water_snapshot_id INTEGER NOT NULL DEFAULT 0,
                    authoritative INTEGER NOT NULL DEFAULT 0,
                    verified_at_utc TEXT,
                    UNIQUE(partition_name, file_path)
                );
                """, cancellationToken).ConfigureAwait(false);
            return;
        }

        await AddColumnIfMissingAsync(connection, transaction, columns, "archive_manifest",
            "schema_version", "INTEGER NOT NULL DEFAULT 2", cancellationToken).ConfigureAwait(false);
        await AddColumnIfMissingAsync(connection, transaction, columns, "archive_manifest",
            "from_utc", "TEXT", cancellationToken).ConfigureAwait(false);
        await AddColumnIfMissingAsync(connection, transaction, columns, "archive_manifest",
            "to_utc", "TEXT", cancellationToken).ConfigureAwait(false);
        await AddColumnIfMissingAsync(connection, transaction, columns, "archive_manifest",
            "source_count", "INTEGER NOT NULL DEFAULT 0", cancellationToken).ConfigureAwait(false);
        await AddColumnIfMissingAsync(connection, transaction, columns, "archive_manifest",
            "project_count", "INTEGER NOT NULL DEFAULT 0", cancellationToken).ConfigureAwait(false);
        await AddColumnIfMissingAsync(connection, transaction, columns, "archive_manifest",
            "high_water_snapshot_id", "INTEGER NOT NULL DEFAULT 0", cancellationToken).ConfigureAwait(false);
        await AddColumnIfMissingAsync(connection, transaction, columns, "archive_manifest",
            "authoritative", "INTEGER NOT NULL DEFAULT 0", cancellationToken).ConfigureAwait(false);
        await AddColumnIfMissingAsync(connection, transaction, columns, "archive_manifest",
            "verified_at_utc", "TEXT", cancellationToken).ConfigureAwait(false);
    }

    private static async Task AddColumnIfMissingAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IReadOnlySet<string> columns,
        string tableName,
        string columnName,
        string definition,
        CancellationToken cancellationToken)
    {
        if (!columns.Contains(columnName))
        {
            await ExecuteAsync(connection, transaction,
                $"ALTER TABLE {tableName} ADD COLUMN {columnName} {definition};", cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task BackfillSnapshotFactsOnceAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        await ExecuteAsync(connection, transaction, $"""
            UPDATE project_snapshots
            SET title = COALESCE(title, (SELECT title FROM projects WHERE project_id = project_snapshots.project_id)),
                url = COALESCE(url, (SELECT url FROM projects WHERE project_id = project_snapshots.project_id)),
                client_name = COALESCE(client_name, (SELECT client_name FROM projects WHERE project_id = project_snapshots.project_id)),
                client_meta = COALESCE(client_meta, (SELECT client_meta FROM projects WHERE project_id = project_snapshots.project_id)),
                publish_time_number = COALESCE(publish_time_number, (SELECT publish_time_number FROM projects WHERE project_id = project_snapshots.project_id)),
                publish_time_text = COALESCE(publish_time_text, (SELECT publish_time_text FROM projects WHERE project_id = project_snapshots.project_id)),
                proposal_count_text = COALESCE(proposal_count_text, (SELECT proposal_count_text FROM projects WHERE project_id = project_snapshots.project_id)),
                description = COALESCE(description, (SELECT description FROM projects WHERE project_id = project_snapshots.project_id)),
                project_type = COALESCE(project_type, (SELECT project_type FROM projects WHERE project_id = project_snapshots.project_id)),
                renewal_period = COALESCE(renewal_period, (SELECT renewal_period FROM projects WHERE project_id = project_snapshots.project_id)),
                delivery_days = COALESCE(delivery_days, (SELECT delivery_days FROM projects WHERE project_id = project_snapshots.project_id)),
                executor_name = COALESCE(executor_name, (SELECT executor_name FROM projects WHERE project_id = project_snapshots.project_id)),
                owner_id = COALESCE(owner_id, (SELECT owner_id FROM projects WHERE project_id = project_snapshots.project_id)),
                enrichment_error = COALESCE(enrichment_error, (SELECT enrichment_error FROM projects WHERE project_id = project_snapshots.project_id)),
                enrichment_error_at = COALESCE(enrichment_error_at, (SELECT enrichment_error_at FROM projects WHERE project_id = project_snapshots.project_id)),
                enriched_at = COALESCE(enriched_at, (SELECT enriched_at FROM projects WHERE project_id = project_snapshots.project_id)),
                skill_count = COALESCE(skill_count, (SELECT COUNT(*) FROM project_skills WHERE project_id = project_snapshots.project_id)),
                asset_count = COALESCE(asset_count, (SELECT COUNT(*) FROM assets WHERE project_id = project_snapshots.project_id)),
                skills_text = COALESCE(skills_text, {CoreSchemaCatalog.SkillsAggregateSql(NonEmptyString.From(PlainString.From("project_snapshots.project_id"))).Value}),
                assets_text = COALESCE(assets_text, {CoreSchemaCatalog.AssetsAggregateSql(NonEmptyString.From(PlainString.From("project_snapshots.project_id"))).Value})
            WHERE title IS NULL OR url IS NULL OR client_name IS NULL OR client_meta IS NULL
               OR publish_time_number IS NULL OR publish_time_text IS NULL OR proposal_count_text IS NULL
               OR description IS NULL OR project_type IS NULL OR renewal_period IS NULL
               OR delivery_days IS NULL OR executor_name IS NULL OR owner_id IS NULL
               OR enrichment_error IS NULL OR enrichment_error_at IS NULL OR enriched_at IS NULL
               OR skill_count IS NULL OR asset_count IS NULL OR skills_text IS NULL OR assets_text IS NULL;
            """, cancellationToken).ConfigureAwait(false);
    }

    private static async Task CreateTriggersAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        await ExecuteAsync(connection, transaction, $"""
            DROP TRIGGER IF EXISTS trg_project_snapshots_capture_facts;
            CREATE TRIGGER trg_project_snapshots_capture_facts
            AFTER INSERT ON project_snapshots
            BEGIN
                UPDATE project_snapshots
                SET title = COALESCE(NEW.title, (SELECT title FROM projects WHERE project_id = NEW.project_id)),
                    url = COALESCE(NEW.url, (SELECT url FROM projects WHERE project_id = NEW.project_id)),
                    client_name = COALESCE(NEW.client_name, (SELECT client_name FROM projects WHERE project_id = NEW.project_id)),
                    client_meta = COALESCE(NEW.client_meta, (SELECT client_meta FROM projects WHERE project_id = NEW.project_id)),
                    publish_time_number = COALESCE(NEW.publish_time_number, (SELECT publish_time_number FROM projects WHERE project_id = NEW.project_id)),
                    publish_time_text = COALESCE(NEW.publish_time_text, (SELECT publish_time_text FROM projects WHERE project_id = NEW.project_id)),
                    proposal_count_text = COALESCE(NEW.proposal_count_text, (SELECT proposal_count_text FROM projects WHERE project_id = NEW.project_id)),
                    description = COALESCE(NEW.description, (SELECT description FROM projects WHERE project_id = NEW.project_id)),
                    project_type = COALESCE(NEW.project_type, (SELECT project_type FROM projects WHERE project_id = NEW.project_id)),
                    renewal_period = COALESCE(NEW.renewal_period, (SELECT renewal_period FROM projects WHERE project_id = NEW.project_id)),
                    delivery_days = COALESCE(NEW.delivery_days, (SELECT delivery_days FROM projects WHERE project_id = NEW.project_id)),
                    executor_name = COALESCE(NEW.executor_name, (SELECT executor_name FROM projects WHERE project_id = NEW.project_id)),
                    owner_id = COALESCE(NEW.owner_id, (SELECT owner_id FROM projects WHERE project_id = NEW.project_id)),
                    enrichment_error = COALESCE(NEW.enrichment_error, (SELECT enrichment_error FROM projects WHERE project_id = NEW.project_id)),
                    enrichment_error_at = COALESCE(NEW.enrichment_error_at, (SELECT enrichment_error_at FROM projects WHERE project_id = NEW.project_id)),
                    enriched_at = COALESCE(NEW.enriched_at, (SELECT enriched_at FROM projects WHERE project_id = NEW.project_id)),
                    skill_count = COALESCE(NEW.skill_count, (SELECT COUNT(*) FROM project_skills WHERE project_id = NEW.project_id)),
                    asset_count = COALESCE(NEW.asset_count, (SELECT COUNT(*) FROM assets WHERE project_id = NEW.project_id)),
                    skills_text = COALESCE(NEW.skills_text, {CoreSchemaCatalog.SkillsAggregateSql(NonEmptyString.From(PlainString.From("NEW.project_id"))).Value}),
                    assets_text = COALESCE(NEW.assets_text, {CoreSchemaCatalog.AssetsAggregateSql(NonEmptyString.From(PlainString.From("NEW.project_id"))).Value})
                WHERE snapshot_id = NEW.snapshot_id;
            END;

            CREATE INDEX IF NOT EXISTS idx_project_snapshots_observed
                ON project_snapshots(observed_at_utc, snapshot_id);

            CREATE TRIGGER IF NOT EXISTS trg_ingestion_outbox_watermark
            AFTER INSERT ON ingestion_outbox
            BEGIN
                INSERT INTO projection_watermarks
                    (source_id, last_sequence, source_sequence, source_watermark_utc, updated_at_utc)
                VALUES (NEW.source_id, 0, NEW.sequence, NEW.created_at, NEW.created_at)
                ON CONFLICT(source_id) DO UPDATE SET
                    source_sequence = MAX(projection_watermarks.source_sequence, excluded.source_sequence),
                    source_watermark_utc = excluded.source_watermark_utc,
                    updated_at_utc = excluded.updated_at_utc;
            END;

            CREATE TRIGGER IF NOT EXISTS trg_projects_outbox_insert
            AFTER INSERT ON projects
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('project:' || lower(hex(randomblob(16))), NEW.source_id, 'project_upsert',
                     NEW.source_id || ':' || CAST(NEW.site_project_id AS TEXT),
                     json_object('project_id', NEW.project_id), strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            DROP TRIGGER IF EXISTS trg_projects_outbox_update;
            CREATE TRIGGER trg_projects_outbox_update
            AFTER UPDATE ON projects
            WHEN NEW.title IS NOT OLD.title OR NEW.url IS NOT OLD.url OR NEW.client_name IS NOT OLD.client_name
              OR NEW.client_meta IS NOT OLD.client_meta
              OR NEW.publish_time_number IS NOT OLD.publish_time_number OR NEW.publish_time_text IS NOT OLD.publish_time_text
              OR NEW.proposal_count IS NOT OLD.proposal_count OR NEW.proposal_count_text IS NOT OLD.proposal_count_text
              OR NEW.description IS NOT OLD.description OR NEW.budget IS NOT OLD.budget
              OR NEW.project_type IS NOT OLD.project_type OR NEW.renewal_period IS NOT OLD.renewal_period
              OR NEW.delivery_days IS NOT OLD.delivery_days OR NEW.project_status IS NOT OLD.project_status
              OR NEW.executor_name IS NOT OLD.executor_name
              OR NEW.enrichment_status IS NOT OLD.enrichment_status
              OR NEW.enrichment_error IS NOT OLD.enrichment_error
              OR NEW.enrichment_error_at IS NOT OLD.enrichment_error_at
              OR NEW.owner_id IS NOT OLD.owner_id
              OR NEW.budget_shape IS NOT OLD.budget_shape
              OR NEW.budget_min IS NOT OLD.budget_min OR NEW.budget_max IS NOT OLD.budget_max
              OR NEW.budget_currency IS NOT OLD.budget_currency
              OR NEW.duration_shape IS NOT OLD.duration_shape
              OR NEW.client_identity_state IS NOT OLD.client_identity_state
              OR NEW.bronze_synced_at_utc IS NOT OLD.bronze_synced_at_utc
              OR NEW.discovered_at IS NOT OLD.discovered_at
              OR NEW.enriched_at IS NOT OLD.enriched_at
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('project:' || lower(hex(randomblob(16))), NEW.source_id, 'project_upsert',
                     NEW.source_id || ':' || CAST(NEW.site_project_id AS TEXT),
                     json_object('project_id', NEW.project_id), strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            CREATE TRIGGER IF NOT EXISTS trg_projects_outbox_delete
            AFTER DELETE ON projects
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('project-delete:' || lower(hex(randomblob(16))), OLD.source_id, 'project_deleted',
                     OLD.source_id || ':' || CAST(OLD.site_project_id AS TEXT),
                     json_object('project_id', OLD.project_id), strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            CREATE TRIGGER IF NOT EXISTS trg_snapshots_outbox_insert
            AFTER INSERT ON project_snapshots
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('snapshot:' || CAST(NEW.snapshot_id AS TEXT), NEW.source_id, 'snapshot_committed',
                     'snapshot:' || CAST(NEW.snapshot_id AS TEXT),
                     json_object('snapshot_id', NEW.snapshot_id), strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            CREATE TRIGGER IF NOT EXISTS trg_project_skills_outbox_insert
            AFTER INSERT ON project_skills
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('skills:' || lower(hex(randomblob(16))),
                     (SELECT source_id FROM projects WHERE project_id = NEW.project_id),
                     'project_relations',
                     (SELECT source_id || ':' || CAST(site_project_id AS TEXT) FROM projects WHERE project_id = NEW.project_id),
                     json_object('project_id', NEW.project_id), strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            CREATE TRIGGER IF NOT EXISTS trg_project_skills_outbox_delete
            AFTER DELETE ON project_skills
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('skills:' || lower(hex(randomblob(16))),
                     (SELECT source_id FROM projects WHERE project_id = OLD.project_id),
                     'project_relations',
                     (SELECT source_id || ':' || CAST(site_project_id AS TEXT) FROM projects WHERE project_id = OLD.project_id),
                     json_object('project_id', OLD.project_id), strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            CREATE TRIGGER IF NOT EXISTS trg_assets_outbox_insert
            AFTER INSERT ON assets
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('assets:' || lower(hex(randomblob(16))),
                     (SELECT source_id FROM projects WHERE project_id = NEW.project_id),
                     'project_relations',
                     (SELECT source_id || ':' || CAST(site_project_id AS TEXT) FROM projects WHERE project_id = NEW.project_id),
                     json_object('project_id', NEW.project_id), strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            CREATE TRIGGER IF NOT EXISTS trg_assets_outbox_delete
            AFTER DELETE ON assets
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('assets:' || lower(hex(randomblob(16))),
                     (SELECT source_id FROM projects WHERE project_id = OLD.project_id),
                     'project_relations',
                     (SELECT source_id || ':' || CAST(site_project_id AS TEXT) FROM projects WHERE project_id = OLD.project_id),
                     json_object('project_id', OLD.project_id), strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            CREATE TRIGGER IF NOT EXISTS trg_owners_outbox_insert
            AFTER INSERT ON owners
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('owner:' || lower(hex(randomblob(16))), NEW.source_id, 'owner_upsert',
                     NEW.source_id || ':owner:' || CAST(NEW.owner_id AS TEXT),
                     json_object('owner_id', NEW.owner_id), strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            DROP TRIGGER IF EXISTS trg_owners_outbox_update;
            CREATE TRIGGER trg_owners_outbox_update
            AFTER UPDATE ON owners
            WHEN NEW.name IS NOT OLD.name
              OR NEW.profile_url IS NOT OLD.profile_url OR NEW.avatar_url IS NOT OLD.avatar_url
              OR NEW.rating IS NOT OLD.rating
              OR NEW.completed_projects_count IS NOT OLD.completed_projects_count
              OR NEW.hiring_rate_percent IS NOT OLD.hiring_rate_percent OR NEW.registered_at IS NOT OLD.registered_at
              OR NEW.open_projects_count IS NOT OLD.open_projects_count
              OR NEW.in_progress_projects_count IS NOT OLD.in_progress_projects_count
              OR NEW.ongoing_communications_count IS NOT OLD.ongoing_communications_count
              OR NEW.last_seen_at IS NOT OLD.last_seen_at
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('owner:' || lower(hex(randomblob(16))), NEW.source_id, 'owner_upsert',
                     NEW.source_id || ':owner:' || CAST(NEW.owner_id AS TEXT),
                     json_object('owner_id', NEW.owner_id), strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            CREATE TRIGGER IF NOT EXISTS trg_admin_work_outbox_insert
            AFTER INSERT ON admin_work_items
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('work:' || lower(hex(randomblob(16))), NEW.source_id, 'backlog_changed',
                     NEW.source_id || ':' || CAST(NEW.site_project_id AS TEXT) || ':' || NEW.kind,
                     json_object('kind', NEW.kind, 'site_project_id', NEW.site_project_id),
                     strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            CREATE TRIGGER IF NOT EXISTS trg_admin_work_outbox_update
            AFTER UPDATE ON admin_work_items
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('work:' || lower(hex(randomblob(16))), NEW.source_id, 'backlog_changed',
                     NEW.source_id || ':' || CAST(NEW.site_project_id AS TEXT) || ':' || NEW.kind,
                     json_object('kind', NEW.kind, 'site_project_id', NEW.site_project_id),
                     strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            CREATE TRIGGER IF NOT EXISTS trg_admin_work_outbox_delete
            AFTER DELETE ON admin_work_items
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('work:' || lower(hex(randomblob(16))), OLD.source_id, 'backlog_changed',
                     OLD.source_id || ':' || CAST(OLD.site_project_id AS TEXT) || ':' || OLD.kind,
                     json_object('kind', OLD.kind, 'site_project_id', OLD.site_project_id),
                     strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            CREATE TRIGGER IF NOT EXISTS trg_discovery_backlog_outbox_insert
            AFTER INSERT ON discovery_backlog
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('discovery:' || lower(hex(randomblob(16))), NEW.source_id, 'backlog_changed',
                     NEW.source_id || ':internal:' || CAST(NEW.project_id AS TEXT),
                     json_object('project_id', NEW.project_id), strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            CREATE TRIGGER IF NOT EXISTS trg_discovery_backlog_outbox_update
            AFTER UPDATE ON discovery_backlog
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('discovery:' || lower(hex(randomblob(16))), NEW.source_id, 'backlog_changed',
                     NEW.source_id || ':internal:' || CAST(NEW.project_id AS TEXT),
                     json_object('project_id', NEW.project_id), strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            CREATE TRIGGER IF NOT EXISTS trg_discovery_backlog_outbox_delete
            AFTER DELETE ON discovery_backlog
            BEGIN
                INSERT INTO ingestion_outbox
                    (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('discovery:' || lower(hex(randomblob(16))), OLD.source_id, 'backlog_changed',
                     OLD.source_id || ':internal:' || CAST(OLD.project_id AS TEXT),
                     json_object('project_id', OLD.project_id), strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            END;

            DROP TRIGGER IF EXISTS trg_project_snapshots_facts_immutable;
            CREATE TRIGGER trg_project_snapshots_facts_immutable
            BEFORE UPDATE OF title, url, client_name, client_meta, publish_time_number, publish_time_text,
                             proposal_count_text, description, project_type, renewal_period, delivery_days,
                             executor_name, owner_id, enrichment_error, enrichment_error_at, enriched_at,
                             skill_count, asset_count, skills_text, assets_text
            ON project_snapshots
            WHEN (OLD.title IS NOT NULL AND NEW.title IS NOT OLD.title)
              OR (OLD.url IS NOT NULL AND NEW.url IS NOT OLD.url)
              OR (OLD.client_name IS NOT NULL AND NEW.client_name IS NOT OLD.client_name)
              OR (OLD.client_meta IS NOT NULL AND NEW.client_meta IS NOT OLD.client_meta)
              OR (OLD.publish_time_number IS NOT NULL AND NEW.publish_time_number IS NOT OLD.publish_time_number)
              OR (OLD.publish_time_text IS NOT NULL AND NEW.publish_time_text IS NOT OLD.publish_time_text)
              OR (OLD.proposal_count_text IS NOT NULL AND NEW.proposal_count_text IS NOT OLD.proposal_count_text)
              OR (OLD.description IS NOT NULL AND NEW.description IS NOT OLD.description)
              OR (OLD.project_type IS NOT NULL AND NEW.project_type IS NOT OLD.project_type)
              OR (OLD.renewal_period IS NOT NULL AND NEW.renewal_period IS NOT OLD.renewal_period)
              OR (OLD.delivery_days IS NOT NULL AND NEW.delivery_days IS NOT OLD.delivery_days)
              OR (OLD.executor_name IS NOT NULL AND NEW.executor_name IS NOT OLD.executor_name)
              OR (OLD.owner_id IS NOT NULL AND NEW.owner_id IS NOT OLD.owner_id)
              OR (OLD.enrichment_error IS NOT NULL AND NEW.enrichment_error IS NOT OLD.enrichment_error)
              OR (OLD.enrichment_error_at IS NOT NULL AND NEW.enrichment_error_at IS NOT OLD.enrichment_error_at)
              OR (OLD.enriched_at IS NOT NULL AND NEW.enriched_at IS NOT OLD.enriched_at)
              OR (OLD.skill_count IS NOT NULL AND NEW.skill_count IS NOT OLD.skill_count)
              OR (OLD.asset_count IS NOT NULL AND NEW.asset_count IS NOT OLD.asset_count)
              OR (OLD.skills_text IS NOT NULL AND NEW.skills_text IS NOT OLD.skills_text)
              OR (OLD.assets_text IS NOT NULL AND NEW.assets_text IS NOT OLD.assets_text)
            BEGIN
                SELECT RAISE(ABORT, 'project_snapshots facts are immutable');
            END;
            """, cancellationToken).ConfigureAwait(false);
    }

    private static async Task BackfillOutboxOnceAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        var marker = await ExecuteScalarAsync(connection, transaction,
            "SELECT 1 FROM analytics_outbox_backfill WHERE id = 1;", cancellationToken).ConfigureAwait(false);
        if (marker is not null)
        {
            return;
        }

        await ExecuteAsync(connection, transaction, """
            INSERT OR IGNORE INTO ingestion_outbox
                (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
            SELECT 'backfill:project:' || CAST(project_id AS TEXT), source_id, 'project_upsert',
                   source_id || ':' || CAST(site_project_id AS TEXT),
                   json_object('project_id', project_id), COALESCE(enriched_at, discovered_at)
            FROM projects;

            INSERT OR IGNORE INTO ingestion_outbox
                (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
            SELECT 'snapshot:' || CAST(snapshot_id AS TEXT), source_id, 'snapshot_committed',
                   'snapshot:' || CAST(snapshot_id AS TEXT),
                   json_object('snapshot_id', snapshot_id), observed_at_utc
            FROM project_snapshots;

            INSERT OR IGNORE INTO ingestion_outbox
                (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
            SELECT 'backfill:owner:' || source_id || ':' || CAST(owner_id AS TEXT), source_id, 'owner_upsert',
                   source_id || ':owner:' || CAST(owner_id AS TEXT),
                   json_object('source_id', source_id, 'owner_id', owner_id), last_seen_at
            FROM owners;

            INSERT OR IGNORE INTO ingestion_outbox
                (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
            SELECT 'backfill:work:' || CAST(id AS TEXT), source_id, 'backlog_changed',
                   source_id || ':' || CAST(site_project_id AS TEXT) || ':' || kind,
                   json_object('kind', kind, 'site_project_id', site_project_id), created_at_utc
            FROM admin_work_items;

            INSERT OR IGNORE INTO ingestion_outbox
                (event_id, source_id, event_type, aggregate_key, payload_json, created_at)
            SELECT 'backfill:discovery:' || source_id || ':' || CAST(project_id AS TEXT), source_id,
                   'backlog_changed', source_id || ':internal:' || CAST(project_id AS TEXT),
                   json_object('project_id', project_id), COALESCE(discovered_at, strftime('%Y-%m-%dT%H:%M:%fZ', 'now'))
            FROM discovery_backlog;

            INSERT INTO analytics_outbox_backfill (id, completed_at_utc)
            VALUES (1, strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            """, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<HashSet<string>> GetColumnsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string tableName,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
        command.CommandText = $"PRAGMA table_info({tableName});";
#pragma warning restore S2077
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            columns.Add(reader.GetString(1));
        }

        return columns;
    }

    private static async Task ExecuteAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string sql,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<object?> ExecuteScalarAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string sql,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }
}
