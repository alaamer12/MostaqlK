# Database & Storage Architecture

> Dumb-store SQLite discipline, independent per-host local databases
> (`apps/desktop`, `apps/mobile`, `apps/admin`), modular schema migrations,
> Admin DuckDB projections, and Web PocketBase isolation.
> DDL reference:
> [`../reference/table-reference.md`](../reference/table-reference.md) ·
> Ownership contracts:
> [`relational_write_arbitration.md`](../contract/relational_write_arbitration.md)
> & [`schema_migration_ordering.md`](../contract/schema_migration_ordering.md)
> · Seams: [`seams-architecture.md`](seams-architecture.md) · Gates:
> [`gates-architecture.md`](gates-architecture.md).

---

## 1. Dumb-Store SQLite Law

- **Intelligence lives in C#, never in SQL:** Stored procedures,
  computed/generated columns, `RIGHT`/`FULL OUTER` joins, implicit
  `ON CONFLICT DO UPDATE` upserts, and SQLite `datetime('now')` calls inside
  repositories (`BugfreeLayerAndGuardGate`) are prohibited.
- **Portable Column Types:**
  - `INTEGER`: IDs, counts, booleans (`0`/`1` with `CHECK (col IN (0, 1))`)
  - `REAL`: calibrated scores / rates
  - `TEXT`: strings, enums with `CHECK`, and invariant UTC ISO-8601 `"O"`
    timestamps (`UtcInstant` / `CanonicalTimestamp`, never Unix epoch integers
    or localized dates)
- **Write-Once Client Archive:** Watcher enrichment inserts projects via
  `INSERT OR IGNORE` (`projects`, `project_skills`, `assets`, `projects_fts`)
  inside one transaction before marking `InFlightTracker.MarkComplete`. Only
  `owners` rows update on repeat encounters (explicit upsert exception).
- **Parameterized Queries Only:** Dynamic `WHERE` clauses compile exclusively
  through `QueryCompiler`'s whitelisted field/operator registry.

---

## 2. Independent Per-Host Databases (Zero Cross-App Sync)

Per
[`desktop-mobile-host-split.md`](../decisions/desktop-mobile-host-split.md),
every host owns a completely independent local database:

| Host                                          | Primary Store                                                          | Path & Channel Isolation                                                                                | Sync With Sibling Hosts                             |
| --------------------------------------------- | ---------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------- | --------------------------------------------------- |
| **`apps/desktop`** (`Windows`, `MacCatalyst`) | SQLite `mostaqlk.sv{N}.db`                                             | `%LocalAppData%\MostaqlK[.Canary]\Data\mostaqlk.sv{N}.db` (`ChannelIdentity`)                           | **None**                                            |
| **`apps/mobile`** (`Android`, `iOS`)          | SQLite `mostaqlk.sv{N}.db`                                             | Sandbox `FileSystem.AppDataDirectory / ChannelIdentity.AppName / Data / mostaqlk.sv{N}.db` (Wave 2 fix) | **None** — independent local archive & pipeline     |
| **`apps/admin`** (`Headless`)                 | `admin_live.db` + `identity.db` + `hangfire.db` + `analytics.duckdb`   | `AdminOptions.DataRoot` (Docker `/data` volume or local `.data`)                                        | **None**                                            |
| **`apps/telegram`** (`Headless` bot)          | SQLite `telegram.sv{N}.db` (`TelegramBotSchemaModule`, `telegram.bot`) | `MOSTAQLK_TG_DATA_ROOT` channel-isolated root                                                           | **None** — consumes admin Platform API v1 over HTTP |
| **`apps/web`** (`Astro SSR`)                  | PocketBase `pb_data/data.db`                                           | Managed by PocketBase (`pb_migrations/` + `pb_hooks/`)                                                  | **None**                                            |

- **Schema-Version File Isolation (`sv{N}`):** Client DB filenames include
  `CoreSchemaModule.SchemaVersion` (`mostaqlk.sv{N}.db`; `sv16` since the core
  v16 medallion polymorphic projection), ensuring an older `main` binary can never open or
  corrupt a newer `canary` database (`DatabaseIsolationGate`).
  `SchemaVersionedDatabasePath.Resolve` MOVES the previous `sv{N-1}` file to
  `sv{N}` before migrating — rollback is a manual rename back, not a preserved
  copy.

---

## 3. Modular Schema, Cross-Source Identity & Write Arbitration

1. **Modular Migrations (`ISchemaModule`):** `SchemaMigrationRunner` orders
   schema modules topologically (`CoreSchemaModule` in `runtime/`, plus
   `AdminIngestionSchemaModule`, `AdminAnalyticsSchemaModule`, and
   `AdminPlatformApiSchemaModule` (`admin.platform_api`) in `apps/admin`,
   `TelegramBotSchemaModule` (`telegram.bot`) in `apps/telegram`), and
   `TransportStateSchemaModule` (`runtime.transport_state` v1, in
   `runtime/`), tracks
   checksums in `schema_module_migrations`, and verifies
   `PRAGMA foreign_key_check` (`SchemaParityGate` + `DbMigrationTests`).
2. **Band-Keyed Cross-Source Identity (`ADR-0016`):** Each `ISourceModule`
   declares a disjoint `InternalIdBand` (`Mostaql = 0`,
   `Nafezly = 1_000_000_000_000`) validated at startup by `SourceRegistry`.
   Numeric IDs and `owners` rows (`(source_id, owner_id)`) never collide across
   platforms.
3. **Serialized Writes (`DbWriteContext` + `WritePolicies`):** UI preference
   writes and background enrichment transactions serialize through
   `DbWriteContext` with `WAL` mode, `foreign_keys = ON`,
   `busy_timeout = 5000`, and `synchronous = NORMAL`.
4. **Repository Ownership (`RepositoryOwnershipGate`):** Raw SQL
   `INSERT`/`UPDATE`/`DELETE` on the core tables is forbidden outside
   `runtime/Infrastructure/Database/` (and 5 declared Admin schema files).
5. **Core v14 — 3NF normalization:** `projects.is_unread` moved to
   `project_read_state(source_id, site_project_id, read_at_utc)` (a row exists
   only for read projects; unread is absence — every reader LEFT JOINs via
   `ProjectReadStateSql`); `project_skills` gained
   `PRIMARY KEY (project_id, name)` + `ON DELETE CASCADE`;
   `project_bidders.display_name` dropped in favor of `performers`;
   `user_bids.project_title`/`category` dropped (readers LEFT JOIN `projects`);
   `user_profile.completeness_missing_json` exploded into
   `user_profile_missing_fields(source_id, field_key)`; `projects` gained
   `ix_projects_source_id_project_id`. Migration
   `0014_core_3nf_normalization.sql` rebuilds tables, so
   `SchemaMigrationRunner.ExecuteStep` disables `PRAGMA foreign_keys` outside
   the step transaction and asserts `PRAGMA foreign_key_check` is clean before
   commit.
6. **Admin flag authority (`admin.feature_flags` v1):** The `/ff` scale
   upgrade adds `AdminFeatureFlagSchemaModule` — strict 3NF tables
   `ff_definitions`, `ff_targeting_rules` (NULL = wildcard, `CHECK`
   constraints), `ff_rule_capabilities` (junction), and `ff_overrides`
   (time-bounded kill switches) — all `INTEGER 0/1` with `CHECK`, UTC ISO-8601
   `"O"` timestamps, zero JSON rule blobs, `ON DELETE CASCADE` FKs verified by
   `PRAGMA foreign_key_check`. Flags never own feature data: OFF removes
   behavior, never schema.
7. **`runtime.transport_state` v1 — transport ladder hysteresis:**
   `source_transport_state(source_id PK, active_tier CHECK IN
   ('requests','cffi'), consecutive_blocks INTEGER >= 0, escalation_count
   INTEGER >= 0, escalated_at_utc, next_probe_at_utc, last_signal_kind,
   updated_at_utc)` persists the `Auto` ladder's de-escalation state per
   source (UTC ISO-8601 `"O"`, `DbWriteContext`). Rows for unknown/removed
   `source_id`s stay inert — startup never crashes on stale transport
   state. Owned by `ITransportLadderStateStore`
   (`SqliteTransportLadderStateStore`); see
   [`plugin-architecture.md`](plugin-architecture.md).
8. **Core v15 — lossless full-parse attributes (ADR-0022):**
   `source_attribute_definitions(source_id, attribute_key, …)`,
   `project_attributes(project_id → projects, attribute_key, section, ordinal,
   raw_value, normalized_value, value_kind, unit, captured_at_utc)` and
   `owner_attributes(source_id, owner_id → owners, …)` persist every scraped
   fact without a canonical column — pure 3NF, zero JSON blobs. Writers
   upsert definitions (`INSERT OR IGNORE`) and replace value rows inside the
   same `DbWriteContext` transaction as the canonical upsert; entity deletes
   cascade, definitions never do.
9. **Core v16 — Medallion Bronze/Silver projection (ADR-0023):** each source
   module registers a source-owned Bronze `ISchemaModule`
   (`source.mostaql`/`source.nafezly`/`source.upwork`/`source.elharefa`)
   under `sources/*/Persistence/` holding native 3NF tables that mirror the
   site's real domain (NULL for unset/auth-gated values, source-owned URL
   `CHECK`s, enum-code lookup tables). Silver `projects` gains polymorphic
   shape columns — `budget_shape`/`budget_min`/`budget_max`/`budget_currency`,
   `duration_shape`, `client_identity_state`, `bronze_synced_at_utc` — and the
   rigid v11 enriched-contract triggers are replaced by shape-consistent
   triggers that accept honest `unset`/`auth_gated`/`anonymous`/`bucket`
   rows; the source-hardcoded URL triggers move into the owning Bronze
   schemas. `BronzeSilverCoordinator` commits Bronze upsert → Silver
   projection → `0015` drift overflow → FTS/outbox atomically and replays
   Bronze → Silver offline via `ReprojectSourceAsync`. See
   [`../contract/medallion_bronze_silver_projection.md`](../contract/medallion_bronze_silver_projection.md).

---

## 4. Admin DuckDB & Web PocketBase Seams

- **Admin (`apps/admin`):** `admin_live.db` is the single operational truth;
  `analytics.duckdb` and Parquet exports are rebuildable read projections.
  During projection rebuilds, reads/exports return `503` (`ADR-0019`). Hangfire
  runs single-replica SQLite storage with `FullMutex`. Wave 4 burns down direct
  `SqliteConnection`/`Dapper` usage across the 14 Admin files currently outside
  `Persistence/`.
- **Web (`apps/web`):** PocketBase access and generated DTO types are sealed
  behind `lib/repositories/` + Anti-Corruption Layer mappers
  (`seams-architecture.md` §3–4).
