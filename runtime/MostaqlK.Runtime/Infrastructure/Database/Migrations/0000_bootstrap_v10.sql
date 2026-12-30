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
    enriched_at TEXT,
    -- v16 (ADR-0023): polymorphic canonical shape columns. 'unknown' is the
    -- honest default; 'unset'/'anonymous'/'auth_gated'/'bucket' are facts.
    budget_shape TEXT NOT NULL DEFAULT 'unknown'
        CHECK (budget_shape IN ('exact', 'range', 'hourly_range', 'qualitative', 'unset', 'unknown')),
    budget_min REAL,
    budget_max REAL,
    budget_currency TEXT,
    duration_shape TEXT NOT NULL DEFAULT 'unknown'
        CHECK (duration_shape IN ('exact_days', 'range_days', 'recurring', 'bucket', 'unset', 'unknown')),
    client_identity_state TEXT NOT NULL DEFAULT 'unknown'
        CHECK (client_identity_state IN ('named', 'anonymous', 'auth_gated', 'unknown')),
    bronze_synced_at_utc TEXT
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

-- Shape-coherence + Enriched-contract enforcement (schema v16, mirrors
-- 0016_medallion_canonical_projection.sql; ADR-0023). Numeric budget bounds
-- require a numeric shape and a currency; a 'bucket' duration never carries
-- delivery_days; the Enriched contract is shape-aware — 'unset' budget,
-- 'anonymous'/'auth_gated' client identity, and 'recurring'/'bucket'/'unset'
-- duration are honest absences, not violations. The source-hardcoded URL shape
-- triggers were retired: URL shape is source-owned Bronze knowledge now.

CREATE TRIGGER IF NOT EXISTS trg_projects_budget_bounds_ins
BEFORE INSERT ON projects
WHEN (NEW.budget_min IS NOT NULL OR NEW.budget_max IS NOT NULL OR NEW.budget_currency IS NOT NULL)
 AND (NEW.budget_shape IS NULL OR NEW.budget_shape NOT IN ('exact', 'range', 'hourly_range'))
BEGIN
    SELECT RAISE(ABORT, 'projects: budget bounds require a numeric budget_shape');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_budget_bounds_upd
BEFORE UPDATE ON projects
WHEN (NEW.budget_min IS NOT NULL OR NEW.budget_max IS NOT NULL OR NEW.budget_currency IS NOT NULL)
 AND (NEW.budget_shape IS NULL OR NEW.budget_shape NOT IN ('exact', 'range', 'hourly_range'))
BEGIN
    SELECT RAISE(ABORT, 'projects: budget bounds require a numeric budget_shape');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_budget_bounds_order_ins
BEFORE INSERT ON projects
WHEN (NEW.budget_min IS NOT NULL AND NEW.budget_max IS NOT NULL AND NEW.budget_min > NEW.budget_max)
    OR (NEW.budget_min IS NOT NULL AND NEW.budget_currency IS NULL)
    OR (NEW.budget_max IS NOT NULL AND NEW.budget_currency IS NULL)
BEGIN
    SELECT RAISE(ABORT, 'projects: budget bounds must be ordered and carry a currency');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_budget_bounds_order_upd
BEFORE UPDATE ON projects
WHEN (NEW.budget_min IS NOT NULL AND NEW.budget_max IS NOT NULL AND NEW.budget_min > NEW.budget_max)
    OR (NEW.budget_min IS NOT NULL AND NEW.budget_currency IS NULL)
    OR (NEW.budget_max IS NOT NULL AND NEW.budget_currency IS NULL)
BEGIN
    SELECT RAISE(ABORT, 'projects: budget bounds must be ordered and carry a currency');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_duration_bucket_ins
BEFORE INSERT ON projects
WHEN NEW.duration_shape = 'bucket' AND NEW.delivery_days IS NOT NULL
BEGIN
    SELECT RAISE(ABORT, 'projects: bucket duration must not carry delivery_days');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_duration_bucket_upd
BEFORE UPDATE ON projects
WHEN NEW.duration_shape = 'bucket' AND NEW.delivery_days IS NOT NULL
BEGIN
    SELECT RAISE(ABORT, 'projects: bucket duration must not carry delivery_days');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_duration_unset_ins
BEFORE INSERT ON projects
WHEN NEW.duration_shape = 'unset' AND NEW.delivery_days IS NOT NULL
BEGIN
    SELECT RAISE(ABORT, 'projects: unset duration must not carry delivery_days');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_duration_unset_upd
BEFORE UPDATE ON projects
WHEN NEW.duration_shape = 'unset' AND NEW.delivery_days IS NOT NULL
BEGIN
    SELECT RAISE(ABORT, 'projects: unset duration must not carry delivery_days');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_client_identity_ins
BEFORE INSERT ON projects
WHEN NEW.client_identity_state IN ('anonymous', 'auth_gated')
 AND NEW.client_name IS NOT NULL AND NEW.client_name <> ''
BEGIN
    SELECT RAISE(ABORT, 'projects: withheld client identity must not carry client_name');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_client_identity_upd
BEFORE UPDATE ON projects
WHEN NEW.client_identity_state IN ('anonymous', 'auth_gated')
 AND NEW.client_name IS NOT NULL AND NEW.client_name <> ''
BEGIN
    SELECT RAISE(ABORT, 'projects: withheld client identity must not carry client_name');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_budget_shape_text_ins
BEFORE INSERT ON projects
WHEN (NEW.budget_shape = 'unset' AND NEW.budget IS NOT NULL)
    OR (NEW.budget_shape IN ('exact', 'range', 'hourly_range', 'qualitative') AND NEW.budget IS NULL)
BEGIN
    SELECT RAISE(ABORT, 'projects: budget text and budget_shape are incoherent');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_budget_shape_text_upd
BEFORE UPDATE ON projects
WHEN (NEW.budget_shape = 'unset' AND NEW.budget IS NOT NULL)
    OR (NEW.budget_shape IN ('exact', 'range', 'hourly_range', 'qualitative') AND NEW.budget IS NULL)
BEGIN
    SELECT RAISE(ABORT, 'projects: budget text and budget_shape are incoherent');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_enriched_contract_ins
BEFORE INSERT ON projects
WHEN NEW.enrichment_status = 'Enriched'
 AND ((NEW.budget IS NULL AND COALESCE(NEW.budget_shape, 'unknown') <> 'unset')
      OR NEW.project_status IS NULL
      OR (NEW.client_name IS NULL OR NEW.client_name = '')
         AND COALESCE(NEW.client_identity_state, 'unknown') NOT IN ('anonymous', 'auth_gated')
      OR NEW.enriched_at IS NULL
      OR (NEW.delivery_days IS NULL AND NEW.renewal_period IS NULL
          AND COALESCE(NEW.duration_shape, 'unknown') NOT IN ('recurring', 'bucket', 'unset')))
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
      OR NEW.enriched_at IS NOT OLD.enriched_at
      OR NEW.budget_shape IS NOT OLD.budget_shape
      OR NEW.client_identity_state IS NOT OLD.client_identity_state
      OR NEW.duration_shape IS NOT OLD.duration_shape)
 AND ((NEW.budget IS NULL AND COALESCE(NEW.budget_shape, 'unknown') <> 'unset')
      OR NEW.project_status IS NULL
      OR (NEW.client_name IS NULL OR NEW.client_name = '')
         AND COALESCE(NEW.client_identity_state, 'unknown') NOT IN ('anonymous', 'auth_gated')
      OR NEW.enriched_at IS NULL
      OR (NEW.delivery_days IS NULL AND NEW.renewal_period IS NULL
          AND COALESCE(NEW.duration_shape, 'unknown') NOT IN ('recurring', 'bucket', 'unset')))
BEGIN
    SELECT RAISE(ABORT, 'projects: Enriched row violates the detail contract');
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

CREATE TRIGGER IF NOT EXISTS trg_project_attributes_def_ins
BEFORE INSERT ON project_attributes
WHEN NOT EXISTS (
    SELECT 1
    FROM projects p
    JOIN source_attribute_definitions d
      ON d.source_id = p.source_id AND d.attribute_key = NEW.attribute_key
    WHERE p.project_id = NEW.project_id
)
BEGIN
    SELECT RAISE(ABORT, 'project_attributes: attribute_key missing from source_attribute_definitions');
END;

CREATE TRIGGER IF NOT EXISTS trg_project_attributes_def_upd
BEFORE UPDATE OF project_id, attribute_key ON project_attributes
WHEN NOT EXISTS (
    SELECT 1
    FROM projects p
    JOIN source_attribute_definitions d
      ON d.source_id = p.source_id AND d.attribute_key = NEW.attribute_key
    WHERE p.project_id = NEW.project_id
)
BEGIN
    SELECT RAISE(ABORT, 'project_attributes: attribute_key missing from source_attribute_definitions');
END;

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
