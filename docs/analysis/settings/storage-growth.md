---
name: Shared Storage Growth (SQLite + DuckDB + Parquet)
page: /admin/settings
kind: raw
data-shape: monthly stacked area time series (MB) across 3 storage tiers against disk quota
interaction: interactive
variations: none
uses: [_inputs/pipeline-telemetry, _helpers/status-color, _helpers/domain-fit, _helpers/format-value]
---

# Shared Storage Growth (SQLite + DuckDB + Parquet)

## 1. Question & audience

"How fast are our live database, analytical warehouse, and cold Parquet archive
growing relative to our `1,024 MB` disk guard quota?" Used by operators tuning
retention and rotation jobs.
Literacy tier: **A** (`C-1`).
**Consolidation check:** accompanies the background maintenance job schedule
table (`DatabaseMaintenanceJob`, `ParquetArchiveJob`, `AnomalyAndRollupJob`,
`HealthAndDiskGuardJob`) in the Shared Storage zone.

## 2. What the viewer sees

|   | meaning                                         | unit / scale                                                                                        |
| - | ----------------------------------------------- | --------------------------------------------------------------------------------------------------- |
| X | monthly snapshot (last `6` months)              | chronological month labels                                                                          |
| Y | cumulative storage footprint across all 3 tiers | `MB`, zero-based (`domain-fit`, extending to show `quota_mb` reference line when `>= 60%` utilized) |

- Frame (`C-2`): title, description, headline utilization pill
  (`"<used> MB / <quota> MB (<pct>%)"`), as-of.

## 3. Marks & layers

| # | drawable (role)                                                       | represents                                     | source               | drawn when                   | label                                        |
| - | --------------------------------------------------------------------- | ---------------------------------------------- | -------------------- | ---------------------------- | -------------------------------------------- |
| 1 | **Live SQLite WAL (`admin_live.db`)** (data series, stacked area)     | hot operational DB size (MB)                   | `live_db_mb`         | always                       | legend `"admin_live.db (SQLite)"`            |
| 2 | **Analytical Store (`analytics.duckdb`)** (data series, stacked area) | rollup & VARIANT analytics DB size (MB)        | `analytics_db_mb`    | always                       | legend `"analytics.duckdb (DuckDB)"`         |
| 3 | **Cold Archive (`archive/*.parquet`)** (data series, stacked area)    | ZSTD-compressed `>90d` historical archive (MB) | `archive_parquet_mb` | always                       | legend `"archive/*.parquet (ZSTD)"`          |
| 4 | **Disk Guard Quota** (reference line, dashed alarm)                   | configured hard capacity cap (`quota_mb`)      | `quota_mb`           | when total `>= 60%` of quota | edge label `"Disk Guard Quota (<quota> MB)"` |

## 4. Data it needs

- **Data shape:** monthly stacked sizes · **Grain:** `snapshot_month` (global
  across all platforms) · **Default span:** `6` months · **Freshness:** every
  `30m` via `HealthAndDiskGuardJob`.
- **Clean entities:** `_inputs/pipeline-telemetry` (`storage-snapshot`).
- **View-ready structure:**
  `rows: [{ month, live_db_mb, analytics_db_mb, archive_parquet_mb, total_mb,
  quota_mb }]`

## 5. Calculation

Direct monthly end-of-period snapshot values;
`total_mb = live_db_mb + analytics_db_mb + archive_parquet_mb`;
`utilization_pct = 100 * total_mb / quota_mb`.

## 6. Parameters

| parameter            | value      | reason                                                | tunable |
| -------------------- | ---------- | ----------------------------------------------------- | ------- |
| `quota_mb`           | `1,024 MB` | default local disk guard threshold observed in v3.5   | yes     |
| `retention_hot_days` | `90 days`  | triggers Parquet cold rotation in `ParquetArchiveJob` | yes     |

## 7. More than one series or variable

3 fixed storage-tier series using ordered tonal intensity (`sequential-ramp`).
Ignores global `platforms` filter (shared storage across all sources).

## 8. States (concrete)

| state (scope)                                    | treatment | what the viewer sees                                                               |
| ------------------------------------------------ | --------- | ---------------------------------------------------------------------------------- |
| `LOW_HISTORY` (chart: `< 2` monthly snapshots)   | `reduce`  | single stacked bar for current month + note "Trend curve activates after 2 months" |
| `STALE` (chart: `HealthAndDiskGuardJob` overdue) | `warn`    | caution as-of pill                                                                 |

## 10. Interaction

| alias | fills                                                                                               |
| ----- | --------------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: month, MB per storage tier, total MB, `%` of quota                                  |
| `S`   | selectable: storage tiers (`Disk Guard Quota` non-hideable)                                         |
| `F`   | `[EXCEPTION]` ignores global `platforms` filter because storage files are shared across all sources |

- **URL parameters:** none (shared operational state).

## 11. Worked example

`Dec` snapshot: `SQLite = 268 MB`, `DuckDB = 202 MB`, `Parquet = 214 MB` ->
`Total = 684 MB / 1,024 MB` (`66.8%` utilization -> Disk Guard Quota line
shown).

## 12. Reading guide

- Watch whether `admin_live.db` flattens after 90 days (confirming
  `ParquetArchiveJob` rotation is working) while compressed Parquet grows
  linearly at a lower slope.
- **Does not prove:** per-platform disk share — check table row counts in
  `telemetry` if one high-volume platform like Upwork dominates growth.

## 13. Open decisions

- `O-4` (resolved): periodic storage snapshots are already persisted in DuckDB
  `projection_storage_history` (`recorded_at`, `sqlite_mb`, `duckdb_mb`,
  `archive_mb`, `attachments_mb`) via `RecordStorageHistoryAsync`.
