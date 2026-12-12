-- Canonical project-URL enforcement at the database layer.
--
-- Both monitored sites address a project detail page as
--   https://{host}/project/{numeric-id}-{slug}
-- The slugless /project/{id} form is only a fetch redirect target the sites resolve
-- server-side; it is never the canonical address and must never be stored. This
-- trigger rejects any projects row whose url claims a real source host
-- (mostaql.com / nafezly.com) without the canonical shape. Fixture and mirror hosts
-- (example.invalid and friends) are exempt — the check keys on the real domains only.
--
-- The UPDATE trigger re-validates only when url or source_id actually changes, so
-- unrelated writes (is_unread, FTS refreshes, diagnostics) never trip it; legacy
-- slugless rows fail loudly the next time enrichment rewrites their address.
--
-- Shape verified: '/project/' must sit immediately after the host (position 20),
-- the first '-' must come after position 29 with an all-digit id segment before it,
-- and at least one slug character must follow the '-'. Slug charset rules live in
-- the UrlSlug brand — the database guards shape, the type system guards content.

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
