# Core SQLite 3NF Normalization Migration Plan (`core` v13 -> v14)

> **Status:** Ready for execution (Agent A handoff specification)
> **Base Branch:** `canary` -> create feature branch `feat/core-3nf-v14`
> **Companion Parallel Branch:** `feat/telegram` (Agent B — see
> `telegram-bot-plan.md`)
> **Merge Order:** **`feat/core-3nf-v14` merges to `canary` FIRST**, then
> `feat/telegram` rebases/merges onto `canary`.
> **Standards Enforced:** `/architecture` (Database Pillar — Dumb-Store SQLite
> Law), `/bugfree`, `/typing`, `SchemaParityGate`, `RepositoryOwnershipGate`,
> `DatabaseIsolationGate`, zero data loss across existing v13 databases.

---

## 1. Parallel-Agent Ownership Contract (Disjoint File Split)

Two agents execute in parallel — **never cross the boundary below:**

| Agent & Branch                                         | Exclusive File Ownership                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                         | Strictly Out of Scope (Do NOT Touch)                                                                                                                                                                                                                                                                                                                                                                                                                   |
| ------------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| **Agent A (`feat/core-3nf-v14`) — THIS PLAN**          | `runtime/MostaqlK.Runtime/Infrastructure/Database/**` (`0014_core_3nf_normalization.sql`, `CoreSchemaModule.cs`, `CoreSchemaCatalog.cs`, repositories)<br>`apps/admin/src/MostaqlK.Admin/Analytics/{AnalyticsPersistenceSchema,DuckDbAnalyticsProjection}.cs`<br>`apps/admin/src/MostaqlK.Admin/Persistence/AdminIngestionSchemaModule.cs` *(XML doc fix `version 6 -> 7` only)*<br>`apps/admin/tools/ParserTests/SchemaParityGate.cs`<br>`apps/desktop/tools/DbMigrationTests/**`<br>`apps/admin/tests/MostaqlK.Admin.Tests/SchemaMigrationTests.cs`<br>`apps/admin/tests/MostaqlK.Engine.Tests/**` *(repository/schema tests only)*<br>`docs/decisions/core-3nf-v14-migration.md`<br>`docs/architecture/db-architecture.md` *(remove stale `project_details` typo + document v14 core tables & `sv14`)*<br>`docs/reference/table-reference.md` | `apps/telegram/**`<br>`apps/admin/src/MostaqlK.Admin/Api/**`<br>`apps/admin/src/MostaqlK.Admin/Persistence/AdminPlatformApiSchemaModule.cs`<br>`apps/admin/src/MostaqlK.Admin/Persistence/AdminDatabaseMigrator.cs`<br>`packages/MostaqlK.Types/Brands/{Api*,Telegram*}.cs`<br>`packages/MostaqlK.Foundation/Core/FeatureFlags/**`<br>`docs/api/**`, `docs/features/telegram-bot.md`<br>Unrelated in-progress mobile UI/wiring changes in working tree |
| **Agent B (`feat/telegram`) — `telegram-bot-plan.md`** | `apps/telegram/**`, `apps/admin/src/MostaqlK.Admin/Api/**`, `AdminPlatformApiSchemaModule.cs`, `AdminDatabaseMigrator.cs`, `PlatformApi` brands, `/ff` flags, `docs/api/**`, `docs/features/telegram-bot.md`, `MostaqlK.Telegram.Tests/**`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                       | All `core` schema files, `CoreSchemaModule.cs`, `CoreSchemaCatalog.cs`, `0014_*.sql`, `DuckDbAnalyticsProjection.cs`, `SchemaParityGate.cs`                                                                                                                                                                                                                                                                                                            |

**Compatibility rule:** Keep all public C# repository method signatures
(`IProjectRepository`, `IProjectBidderRepository`, `IUserProfileRepository`,
etc.) **backward-compatible** so MAUI (`apps/desktop`, `apps/mobile`,
`packages/MostaqlK.Maui.Shared`) and Agent B's `apps/admin` reads require
**zero or minimal** call-site edits.

---

## 2. Grounded `core` v13 3NF Audit Table

Inspected directly in
`runtime/MostaqlK.Runtime/Infrastructure/Database/Migrations/0000_bootstrap_v10.sql`

+ `0011..0013` and `CoreSchemaCatalog.cs`.

*(Note on `project_details`: Neither MAUI nor Blazor has a `project_details`
table — both share the exact same `CoreSchemaModule` `projects` table. The sole
mention of `project_details` was a stale line in
`docs/architecture/db-architecture.md` §1, fixed in Phase 0 below.)*

| Table                 | Violation Type                                                                 | Exact Current Issue                                                                                                                                | v14 3NF Remediation                                                                                                                                                                                                                                                                                                 |
| --------------------- | ------------------------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **`projects`**        | Mixed concern (personal UI state on shared market entity) + missing read index | `is_unread INTEGER NOT NULL DEFAULT 1` lives on `projects` (unlike `saved_projects` extracted in v13). Also lacks `(source_id, project_id)` index. | Extract **`project_read_state(source_id, site_project_id, read_at_utc)`** (rows exist for read projects; backfill every `projects` row where `is_unread = 0`). Remove `is_unread` from `projects`. Add `ix_projects_source_id_project_id ON projects(source_id, project_id)`.                                       |
| **`project_skills`**  | Missing PK (allows duplicate rows) + missing read index                        | `(project_id, name, url)` has no `PRIMARY KEY` and no index on `project_id` (full-table scan per project).                                         | Rebuild with **`PRIMARY KEY (project_id, name)`**, `FOREIGN KEY (project_id) REFERENCES projects(project_id) ON DELETE CASCADE`, and **`ix_project_skills_project_id ON project_skills(project_id)`**. Deduplicate legacy rows via `INSERT OR IGNORE`.                                                              |
| **`project_bidders`** | **3NF transitive dependency**                                                  | `(source_id, performer_key)` already determines `display_name` in `performers`. Duplicating `display_name` here causes update anomalies.           | Backfill missing `performers(source_id, performer_key, display_name)` rows + fill `NULL` `performers.display_name` from `project_bidders.display_name`, then rebuild `project_bidders` **without `display_name`** and add `FOREIGN KEY (source_id, performer_key) REFERENCES performers(source_id, performer_key)`. |
| **`user_bids`**       | **3NF transitive dependency**                                                  | `(source_id, site_project_id)` determines `project_title` and `category` in `projects`.                                                            | Rebuild `user_bids` **without `project_title` and `category`**; C# reads `LEFT JOIN projects` on `(source_id, site_project_id)` with nullable fallback if a historical project was pruned.                                                                                                                          |
| **`user_profile`**    | **1NF violation**                                                              | `completeness_missing_json TEXT` stores a JSON string array instead of relational rows.                                                            | Create **`user_profile_missing_fields(source_id, field_key, PRIMARY KEY (source_id, field_key), FOREIGN KEY (source_id) REFERENCES user_profile(source_id) ON DELETE CASCADE)`**. Backfill via SQLite `json_each(completeness_missing_json)`. Rebuild `user_profile` without `completeness_missing_json`.           |

### Explicitly Documented Intentional Non-Changes (Do NOT Touch)

1. **`projects.client_name` & `projects.client_meta`:** Keep nullable
   pre-enrichment fallback columns. Listing pages often expose `client_name`
   before `owner_id` is scraped during enrichment, and
   `trg_projects_enriched_contract_{ins,upd}` enforces
   `client_name IS NOT NULL AND client_name <> ''`. Removing them would lose
   pre-enrichment data or break existing listing contracts. Document this
   explicitly in `docs/decisions/core-3nf-v14-migration.md`.
2. **`performers.fields_json` & `profile_snapshots.fields_json`:**
   Semi-structured schema-drift wire-payload catch-alls (not queryable
   relational entity attributes). Preserved intentionally per `de-pipeline` /
   lossless capture.
3. **`assets`:** Already normalized (`asset_id PK`,
   `FK -> projects(project_id)`). Leave untouched unless a verified bug is
   found.

---

## 3. Phase 0 — Documentation First (Before Editing Code)

| Path                                       | Action                                                                                                                                                                                                                                                                                                                                                |
| ------------------------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `docs/decisions/core-3nf-v14-migration.md` | **Create ADR:** record every 3NF change above, legacy data backfill strategy, intentional non-changes (`client_name`, `fields_json`), rollback safety via `sv13` backup isolation, and the `feat/core-3nf-v14` -> `canary` merge order.                                                                                                               |
| `docs/architecture/db-architecture.md`     | **Update:** remove the stale `project_details` table reference in §1 so MAUI and Admin docs match `CoreSchemaModule` 1:1; document v14 tables (`project_read_state`, `user_profile_missing_fields`) and `sv14` isolation. *(Keep edits strictly to core sections; Agent B appends `apps/telegram` & `AdminPlatformApiSchemaModule` rows separately.)* |
| `docs/reference/table-reference.md`        | **Update:** reflect v14 columns, PKs, FKs, and new indexes (`ix_projects_source_id_project_id`, `ix_project_skills_project_id`).                                                                                                                                                                                                                      |

---

## 4. Phase 1 — Safe Zero-Data-Loss SQLite Migration (`0014_core_3nf_normalization.sql`)

### 4.1 File Placement & Registration

1. Create
   `runtime/MostaqlK.Runtime/Infrastructure/Database/Migrations/0014_core_3nf_normalization.sql`.
2. Verify it is embedded as an `EmbeddedResource` in
   `runtime/MostaqlK.Runtime/MostaqlK.Runtime.csproj` (check wildcard vs
   explicit list!).
3. Register version `14` (`"core_3nf_normalization"`) in
   `runtime/MostaqlK.Runtime/Infrastructure/Database/Schema/CoreSchemaModule.cs`
   and bump `SchemaVersion` from `13` to **`14`**.
4. Update
   `runtime/MostaqlK.Runtime/Infrastructure/Database/Schema/CoreSchemaCatalog.cs`:
   remove `Col("is_unread")` from `ProjectsColumns`.
5. Update `0000_bootstrap_v10.sql` **ONLY** if repository tests mandate
   bootstrap parity with v14 — check `SchemaMigrationRunner` and
   `SchemaParityGate` first! *(Never break existing v10->v14 replay; if
   `BootstrapSql` must stay at v10, leave `0000_bootstrap_v10.sql` untouched
   and verify `0011..0014` run cleanly on fresh installs.)*

### 4.2 Exact Transactional Migration Pattern (Dumb-Store SQLite Law)

No `datetime('now')` in **new** repositories (in SQL backfill, use
`COALESCE(discovered_at, '1970-01-01T00:00:00.0000000Z')` or pass UTC ISO-8601
`"O"` via C# `OnAfterApply` when exact migration time is preferred). Execute in
strict order:

```sql
-- 0014_core_3nf_normalization.sql — zero-data-loss 3NF upgrade (core v13 -> v14)
-- NOTE: Verify whether SchemaMigrationRunner wraps each migration inside a transaction
--       and how PRAGMA foreign_keys is managed BEFORE adding/removing BEGIN/COMMIT here!
--       In SQLite, PRAGMA foreign_keys = OFF is a NO-OP inside an active transaction.

-- 1. Extract personal UI state out of market entity `projects`
CREATE TABLE IF NOT EXISTS project_read_state (
    source_id       TEXT NOT NULL,
    site_project_id INTEGER NOT NULL,
    read_at_utc     TEXT NOT NULL,
    PRIMARY KEY (source_id, site_project_id)
);

INSERT OR IGNORE INTO project_read_state (source_id, site_project_id, read_at_utc)
SELECT source_id, site_project_id, COALESCE(enriched_at, discovered_at)
FROM projects
WHERE is_unread = 0;

-- 2. Rebuild `projects` without `is_unread` (drop dependent triggers first, then recreate)
DROP TRIGGER IF EXISTS trg_projects_enriched_contract_ins;
DROP TRIGGER IF EXISTS trg_projects_enriched_contract_upd;
DROP TRIGGER IF EXISTS trg_projects_url_shape_ins;
DROP TRIGGER IF EXISTS trg_projects_url_shape_upd;
DROP TRIGGER IF EXISTS trg_projects_outbox_insert;
DROP TRIGGER IF EXISTS trg_projects_outbox_update;
DROP TRIGGER IF EXISTS trg_projects_outbox_delete;

CREATE TABLE projects_v14 (
    project_id          INTEGER PRIMARY KEY,
    source_id           TEXT NOT NULL,
    site_project_id     INTEGER NOT NULL,
    title               TEXT NOT NULL,
    url                 TEXT NOT NULL,
    client_name         TEXT,
    client_meta         TEXT,
    publish_time_number INTEGER,
    publish_time_text   TEXT,
    proposal_count      INTEGER,
    proposal_count_text TEXT,
    description         TEXT,
    budget              TEXT,
    project_type        TEXT,
    renewal_period      TEXT,
    delivery_days       INTEGER,
    project_status      TEXT,
    executor_name       TEXT,
    owner_id            INTEGER,
    enrichment_status   TEXT NOT NULL DEFAULT 'Pending',
    enrichment_error    TEXT,
    enrichment_error_at TEXT,
    discovered_at       TEXT NOT NULL,
    enriched_at         TEXT
);

INSERT INTO projects_v14 (
    project_id, source_id, site_project_id, title, url, client_name, client_meta,
    publish_time_number, publish_time_text, proposal_count, proposal_count_text,
    description, budget, project_type, renewal_period, delivery_days, project_status,
    executor_name, owner_id, enrichment_status, enrichment_error, enrichment_error_at,
    discovered_at, enriched_at
)
SELECT
    project_id, source_id, site_project_id, title, url, client_name, client_meta,
    publish_time_number, publish_time_text, proposal_count, proposal_count_text,
    description, budget, project_type, renewal_period, delivery_days, project_status,
    executor_name, owner_id, enrichment_status, enrichment_error, enrichment_error_at,
    discovered_at, enriched_at
FROM projects;

DROP TABLE projects;
ALTER TABLE projects_v14 RENAME TO projects;

CREATE UNIQUE INDEX IF NOT EXISTS ux_projects_source_site ON projects(source_id, site_project_id);
CREATE INDEX IF NOT EXISTS ix_projects_source_id_project_id ON projects(source_id, project_id);

-- 3. Rebuild `project_skills` with PK + FK + read index (deduplicating legacy rows)
CREATE TABLE project_skills_v14 (
    project_id INTEGER NOT NULL,
    name       TEXT NOT NULL,
    url        TEXT,
    PRIMARY KEY (project_id, name),
    FOREIGN KEY (project_id) REFERENCES projects(project_id) ON DELETE CASCADE
);

INSERT OR IGNORE INTO project_skills_v14 (project_id, name, url)
SELECT s.project_id, s.name, s.url
FROM project_skills s
INNER JOIN projects p ON p.project_id = s.project_id;

DROP TABLE project_skills;
ALTER TABLE project_skills_v14 RENAME TO project_skills;

CREATE INDEX IF NOT EXISTS ix_project_skills_project_id ON project_skills(project_id);

-- 4. Backfill `performers` before dropping `project_bidders.display_name` (3NF)
INSERT OR IGNORE INTO performers (source_id, performer_key, display_name, last_seen_at)
SELECT b.source_id, b.performer_key, b.display_name, b.seen_at
FROM project_bidders b
WHERE NOT EXISTS (
    SELECT 1 FROM performers p
    WHERE p.source_id = b.source_id AND p.performer_key = b.performer_key
);

UPDATE performers
SET display_name = (
    SELECT b.display_name
    FROM project_bidders b
    WHERE b.source_id = performers.source_id
      AND b.performer_key = performers.performer_key
      AND b.display_name IS NOT NULL
      AND b.display_name <> ''
    ORDER BY b.seen_at DESC
    LIMIT 1
)
WHERE display_name IS NULL OR display_name = '';

CREATE TABLE project_bidders_v14 (
    source_id       TEXT NOT NULL,
    site_project_id INTEGER NOT NULL,
    performer_key   TEXT NOT NULL,
    bid_amount      REAL,
    bid_text        TEXT,
    delivered_days  INTEGER,
    state           TEXT,
    seen_at         TEXT NOT NULL,
    PRIMARY KEY (source_id, site_project_id, performer_key),
    FOREIGN KEY (source_id, performer_key) REFERENCES performers(source_id, performer_key)
);

INSERT OR IGNORE INTO project_bidders_v14 (
    source_id, site_project_id, performer_key, bid_amount, bid_text, delivered_days, state, seen_at
)
SELECT source_id, site_project_id, performer_key, bid_amount, bid_text, delivered_days, state, seen_at
FROM project_bidders;

DROP TABLE project_bidders;
ALTER TABLE project_bidders_v14 RENAME TO project_bidders;

-- 5. Rebuild `user_bids` without transitive `project_title` / `category` (3NF)
CREATE TABLE user_bids_v14 (
    source_id         TEXT NOT NULL,
    site_project_id   INTEGER NOT NULL,
    my_bid_amount     REAL,
    agreed_deal_price REAL,
    outcome           TEXT,
    delivered_days    INTEGER,
    bid_created_at    TEXT,
    awarded_at        TEXT,
    PRIMARY KEY (source_id, site_project_id)
);

INSERT OR IGNORE INTO user_bids_v14 (
    source_id, site_project_id, my_bid_amount, agreed_deal_price, outcome,
    delivered_days, bid_created_at, awarded_at
)
SELECT source_id, site_project_id, my_bid_amount, agreed_deal_price, outcome,
       delivered_days, bid_created_at, awarded_at
FROM user_bids;

DROP TABLE user_bids;
ALTER TABLE user_bids_v14 RENAME TO user_bids;

-- 6. Explode `user_profile.completeness_missing_json` into 1NF table
CREATE TABLE IF NOT EXISTS user_profile_missing_fields (
    source_id TEXT NOT NULL,
    field_key TEXT NOT NULL,
    PRIMARY KEY (source_id, field_key),
    FOREIGN KEY (source_id) REFERENCES user_profile(source_id) ON DELETE CASCADE
);

INSERT OR IGNORE INTO user_profile_missing_fields (source_id, field_key)
SELECT up.source_id, CAST(j.value AS TEXT)
FROM user_profile up, json_each(up.completeness_missing_json) j
WHERE up.completeness_missing_json IS NOT NULL
  AND json_valid(up.completeness_missing_json)
  AND j.value IS NOT NULL
  AND TRIM(CAST(j.value AS TEXT)) <> '';

CREATE TABLE user_profile_v14 (
    source_id        TEXT NOT NULL,
    username         TEXT,
    display_name     TEXT,
    headline         TEXT,
    bio              TEXT,
    target_band      TEXT,
    availability     TEXT,
    usual_speed_days INTEGER,
    updated_at       TEXT NOT NULL,
    PRIMARY KEY (source_id)
);

INSERT INTO user_profile_v14 (
    source_id, username, display_name, headline, bio, target_band,
    availability, usual_speed_days, updated_at
)
SELECT source_id, username, display_name, headline, bio, target_band,
       availability, usual_speed_days, updated_at
FROM user_profile;

DROP TABLE user_profile;
ALTER TABLE user_profile_v14 RENAME TO user_profile;

-- 7. Recreate `trg_projects_enriched_contract_{ins,upd}` and `trg_projects_url_shape_{ins,upd}`
--    verbatim from 0011_add_enriched_contract_triggers.sql and 0012_add_project_url_shape_trigger.sql!
--    (Admin's `AdminAnalyticsSchemaModule.OnAfterApply` recreates `trg_projects_outbox_*`.)
```

> **CRITICAL CHECK BEFORE WRITING `0014`:**
>
> 1. Inspect `SchemaMigrationRunner.cs` to verify whether it disables
> `PRAGMA foreign_keys` outside the migration transaction before dropping
> `projects`! Dropping `projects` with `PRAGMA foreign_keys = ON` fails on
> `project_snapshots` / `lifecycle_events` / `admin_project_state` / `assets`
> FKs. If `SchemaMigrationRunner` does not handle `foreign_keys = OFF` outside
> the transaction, add explicit pre/post FK toggle support in
> `SchemaMigrationRunner` for table-rebuild migrations (and ALWAYS run
> `PRAGMA foreign_key_check;` right after re-enabling `foreign_keys = ON` —
> abort/rollback if any row is returned!).
> 2. Verify `trg_projects_outbox_*` are recreated identically by
> `AnalyticsPersistenceSchema.EnsureAsync(...)` right after `CoreSchemaModule`
> upgrades in `AdminDatabaseMigrator` (remember `AdminAnalyticsSchemaModule`
> runs after `core` only on first install unless `OnAfterApply` is idempotent
> on upgrade!). Check this carefully and test an **existing v13 Admin DB
> upgrade**!
> 3. **Preserve `sv13` backup safety:** Check `AppPaths` / `sv{N}` startup copy
> logic so upgrading creates `mostaqlk.sv14.db` copied from `mostaqlk.sv13.db`,
> leaving the original `sv13` file completely untouched as an instant rollback
> point.

---

## 5. Phase 2 — Repositories, Admin Analytics & Parity Gate Updates

1. **`ProjectRepository.cs`**
   (`runtime/MostaqlK.Runtime/Infrastructure/Database/`):
   + Replace `projects.is_unread` reads with
     `CASE WHEN prs.site_project_id IS NULL THEN 1 ELSE 0 END AS is_unread` via
     `LEFT JOIN project_read_state prs ON prs.source_id = p.source_id AND
     prs.site_project_id = p.site_project_id`.
   + Replace `MarkRead` / `MarkUnread` writes with `INSERT OR IGNORE` /
     `DELETE` on `project_read_state` (using `CanonicalTimestamp.NowUtcIso()`).
   + Keep `IProjectRepository` public method signatures unchanged.
   + Update `RepositoryOwnershipGate.cs` core tables list to include
     `project_read_state` and `user_profile_missing_fields` so ownership rules
     stay airtight!
2. **`ProjectBidderRepository.cs`** (and any raw SQL referencing
   `project_bidders.display_name`):
   + `INSERT`/`UPDATE` `performers` first (or upsert `display_name` on
     `performers`), then write `project_bidders` without `display_name`.
   + `SELECT` joins `performers` (`COALESCE(pf.display_name, '')`).
3. **`UserBidRepository.cs` / `user_bids` queries:**
   + Remove `project_title`/`category` writes; `LEFT JOIN projects` on
     `(source_id, site_project_id)` on read.
4. **`UserProfileRepository.cs`:**
   + Read/write `user_profile_missing_fields` atomically inside the same
     `DbWriteContext` transaction as `user_profile` (replace rows with `DELETE`
     + `INSERT OR IGNORE` inside transaction; expose the exact same C# list
     property on the domain model).
5. **Admin Analytics & Gates:**
   + `apps/admin/src/MostaqlK.Admin/Analytics/AnalyticsPersistenceSchema.cs`:
     remove `is_unread` from `trg_projects_outbox_{insert,update,delete}` and
     payload JSON if present; ensure `EnsureAsync` safely recreates dropped
     triggers on v13 -> v14 upgrade.
   + `apps/admin/src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.cs`:
     update `CurrentProjectionColumns` to match
     `CoreSchemaCatalog.ProjectsColumns` (no `is_unread`).
   + `apps/admin/tools/ParserTests/SchemaParityGate.cs`: verify 1:1 parity
     across `CoreSchemaCatalog`, outbox triggers, DuckDB, and
     `IngestionSchema`.
   + `apps/admin/src/MostaqlK.Admin/Persistence/AdminIngestionSchemaModule.cs`:
     fix XML doc comment `version 6` -> `version 7`.
6. **Grep sweep across repo for stale SQL columns:**
   + Search all `.cs` and `.sql` files for `is_unread`,
     `project_bidders.*display_name`, `user_bids.*project_title`,
     `user_bids.*category`, `completeness_missing_json` — update every direct
     SQL reference cleanly (zero dead column reads!).
   + Verify `AdminIngestionStore.cs` does not write `projects.is_unread`.

---

## 6. Phase 3 — Zero-Data-Loss Migration Verification & Tests

1. **Extend `apps/desktop/tools/DbMigrationTests/` and
   `apps/admin/tests/MostaqlK.Admin.Tests/SchemaMigrationTests.cs`:**
   + Construct a **real v13 SQLite database** seeded with:
     + 10 `projects` (5 read `is_unread = 0`, 5 unread `is_unread = 1`),
       enriched + pending, with `assets` and `admin_project_state` rows
       referencing them.
     + `project_skills` containing **duplicate `(project_id, name)` rows** AND
       verify skills count drops cleanly to unique count with zero lost
       distinct skills.
     + `project_bidders` containing both a known performer AND an **orphan
       `performer_key` missing from `performers`** plus a `performers` row
       whose `display_name` is `NULL`.
     + `user_bids` rows (both linked to existing `projects` and 1 historical
       row whose project was pruned).
     + `user_profile` row with
       `completeness_missing_json = '["bio","headline"]'` AND 1 row with `NULL`
       / invalid JSON string (confirm zero crash on malformed legacy JSON!).
   + Execute full v13 -> v14 migration via `CoreSchemaModule` +
     `AdminDatabaseMigrator`:
     + Assert `PRAGMA user_version == 14`.
     + Assert `PRAGMA foreign_key_check` returns **0 rows**.
     + Assert `project_read_state` has exact 5 read projects; unread projects
       remain unread (`LEFT JOIN`).
     + Assert `project_skills` PK rejects duplicate insert &
       `ix_project_skills_project_id` exists in `sqlite_master`
       (`EXPLAIN QUERY PLAN` uses index!).
     + Assert `ix_projects_source_id_project_id` exists in `sqlite_master`.
     + Assert `performers` contains the backfilled orphan performer with
       `display_name` intact and `NULL` name filled.
     + Assert `user_profile_missing_fields` contains `('bio')` and
       `('headline')`.
     + Assert all 4 core triggers (`trg_projects_enriched_contract_*`,
       `trg_projects_url_shape_*`) AND all 3 `trg_projects_outbox_*` triggers
       exist and fire properly!
     + Assert **second boot is 100% idempotent** and `projects_fts` rebuild
       succeeds.
     + Assert original `sv13` file untouched when `sv14` copy migrates.
2. **Run commands (PowerShell):**

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1 -Quick
   dotnet run --project apps/desktop/tools/DbMigrationTests
   dotnet test apps/admin/tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj
   dotnet test apps/admin/tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj
   ```

---

## 7. Phase 4 — Merge Protocol with `feat/telegram` (Conflict Prediction & Resolution)

| Step  | Action                                                                                                  | Expected Conflicts & Exact Resolution                                                                                                                                                                                                                                                                                                                                                                                                 |
| ----- | ------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **1** | Merge **`feat/core-3nf-v14` -> `canary`** first, verify `quality-gate.ps1 -Quick` + `DbMigrationTests`. | Clean (no dependency on `feat/telegram`).                                                                                                                                                                                                                                                                                                                                                                                             |
| **2** | Rebase/merge **`feat/telegram` -> `canary`**.                                                           | **Zero conflicts** expected on `CoreSchemaModule.cs`, `0014_*.sql`, `CoreSchemaCatalog.cs`, `DuckDbAnalyticsProjection.cs`, `SchemaParityGate.cs`, `AdminDatabaseMigrator.cs`, `AdminPlatformApiSchemaModule.cs`, `apps/telegram/**`, and `apps/admin/Api/**`.                                                                                                                                                                        |
| **3** | Resolve the only 2–3 likely **additive** doc/store merge hunks:                                         | - `docs/architecture/db-architecture.md`: keep **both** Agent A's v14 core/removed-`project_details` edits **and** Agent B's `apps/telegram` + `AdminPlatformApiSchemaModule` rows.<br>- `AdminIngestionStore.cs`: keep Agent A's removal of `is_unread` (if touched) **and** Agent B's `INSERT OR IGNORE INTO api_enriched_feed` inside `CommitEnrichmentAsync`.<br>- `AGENTS.md`: keep both changelog/context lines if both edited. |
| **4** | Re-run full verification on merged `canary`:                                                            | `quality-gate.ps1 -Quick`, `DbMigrationTests`, `MostaqlK.Admin.Tests`, `MostaqlK.Telegram.Tests` (including `TG-E2E-04` and `H2`–`H6`), `MostaqlK.Engine.Tests`. Confirm `ix_projects_source_id_project_id` and `ix_project_skills_project_id` exist once (created by `0014_core_3nf_normalization.sql`).                                                                                                                             |
