# Medallion Bronze/Silver Source-Owned 3NF Schemas & Zero-Data-Loss Migration Plan (`feat/sources-upwork-elharefa`)

> **Target Worktree & Branch:** `F:\Projects\Mobile\CSharp\MostaqlK-sources` · branch `feat/sources-upwork-elharefa` (audited at HEAD `6313e0d`).
> **Context:** Direct architectural follow-up to the 13 failed Elharefa jobs (`budgetFrom: 0, budgetTo: 0, currency: 1`) and companion to `ADR-0022` (`0015_full_parse_3nf_attributes.sql`).
> **Core Principle:** Each marketplace owns a **real, native 3NF Bronze schema** matching its *own* business domain (`source.mostaql`, `source.nafezly`, `source.upwork`, `source.elharefa`). The shared canonical `projects` / `owners` tables become a **polymorphic Silver projection** — never a rigid mold that forces fake strings, fake durations, or `Failed` states onto valid upstream jobs.
> **Status:** **Executed** — all phases landed on `feat/sources-upwork-elharefa` (through `d3bc90e`). Table names and column lists below are the *proposed* design; the as-built schema is authoritative in [`docs/architecture/table-reference.md`](docs/architecture/table-reference.md) §21 (Bronze) and migration `0016_medallion_canonical_projection.sql`. Known deltas: Bronze project tables shipped as `mostaql_jobs`, `nafezly_jobs`, `upwork_jobs`, `elharefa_projects` (not the `*_projects`/`elharefa_jobs` names sketched below).

---

## 0. Root-Cause Diagnosis (Audited on `feat/sources-upwork-elharefa` @ `6313e0d`)

### 0.1 Why the 13 Elharefa Jobs Failed (and the Systemic Distortion Across All 4 Sources)

The real defect is **not** a bug in Elharefa's API or sentinel handling — it is an **inverted data model**:

1. **Rigid Single-Mold Trigger in Core SQL:**
   - `runtime/MostaqlK.Runtime/Infrastructure/Database/Migrations/0014_core_3nf_normalization.sql:224-253` (and `0000_bootstrap_v10.sql:210-238`) enforce `trg_projects_enriched_contract_{ins,upd}` on the shared `projects` table, hardcoding **Mostaql v1's domain assumptions** onto *every* marketplace:
     - `NEW.budget IS NULL` → ABORT
     - `NEW.client_name IS NULL OR NEW.client_name = ''` → ABORT
     - `NEW.delivery_days IS NULL AND NEW.renewal_period IS NULL` → ABORT
2. **Duplicate Rigid Validator in Repository Code:**
   - `runtime/MostaqlK.Runtime/Infrastructure/Database/ProjectRepository.cs:44,189,205,259` (`EnrichedContractViolation`) rejects any `Enriched` summary or detail lacking those same Mostaql-shaped columns.
3. **Forced Fabrications & Honest Failures Triggered by That Mold:**
   - **Elharefa (`sources/MostaqlK.Sources.Elharefa/ElharefaSourceServices.cs:294-303`):** Downgrades all **13 valid unset-budget jobs** (`budgetFrom: 0, budgetTo: 0, currency: 1`) to `EnrichmentStatus.Failed` simply because `details.Budget is null`.
   - **Elharefa (`ElharefaSourceServices.cs:262`):** Fabricates `"Elharefa client"` because client profiles are auth-gated (`401`) and the trigger bans empty `client_name`.
   - **Elharefa (`ElharefaSourceServices.cs:316-334`):** Synthesizes `delivery_days = deadline - created` because the API returns an engagement **bucket** (`duration` enum: `"1 - 3 months"`), not an explicit day count.
   - **Upwork (`sources/MostaqlK.Sources.Upwork/Parsing/UpworkNuxtJobDetails.cs:123`):** Fabricates `"Upwork client"` when no company name is exposed.
4. **Hardcoded Source Names Inside Core SQL Triggers:**
   - `0014_core_3nf_normalization.sql:255-290` (`trg_projects_url_shape_{ins,upd}`) hardcodes `'mostaql'` and `'nafezly'` inside the shared Core migration, violating Open/Closed isolation.

### 0.2 The Medallion + `/de-pipeline` Architecture

```text
┌──────────────────────────────────────────────────────────────────────────────┐
│                 BRONZE LAYER — Source-Owned Native 3NF Tables                │
│     (Each ISourceModule registers its own ISchemaModule DependsOn Core)      │
│                                                                              │
│  [source.mostaql]    [source.nafezly]    [source.upwork]   [source.elharefa] │
│  mostaql_projects    nafezly_projects    upwork_jobs       elharefa_jobs     │
│  mostaql_owners      nafezly_owners      upwork_clients    elharefa_job_sk.. │
│  mostaql_project_..  nafezly_project_..  upwork_job_sk..   elharefa_job_at.. │
│                      nafezly_project_..  upwork_screen..   elharefa_code_l.. │
│                                                                              │
│  • Mirrors EACH site's real business domain verbatim (zero fabrication)      │
│  • Allows NULL wherever the remote site allows unset/auth-gated values       │
│  • Source-specific URL CHECKs & FK/CHECK constraints stay inside source SQL  │
└──────────────────────────────────┬───────────────────────────────────────────┘
                                   │  Pure zero-I/O ISourceToCanonicalProjector
                                   │  (atomic DbWriteContext + offline reproject)
                                   ▼
┌──────────────────────────────────────────────────────────────────────────────┐
│           SILVER LAYER — Canonical Polymorphic Projection (Core)             │
│   projects · owners · project_skills · assets · project_bidders · FTS/outbox │
│                                                                              │
│  • Polymorphic shapes: budget_shape, budget_min, budget_max, budget_currency │
│    duration_shape, client_identity_state, bronze_synced_at_utc               │
│  • Shape-consistent triggers (NEVER reject honest unset/auth_gated/bucket!)  │
│  • T→T+1 Drift Overflow (0015_full_parse_3nf_attributes.sql retained ONLY    │
│    for genuinely unmodeled future fields — NOT known native source columns!) │
└──────────────────────────────────┬───────────────────────────────────────────┘
                                   │
                                   ▼
┌──────────────────────────────────────────────────────────────────────────────┐
│          GOLD LAYER — Read Models, UI, API v1, Telegram & DuckDB KPIs        │
│  • UI/Telegram render localized labels for unset / auth_gated (not fake DB)  │
│  • DuckDB excludes budget_shape='unset' from avg/median (zero poisoning!)    │
└──────────────────────────────────────────────────────────────────────────────┘
```

---

## 1. Non-Negotiable Architecture & Skill Compliance (`/de-pipeline`, `/typing`, `db-architecture`)

1. **OCP Source Isolation:**
   - `CoreSchemaModule` and `MostaqlK.Runtime` MUST **never** reference `mostaql_projects`, `nafezly_projects`, `upwork_jobs`, or `elharefa_jobs`.
   - Each Bronze `ISchemaModule`, `ISourceBronzeStore`, and `ISourceToCanonicalProjector` lives strictly inside `sources/MostaqlK.Sources.<Site>/Persistence/`.
2. **5-Tier Topology (`TopologyBoundaryGate`):**
   - `MostaqlK.Types` & `MostaqlK.Capabilities` remain strictly **0 `<PackageReference>`**.
   - `sources/*` never reference sibling `sources/*`, `MostaqlK.Maui.Shared`, or `apps/*`.
3. **Strict 3NF Everywhere:**
   - Every Bronze table satisfies 1NF/2NF/3NF: composite PKs, lookup tables for integer enums (e.g., `elharefa_code_labels`), `ON DELETE CASCADE` on child rows, `CHECK` constraints, UTC ISO-8601 `"O"` timestamps, `PRAGMA foreign_key_check` clean, **zero JSON blobs**.
4. **Polymorphic Lossless Contracts (`/de-pipeline`):**
   - **`budget_shape`:** `CHECK IN ('exact','range','hourly_range','qualitative','unset','unknown')`
     - When Elharefa returns `budgetFrom: 0, budgetTo: 0`: Bronze stores `budget_state = 'unset'` (with `budget_from = NULL, budget_to = NULL` — **never `0`**); Silver stores `budget_shape = 'unset'`, `budget_min = NULL`, `budget_max = NULL`, `budget_currency = NULL`, `budget = NULL`.
     - **Anti-Poisoning:** `unset` / `unknown` rows MUST **never** enter numeric averages, medians, or percentiles as `0`.
   - **`duration_shape`:** `CHECK IN ('exact_days','range_days','recurring','bucket','unset','unknown')`
     - Elharefa's verified engagement bucket (`duration = 3 → "1 - 3 months"`) projects honestly as `duration_shape = 'bucket'` with `delivery_days = NULL` (retiring synthetic `deadline - created`).
   - **`client_identity_state`:** `CHECK IN ('named','anonymous','auth_gated','unknown')`
     - Retires fabricated `"Elharefa client"` and `"Upwork client"` forever! When auth-gated or anonymous, `client_name = NULL` in SQLite; UI/Telegram display layers render a localized label via `LexiconResolver`.
5. **Atomic Bronze → Silver Transaction + Offline Re-Projection:**
   - Every discovery/enrichment commit executes **Bronze upsert + Silver projection + T→T+1 drift overflow + FTS/outbox update** inside a single `DbWriteContext` transaction.
   - `BronzeSilverCoordinator.ReprojectSourceAsync(sourceId)` replays Bronze → Silver **offline with zero HTTP calls**, so improving a projection rule never requires re-scraping.
6. **Zero Data Loss Migration:**
   - Upgrading an existing v14/v15 DB preserves 100% of existing rows: Silver migrates cleanly to v16, and each `source.*` Bronze module executes a one-time idempotent backfill from legacy `projects`/`owners`/`project_skills`/`project_bidders`/`assets` rows scoped to its own `source_id`.

---

## 2. Phased Migration & Implementation Plan

### Phase 0 — Documentation & ADR First (Mandatory per `AGENTS.md`)

1. Create `docs/decisions/adr/core/ADR-0023-medallion-bronze-silver-source-schemas.md` (register in `docs/decisions/adr/core/index.md` & `docs/decisions/index.md`):
   - Supersedes the rigid v11 enriched trigger contract (`0011_add_enriched_contract_triggers.sql`) and source-hardcoded URL triggers (`0012_add_project_url_shape_trigger.sql`).
   - Extends `ADR-0020` (3NF) and `ADR-0022` (retaining `0015_full_parse_3nf_attributes.sql` specifically as the T→T+1 drift overflow layer).
   - Documents Bronze/Silver ownership, polymorphic shapes, zero-data-loss backfill, offline re-projection, and anti-aggregate-poisoning rules.
2. Create ownership contract `docs/contract/medallion_bronze_silver_projection.md` and register in `docs/contract/index.md`.
3. Update `docs/architecture/db-architecture.md`, `docs/contract/relational_write_arbitration.md`, `docs/contract/source_module_isolation.md`, `docs/TYPES_CATALOG.md`, and `runtime/MostaqlK.Runtime/Infrastructure/Database/Migrations/README.md`.

---

### Phase 1 — `/typing` Polymorphic Brands & Runtime Medallion Seams

#### 1.1 New Brands (`packages/MostaqlK.Types/Brands/CanonicalShapeBrands.cs`)
- `BudgetShapeKind` (`Exact`, `Range`, `HourlyRange`, `Qualitative`, `Unset`, `Unknown`) + wire converters (`exact`, `range`, `hourly_range`, `qualitative`, `unset`, `unknown`).
- `DurationShapeKind` (`ExactDays`, `RangeDays`, `Recurring`, `Bucket`, `Unset`, `Unknown`) + wire converters.
- `ClientIdentityState` (`Named`, `Anonymous`, `AuthGated`, `Unknown`) + wire converters.
- `BronzePayloadHash` (validated lowercase SHA-256 hex for idempotent drift/change detection).
- Update `packages/MostaqlK.Types/PublicAPI.Unshipped.txt`.

#### 1.2 Runtime Medallion Contracts (`runtime/MostaqlK.Runtime/Infrastructure/Database/Medallion/`)
1. **`ISourceBronzeStore.cs`:**
   - `SourceId Source { get; }`
   - `Task UpsertSummaryAsync(ProjectSummary summary, DbWriteContext ctx, CancellationToken ct)`
   - `Task UpsertDetailsAsync(ProjectDetails details, DbWriteContext ctx, CancellationToken ct)`
   - `IAsyncEnumerable<BronzeProjectSnapshot> StreamAllAsync(SqliteConnection conn, CancellationToken ct)` (for offline re-projection!)
2. **`ISourceToCanonicalProjector.cs`:**
   - `SourceId Source { get; }`
   - Pure, zero-I/O `CanonicalProjection Project(BronzeProjectSnapshot bronze)` producing validated Silver `ProjectDetails` + polymorphic shape metadata.
3. **`BronzeSilverCoordinator.cs`:**
   - `CommitSummaryAsync(...)` / `CommitDetailsAsync(...)`: single `DbWriteContext` transaction executing: (a) Bronze upsert → (b) Silver upsert via `IProjectRepository` / `IOwnerRepository` / `IProjectBidderRepository` → (c) unmodeled drift attributes into `0015` tables → (d) FTS + outbox update.
   - `ReprojectSourceAsync(SourceId sourceId, CancellationToken ct)` & `ReprojectAllAsync(CancellationToken ct)`: streams Bronze rows in batches and re-applies `ISourceToCanonicalProjector` deterministically with **zero HTTP calls**.

---

### Phase 2 — Core Silver Schema Migration (`CoreSchemaModule` v15 → v16)

Create `runtime/MostaqlK.Runtime/Infrastructure/Database/Migrations/0016_medallion_canonical_projection.sql` and bump `CoreSchemaModule.SchemaVersion` `15 → 16` (update `0000_bootstrap_v10.sql` or confirm `SchemaMigrationRunner` applies migrations after bootstrap cleanly — inspect `SchemaMigrationRunner.cs` lines 90–200 before editing!):

1. **Add polymorphic Silver columns to `projects`:**
   ```sql
   ALTER TABLE projects ADD COLUMN budget_shape TEXT NOT NULL DEFAULT 'unknown'
       CHECK (budget_shape IN ('exact','range','hourly_range','qualitative','unset','unknown'));
   ALTER TABLE projects ADD COLUMN budget_min REAL;
   ALTER TABLE projects ADD COLUMN budget_max REAL;
   ALTER TABLE projects ADD COLUMN budget_currency TEXT;
   ALTER TABLE projects ADD COLUMN duration_shape TEXT NOT NULL DEFAULT 'unknown'
       CHECK (duration_shape IN ('exact_days','range_days','recurring','bucket','unset','unknown'));
   ALTER TABLE projects ADD COLUMN client_identity_state TEXT NOT NULL DEFAULT 'unknown'
       CHECK (client_identity_state IN ('named','anonymous','auth_gated','unknown'));
   ALTER TABLE projects ADD COLUMN bronze_synced_at_utc TEXT;
   ```
2. **Zero-data-loss backfill of existing Silver rows:**
   - Existing rows with `client_name IN ('Elharefa client', 'Upwork client')` → `client_name = NULL`, `client_identity_state = CASE WHEN source_id = 'elharefa' THEN 'auth_gated' ELSE 'anonymous' END`.
   - Remaining rows with non-empty `client_name` → `client_identity_state = 'named'`.
   - Rows with `delivery_days IS NOT NULL` → `duration_shape = 'exact_days'`; else if `renewal_period IS NOT NULL` → `duration_shape = 'recurring'`; else `duration_shape = 'unset'`.
   - Rows with `budget IS NULL OR TRIM(budget) = ''` → `budget_shape = 'unset'`, `budget_min = NULL`, `budget_max = NULL`, `budget_currency = NULL`.
   - Remaining `budget` rows stay `budget_shape = 'unknown'` until Bronze backfill/re-projection computes exact `budget_min`/`budget_max`/`budget_currency` (zero regex guessing in SQL!).
3. **Replace rigid `trg_projects_enriched_contract_{ins,upd}` with shape-consistent triggers:**
   - When `NEW.enrichment_status = 'Enriched'`:
     - ALWAYS require: `NEW.project_status IS NOT NULL` AND `NEW.enriched_at IS NOT NULL`.
     - **Budget consistency (allows `unset`!):** IF `NEW.budget_shape IN ('exact','range','hourly_range')` THEN require `NEW.budget_min IS NOT NULL` AND `NEW.budget_currency IS NOT NULL`; IF `NEW.budget_shape = 'unset'` THEN require `NEW.budget_min IS NULL AND NEW.budget_max IS NULL AND NEW.budget_currency IS NULL`.
     - **Client consistency (allows `anonymous`/`auth_gated`!):** IF `NEW.client_identity_state = 'named'` THEN require `NEW.client_name IS NOT NULL AND NEW.client_name <> ''`; IF `NEW.client_identity_state IN ('anonymous','auth_gated')` THEN require `NEW.client_name IS NULL`.
     - **Duration consistency (allows `bucket`/`unset`!):** IF `NEW.duration_shape = 'exact_days'` THEN require `NEW.delivery_days IS NOT NULL`; IF `NEW.duration_shape = 'recurring'` THEN require `NEW.renewal_period IS NOT NULL`.
4. **Drop source-hardcoded `trg_projects_url_shape_{ins,upd}` from Core** (move URL shape constraints strictly into each source's own Bronze `ISchemaModule`!).
5. **Update `ProjectRepository.EnrichedContractViolation` (`ProjectRepository.cs:189,205`):** Mirror the exact shape-consistent rules above (never reject honest `unset`, `auth_gated`, `anonymous`, or `bucket` rows!).

---

### Phase 3 — Four Per-Source 3NF Bronze `ISchemaModule`s + Stores + Projectors (`sources/*`)

Each source module implements `ISchemaModule` with `DependsOn = [CoreSchemaCatalog.CoreModuleId]`, `CurrentVersion = 1`, its own idempotent backfill from legacy `projects`/`owners` rows (for its own `source_id` only), `ISourceBronzeStore`, and pure `ISourceToCanonicalProjector`.

#### 3.1 Mostaql — `sources/MostaqlK.Sources.Mostaql/Persistence/`
- `MostaqlSchemaModule` (`ModuleId = "source.mostaql"`, v1):
  - `mostaql_owners` (`source_id`, `owner_id`, `display_name`, `country`, `member_since_text`, `hire_rate_percent`, `open_projects_count`, `ongoing_projects_count`, `active_communications_count`, `captured_at_utc`, PK `(source_id, owner_id)`).
  - `mostaql_projects` (`site_project_id PK`, `title`, `url` with Mostaql `/project/{id}-{slug}` CHECK, `description`, `project_status`, `budget_raw`, `budget_min`, `budget_max`, `currency_iso`, `delivery_days`, `proposal_count`, `proposal_count_text`, `publish_time_text`, `publish_time_number`, `executor_name`, `owner_id FK`, `raw_hash`, `discovered_at_utc`, `enriched_at_utc`).
  - `mostaql_project_skills` (`site_project_id FK CASCADE`, `name`, `url`, PK `(site_project_id, name)`).
  - `mostaql_project_attachments` (`site_project_id FK CASCADE`, `ordinal`, `file_name`, `url`, `size_bytes`, PK `(site_project_id, ordinal)`).
- Backfill existing `source_id = 'mostaql'` rows cleanly into `mostaql_*`.
- `MostaqlBronzeStore` + `MostaqlCanonicalProjector`.

#### 3.2 Nafezly — `sources/MostaqlK.Sources.Nafezly/Persistence/`
- `NafezlySchemaModule` (`ModuleId = "source.nafezly"`, v1):
  - `nafezly_owners` (`owner_id PK`, `display_name`, `country`, `rating`, `meta_text`, `captured_at_utc`).
  - `nafezly_projects` (`site_project_id PK`, `title`, `url` with Nafezly `/project/{id}-{slug}` CHECK, `description`, `project_status`, `project_type`, `budget_raw`, `budget_min`, `budget_max`, `currency_iso`, `delivery_days`, `proposal_count`, `proposal_count_text`, `publish_time_text`, `executor_name`, `owner_id FK`, `raw_hash`, `discovered_at_utc`, `enriched_at_utc`).
  - `nafezly_project_skills`, `nafezly_project_attachments`, `nafezly_project_bidders` (3NF FK to `performers` or local bidder key).
- Backfill existing `source_id = 'nafezly'` rows cleanly into `nafezly_*`.
- `NafezlyBronzeStore` + `NafezlyCanonicalProjector`.

#### 3.3 Upwork — `sources/MostaqlK.Sources.Upwork/Persistence/`
- `UpworkSchemaModule` (`ModuleId = "source.upwork"`, v1):
  - `upwork_clients` (`client_key PK`, `company_name NULL`, `country`, `city`, `rating`, `total_reviews`, `total_spent_usd`, `hire_rate_percent`, `open_jobs_count`, `member_since_text`, `payment_verified INTEGER CHECK IN (0,1)`, `captured_at_utc`).
  - `upwork_jobs` (`site_project_id PK`, `ciphertext_id UNIQUE`, `title`, `url`, `description`, `job_status`, `engagement_kind` `CHECK IN ('fixed','hourly','unknown')`, `hourly_min`, `hourly_max`, `fixed_amount`, `currency_iso`, `experience_level`, `duration_label`, `weekly_hours_label`, `connects_required`, `proposals_tier`, `interviewing_count`, `invites_sent_count`, `unanswered_invites_count`, `last_viewed_by_client_text`, `client_key FK NULL`, `raw_hash`, `discovered_at_utc`, `enriched_at_utc`).
  - `upwork_job_skills` (`site_project_id FK CASCADE`, `name`, PK `(site_project_id, name)`).
  - `upwork_screening_questions` (`site_project_id FK CASCADE`, `ordinal`, `question_text`, PK `(site_project_id, ordinal)`).
- **Retire `"Upwork client"` fabrication** in `UpworkNuxtJobDetails.cs:123` (`company_name = NULL` → Silver `client_identity_state = 'anonymous'`).
- Backfill existing `source_id = 'upwork'` rows cleanly into `upwork_*`.
- `UpworkBronzeStore` + `UpworkCanonicalProjector`.

#### 3.4 Elharefa — `sources/MostaqlK.Sources.Elharefa/Persistence/`
- `ElharefaSchemaModule` (`ModuleId = "source.elharefa"`, v1):
  - `elharefa_code_labels` (`domain`, `code`, `label_en`, `label_ar`, PK `(domain, code)`) — seeded from verified Angular bundle codes (`duration`, `experience`, `commitment`, `job_type`, `currency`, `status`, `category`).
  - `elharefa_jobs` (`site_project_id PK`, `job_guid`, `owner_guid NULL`, `permalink`, `title`, `details`, `category_code`, `experience_code`, `commitment_code`, `job_type_code`, `duration_code`, `status_code`, `currency_code`, `budget_state TEXT NOT NULL CHECK (budget_state IN ('exact','range','unset'))`, `budget_from REAL NULL`, `budget_to REAL NULL`, `commission REAL NULL`, `tax REAL NULL`, `deadline_utc TEXT NULL`, `total_proposals INTEGER NULL`, `total_rating REAL NULL`, `total_reviews INTEGER NULL`, `created_utc TEXT NULL`, `last_modified_utc TEXT NULL`, `raw_hash`, `discovered_at_utc`, `enriched_at_utc`, `CHECK ((budget_state = 'unset' AND budget_from IS NULL AND budget_to IS NULL) OR (budget_state IN ('exact','range') AND (budget_from IS NOT NULL OR budget_to IS NOT NULL)))`).
  - `elharefa_job_skills` (`site_project_id FK CASCADE`, `skill_guid`, `name`, `sort_order`, PK `(site_project_id, skill_guid)`).
  - `elharefa_job_attachments` (`site_project_id FK CASCADE`, `attachment_guid`, `file_name`, `url`, `size_bytes`, PK `(site_project_id, attachment_guid)`).
- **Direct Fix for the 13 Failed Jobs:**
  - When API returns `budgetFrom: 0, budgetTo: 0`: Bronze stores `budget_state = 'unset'`, `budget_from = NULL`, `budget_to = NULL` (keeping `currency_code = 1` intact as raw source fact!).
  - Silver projector emits: `enrichment_status = 'Enriched'`, `budget_shape = 'unset'`, `budget_min = NULL`, `budget_max = NULL`, `budget_currency = NULL`, `budget = NULL`, `client_identity_state = 'auth_gated'`, `client_name = NULL`, `duration_shape = 'bucket'` (when `duration_code` present, otherwise `'unset'`).
  - **Retire** fabricated `"Elharefa client"` (`ElharefaSourceServices.cs:262`), **retire** synthetic `deadline - created` (`ElharefaSourceServices.cs:316-334`), and **retire** the downgrade-to-`Failed` on null budget (`ElharefaSourceServices.cs:295`).
- Backfill existing `source_id = 'elharefa'` rows cleanly into `elharefa_*`.
- `ElharefaBronzeStore` + `ElharefaCanonicalProjector`.

---

### Phase 4 — Pipeline, Composition Roots, Re-Projection CLI & UI Display

1. **Register Bronze Modules in DI (All Hosts Automatically Pick Them Up via `ISchemaModule`):**
   - Inside `AddMostaqlSource()`, `AddNafezlySource()`, `AddUpworkSource()`, and `AddElharefaSource()`, register each source's `ISchemaModule`, `ISourceBronzeStore`, and `ISourceToCanonicalProjector`.
   - Ensure `SqliteConnectionFactory` in Desktop (`MauiProgram.cs`), Mobile (`MauiProgram.cs`), and Admin (`Program.cs`) receives `IEnumerable<ISchemaModule>` so `SchemaMigrationRunner.TopologicalSort` runs `CoreSchemaModule` (v16) → all 4 `source.*` Bronze modules cleanly!
2. **Route All Ingestion Writes Through `BronzeSilverCoordinator`:**
   - Update `EnrichmentWorker.cs`, `PollService.cs`, and `AdminIngestionStore.cs` (single atomic Bronze + Silver + drift overflow write).
3. **Offline Re-Projection Tooling:**
   - Expose CLI command or Admin endpoint (`--reproject [sourceId|all]`) invoking `BronzeSilverCoordinator.ReprojectSourceAsync(...)`.
4. **Honest Display Layer (Desktop, Mobile, Admin Blazor, Telegram):**
   - Update formatters/view-models to render localized copy strictly from polymorphic shapes:
     - `budget_shape == 'unset'` → `"غير محددة / قابل للتفاوض"` (EN: `"Not specified / Negotiable"`).
     - `client_identity_state == 'auth_gated'` → `"يتطلب تسجيل الدخول"` (EN: `"Sign-in required"`).
     - `client_identity_state == 'anonymous'` → `"عميل غير مُفصح عنه"` (EN: `"Anonymous client"`).
     - `duration_shape == 'bucket'` → renders raw bucket label (e.g. `"1 - 3 months"`) without inventing days.

---

### Phase 5 — Anti-Aggregate-Poisoning in Admin Analytics & DuckDB (`apps/admin`)

1. Update `apps/admin/src/MostaqlK.Admin/Analytics/AnalyticsPersistenceSchema.cs` (`project_snapshots` backfill & triggers around line 230) to carry `budget_shape`, `budget_min`, `budget_max`, `budget_currency`, `duration_shape`, `client_identity_state`.
2. Update DuckDB KPI, chart, and Parquet export queries so:
   - Averages, medians, and percentiles filter strictly `WHERE budget_shape IN ('exact','range') AND budget_min IS NOT NULL` (never coercing `unset` to `0`!).
   - KPI responses include `unset_budget_count` alongside numeric summaries so consumers know how many jobs were excluded honestly (`/de-pipeline` consumer readiness).

---

### Phase 6 — Migration, Backfill, Re-Projection & Gate Verification

1. **Update `apps/desktop/tools/DbMigrationTests/Program.cs`:**
   - Update trigger assertions at lines `98, 168, 499, 500, 822` for v16 shape-consistent triggers (and removal of Core source-hardcoded URL triggers).
   - Add **real v14/v15 → v16 + 4-source Bronze backfill tests**: assert 100% row preservation, `PRAGMA foreign_key_check` clean, idempotent double-run, zero `"Elharefa client"` / `"Upwork client"` strings left in Silver, and valid `source_url` CHECK enforcement inside `mostaql_projects` & `nafezly_projects`.
2. **Elharefa 13-Job Regression Suite (`apps/admin/tests/MostaqlK.Engine.Tests/ElharefaSourceTests.cs`):**
   - Update line `261` (no longer expects fabricated `"Elharefa client"` — asserts `client_name == null` and `client_identity_state == AuthGated`).
   - Feed all 13 `budgetFrom: 0, budgetTo: 0, currency: 1` permalink payloads → assert **13/13** persist cleanly in `elharefa_jobs` (`budget_state = 'unset'`, `budget_from IS NULL`, `budget_to IS NULL`) AND project into `projects` as **`Enriched`** with `budget_shape = 'unset'`, `budget_min IS NULL`, `budget_max IS NULL`, `budget_currency IS NULL`.
3. **Update `UpworkNuxtPayloadTests.cs:54`:** Assert `client_name == null` and `client_identity_state == Anonymous` (retiring fabricated `"Upwork client"`).
4. **Offline Re-Projection Proof Test:** Populate Bronze tables, alter Silver row manually (or tweak projector mapping), invoke `ReprojectSourceAsync(sourceId)` with **zero HTTP calls**, and assert Silver regenerates deterministically from Bronze.
5. **Anti-Poisoning Analytics Test (`MostaqlK.Admin.Tests`):** Feed 2 priced jobs (`100`, `200`) + 13 `unset` Elharefa jobs → assert average budget is **`150`** (NOT `20`!) and `unset_budget_count == 13`.
6. **New Static Gate (`apps/admin/tools/ParserTests/MedallionBoundaryGate.cs`):**
   - Forbids Bronze table names (`mostaql_projects`, `nafezly_projects`, `upwork_jobs`, `elharefa_jobs`, etc.) outside their owning `sources/MostaqlK.Sources.<Site>/`.
   - Forbids fabricated `"Elharefa client"` / `"Upwork client"` literals in production source code.
   - Asserts every `ISourceModule` registers a Bronze `ISchemaModule` depending on `CoreSchemaCatalog.CoreModuleId`.
7. **Verification Commands (All Must Exit `0`):**
   - `dotnet run --project apps/desktop/tools/DbMigrationTests/DbMigrationTests.csproj`
   - `dotnet run --project apps/admin/tools/ParserTests/ParserTests.csproj`
   - `dotnet test apps/admin/tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj`
   - `dotnet test apps/admin/tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj`
   - `dotnet test apps/telegram/tests/MostaqlK.Telegram.Tests/MostaqlK.Telegram.Tests.csproj`
   - `powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1 -Quick`
   - Live check against the 13 Elharefa API permalink URLs confirming `0/13` failures!

---

## 3. Pitfalls & Guardrails

1. **Do NOT leave `"Elharefa client"` or `"Upwork client"` anywhere in DB writes or parsers** — render fallback labels strictly in UI/Telegram display layers using `client_identity_state`.
2. **Never store `0` for Elharefa's `0/0` budget sentinel** — map `0/0` to `budget_state = 'unset'` and `NULL` bounds in Bronze and `budget_shape = 'unset'` / `NULL` bounds in Silver.
3. **Verify `BootstrapSql` vs `Migrations` ordering in `SchemaMigrationRunner.cs`** before updating `0000_bootstrap_v10.sql` so both fresh installs and v14/v15 upgrades land on the exact same v16 triggers and columns.
4. **Keep `0015_full_parse_3nf_attributes.sql`** strictly for genuinely unmodeled T→T+1 drift fields — known native site columns belong in each source's typed 3NF Bronze tables.
5. **Respect `[ErrorOutcome]` annotations** so `ErrorHandlingAudit` stays within baseline.
6. **Zero cross-source or Bronze-table leaks outside `sources/*`** — enforced by `MedallionBoundaryGate`.
