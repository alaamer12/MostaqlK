-- 0000_bootstrap_v10.sql — canonical fresh-install bootstrap schema for CoreSchemaModule.
-- New databases land directly at the current schema version (v14) without replaying
-- historical v1..v14 alter steps; the numbered steps are recorded as applied.
-- Despite the historical filename, this file mirrors the POST-0014 schema: whenever a
-- migration changes schema objects, mirror the final shape here too.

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
    enrichment_status TEXT NOT NULL DEFAULT 'Pending',
    enrichment_error TEXT,
    enrichment_error_at TEXT,
    discovered_at TEXT NOT NULL,
    enriched_at TEXT
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_projects_source_site ON projects(source_id, site_project_id);
CREATE INDEX IF NOT EXISTS ix_projects_source_id_project_id ON projects(source_id, project_id);

-- v14: personal read state lives outside the shared market entity. A row exists only
-- for projects the user marked read; unread is the absence of a row.
CREATE TABLE IF NOT EXISTS project_read_state (
    source_id TEXT NOT NULL,
    site_project_id INTEGER NOT NULL,
    read_at_utc TEXT NOT NULL,
    PRIMARY KEY (source_id, site_project_id)
);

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
    PRIMARY KEY (project_id, name),
    FOREIGN KEY (project_id) REFERENCES projects (project_id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS ix_project_skills_project_id ON project_skills(project_id);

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
    updated_at TEXT NOT NULL DEFAULT (datetime('now')),
    PRIMARY KEY (source_id)
);

-- v14: completeness_missing_json exploded into relational rows (1NF).
CREATE TABLE IF NOT EXISTS user_profile_missing_fields (
    source_id TEXT NOT NULL,
    field_key TEXT NOT NULL,
    PRIMARY KEY (source_id, field_key),
    FOREIGN KEY (source_id) REFERENCES user_profile(source_id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS user_profile_tags (
    source_id TEXT NOT NULL,
    kind TEXT NOT NULL,
    slug TEXT NOT NULL,
    name TEXT NOT NULL,
    PRIMARY KEY (source_id, kind, slug)
);

-- v13: saved-projects bookmarks live in their own table (never a column on projects).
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

-- v14: display_name removed (3NF — determined by performers); FK guarantees every
-- bidder's performer exists.
CREATE TABLE IF NOT EXISTS project_bidders (
    source_id TEXT NOT NULL,
    site_project_id INTEGER NOT NULL,
    performer_key TEXT NOT NULL,
    bid_amount REAL,
    bid_text TEXT,
    delivered_days INTEGER,
    state TEXT,
    seen_at TEXT NOT NULL DEFAULT (datetime('now')),
    PRIMARY KEY (source_id, site_project_id, performer_key),
    FOREIGN KEY (source_id, performer_key) REFERENCES performers(source_id, performer_key)
);

-- v14: project_title / category removed (3NF — determined by projects via
-- (source_id, site_project_id)); readers LEFT JOIN projects for display fields.
CREATE TABLE IF NOT EXISTS user_bids (
    source_id TEXT NOT NULL,
    site_project_id INTEGER NOT NULL,
    my_bid_amount REAL,
    agreed_deal_price REAL,
    outcome TEXT,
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

-- Canonical project-URL enforcement (schema v12, mirrors 0012_add_project_url_shape_trigger.sql):
-- rejects any projects row whose url claims a real source host without the canonical
-- https://{host}/project/{numeric-id}-{slug} shape.
CREATE TRIGGER IF NOT EXISTS trg_projects_url_shape_ins
BEFORE INSERT ON projects
WHEN NEW.url IS NOT NULL
 AND ((NEW.source_id = 'mostaql' AND NEW.url LIKE 'https://mostaql.com/%')
      OR (NEW.source_id = 'nafezly' AND NEW.url LIKE 'https://nafezly.com/%'))
BEGIN
    SELECT CASE
        WHEN instr(NEW.url, '/project/') <> 20 THEN RAISE(ABORT, 'projects: url violates canonical /project/{id}-{slug} shape')
        WHEN instr(NEW.url, '-') <= 29 THEN RAISE(ABORT, 'projects: url violates canonical /project/{id}-{slug} shape')
        WHEN substr(NEW.url, 29, instr(NEW.url, '-') - 29) GLOB '*[^0-9]*'
          OR length(substr(NEW.url, 29, instr(NEW.url, '-') - 29)) = 0
            THEN RAISE(ABORT, 'projects: url violates canonical /project/{id}-{slug} shape')
        WHEN substr(NEW.url, instr(NEW.url, '-') + 1, 1) IN ('', '/', '?', '#')
            THEN RAISE(ABORT, 'projects: url violates canonical /project/{id}-{slug} shape')
        ELSE 1
    END;
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_url_shape_upd
BEFORE UPDATE ON projects
WHEN NEW.url IS NOT NULL
 AND (OLD.url IS NOT NEW.url OR OLD.source_id IS NOT NEW.source_id)
 AND ((NEW.source_id = 'mostaql' AND NEW.url LIKE 'https://mostaql.com/%')
      OR (NEW.source_id = 'nafezly' AND NEW.url LIKE 'https://nafezly.com/%'))
BEGIN
    SELECT CASE
        WHEN instr(NEW.url, '/project/') <> 20 THEN RAISE(ABORT, 'projects: url violates canonical /project/{id}-{slug} shape')
        WHEN instr(NEW.url, '-') <= 29 THEN RAISE(ABORT, 'projects: url violates canonical /project/{id}-{slug} shape')
        WHEN substr(NEW.url, 29, instr(NEW.url, '-') - 29) GLOB '*[^0-9]*'
          OR length(substr(NEW.url, 29, instr(NEW.url, '-') - 29)) = 0
            THEN RAISE(ABORT, 'projects: url violates canonical /project/{id}-{slug} shape')
        WHEN substr(NEW.url, instr(NEW.url, '-') + 1, 1) IN ('', '/', '?', '#')
            THEN RAISE(ABORT, 'projects: url violates canonical /project/{id}-{slug} shape')
        ELSE 1
    END;
END;

-- v15 (ADR-0022): lossless full-parse 3NF attribute store. Mirrors
-- 0015_full_parse_3nf_attributes.sql — fresh databases receive the bootstrap
-- schema with every migration recorded as applied, so the bootstrap must carry
-- the current shape.
CREATE TABLE IF NOT EXISTS source_attribute_definitions (
    source_id   TEXT NOT NULL,
    attribute_key TEXT NOT NULL,
    section     TEXT NOT NULL,
    label       TEXT,
    value_kind  TEXT NOT NULL,
    unit        TEXT,
    PRIMARY KEY (source_id, attribute_key)
);

CREATE TABLE IF NOT EXISTS project_attributes (
    project_id      INTEGER NOT NULL,
    attribute_key   TEXT NOT NULL,
    section         TEXT NOT NULL,
    ordinal         INTEGER NOT NULL DEFAULT 0,
    raw_value       TEXT,
    normalized_value TEXT,
    value_kind      TEXT NOT NULL,
    unit            TEXT,
    captured_at_utc TEXT NOT NULL,
    PRIMARY KEY (project_id, attribute_key, ordinal),
    FOREIGN KEY (project_id) REFERENCES projects (project_id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS ix_project_attributes_key
    ON project_attributes (attribute_key, section);

CREATE TABLE IF NOT EXISTS owner_attributes (
    source_id       TEXT NOT NULL,
    owner_id        INTEGER NOT NULL,
    attribute_key   TEXT NOT NULL,
    section         TEXT NOT NULL,
    ordinal         INTEGER NOT NULL DEFAULT 0,
    raw_value       TEXT,
    normalized_value TEXT,
    value_kind      TEXT NOT NULL,
    unit            TEXT,
    captured_at_utc TEXT NOT NULL,
    PRIMARY KEY (source_id, owner_id, attribute_key, ordinal),
    FOREIGN KEY (source_id, owner_id) REFERENCES owners (source_id, owner_id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS ix_owner_attributes_key
    ON owner_attributes (attribute_key, section);
