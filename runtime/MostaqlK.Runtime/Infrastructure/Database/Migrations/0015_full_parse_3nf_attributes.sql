-- 0015_full_parse_3nf_attributes.sql — lossless full-parse 3NF attribute store (core v14 -> v15)
--
-- ADR-0022: every source persists 100% of displayed data. Canonical columns on
-- projects/owners keep their query-optimized projections; this migration adds
-- the generic attribute layer for every fact that has no dedicated column.
--
-- Design:
--   1. source_attribute_definitions — per-(source, key) catalog rows describing
--      section, label, value kind, and unit. Self-healing: writers upsert with
--      INSERT OR IGNORE so parser output defines the catalog.
--   2. project_attributes — value rows keyed by the internal projects.project_id,
--      carrying raw + normalized values and display ordinal for repeated keys.
--   3. owner_attributes — same shape keyed by owners(source_id, owner_id).
--
-- All three are pure 3NF: no JSON blobs, no repeating groups, every non-key
-- attribute functionally dependent on the full key. Value rows cascade with
-- their entity; definitions are never deleted by entity removal.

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
    ordinal         INTEGER NOT NULL DEFAULT 0 CHECK (ordinal >= 0),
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

-- Enforce definition catalog membership on project_attributes via the owning
-- project's source_id (project_attributes intentionally omits redundant source_id).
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
    ordinal         INTEGER NOT NULL DEFAULT 0 CHECK (ordinal >= 0),
    raw_value       TEXT,
    normalized_value TEXT,
    value_kind      TEXT NOT NULL,
    unit            TEXT,
    captured_at_utc TEXT NOT NULL,
    PRIMARY KEY (source_id, owner_id, attribute_key, ordinal),
    FOREIGN KEY (source_id, owner_id) REFERENCES owners (source_id, owner_id) ON DELETE CASCADE,
    FOREIGN KEY (source_id, attribute_key) REFERENCES source_attribute_definitions (source_id, attribute_key)
);

CREATE INDEX IF NOT EXISTS ix_owner_attributes_key
    ON owner_attributes (attribute_key, section);
