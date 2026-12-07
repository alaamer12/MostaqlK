-- Schema step 10: per-project enrichment failure detail.
--
-- Until now a failed scrape left only discovery_backlog.last_error_code (a bare code, on a
-- table that is cleaned up) — the projects row itself kept enrichment_status='Pending' forever
-- with no way to ask "why did this one fail?". These two additive nullable columns hold the
-- last failure's one-line detail ("CODE: message", bounded) and its UTC timestamp; a
-- successful detail upsert clears both. Existing rows stay NULL until their next attempt.
ALTER TABLE projects ADD COLUMN enrichment_error TEXT;
ALTER TABLE projects ADD COLUMN enrichment_error_at TEXT;
