# Migrations

Numbered schema steps for the `core` module, executed by `SchemaMigrationRunner.ApplyAll`
(via `SqliteConnectionFactory.EnsureSchema`) and tracked per-module in
`schema_module_migrations` with SHA-256 checksums. Each `.sql` file is embedded as a
resource (`EmbeddedResource Include="Infrastructure\Database\Migrations\*.sql"`) and loaded
by `CoreSchemaModule.Migrations` through `EmbeddedSqlLoader.LoadMigration` — the file itself
is the executable copy. A step runs only when the database sits below its version, inside
its own transaction — so re-runs are no-ops and a failed step leaves the version untouched.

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
| 11 | `0011_add_enriched_contract_triggers.sql` | Enforces the Enriched contract at the database layer: `trg_projects_enriched_contract_ins`/`_upd` abort any write that would leave `enrichment_status='Enriched'` without `budget`, `project_status`, a non-empty `client_name`, `enriched_at`, and either `delivery_days` or `renewal_period` (recurring contracts). The UPDATE trigger re-validates only on status transition or contract-column change, so unrelated writes and legacy rows are unaffected. The same triggers are duplicated at the foot of `0000_bootstrap_v10.sql` because fresh installs record all migrations without executing them. |
| 12 | `0012_add_project_url_shape_trigger.sql` | `trg_projects_url_shape_ins`/`_upd` reject `mostaql.com`/`nafezly.com` URLs that are not canonical `…/project/{id}-{slug}`; mirrored into the bootstrap. |
| 13 | `0013_add_saved_projects_and_profile_identity.sql` | `saved_projects` bookmark table (deliberately separate from `projects`) + `user_profile.{display_name,headline,bio}` so mobile stops duplicating `local_profile_*` keys. |
| 14 | `0014_core_3nf_normalization.sql` | Zero-data-loss 3NF rebuild (ADR-0020): `projects.is_unread` → `project_read_state`; `project_skills` PK `(project_id,name)` + cascade; `project_bidders.display_name` → `performers` (+FK); `user_bids.{project_title,category}` dropped; `user_profile.completeness_missing_json` → `user_profile_missing_fields`; `ix_projects_source_id_project_id`. Requires the runner's FK-off/`foreign_key_check` contract. |

Fresh installs never replay steps: the bootstrap script (`0000_bootstrap_v10.sql`, the
current-schema snapshot despite its historical name) lands the whole schema — including
objects added by later steps like the v11 triggers — and the numbered steps are recorded
as applied without running. **When a step adds schema objects, mirror them into the
bootstrap file too.**

Adding a step: create `NNNN_name.sql` here, register it in `CoreSchemaModule.Migrations`
via `EmbeddedSqlLoader.LoadMigration`, bump `CoreSchemaModule.SchemaVersion`, mirror any
new schema objects into `0000_bootstrap_v10.sql`, extend `apps/desktop/tools/DbMigrationTests`
with upgrade + fresh-install assertions, and update the table above.
