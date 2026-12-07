using Microsoft.Data.Sqlite;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Creates configured, already-open <see cref="SqliteConnection"/> instances pointing at the
/// app's local database file under app data, ensuring the schema/migrations have been applied
/// (stepwise <c>PRAGMA user_version</c> runner: 0→1 bootstrap, 1→2 source identity).
/// </summary>
public sealed class SqliteConnectionFactory
{
    /// <summary>
    /// Current schema version expected by this build. Numbered migrations live as
    /// <c>Migrations/NNNN_*.sql</c> reference files; the executable copy of each step is the
    /// matching SQL constant below, applied in order by <see cref="EnsureSchema"/>.
    /// </summary>
    public const int CurrentSchemaVersion = 10;

    private readonly string _connectionString;
    private static readonly object SchemaGate = new();
    private readonly bool _ensureSchema;
    private bool _schemaVerified;

#if DEBUG
    private static readonly bool DebugLatencyEnabled =
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MOSTAQLK_DB_LATENCY"));

    /// <summary>
    /// DEBUG-only: when <c>MOSTAQLK_DB_LATENCY</c> is set (any non-empty value; same generic env
    /// pattern as the <c>MOSTAQLK_COOKIE_*</c> development fallbacks), randomly pause the calling
    /// thread before every connection/command: uniform 0-300ms, with a ~5% chance of an 800-1200ms
    /// outlier. Blocking the caller thread is intentional — a real slow source parks whoever awaits
    /// it, and any UI thread that ends up parked here IS the coupling this test exists to expose.
    /// </summary>
    [System.Diagnostics.Conditional("DEBUG")]
    private static void ApplyDebugLatencyPoison()
    {
        if (!DebugLatencyEnabled)
        {
            return;
        }

        var delayMs = Random.Shared.Next(100) < 5
            ? Random.Shared.Next(800, 1200)
            : Random.Shared.Next(0, 300);

        if (delayMs > 0)
        {
            System.Diagnostics.Debug.WriteLine($"[MOSTAQLK_DB_LATENCY] injected {delayMs}ms before DB command");
            Task.Delay(delayMs).GetAwaiter().GetResult();
        }
    }
#endif

    public SqliteConnectionFactory(string dbPath, bool ensureSchema = true)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString();
        _ensureSchema = ensureSchema;
    }

    /// <summary>
    /// Opens a new connection to the local database, verifying (and, when behind, migrating)
    /// the schema first.
    /// </summary>
    public SqliteConnection CreateConnection()
    {
#if DEBUG
        // Dev-only tail-latency poison (plan step 5): every repository call goes through this
        // per-call seam, so a random 0-300ms (+ ~5% 800-1200ms outlier) pause lands before each
        // command executes — a fast local DB is still a slow SOURCE. The click path must stay
        // responsive anyway (reveal starts in-frame, feed paints from memory). Zero effect when
        // the env var is unset, and the whole member compiles away outside DEBUG.
        ApplyDebugLatencyPoison();
#endif

        var connection = new SqliteConnection(_connectionString);
        connection.Open();

        // WAL mode lets readers (e.g. the search/feed queries) proceed concurrently with
        // writers (PollService/EnrichmentWorker/AssetDownloadService), instead of the default
        // rollback-journal mode where a writer's exclusive lock blocks readers entirely. The
        // busy_timeout is a second line of defense: if a writer is still mid-transaction when a
        // read starts, SQLite will retry internally for up to 5s instead of failing immediately
        // with SQLITE_BUSY (which previously surfaced as an intermittent, hard-to-reproduce
        // "search returns 0 results with no visible error" bug caused by a lock momentarily
        // held by a concurrent background write).
        using (var pragmaCommand = connection.CreateCommand())
        {
            pragmaCommand.CommandText = "PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 5000;";
            pragmaCommand.ExecuteNonQuery();
        }

        if (_ensureSchema)
        {
            lock (SchemaGate)
            {
                if (!_schemaVerified)
                {
                    EnsureSchema(connection);
                    _schemaVerified = true;
                }
            }
        }

        return connection;
    }

    public static void EnsureSchema(SqliteConnection connection)
    {
        lock (SchemaGate)
        {
            var currentVersion = GetUserVersion(connection);

            if (currentVersion > CurrentSchemaVersion)
            {
                throw DatabaseErrors.SchemaVersionMismatch(currentVersion, CurrentSchemaVersion);
            }

            // Stepwise runner: each step upgrades exactly one version and is applied only when
            // the database is at that version, so re-runs are no-ops and a downgrade by an older
            // build surfaces as the mismatch throw above rather than a half-applied schema.
            // The bootstrap schema already lands at the current version, so version 0 never
            // runs the numbered steps.
            if (currentVersion == 0)
            {
                RunStep(connection, InitialSchemaSql);
            }
            else if (currentVersion == 1)
            {
                RunStep(connection, Migration0002Sql);
                currentVersion = 2;
            }

            if (currentVersion == 2)
            {
                RunStep(connection, Migration0003Sql);
                currentVersion = 3;
            }

            if (currentVersion == 3)
            {
                RunStep(connection, Migration0004Sql);
                currentVersion = 4;
            }

            if (currentVersion == 4)
            {
                RunStep(connection, Migration0005Sql);
                currentVersion = 5;
            }

            if (currentVersion == 5)
            {
                RunStep(connection, Migration0006Sql);
                currentVersion = 6;
            }

            if (currentVersion == 6)
            {
                RunStep(connection, Migration0007Sql);
                currentVersion = 7;
            }

            if (currentVersion == 7)
            {
                RunStep(connection, Migration0008Sql);
                currentVersion = 8;
            }

            if (currentVersion == 8)
            {
                RunStep(connection, Migration0009Sql);
                currentVersion = 9;
            }

            if (currentVersion == 9)
            {
                RunStep(connection, Migration0010Sql);
            }
            SetUserVersion(connection, CurrentSchemaVersion);

            // One-time-per-process backfill: covers rows written by older builds, where
            // `InsertSummaryAsync` did not yet write to `projects_fts`, so any row inserted
            // while still "Pending" was never searchable until enriched. Idempotent - only
            // touches rows that don't have an FTS row yet.
            BackfillMissingFtsRows(connection);

            // Idempotent add-on table (see `SecretsTableSql`). Deliberately *not* a user_version
            // bump: existing databases stay schema-compatible, and adding a step without a real
            // migration path would make already-installed apps throw `SchemaVersionMismatch`.
            EnsureSecretsTable(connection);
        }
    }

    private static long GetUserVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return (long)command.ExecuteScalar()!;
    }

    private static void SetUserVersion(SqliteConnection connection, int version)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA user_version = {version};";
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Runs one migration step inside a transaction, so a failure mid-step leaves
    /// <c>user_version</c> untouched and the next launch retries the same step cleanly.
    /// </summary>
    private static void RunStep(SqliteConnection connection, string stepSql)
    {
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = stepSql;
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    private static void BackfillMissingFtsRows(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO projects_fts (project_id, title, description, skills)
            SELECT p.project_id, p.title, COALESCE(p.description, ''),
                   COALESCE((SELECT group_concat(name, ' ') FROM project_skills s WHERE s.project_id = p.project_id), '')
            FROM projects p
            WHERE p.project_id NOT IN (SELECT project_id FROM projects_fts);
            """;
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Creates the encrypted secrets table if it is missing. Values are ciphertext produced by
    /// <c>SecretProtector</c>, so the column stays opaque even to someone opening the .db file.
    /// </summary>
    private static void EnsureSecretsTable(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = SecretsTableSql;
        command.ExecuteNonQuery();
    }

    private const string SecretsTableSql = """
        CREATE TABLE IF NOT EXISTS app_secrets (
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        """;

    /// <summary>
    /// v1 -&gt; v2 step (see <c>Migrations/0002_add_source_identity.sql</c> for the same
    /// statements as a readable reference file): <c>project_id</c>/<c>owner_id</c> become
    /// INTERNAL row ids (descriptor band + site id); Mostaql's band is 0, so existing values and
    /// every child-table / FTS reference to them stay valid untouched. The site's own numeric id
    /// moves to <c>site_project_id</c>, unique per source. The <c>DEFAULT 'mostaql'</c> on the
    /// added columns only backfills pre-existing v1 rows; new writes always set source explicitly.
    /// </summary>
    private const string Migration0002Sql = """
        ALTER TABLE projects ADD COLUMN source_id TEXT NOT NULL DEFAULT 'mostaql';
        ALTER TABLE projects ADD COLUMN site_project_id INTEGER;
        UPDATE projects SET site_project_id = project_id WHERE site_project_id IS NULL;
        CREATE UNIQUE INDEX IF NOT EXISTS ux_projects_source_site ON projects(source_id, site_project_id);
        ALTER TABLE owners ADD COLUMN source_id TEXT NOT NULL DEFAULT 'mostaql';
        ALTER TABLE discovery_backlog ADD COLUMN source_id TEXT NOT NULL DEFAULT 'mostaql';
        """;

    /// <summary>
    /// v2 -&gt; v3 step (see <c>Migrations/0003_add_source_unique_keys.sql</c>): makes the composite
    /// identity enforceable in storage instead of relying on internal-id band disjointness alone —
    /// owners get a unique <c>(source_id, owner_id)</c> index and the discovery backlog is rebuilt
    /// keyed <c>(source_id, project_id)</c>. Without these, an accidental band overlap would let two
    /// sources' FNV-hashed owner ids silently overwrite each other through <c>ON CONFLICT(owner_id)</c>.
    /// </summary>
    private const string Migration0003Sql = """
        CREATE UNIQUE INDEX IF NOT EXISTS ux_owners_source_owner ON owners(source_id, owner_id);
        CREATE TABLE discovery_backlog_new (
            source_id TEXT NOT NULL,
            project_id INTEGER NOT NULL,
            discovered_at DATETIME DEFAULT CURRENT_TIMESTAMP,
            retry_count INTEGER DEFAULT 0,
            PRIMARY KEY (source_id, project_id)
        );
        INSERT INTO discovery_backlog_new (source_id, project_id, discovered_at, retry_count)
            SELECT source_id, project_id, discovered_at, retry_count FROM discovery_backlog;
        DROP TABLE discovery_backlog;
        ALTER TABLE discovery_backlog_new RENAME TO discovery_backlog;
        """;

    /// <summary>
    /// v3 -&gt; v4 step (see <c>Migrations/0004_add_executor.sql</c>): adds the nafezly-only
    /// <c>executor_name</c> column (منفذ المشروع). Additive-only — a nullable <c>TEXT</c> column,
    /// no rebuild, no drop, no index/FTS change (the UI never searches executors). Existing rows keep
    /// NULL; <c>UpsertDetailsAsync</c> fills it as nafezly projects are enriched.
    /// </summary>
    private const string Migration0004Sql = """
        ALTER TABLE projects ADD COLUMN executor_name TEXT;
        """;

    /// <summary>
    /// v4 -&gt; v5 step (see <c>Migrations/0005_add_client_meta.sql</c>): adds the listing owner
    /// sub-line (nafezly's country, e.g. "مصر") persisted alongside <c>client_name</c> so the feed
    /// card can show it instead of the descriptor fallback. Additive nullable TEXT, no rebuild.
    /// </summary>
    private const string Migration0005Sql = """
        ALTER TABLE projects ADD COLUMN client_meta TEXT;
        """;

    /// <summary>
    /// v5 -&gt; v6 step: backlog work now records a durable pending/retryable/failed outcome and
    /// the last safe error code. Existing rows remain pending, so startup recovery still resumes them.
    /// </summary>
    private const string Migration0006Sql = """
        ALTER TABLE discovery_backlog ADD COLUMN status TEXT NOT NULL DEFAULT 'pending';
        ALTER TABLE discovery_backlog ADD COLUMN last_error_code TEXT;
        ALTER TABLE discovery_backlog ADD COLUMN last_error_at TEXT;
        """;

    /// <summary>
    /// v6 -&gt; v7 step (see <c>Migrations/0007_owners_composite_key.sql</c>): <c>owners</c> stops being
    /// keyed by <c>owner_id</c> alone. The band scheme in <c>SourceRegistry.ToInternalId</c> makes the
    /// numeric ids disjoint, but a numeric primary key made that the only thing preventing one source's
    /// owner row from being overwritten by another's. The key becomes the composite
    /// <c>(source_id, owner_id)</c> the upserts already claim to arbitrate, and the v3 unique index
    /// becomes redundant with it. No row changes identity, so <c>projects.owner_id</c> keeps resolving.
    /// </summary>
    private const string Migration0007Sql = """
        DROP INDEX IF EXISTS ux_owners_source_owner;
        CREATE TABLE owners_new (
            source_id TEXT NOT NULL,
            owner_id INTEGER NOT NULL,
            name TEXT NOT NULL,
            profile_url TEXT,
            avatar_url TEXT,
            rating REAL,
            completed_projects_count INTEGER,
            hiring_rate_percent REAL,
            registered_at TEXT,
            open_projects_count INTEGER,
            in_progress_projects_count INTEGER,
            ongoing_communications_count INTEGER,
            last_seen_at TEXT NOT NULL,
            PRIMARY KEY (source_id, owner_id)
        );
        INSERT INTO owners_new (
            source_id, owner_id, name, profile_url, avatar_url, rating, completed_projects_count,
            hiring_rate_percent, registered_at, open_projects_count, in_progress_projects_count,
            ongoing_communications_count, last_seen_at)
        SELECT
            source_id, owner_id, name, profile_url, avatar_url, rating, completed_projects_count,
            hiring_rate_percent, registered_at, open_projects_count, in_progress_projects_count,
            ongoing_communications_count, last_seen_at
        FROM owners;
        DROP TABLE owners;
        ALTER TABLE owners_new RENAME TO owners;
        """;

    /// <summary>
    /// v7 -&gt; v8 step (see <c>Migrations/0008_add_competitor_analysis.sql</c>): the v4 competitor-analysis
    /// tables. Additive only; every table carries an explicit <c>source_id</c> + composite natural key so a
    /// source's rows never alias another's, and no score column exists anywhere (R4.12: derived at read).
    /// </summary>
    private const string Migration0008Sql = """
        CREATE TABLE IF NOT EXISTS profile_snapshots (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            source_id TEXT NOT NULL,
            crawled_at TEXT NOT NULL DEFAULT (datetime('now')),
            ok INTEGER NOT NULL,                              -- 1 usable, 0 failed attempt
            fields_json TEXT,                                 -- NULL when ok = 0
            error_kind TEXT,                                  -- session_expired | waf_challenge | not_found | network | parse_empty
            http_status INTEGER,                              -- recorded because it is NOT the success signal (R1.4)
            body_bytes INTEGER,                               -- the discriminator that works (~2 KB shell vs ~200 KB data)
            pages_read INTEGER                                -- how many of the read pages completed; honest progress
        );
        CREATE INDEX IF NOT EXISTS ix_snapshots_source_ok_time ON profile_snapshots(source_id, ok, crawled_at DESC);
        CREATE TABLE IF NOT EXISTS user_profile (
            source_id TEXT NOT NULL,
            username TEXT,
            target_band TEXT,
            availability TEXT,
            usual_speed_days INTEGER,
            completeness_missing_json TEXT,                   -- R2.6: maturity = the exact list of missing canon fields
            updated_at TEXT NOT NULL DEFAULT (datetime('now')),
            PRIMARY KEY (source_id)
        );
        CREATE TABLE IF NOT EXISTS user_profile_tags (
            source_id TEXT NOT NULL,
            kind TEXT NOT NULL,                               -- 'skill' | 'interest'
            slug TEXT NOT NULL,
            name TEXT NOT NULL,
            PRIMARY KEY (source_id, kind, slug)
        );
        CREATE TABLE IF NOT EXISTS performers (
            source_id TEXT NOT NULL,
            performer_key TEXT NOT NULL,
            display_name TEXT,
            profile_url TEXT,
            avatar_url TEXT,
            rating REAL,
            completed_projects_count INTEGER,
            completion_rate REAL,
            live_presence TEXT,
            last_seen_at TEXT,
            fields_json TEXT,
            PRIMARY KEY (source_id, performer_key)
        );
        CREATE TABLE IF NOT EXISTS project_bidders (
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            performer_key TEXT NOT NULL,
            display_name TEXT,
            bid_amount REAL,
            bid_text TEXT,
            delivered_days INTEGER,
            state TEXT,
            seen_at TEXT NOT NULL DEFAULT (datetime('now')),
            PRIMARY KEY (source_id, site_project_id, performer_key)
        );
        CREATE TABLE IF NOT EXISTS user_bids (
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            my_bid_amount REAL,
            agreed_deal_price REAL,
            outcome TEXT,
            project_title TEXT,
            category TEXT,
            delivered_days INTEGER,
            bid_created_at TEXT,
            awarded_at TEXT,
            PRIMARY KEY (source_id, site_project_id)
        );
        """;

    /// <summary>
    /// v8 -&gt; v9 step (see <c>Migrations/0009_add_project_type.sql</c>): mostaql's recurring-contracts
    /// feature added the «نوع المشروع»/«يتجدد كل» meta rows; both land as additive nullable TEXT
    /// columns holding the scraped value verbatim. No rebuild/drop, FTS untouched.
    /// </summary>
    private const string Migration0009Sql = """
        ALTER TABLE projects ADD COLUMN project_type TEXT;
        ALTER TABLE projects ADD COLUMN renewal_period TEXT;
        """;

    /// <summary>
    /// v9 -&gt; v10 step (see <c>Migrations/0010_add_enrichment_error.sql</c>): per-project scrape
    /// failure detail — the last error's one-line "CODE: message" plus its UTC timestamp, so a
    /// failed project can be diagnosed from the row itself instead of a transient log line.
    /// Additive nullable TEXT; a successful detail upsert clears both.
    /// </summary>
    private const string Migration0010Sql = """
        ALTER TABLE projects ADD COLUMN enrichment_error TEXT;
        ALTER TABLE projects ADD COLUMN enrichment_error_at TEXT;
        """;

    /// <summary>
    /// Bootstrap ("version 0") schema - lands directly at the current schema version so new DBs
    /// never run the numbered steps; see <c>Migrations/0001_initial_schema.sql</c> for the
    /// historical v1 statements.
    /// </summary>
    private const string InitialSchemaSql = """
        CREATE TABLE IF NOT EXISTS projects (
            project_id INTEGER PRIMARY KEY,
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            title TEXT NOT NULL,
            url TEXT NOT NULL,
            client_name TEXT,
            client_meta TEXT,
            publish_time_number INTEGER,
            publish_time_text TEXT,
            proposal_count INTEGER,
            proposal_count_text TEXT,
            description TEXT,
            budget TEXT,
            project_type TEXT,
            renewal_period TEXT,
            delivery_days INTEGER,
            project_status TEXT,
            executor_name TEXT,
            owner_id INTEGER,
            is_unread INTEGER NOT NULL DEFAULT 1,
            enrichment_status TEXT NOT NULL DEFAULT 'Pending',
            enrichment_error TEXT,
            enrichment_error_at TEXT,
            discovered_at TEXT NOT NULL,
            enriched_at TEXT
        );

        CREATE UNIQUE INDEX IF NOT EXISTS ux_projects_source_site ON projects(source_id, site_project_id);

        CREATE TABLE IF NOT EXISTS owners (
            source_id TEXT NOT NULL,
            owner_id INTEGER NOT NULL,
            name TEXT NOT NULL,
            profile_url TEXT,
            avatar_url TEXT,
            rating REAL,
            completed_projects_count INTEGER,
            hiring_rate_percent REAL,
            registered_at TEXT,
            open_projects_count INTEGER,
            in_progress_projects_count INTEGER,
            ongoing_communications_count INTEGER,
            last_seen_at TEXT NOT NULL,
            PRIMARY KEY (source_id, owner_id)
        );

        CREATE TABLE IF NOT EXISTS project_skills (
            project_id INTEGER NOT NULL,
            name TEXT NOT NULL,
            url TEXT,
            FOREIGN KEY (project_id) REFERENCES projects (project_id)
        );

        CREATE TABLE IF NOT EXISTS assets (
            asset_id INTEGER PRIMARY KEY AUTOINCREMENT,
            project_id INTEGER NOT NULL,
            file_name TEXT NOT NULL,
            url TEXT,
            raw_url TEXT,
            local_path TEXT,
            size_bytes INTEGER,
            extension TEXT,
            requires_auth INTEGER NOT NULL DEFAULT 0,
            size_text TEXT,
            FOREIGN KEY (project_id) REFERENCES projects (project_id)
        );

        CREATE TABLE IF NOT EXISTS discovery_backlog (
            source_id TEXT NOT NULL,
            project_id INTEGER NOT NULL,
            discovered_at DATETIME DEFAULT CURRENT_TIMESTAMP,
            retry_count INTEGER DEFAULT 0,
            status TEXT NOT NULL DEFAULT 'pending',
            last_error_code TEXT,
            last_error_at TEXT,
            PRIMARY KEY (source_id, project_id)
        );

        CREATE VIRTUAL TABLE IF NOT EXISTS projects_fts USING fts5(
            project_id UNINDEXED,
            title,
            description,
            skills,
            tokenize = 'unicode61 remove_diacritics 2'
        );

        CREATE TABLE IF NOT EXISTS profile_snapshots (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            source_id TEXT NOT NULL,
            crawled_at TEXT NOT NULL DEFAULT (datetime('now')),
            ok INTEGER NOT NULL,                              -- 1 usable, 0 failed attempt
            fields_json TEXT,                                 -- NULL when ok = 0
            error_kind TEXT,                                  -- session_expired | waf_challenge | not_found | network | parse_empty
            http_status INTEGER,                              -- recorded because it is NOT the success signal (R1.4)
            body_bytes INTEGER,                               -- the discriminator that works (~2 KB shell vs ~200 KB data)
            pages_read INTEGER                                -- how many of the read pages completed; honest progress
        );
        CREATE INDEX IF NOT EXISTS ix_snapshots_source_ok_time ON profile_snapshots(source_id, ok, crawled_at DESC);
        CREATE TABLE IF NOT EXISTS user_profile (
            source_id TEXT NOT NULL,
            username TEXT,
            target_band TEXT,
            availability TEXT,
            usual_speed_days INTEGER,
            completeness_missing_json TEXT,                   -- R2.6: maturity = the exact list of missing canon fields
            updated_at TEXT NOT NULL DEFAULT (datetime('now')),
            PRIMARY KEY (source_id)
        );
        CREATE TABLE IF NOT EXISTS user_profile_tags (
            source_id TEXT NOT NULL,
            kind TEXT NOT NULL,                               -- 'skill' | 'interest'
            slug TEXT NOT NULL,
            name TEXT NOT NULL,
            PRIMARY KEY (source_id, kind, slug)
        );
        CREATE TABLE IF NOT EXISTS performers (
            source_id TEXT NOT NULL,
            performer_key TEXT NOT NULL,
            display_name TEXT,
            profile_url TEXT,
            avatar_url TEXT,
            rating REAL,
            completed_projects_count INTEGER,
            completion_rate REAL,
            live_presence TEXT,
            last_seen_at TEXT,
            fields_json TEXT,
            PRIMARY KEY (source_id, performer_key)
        );
        CREATE TABLE IF NOT EXISTS project_bidders (
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            performer_key TEXT NOT NULL,
            display_name TEXT,
            bid_amount REAL,
            bid_text TEXT,
            delivered_days INTEGER,
            state TEXT,
            seen_at TEXT NOT NULL DEFAULT (datetime('now')),
            PRIMARY KEY (source_id, site_project_id, performer_key)
        );
        CREATE TABLE IF NOT EXISTS user_bids (
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            my_bid_amount REAL,
            agreed_deal_price REAL,
            outcome TEXT,
            project_title TEXT,
            category TEXT,
            delivered_days INTEGER,
            bid_created_at TEXT,
            awarded_at TEXT,
            PRIMARY KEY (source_id, site_project_id)
        );
        """;
}
