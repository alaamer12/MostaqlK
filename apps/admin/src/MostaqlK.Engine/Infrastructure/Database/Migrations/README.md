# Migrations

Numbered schema steps tracked via `PRAGMA user_version`, executed by the stepwise runner in
`SqliteConnectionFactory.EnsureSchema`. Each `.sql` file here is the readable reference copy;
the executable copy is the matching `MigrationNNNN_*Sql` constant in that class (keep the two
byte-identical). A step runs only when the database sits exactly at its predecessor version,
inside its own transaction, and `user_version` is written after the last step — so re-runs are
no-ops, a failed step leaves the version untouched, and a file newer than this build still
throws `DatabaseSchemaException` (no silent best-effort drift).

| Version | File | What it does |
|---------|------|--------------|
| 1 (bootstrap) | `0001_initial_schema.sql` (historical reference) | V1 tables: `projects` (write-once rows), `owners` (selective-update stats), `project_skills`, `assets` (metadata only), `discovery_backlog`, `projects_fts` (standalone FTS5 kept in sync explicitly by `ProjectRepository`). |
| 2 | `0002_add_source_identity.sql` | Source identity: `source_id` + `site_project_id` on `projects`, `source_id` on `owners`/`discovery_backlog`, unique `(source_id, site_project_id)`. Mostaql's internal-id band is 0, so existing rowids (and every child/FTS reference to them) stay valid untouched. |
| 3 | `0003_add_source_unique_keys.sql` | Enforces composite identity in storage: unique `(source_id, owner_id)` on owners; backlog rebuilt keyed `(source_id, project_id)` — band disjointness alone must not be the only guard against cross-source overwrite. |
| 4 | `0004_add_executor.sql` | Adds the nafezly-only `executor_name` column on `projects` (منفذ المشروع). Additive nullable `TEXT`; no rebuild/drop, FTS untouched (the UI never searches executors). Existing rows keep NULL; enrichment fills it going forward. |
| 5 | `0005_add_client_meta.sql` | Adds `client_meta` on `projects` — the listing owner sub-line (nafezly country, e.g. "مصر") persisted next to `client_name`. Additive nullable `TEXT`. |
| 6 | `0006_add_backlog_outcome.sql` | Backlog work items gain a durable `status` (pending/retryable/failed) plus `last_error_code`/`last_error_at`, so a crashed run resumes instead of re-driving the same failure. Existing rows stay `pending`. |
| 7 | `0007_owners_composite_key.sql` | `owners` is keyed by `(source_id, owner_id)` instead of `owner_id` alone, so a numeric collision between sources cannot overwrite a row, and the v3 unique index folds into the primary key. Reads/joins carry `source_id`. |
| 8 | `0008_add_competitor_analysis.sql` | v4 competitor analysis: `profile_snapshots` (append-only per crawl, `ok=1` read filter, last-20-per-source), `user_profile` + `user_profile_tags` (structured skills/interests, one row per source), `performers`, `project_bidders`, `user_bids`. Every table carries explicit `source_id` + composite natural key; no score column (R4.12 derives it); `fields_json` is public facts only. Additive only. |
| 9 | `0009_add_project_type.sql` | Adds `project_type` («نوع المشروع»: مبلغ ثابت / عقد متجدد) and `renewal_period` («يتجدد كل») on `projects` — mostaql's recurring-contracts meta rows. Additive nullable `TEXT`, verbatim scraped values; existing rows stay NULL until re-enriched. |
| 10 | `0010_add_enrichment_error.sql` | Adds `enrichment_error` (bounded one-line "CODE: message" of the last scrape failure) and `enrichment_error_at` (UTC) on `projects`, so a failed project is diagnosable from its own row. Additive nullable `TEXT`; a successful detail upsert clears both. |

Fresh installs never replay steps: `InitialSchemaSql` (version 0) already lands at the current
`CurrentSchemaVersion`, and the numbered steps only run for databases that predate it.

Adding a step: create `NNNN_name.sql` here, add the matching constant + `else if
(currentVersion == N-1)` branch in `EnsureSchema`, bump `CurrentSchemaVersion`, extend
`apps/maui/tools/DbMigrationTests` with an upgrade assertion, and update the table above.
