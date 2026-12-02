-- v6 -> v7: owners stop being keyed by owner_id alone.
--
-- The internal-id band scheme (SourceRegistry.ToInternalId) makes numeric ids disjoint per source,
-- but a numeric primary key made band disjointness the ONLY thing preventing one source's owner row
-- from being overwritten by another source's. The key becomes the composite (source_id, owner_id)
-- that the upserts already claim to arbitrate, and the v3 unique index becomes redundant with it.
-- No row changes identity, so projects.owner_id keeps resolving; reads and joins gain the source
-- predicate (ProjectRepository) because owner_id alone is no longer storage-unique.
--
-- Executable copy: Migration0007Sql in SqliteConnectionFactory.cs (keep the two byte-identical).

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
