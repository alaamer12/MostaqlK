ALTER TABLE discovery_backlog ADD COLUMN status TEXT NOT NULL DEFAULT 'pending';
ALTER TABLE discovery_backlog ADD COLUMN last_error_code TEXT;
ALTER TABLE discovery_backlog ADD COLUMN last_error_at TEXT;
