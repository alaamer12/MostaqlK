-- 0014_core_3nf_normalization.sql — zero-data-loss 3NF upgrade (core v13 -> v14)
--
-- Runs inside SchemaMigrationRunner.ExecuteStep, which disables PRAGMA foreign_keys
-- outside the step transaction and runs PRAGMA foreign_key_check before commit —
-- table rebuilds (DROP + RENAME) are only safe under that contract.
--
-- Changes:
--   1. projects.is_unread (personal UI state on a shared market entity) moves to
--      project_read_state(source_id, site_project_id, read_at_utc); a row exists only
--      for projects the user marked read. Unread = absence of a row.
--   2. project_skills gains PRIMARY KEY (project_id, name) + FK cascade + read index.
--   3. project_bidders.display_name (transitively determined by performers) is dropped;
--      performers is backfilled first so the new FK never orphans a bidder row.
--   4. user_bids.project_title / category (transitively determined by projects) dropped.
--   5. user_profile.completeness_missing_json (JSON array, 1NF violation) explodes into
--      user_profile_missing_fields(source_id, field_key).
--   6. projects gains ix_projects_source_id_project_id for source-scoped internal-id reads.

-- 1. Extract personal read state out of the market entity `projects`
CREATE TABLE IF NOT EXISTS project_read_state (
    source_id       TEXT NOT NULL,
    site_project_id INTEGER NOT NULL,
    read_at_utc     TEXT NOT NULL,
    PRIMARY KEY (source_id, site_project_id)
);

INSERT OR IGNORE INTO project_read_state (source_id, site_project_id, read_at_utc)
SELECT source_id, site_project_id, COALESCE(enriched_at, discovered_at)
FROM projects
WHERE is_unread = 0;

-- 2. Rebuild `projects` without `is_unread` (drop dependent triggers first, then recreate)
DROP TRIGGER IF EXISTS trg_projects_enriched_contract_ins;
DROP TRIGGER IF EXISTS trg_projects_enriched_contract_upd;
DROP TRIGGER IF EXISTS trg_projects_url_shape_ins;
DROP TRIGGER IF EXISTS trg_projects_url_shape_upd;
DROP TRIGGER IF EXISTS trg_projects_outbox_insert;
DROP TRIGGER IF EXISTS trg_projects_outbox_update;
DROP TRIGGER IF EXISTS trg_projects_outbox_delete;

CREATE TABLE projects_v14 (
    project_id          INTEGER PRIMARY KEY,
    source_id           TEXT NOT NULL,
    site_project_id     INTEGER NOT NULL,
    title               TEXT NOT NULL,
    url                 TEXT NOT NULL,
    client_name         TEXT,
    client_meta         TEXT,
    publish_time_number INTEGER,
    publish_time_text   TEXT,
    proposal_count      INTEGER,
    proposal_count_text TEXT,
    description         TEXT,
    budget              TEXT,
    project_type        TEXT,
    renewal_period      TEXT,
    delivery_days       INTEGER,
    project_status      TEXT,
    executor_name       TEXT,
    owner_id            INTEGER,
    enrichment_status   TEXT NOT NULL DEFAULT 'Pending',
    enrichment_error    TEXT,
    enrichment_error_at TEXT,
    discovered_at       TEXT NOT NULL,
    enriched_at         TEXT
);

INSERT INTO projects_v14 (
    project_id, source_id, site_project_id, title, url, client_name, client_meta,
    publish_time_number, publish_time_text, proposal_count, proposal_count_text,
    description, budget, project_type, renewal_period, delivery_days, project_status,
    executor_name, owner_id, enrichment_status, enrichment_error, enrichment_error_at,
    discovered_at, enriched_at
)
SELECT
    project_id, source_id, site_project_id, title, url, client_name, client_meta,
    publish_time_number, publish_time_text, proposal_count, proposal_count_text,
    description, budget, project_type, renewal_period, delivery_days, project_status,
    executor_name, owner_id, enrichment_status, enrichment_error, enrichment_error_at,
    discovered_at, enriched_at
FROM projects;

DROP TRIGGER IF EXISTS trg_project_attributes_def_ins;
DROP TRIGGER IF EXISTS trg_project_attributes_def_upd;
DROP TABLE projects;
ALTER TABLE projects_v14 RENAME TO projects;

CREATE UNIQUE INDEX IF NOT EXISTS ux_projects_source_site ON projects(source_id, site_project_id);
CREATE INDEX IF NOT EXISTS ix_projects_source_id_project_id ON projects(source_id, project_id);

-- 3. Rebuild `project_skills` with PK + FK + read index (deduplicating legacy rows)
CREATE TABLE project_skills_v14 (
    project_id INTEGER NOT NULL,
    name       TEXT NOT NULL,
    url        TEXT,
    PRIMARY KEY (project_id, name),
    FOREIGN KEY (project_id) REFERENCES projects(project_id) ON DELETE CASCADE
);

-- Deterministic dedup: when legacy duplicates disagree, keep the row with a url
-- (then the lowest rowid) so the survivor never depends on scan order.
INSERT OR IGNORE INTO project_skills_v14 (project_id, name, url)
SELECT s.project_id, s.name, s.url
FROM project_skills s
INNER JOIN projects p ON p.project_id = s.project_id
ORDER BY s.project_id, s.name, (s.url IS NULL), s.rowid;

DROP TABLE project_skills;
ALTER TABLE project_skills_v14 RENAME TO project_skills;

CREATE INDEX IF NOT EXISTS ix_project_skills_project_id ON project_skills(project_id);

-- 4. Backfill `performers` before dropping `project_bidders.display_name` (3NF)
INSERT OR IGNORE INTO performers (source_id, performer_key, display_name, last_seen_at)
SELECT b.source_id, b.performer_key, b.display_name, b.seen_at
FROM project_bidders b
WHERE NOT EXISTS (
    SELECT 1 FROM performers p
    WHERE p.source_id = b.source_id AND p.performer_key = b.performer_key
);

UPDATE performers
SET display_name = (
    SELECT b.display_name
    FROM project_bidders b
    WHERE b.source_id = performers.source_id
      AND b.performer_key = performers.performer_key
      AND b.display_name IS NOT NULL
      AND b.display_name <> ''
    ORDER BY b.seen_at DESC, b.rowid DESC
    LIMIT 1
)
WHERE display_name IS NULL OR display_name = '';

CREATE TABLE project_bidders_v14 (
    source_id       TEXT NOT NULL,
    site_project_id INTEGER NOT NULL,
    performer_key   TEXT NOT NULL,
    bid_amount      REAL,
    bid_text        TEXT,
    delivered_days  INTEGER,
    state           TEXT,
    seen_at         TEXT NOT NULL,
    PRIMARY KEY (source_id, site_project_id, performer_key),
    FOREIGN KEY (source_id, performer_key) REFERENCES performers(source_id, performer_key)
);

INSERT OR IGNORE INTO project_bidders_v14 (
    source_id, site_project_id, performer_key, bid_amount, bid_text, delivered_days, state, seen_at
)
SELECT source_id, site_project_id, performer_key, bid_amount, bid_text, delivered_days, state, seen_at
FROM project_bidders;

DROP TABLE project_bidders;
ALTER TABLE project_bidders_v14 RENAME TO project_bidders;

-- 5. Rebuild `user_bids` without transitive `project_title` / `category` (3NF)
CREATE TABLE user_bids_v14 (
    source_id         TEXT NOT NULL,
    site_project_id   INTEGER NOT NULL,
    my_bid_amount     REAL,
    agreed_deal_price REAL,
    outcome           TEXT,
    delivered_days    INTEGER,
    bid_created_at    TEXT,
    awarded_at        TEXT,
    PRIMARY KEY (source_id, site_project_id)
);

INSERT OR IGNORE INTO user_bids_v14 (
    source_id, site_project_id, my_bid_amount, agreed_deal_price, outcome,
    delivered_days, bid_created_at, awarded_at
)
SELECT source_id, site_project_id, my_bid_amount, agreed_deal_price, outcome,
       delivered_days, bid_created_at, awarded_at
FROM user_bids;

DROP TABLE user_bids;
ALTER TABLE user_bids_v14 RENAME TO user_bids;

-- 6. Explode `user_profile.completeness_missing_json` into 1NF table
CREATE TABLE IF NOT EXISTS user_profile_missing_fields (
    source_id TEXT NOT NULL,
    field_key TEXT NOT NULL,
    PRIMARY KEY (source_id, field_key),
    FOREIGN KEY (source_id) REFERENCES user_profile(source_id) ON DELETE CASCADE
);

INSERT OR IGNORE INTO user_profile_missing_fields (source_id, field_key)
SELECT up.source_id, CAST(j.value AS TEXT)
FROM user_profile up, json_each(up.completeness_missing_json) j
WHERE up.completeness_missing_json IS NOT NULL
  AND json_valid(up.completeness_missing_json)
  AND j.value IS NOT NULL
  AND TRIM(CAST(j.value AS TEXT)) <> '';

CREATE TABLE user_profile_v14 (
    source_id        TEXT NOT NULL,
    username         TEXT,
    display_name     TEXT,
    headline         TEXT,
    bio              TEXT,
    target_band      TEXT,
    availability     TEXT,
    usual_speed_days INTEGER,
    updated_at       TEXT NOT NULL,
    PRIMARY KEY (source_id)
);

INSERT INTO user_profile_v14 (
    source_id, username, display_name, headline, bio, target_band,
    availability, usual_speed_days, updated_at
)
SELECT source_id, username, display_name, headline, bio, target_band,
       availability, usual_speed_days, updated_at
FROM user_profile;

DROP TABLE user_profile;
ALTER TABLE user_profile_v14 RENAME TO user_profile;

-- 7. Recreate `trg_projects_enriched_contract_{ins,upd}` verbatim from
--    0011_add_enriched_contract_triggers.sql and `trg_projects_url_shape_{ins,upd}`
--    verbatim from 0012_add_project_url_shape_trigger.sql.
--    (Admin's AdminAnalyticsSchemaModule.OnAfterApply recreates `trg_projects_outbox_*`
--    without is_unread on every EnsureSchema pass.)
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
