# MostaqlK Admin Database & DuckDB 2.0 LTS Analytics Architecture

> **Target Engine:** DuckDB **2.0.1 LTS ("Cinnamon Teal")** (released Oct–Nov 2026) with **`DuckDB.NET.Data.Full` 2.0.1-preview.1** on **.NET 10**.
> Built against the official [DuckDB 2.0 Migration Guide](https://duckdb.org/docs/2.0/operations_manual/migration) and [DuckDB 2.0 Highlights](https://duckdb.org/2026/08/17/duckdb-20-highlights).

---

## 1. Architectural Overview & Separation from Desktop

The **MostaqlK Admin Dashboard** (`MostaqlK.Admin`) runs on Linux cloud hosts (Render / Railway) as a completely independent system from the local **MAUI Desktop** app (`MostaqlK.Desktop`). Because their workloads are fundamentally different, they must **not** share a database schema or storage engine:

| Dimension | `MostaqlK.Desktop` (Local-First) | `MostaqlK.Admin` (Cloud Analytics) |
| :--- | :--- | :--- |
| **Primary Workload** | Personal project feed, unread badges, instant desktop alerts | Market intelligence, lifecycle tracking, longitudinal statistics |
| **Scraping Throughput** | Conservative (~2 RPM, 3 workers) | High-throughput (30–100 RPM, 8–15 workers + priority queue) |
| **Capture Strategy** | **Store-and-Forget** (single snapshot on discovery) | **Continuous Lifecycle Tracking** (multi-snapshot time series) |
| **Storage Engine** | Local SQLite (`mostaqlk.db`) | **Hybrid Local Lakehouse**: SQLite (OLTP) + **DuckDB 2.0 LTS** (OLAP) + **Parquet** (Archive) |

### What DuckDB 2.0 Changes for Our Architecture

DuckDB 2.0 ("Cinnamon Teal") introduces major architectural upgrades that directly strengthen `MostaqlK.Admin`:

1. **Storage Format v2.0 (Storage Version 69):** Lazy column metadata loading, `DICT_FSST` string compression enabled by default, compact deletes, incremental ART index remapping during checkpoint vacuuming, and **disk-spilling aggregations**—reducing memory pressure on 512 MB–1 GB Render/Railway containers.
2. **First-Class `VARIANT` Type (Shredded Storage + Parquet):** Semi-structured payloads such as `parser_telemetry` mismatch reports can be stored as native `VARIANT` instead of raw `TEXT` JSON, getting automatic columnar shredding and fast `variant_keys()` / `variant_contains()` queries.
3. **DML Inside CTEs (`WITH ... DELETE ... RETURNING *`):** Enables atomic, single-statement archival pipelines (moving settled rows or rolling up metrics cleanly).
4. **Native Timezones without the ICU Library:** DuckDB 2.0 dropped the heavy ICU C++ library in favor of a lightweight (~45 KB IANA) native `icu` extension (~2.2× faster `AT TIME ZONE`), allowing accurate DST-aware `'Africa/Cairo'` and `'Asia/Riyadh'` reporting instead of hardcoded `+ INTERVAL 2 HOUR` offsets.
5. **Triggers (`BEFORE`/`AFTER`, `FOR EACH ROW`/`STATEMENT`):** Supported natively in DuckDB 2.0 for audit tables—**with an important v2.0 caveat** (see Section 8): tables with `UPDATE`/`DELETE` triggers currently reject `INSERT ... ON CONFLICT`, `INSERT OR REPLACE`, and `MERGE INTO`.
6. **Client/Server Mode via `quack` & `CONNECT`:** Any DuckDB 2.0 instance can expose its analytical catalog remotely (`CALL quack_serve(...)`), letting you connect from a local DuckDB CLI or BI tool to the live admin analytics database over the network in the future.
7. **Asynchronous I/O:** Async Parquet reads/writes and remote object storage support make migrating `/data/archive/*.parquet` to S3 / Cloudflare R2 seamless if local disk fills up.

### Why Keep SQLite (WAL) Alongside DuckDB 2.0?

Although DuckDB 2.0 improves transactional MVCC and compact deletes, our scraper at **30–100 RPM** performs frequent single-row `UPSERT` / `UPDATE` operations on the re-check queue (`next_recheck_at_utc`, `recheck_count`, `current_proposal_count`). Keeping a **Hybrid Local Lakehouse** inside `/data` gives the cleanest separation of concerns:

* **Operational Store (`admin_live.db` — SQLite WAL):** Fast single-row upserts and re-poller state management with zero analytical lock contention.
* **Analytical Engine (`analytics.duckdb` — DuckDB 2.0.1 LTS):** Attaches `admin_live.db` in `READ_ONLY` mode via the `sqlite` extension, stores DuckDB-native `VARIANT` telemetry / materialized rollups, serves all Blazor Admin charts, and unions live rows with Parquet archives.
* **Long-Term Archive (`/data/archive/*.parquet`):** Compressed ZSTD Parquet files (with native shredded `VARIANT` and Bloom-filter/min-max row-group pruning in v2.0) for multi-year retention.

*(Alternative — Pure DuckDB 2.0 Mode: If you prefer a single database file without SQLite, DuckDB 2.0's compact deletes + `DuckDBAppender` micro-batching makes it viable—just ensure ingestion tables avoid `INSERT ... ON CONFLICT` if you attach DuckDB 2.0 `UPDATE`/`DELETE` triggers.)*

---

## 2. Storage Abstractions (CQRS-Lite Separation)

Split **Ingestion (Write)** from **Analytics (Read)** so `MostaqlK.Engine` stays completely decoupled from both Desktop SQLite and Admin DuckDB 2.0:

```text
src/MostaqlK.Engine/                 # Shared across Desktop & Admin (Zero DB engine lock-in)
└── Core/Abstractions/
    ├── IKnownStateProvider.cs       # Already exists for DiffEngine
    ├── IProjectIngestionStore.cs    # Thin write contract used by PollService & WorkerPool
    └── IPipelinePolicy.cs           # Configurable RPM, worker count, and concurrency rules

src/MostaqlK.Desktop/                # Desktop-only storage
└── Infrastructure/Database/
    └── DesktopSqliteStore.cs        # Implements IProjectIngestionStore -> local V1 SQLite

src/MostaqlK.Admin/                  # Admin-only storage & DuckDB 2.0 analytics
└── Infrastructure/
    ├── Storage/
    │   ├── AdminLiveSqliteStore.cs  # Implements IProjectIngestionStore + Re-check scheduling
    │   └── ParquetArchiveJob.cs     # Background job: SQLite -> DuckDB 2.0 -> Parquet
    └── Analytics/
        ├── IMarketAnalyticsService.cs   # Admin-only analytical query contract
        └── DuckDbAnalyticsService.cs    # DuckDB 2.0 SQL implementation (MEDIAN, VARIANT, etc.)
```

### Core Shared Write Interface (`MostaqlK.Engine`)

```csharp
public interface IProjectIngestionStore
{
    Task SaveDiscoveredBatchAsync(IReadOnlyList<ProjectSummary> summaries, CancellationToken ct);
    Task SaveEnrichedProjectAsync(ProjectDetails details, CancellationToken ct);
    Task RecordSnapshotAsync(ProjectSnapshot snapshot, CancellationToken ct);
    Task RecordParserTelemetryAsync(ParserTelemetryEntry telemetry, CancellationToken ct);
}
```

### Admin-Only Read Interface (`MostaqlK.Admin`)

```csharp
public interface IMarketAnalyticsService
{
    Task<IReadOnlyList<BudgetTierLifecycleDto>> GetTimeToHireByBudgetAsync(AnalyticsFilter filter, CancellationToken ct);
    Task<IReadOnlyList<SkillOpportunityDto>> GetSkillOpportunityMatrixAsync(AnalyticsFilter filter, CancellationToken ct);
    Task<IReadOnlyList<ProposalVelocityPointDto>> GetProposalVelocityCurveAsync(string? budgetTier, CancellationToken ct);
    Task<IReadOnlyList<HeatmapCellDto>> GetPostingHeatmapAsync(AnalyticsFilter filter, CancellationToken ct);
    Task<ClientQualitySummaryDto> GetClientQualityMetricsAsync(AnalyticsFilter filter, CancellationToken ct);
    Task<ParserHealthSummaryDto> GetParserDriftMetricsAsync(int lastDays, CancellationToken ct);
}
```

---

## 3. Pipeline & Scraper Modifications for Admin Throughput

Refactor three Desktop-oriented constraints in `MostaqlK.Engine` into injectable `PipelineOptions`:

1. **Remove the Hardcoded 60 RPM Ceiling in `TokenBucketRateLimiter`:**
   * Currently, `SafeModeMinimumSpacing` is fixed at `1 second` (capping at 60 RPM), while disabling safe mode applies `FastModeRefillMultiplier = 10.0`.
   * **Fix:** Calculate spacing dynamically as `(60.0 / MaxRequestsPerMinute)` with randomized jitter (`±15%`), plus **Adaptive Backoff** (on HTTP `429`/`403`, halve active RPM for 5 minutes and ramp back gradually).
2. **Configurable Concurrency in `WorkerPool`:**
   * Replace hardcoded `WorkerCount = 3` with an injectable value (`3` for Desktop; `8–15` for Admin).
3. **3-Tier Priority Queue for Lifecycle Re-Polling:**
   * **Priority 1 (Highest):** `ListingPoll` — discover brand-new projects immediately.
   * **Priority 2 (Normal):** `NewProjectEnrichment` — fetch full details for newly discovered projects.
   * **Priority 3 (Background):** `LifecycleReCheck` — consume remaining RPM budget to track open projects.

### Lifecycle Re-Polling Schedule (Exponential Backoff)

| Phase | Project Age | Re-Check Interval | Analytical Purpose |
| :--- | :--- | :--- | :--- |
| **Hot** | 0 – 3 hours | Every 15–30 minutes | Capture rapid proposal accumulation & fast awards (`$25–$100` tier) |
| **Active** | 3 – 48 hours | Every 2–4 hours | Capture median award timestamps for standard projects |
| **Cold** | 2 – 14 days | Every 12–24 hours | Capture high-budget (`$500+`) projects & completion transitions |
| **Settled / Expired** | `> 14 days` or Closed | Stop tracking | Prevent wasted HTTP budget; mark eligible for Parquet archival |

---

## 4. Admin Database Schema Design

### A. Operational SQLite Schema (`admin_live.db`)

Designed for normalized numeric analytics and fast re-check scheduling (`PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;`):

```sql
-- 1. Normalized Projects Table
CREATE TABLE projects (
    project_id              INTEGER PRIMARY KEY,
    title                   TEXT NOT NULL,
    url                     TEXT NOT NULL,
    owner_id                INTEGER,
    category                TEXT,
    description             TEXT,
    description_word_count  INTEGER NOT NULL DEFAULT 0,

    -- Normalized financials
    budget_raw              TEXT,
    budget_min              REAL,
    budget_max              REAL,
    budget_mid              REAL,
    budget_tier             TEXT,      -- '25-50', '50-100', '100-250', '250-500', '500-1000', '1000+'
    delivery_days           INTEGER,
    daily_rate_est          REAL,      -- budget_mid / NULLIF(delivery_days, 0)

    -- Precise UTC Lifecycle Timestamps (ISO-8601)
    published_at_utc        TEXT,
    discovered_at_utc       TEXT NOT NULL,
    first_enriched_at_utc   TEXT,
    awarded_at_utc          TEXT,      -- First snapshot observed as InProgress
    completed_at_utc        TEXT,      -- First snapshot observed as Completed
    closed_at_utc           TEXT,      -- Closed/Cancelled without hiring
    time_to_award_minutes   INTEGER,   -- Precomputed: awarded_at - published_at

    -- Current State & Derived Scores
    current_status          TEXT NOT NULL, -- Open, InProgress, Completed, Closed
    current_proposal_count  INTEGER NOT NULL DEFAULT 0,
    attachments_count       INTEGER NOT NULL DEFAULT 0,
    seriousness_score       REAL,          -- Composite 0..100 client/brief quality score

    -- Re-Poller State Machine
    tracking_state          TEXT NOT NULL DEFAULT 'Active', -- Active, Settled, Expired
    recheck_count           INTEGER NOT NULL DEFAULT 0,
    last_checked_at_utc     TEXT,
    next_recheck_at_utc     TEXT
);

-- 2. Time-Series Lifecycle Snapshots (Append-Only)
CREATE TABLE project_snapshots (
    snapshot_id             INTEGER PRIMARY KEY AUTOINCREMENT,
    project_id              INTEGER NOT NULL,
    captured_at_utc         TEXT NOT NULL,
    minutes_since_publish   INTEGER,
    status                  TEXT NOT NULL,
    proposal_count          INTEGER NOT NULL,
    FOREIGN KEY (project_id) REFERENCES projects(project_id)
);

-- 3. Owners / Clients
CREATE TABLE owners (
    owner_id                    INTEGER PRIMARY KEY,
    name                        TEXT NOT NULL,
    profile_url                 TEXT,
    registered_at_raw           TEXT,
    rating                      REAL,
    hiring_rate_percent         REAL,
    completed_projects_count    INTEGER,
    open_projects_count         INTEGER,
    in_progress_projects_count  INTEGER,
    first_seen_at_utc           TEXT NOT NULL,
    last_seen_at_utc            TEXT NOT NULL
);

-- 4. Normalized Skills Graph
CREATE TABLE skills (
    skill_id                INTEGER PRIMARY KEY AUTOINCREMENT,
    name_normalized         TEXT NOT NULL UNIQUE,
    display_name            TEXT NOT NULL
);

CREATE TABLE project_skills (
    project_id              INTEGER NOT NULL,
    skill_id                INTEGER NOT NULL,
    PRIMARY KEY (project_id, skill_id)
);

CREATE INDEX idx_projects_recheck ON projects(tracking_state, next_recheck_at_utc);
CREATE INDEX idx_projects_tier_pub ON projects(budget_tier, published_at_utc);
CREATE INDEX idx_snapshots_proj_time ON project_snapshots(project_id, captured_at_utc);
CREATE INDEX idx_project_skills_skill ON project_skills(skill_id, project_id);
```

### B. DuckDB 2.0 Native Analytical Catalog (`analytics.duckdb`, Storage Version 69)

Store semi-structured telemetry directly in DuckDB 2.0 using the new **`VARIANT`** type and **nested schemas** (`admin.telemetry`, `admin.rollups`), while attaching live SQLite and Parquet archives:

```sql
-- Initialize DuckDB 2.0 session (outside any explicit transaction)
SET memory_limit = '256MB';
SET threads = 2;

LOAD sqlite;
LOAD icu; -- Native timezone/collation engine (~45 KB IANA db; ICU library removed from core in v2.0)

ATTACH '/data/admin_live.db' AS live (TYPE SQLITE, READ_ONLY);

-- DuckDB 2.0 Nested Schemas
CREATE SCHEMA IF NOT EXISTS admin;
CREATE SCHEMA IF NOT EXISTS admin.telemetry;

-- DuckDB 2.0 VARIANT column for shredded, schema-less parser mismatch diagnostics
CREATE TABLE IF NOT EXISTS admin.telemetry.parser_events (
    captured_at         TIMESTAMPTZ NOT NULL,
    project_id          BIGINT,
    structural_hits     INTEGER NOT NULL,
    inference_fallbacks INTEGER NOT NULL,
    mismatch_count      INTEGER NOT NULL,
    mismatch_payload    VARIANT, -- Stored shredded in v2.0 storage & Parquet
    http_status         INTEGER
);

-- Unified Snapshots View: Live SQLite + Historical Parquet Archive
-- Note: Ensure a 0-row seed Parquet file exists on first boot so read_parquet never fails
CREATE OR REPLACE VIEW v_all_snapshots AS
SELECT
    project_id,
    CAST(captured_at_utc AS TIMESTAMPTZ) AS captured_at,
    minutes_since_publish,
    status,
    proposal_count
FROM live.project_snapshots
UNION ALL
SELECT
    project_id,
    captured_at,
    minutes_since_publish,
    status,
    proposal_count
FROM read_parquet('/data/archive/snapshots_*.parquet', union_by_name = true);
```

---

## 5. Core DuckDB 2.0 Analytical Queries

All queries below are written for **DuckDB 2.0 LTS** (using native `TIMESTAMPTZ AT TIME ZONE`, `TRY(...)` division safety, Python-style lambdas if needed, `VARIANT` inspection, and explicit types).

### 1. Time-to-Hire & Fill Rate by Budget Tier (Cohort-Safe)

Uses a 14-day cohort maturity cutoff to avoid right-censoring bias and casts aggregates explicitly to avoid `Int128` / fractional-cast surprises in `DuckDB.NET 2.0`:

```sql
SELECT
    budget_tier,
    CAST(COUNT(*) AS BIGINT) AS total_projects,
    ROUND(100.0 * COUNT(*) FILTER (WHERE awarded_at_utc IS NOT NULL) / NULLIF(COUNT(*), 0), 1) AS fill_rate_pct,
    ROUND(MEDIAN(time_to_award_minutes) FILTER (WHERE time_to_award_minutes IS NOT NULL) / 60.0, 2) AS median_hours_to_hire,
    ROUND(QUANTILE_CONT(time_to_award_minutes, 0.75) FILTER (WHERE time_to_award_minutes IS NOT NULL) / 60.0, 2) AS p75_hours_to_hire,
    ROUND(QUANTILE_CONT(time_to_award_minutes, 0.90) FILTER (WHERE time_to_award_minutes IS NOT NULL) / 60.0, 2) AS p90_hours_to_hire,
    ROUND(MEDIAN(current_proposal_count) FILTER (WHERE awarded_at_utc IS NOT NULL), 1) AS median_proposals_at_award,
    CAST(ROUND(COALESCE(SUM(budget_mid) FILTER (WHERE awarded_at_utc IS NOT NULL), 0), 0) AS DOUBLE) AS awarded_gmv_usd
FROM live.projects
WHERE CAST(published_at_utc AS TIMESTAMPTZ) <= NOW() - INTERVAL 14 DAY
  AND budget_tier IS NOT NULL
GROUP BY budget_tier
ORDER BY MIN(budget_min);
```

### 2. Blue-Ocean Skill Opportunity Matrix

```sql
SELECT
    s.display_name AS skill,
    CAST(COUNT(DISTINCT p.project_id) AS BIGINT) AS project_count,
    ROUND(MEDIAN(p.budget_mid), 0) AS median_budget_usd,
    ROUND(MEDIAN(p.current_proposal_count), 1) AS median_proposals,
    ROUND(MEDIAN(p.daily_rate_est), 1) AS median_daily_rate_usd,
    ROUND(100.0 * COUNT(*) FILTER (WHERE p.awarded_at_utc IS NOT NULL) / NULLIF(COUNT(*), 0), 1) AS fill_rate_pct
FROM live.project_skills ps
JOIN live.skills s ON s.skill_id = ps.skill_id
JOIN live.projects p ON p.project_id = ps.project_id
WHERE CAST(p.published_at_utc AS TIMESTAMPTZ) >= NOW() - INTERVAL 90 DAY
GROUP BY s.display_name
HAVING COUNT(DISTINCT p.project_id) >= 10
ORDER BY median_budget_usd DESC;
```

### 3. Proposal Velocity Curve (The "Golden Window")

```sql
WITH bucketed AS (
    SELECT
        p.budget_tier,
        CASE
            WHEN s.minutes_since_publish <= 15   THEN '0-15m'
            WHEN s.minutes_since_publish <= 60   THEN '15-60m'
            WHEN s.minutes_since_publish <= 180  THEN '1-3h'
            WHEN s.minutes_since_publish <= 360  THEN '3-6h'
            WHEN s.minutes_since_publish <= 1440 THEN '6-24h'
            ELSE '24h+'
        END AS time_bucket,
        s.proposal_count
    FROM v_all_snapshots s
    JOIN live.projects p ON p.project_id = s.project_id
    WHERE s.status = 'Open'
)
SELECT
    budget_tier,
    time_bucket,
    ROUND(MEDIAN(proposal_count), 1) AS median_proposals,
    ROUND(QUANTILE_CONT(proposal_count, 0.90), 1) AS p90_proposals
FROM bucketed
GROUP BY budget_tier, time_bucket;
```

### 4. DST-Aware Posting Activity Heatmap (DuckDB 2.0 Native `AT TIME ZONE`)

Replaces hardcoded UTC+2 offsets with DuckDB 2.0's native IANA timezone conversion (`'Africa/Cairo'` handles Egypt DST automatically):

```sql
SELECT
    CAST(EXTRACT(DOW FROM (CAST(published_at_utc AS TIMESTAMPTZ) AT TIME ZONE 'Africa/Cairo')) AS INTEGER) AS day_of_week,
    CAST(EXTRACT(HOUR FROM (CAST(published_at_utc AS TIMESTAMPTZ) AT TIME ZONE 'Africa/Cairo')) AS INTEGER) AS hour_of_day,
    CAST(COUNT(*) AS BIGINT) AS projects_posted,
    ROUND(MEDIAN(budget_mid), 0) AS median_budget_usd,
    ROUND(MEDIAN(current_proposal_count), 1) AS median_proposals
FROM live.projects
WHERE CAST(published_at_utc AS TIMESTAMPTZ) >= NOW() - INTERVAL 60 DAY
GROUP BY 1, 2
ORDER BY 1, 2;
```

### 5. Parser Drift & `VARIANT` Telemetry Monitoring

Queries DuckDB 2.0's shredded `VARIANT` column directly to pinpoint which specific Mostaql DOM fields are drifting:

```sql
SELECT
    DATE_TRUNC('day', captured_at) AS day,
    CAST(COUNT(*) AS BIGINT) AS pages_parsed,
    ROUND(100.0 * COUNT(*) FILTER (WHERE inference_fallbacks > 0) / NULLIF(COUNT(*), 0), 2) AS fallback_rate_pct,
    ROUND(100.0 * COUNT(*) FILTER (WHERE mismatch_count > 0) / NULLIF(COUNT(*), 0), 2) AS mismatch_rate_pct,
    CAST(COUNT(*) FILTER (WHERE http_status IN (403, 429)) AS BIGINT) AS rate_limit_errors,
    -- Inspect which fields mismatched most often inside the VARIANT payload
    LIST(DISTINCT variant_keys(mismatch_payload)) FILTER (WHERE mismatch_count > 0) AS mismatched_field_sets
FROM admin.telemetry.parser_events
WHERE captured_at >= NOW() - INTERVAL 30 DAY
GROUP BY 1
ORDER BY 1 DESC;
```

---

## 6. Long-Term Parquet Archival & DuckDB 2.0 DML-in-CTE Cleanup

### Archiving SQLite Snapshots to Parquet (Async Parquet Writes in v2.0)

```sql
-- Export settled snapshots older than 90 days into compressed Parquet
COPY (
    SELECT s.project_id,
           CAST(s.captured_at_utc AS TIMESTAMPTZ) AS captured_at,
           s.minutes_since_publish,
           s.status,
           s.proposal_count
    FROM live.project_snapshots s
    JOIN live.projects p ON p.project_id = s.project_id
    WHERE p.tracking_state IN ('Settled', 'Expired')
      AND CAST(s.captured_at_utc AS TIMESTAMPTZ) < NOW() - INTERVAL 90 DAY
) TO '/data/archive/snapshots_2026_11.parquet' (FORMAT PARQUET, COMPRESSION ZSTD);
```

### Atomic Telemetry Rotation via DuckDB 2.0 DML-in-CTE

For tables stored directly inside `analytics.duckdb` (such as `admin.telemetry.parser_events`), DuckDB 2.0 lets you delete and export in a single atomic statement—preserving shredded `VARIANT` columns inside Parquet:

```sql
WITH archived AS MATERIALIZED (
    DELETE FROM admin.telemetry.parser_events
    WHERE captured_at < NOW() - INTERVAL 90 DAY
    RETURNING *
)
COPY (SELECT * FROM archived)
TO '/data/archive/telemetry_2026_11.parquet' (FORMAT PARQUET, COMPRESSION ZSTD);
```

---

## 7. Optional Remote Access via DuckDB 2.0 `quack` Protocol

If you ever want to run ad-hoc SQL queries from your local machine against the live Render/Railway analytics catalog without downloading the files, DuckDB 2.0's `quack` extension supports authenticated remote serving:

```sql
-- On Admin Server (opt-in behind private networking / strong token)
LOAD quack;
CALL quack_serve(token = getenv('DUCKDB_QUACK_TOKEN'));

-- From your local developer workstation (DuckDB 2.0 CLI)
ATTACH 'quack:your-private-host' AS prod_analytics (TOKEN '...');
CONNECT prod_analytics;
SELECT * FROM admin.telemetry.parser_events LIMIT 20;
DISCONNECT;
```

---

## 8. DuckDB 2.0 & `DuckDB.NET` 2.0 Breaking Changes Checklist

When writing C# and SQL for `MostaqlK.Admin`, enforce these **DuckDB 2.0** and **`DuckDB.NET` 2.0** rules to prevent silent bugs and runtime crashes:

| Area | Breaking Change in v2.0 | Required Mitigation in `MostaqlK.Admin` |
| :--- | :--- | :--- |
| **Storage Version 69** | Databases created by DuckDB 2.0 use storage format v69 and **cannot** be opened by DuckDB 1.x CLI or tools. | Pin all tooling (Docker container + local CLI) to **DuckDB 2.0.1 LTS**. Only use `STORAGE_VERSION 'v1.5.6'` if legacy v1.5 compatibility is explicitly required. |
| **NuGet Package Sync** | `DuckDB.NET.Data` 2.0 requires `DuckDB.NET.Bindings` 2.0; mixing 1.x and 2.0 throws `TypeLoadException`. | Reference `DuckDB.NET.Data.Full` `2.0.1-preview.1` (and upgrade to `2.0.1` stable upon GA) so data and native bindings stay locked together. |
| **`HUGEINT` → `Int128`** | `DuckDB.NET` 2.0 returns **`Int128`** (not `BigInteger`) for `HUGEINT` columns (including `SUM()` over integers). | Read `SUM()`/`COUNT()` results as `Int128` / `long` via `GetFieldValue<long>()` or cast explicitly in SQL (`CAST(... AS BIGINT)` / `DOUBLE`). |
| **Strict Float-to-Int Reads** | Reading a `DOUBLE`/`DECIMAL` with a fractional part as an integer now throws `InvalidCastException` instead of rounding. | Cast explicitly in SQL (`::INTEGER`) or read as `double`/`decimal` in C# and round in application code. |
| **`Prepare()` Lifecycle** | `DuckDBCommand.Prepare()` is now real (caches statements per connection and requires an open connection). | Open `DuckDBConnection` before calling `Prepare()`, and reuse prepared commands for repeated dashboard/telemetry writes. |
| **Transaction Abortion** | Any error inside `BEGIN ... COMMIT` (including a missing table or syntax/binder error) now immediately aborts the transaction. | Never probe for optional tables/Parquet files inside a transaction; always `ROLLBACK` on exception. |
| **Lambda Syntax** | Single-arrow lambdas (`x -> x + 1`) are disabled by default in v2.0 (and removed in v2.1). | Always use Python-style lambdas: `lambda x : x + 1`. |
| **Division / Modulo by Zero** | Integer division (`//`) and modulo (`%`) by zero throw an error instead of returning `NULL`. | Always guard with `TRY(a // b)` or `NULLIF(b, 0)`. |
| **Untyped `NULL` Columns** | `SELECT NULL AS x` creates a column of type `"NULL"` (rejecting later non-null inserts) instead of defaulting to `INTEGER`. | Always cast literals explicitly: `NULL::VARCHAR`, `NULL::DOUBLE`, `NULL::TIMESTAMPTZ`. |
| **PEG Parser Changes** | `~` / `!~` now perform **partial** regex matches (PostgreSQL behavior); `X'...'` / `B'...'` yield `BLOB`/`BITSTRING`. | Anchor regexes explicitly with `^...$` when full-string matching is intended. |
| **Triggers + Upserts** | Tables with `UPDATE`/`DELETE` triggers reject `INSERT ... ON CONFLICT`, `INSERT OR REPLACE`, and `MERGE INTO`. | Keep upsert-heavy operational state in SQLite (`admin_live.db`), or use explicit `INSERT`/`UPDATE` statements if adding DuckDB 2.0 triggers. |
| **ICU Removed from Core** | Timezones and collations moved out of the core binary into the native `icu` extension. | Pre-install both `sqlite` and `icu` extensions during Docker build so offline/cold-start containers never fail on `AT TIME ZONE`. |
| **`MERGE INTO` Duplicates** | Multiple source rows matching the same target row in `MERGE INTO` now throw an error. | Deduplicate source CTEs (`QUALIFY ROW_NUMBER() OVER (...) = 1`) before any `MERGE INTO`. |

---

## 9. Production Deployment on Linux (Render / Railway)

### NuGet Packages (`src/MostaqlK.Admin/MostaqlK.Admin.csproj`)

```xml
<ItemGroup>
  <PackageReference Include="Microsoft.Data.Sqlite" Version="10.0.10" />
  <PackageReference Include="SQLitePCLRaw.bundle_e_sqlite3" Version="3.0.5" />
  <!-- DuckDB 2.0.1 LTS bindings for .NET 10 (update to 2.0.1 stable when released) -->
  <PackageReference Include="DuckDB.NET.Data.Full" Version="2.0.1-preview.1" />
</ItemGroup>
```

### Pre-Install DuckDB 2.0 Extensions at Docker Build Time

Because DuckDB 2.0 moved `icu` out of core and our hybrid setup requires `sqlite`, bake both extensions into the container image (stored under `/app/duckdb_extensions`) so Railway/Render cold starts are instant and do not rely on runtime extension downloads:

```dockerfile
# Inside Stage 2 (Runtime) of Dockerfile
ENV DUCKDB_EXTENSION_DIR=/app/duckdb_extensions
RUN mkdir -p /data /data/archive /app/duckdb_extensions
```

At startup in `DuckDbAnalyticsService`, point DuckDB to the pre-installed extension directory:

```sql
SET extension_directory = '/app/duckdb_extensions';
LOAD sqlite;
LOAD icu;
```

### Persistent Volume Directory Layout (`/data`)

```text
/data/
├── admin_live.db          # Active SQLite OLTP database (WAL mode)
├── admin_live.db-wal      # SQLite write-ahead log
├── analytics.duckdb       # DuckDB 2.0.1 LTS catalog (Storage v69, VARIANT telemetry, views)
├── settings.json          # Admin scraper & rate-limit settings
├── keys/                  # ASP.NET Core DataProtection keys (cookie encryption)
└── archive/
    ├── snapshots_seed.parquet   # Empty schema-matching Parquet seed for first boot
    ├── snapshots_2026_11.parquet
    └── telemetry_2026_11.parquet
```

### Critical Cloud Guardrails

1. **Cap DuckDB Memory Explicitly:** DuckDB's `memory_limit` is a soft cap and defaults to ~80% of host RAM. On 512 MB–1 GB containers, set `SET memory_limit='256MB'; SET threads=2;`. DuckDB 2.0's new **disk-spilling aggregations** will automatically spill large `GROUP BY` queries to `/tmp` instead of crashing the container with OOM.
2. **Cache Expensive Dashboard Queries:** Wrap `DuckDbAnalyticsService` calls in `IMemoryCache` with a 2–5 minute TTL (plus a manual "Refresh Analytics" button in Blazor).
3. **Use DuckDB 2.0 Native Logging (Not Removed Settings):** Do not use removed v1.x settings like `enable_http_logging` or `custom_profiling_settings`. Use `CALL enable_logging('HTTP')` and `tracked_metrics` instead.
4. **Graceful Shutdown (`SIGTERM`):** In `PipelineBackgroundHost.StopAsync`, drain scraper workers, flush pending telemetry, run `CHECKPOINT;` on `analytics.duckdb`, and run `PRAGMA wal_checkpoint(TRUNCATE);` on `admin_live.db` before exit.