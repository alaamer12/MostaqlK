# Database & Storage Architecture

> Storage philosophy across SQLite (`mostaqlk.sv{N}.db` / `admin_live.db`), Admin DuckDB analytics projections, and Web PocketBase.
> Full legacy SQLite DDL reference: [`../reference/table-reference.md`](../reference/table-reference.md). Ownership contracts: [`relational_write_arbitration.md`](../contract/relational_write_arbitration.md) & [`schema_migration_ordering.md`](../contract/schema_migration_ordering.md).

## 1. Core SQLite Philosophy (Dumb Store)

- **Intelligence lives in C#, never in SQL.** Stored procedures, triggers, application views, generated/computed columns, JSON/JSONB columns (except the `settings` store legacy note), `RIGHT`/`FULL OUTER` joins, and implicit `ON CONFLICT DO UPDATE` upserts are prohibited.
- **Portable types:** `INTEGER` (IDs, counts, booleans `0`/`1` with `CHECK (col IN (0,1))`), `REAL` (decimals), `TEXT` (strings, enums with `CHECK`, UTC ISO-8601 `"O"` timestamps — never Unix integers or relative strings).
- **Parameterized queries only:** Only `QueryCompiler`'s whitelisted field/operator path assembles dynamic `WHERE` clauses.
- **Transaction discipline:** Enrichment writes (`projects` via `INSERT OR IGNORE`, `project_details`, `owners` via explicit upsert exception, `project_skills`, `assets`, `projects_fts`) commit inside one transaction before `InFlightTracker.MarkComplete`.

## 2. Modular Schema & Per-Version DB Isolation

- **Schema modules (`runtime/MostaqlK.Runtime/Infrastructure/Database/Schema/`):** `CoreSchemaModule` (managed by `SchemaMigrationRunner` and `schema_module_migrations`) installs and upgrades core SQLite tables (`projects`, `owners`, `project_details`, `skills`, `project_skills`, `assets`, `projects_fts`, `discovery_backlog`, `app_secrets`, `profile_snapshots`, `user_profile`, `project_bidders`, etc.). Admin registers `AdminIngestionSchemaModule` and `AdminAnalyticsSchemaModule` on top of the same runner.
- **Per-schema-version client DB isolation (`mostaqlk.sv{N}.db`):** Desktop/Mobile app databases isolate per schema version (`SchemaIsolationContract` / `DatabaseIsolationGate`), preventing an older build from corrupting a newer canary schema and ensuring canary/stable channels remain strictly isolated.
- **Band-keyed cross-source identity (`ADR-0016`):** Each `ISourceModule` declares a disjoint `InternalIdBand` (`Mostaql = 0`, `Nafezly = 1_000_000_000_000`) enforced by `SourceRegistry` so numeric IDs never collide across platforms, keyed with `source_id` (`SourceProjectId`).
- **Serialized local writes (`DbWriteContext` + `WritePolicies`):** Concurrent UI edits and background pipelines serialize through guarded write contexts with `WAL` journal mode, `foreign_keys = ON`, `busy_timeout = 5000`, and `synchronous = NORMAL`.

## 3. Host-Specific Stores

- **Admin (`apps/admin`):** `admin_live.db` (authoritative operational SQLite), `identity.db` (ASP.NET Identity), `hangfire.db` (`SingleReplicaSQLiteStorage` with `FullMutex`), plus rebuildable `analytics.duckdb` projections and Parquet archives (reads/exports return `503` while a rebuild runs per `ADR-0019`).
- **Web (`apps/web`):** Standalone PocketBase `0.40.6` SQLite (`pb_data/data.db`) with JavaScript migrations (`pb_migrations/`) and structural validation hooks (`pb_hooks/validation.pb.js`), zero shared schema with `.NET`.
