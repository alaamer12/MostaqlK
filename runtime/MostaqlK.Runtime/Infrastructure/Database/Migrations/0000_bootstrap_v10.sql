-- 0000_bootstrap_v10.sql — canonical v10 fresh-install bootstrap schema for CoreSchemaModule.
-- New databases land directly at schema version 10 without replaying historical v1..v10 alter steps.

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
    ok INTEGER NOT NULL,
    fields_json TEXT,
    error_kind TEXT,
    http_status INTEGER,
    body_bytes INTEGER,
    pages_read INTEGER
);
CREATE INDEX IF NOT EXISTS ix_snapshots_source_ok_time ON profile_snapshots(source_id, ok, crawled_at DESC);

CREATE TABLE IF NOT EXISTS user_profile (
    source_id TEXT NOT NULL,
    username TEXT,
    display_name TEXT,
    headline TEXT,
    bio TEXT,
    target_band TEXT,
    availability TEXT,
    usual_speed_days INTEGER,
    completeness_missing_json TEXT,
    updated_at TEXT NOT NULL DEFAULT (datetime('now')),
    PRIMARY KEY (source_id)
);

CREATE TABLE IF NOT EXISTS user_profile_tags (
    source_id TEXT NOT NULL,
    kind TEXT NOT NULL,
    slug TEXT NOT NULL,
    name TEXT NOT NULL,
    PRIMARY KEY (source_id, kind, slug)
);

-- v13: saved-projects bookmarks live in their own table (never a column on projects — the
-- projects contract is mirrored through SchemaParityGate/Admin/DuckDB and must stay untouched).
CREATE TABLE IF NOT EXISTS saved_projects (
    source_id TEXT NOT NULL,
    site_project_id INTEGER NOT NULL,
    saved_at TEXT NOT NULL,
    PRIMARY KEY (source_id, site_project_id)
);
CREATE INDEX IF NOT EXISTS ix_saved_projects_saved_at ON saved_projects(saved_at DESC);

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

CREATE TABLE IF NOT EXISTS app_secrets (
    key TEXT PRIMARY KEY,
    value TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

-- Enriched-contract enforcement (schema v11, mirrors 0011_add_enriched_contract_triggers.sql):
-- a projects row may only carry enrichment_status = 'Enriched' when budget, project_status,
-- a non-empty client_name, enriched_at, and either delivery_days or renewal_period are present.
CREATE TRIGGER IF NOT EXISTS trg_projects_enriched_contract_ins
BEFORE INSERT ON projects
WHEN NEW.enrichment_status = 'Enriched'
 AND (NEW.budget IS NULL
      OR NEW.project_status IS NULL
      OR NEW.client_name IS NULL OR NEW.client_name = ''
      OR NEW.enriched_at IS NULL
      OR (NEW.delivery_days IS NULL AND NEW.renewal_period IS NULL))
BEGIN
    SELECT RAISE(ABORT, 'projects: Enriched row violates the detail contract');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_enriched_contract_upd
BEFORE UPDATE ON projects
WHEN NEW.enrichment_status = 'Enriched'
 AND (OLD.enrichment_status IS NOT 'Enriched'
      OR NEW.budget IS NOT OLD.budget
      OR NEW.project_status IS NOT OLD.project_status
      OR NEW.delivery_days IS NOT OLD.delivery_days
      OR NEW.renewal_period IS NOT OLD.renewal_period
      OR NEW.client_name IS NOT OLD.client_name
      OR NEW.enriched_at IS NOT OLD.enriched_at)
 AND (NEW.budget IS NULL
      OR NEW.project_status IS NULL
      OR NEW.client_name IS NULL OR NEW.client_name = ''
      OR NEW.enriched_at IS NULL
      OR (NEW.delivery_days IS NULL AND NEW.renewal_period IS NULL))
BEGIN
    SELECT RAISE(ABORT, 'projects: Enriched row violates the detail contract');
END;
