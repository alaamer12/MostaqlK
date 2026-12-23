-- Saved-projects bookmarks + user-profile identity fields.
--
-- saved_projects is a separate table (NOT a column on projects) on purpose:
-- SchemaParityGate enforces 1:1 parity between projects columns, the core schema
-- catalog, Admin IngestionSchema, and the DuckDB projection — a bookmark flag on
-- projects would have to be mirrored through all of them. A dedicated table keeps
-- the shared contract untouched while giving mobile a real, queryable bookmark set
-- that survives the Preferences.Default JSON bypass this replaces.
--
-- user_profile gains display_name/headline/bio so ProfilePage, ProfileEditPage and
-- OnboardingPage can stop duplicating local_profile_* keys in Preferences.Default —
-- one row per source, nullable so existing installs keep working.

CREATE TABLE IF NOT EXISTS saved_projects (
    source_id TEXT NOT NULL,
    site_project_id INTEGER NOT NULL,
    saved_at TEXT NOT NULL,
    PRIMARY KEY (source_id, site_project_id)
);
CREATE INDEX IF NOT EXISTS ix_saved_projects_saved_at ON saved_projects(saved_at DESC);

ALTER TABLE user_profile ADD COLUMN display_name TEXT;
ALTER TABLE user_profile ADD COLUMN headline TEXT;
ALTER TABLE user_profile ADD COLUMN bio TEXT;
