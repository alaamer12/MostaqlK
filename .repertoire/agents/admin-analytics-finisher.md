# Admin Analytics Finisher

**Agent:** admin-analytics-finisher (master completed verification after stopping the background slice)

## Goal

Finish the partially implemented analytics review remediation for authoritative history, per-source freshness, archive integrity, and operation-level read consistency.

## Changes

- Rebuild/refresh now projects immutable `project_snapshots` by stable `snapshot:<id>` event identity and preserves `observed_at_utc`; current project rows are only a fallback for projects without snapshots.
- Freshness now compares normalized per-source row counts and microsecond watermarks, including multi-source backfills and sources with no current rows.
- Archive startup/recovery verifies every manifested Parquet file checksum, schema, row count, and readability before trusting archive views or deleting duplicate live observations. Corruption fails closed and restores live coverage.
- Added `AnalyticsReadLease`; dashboard and export operations hold one lease across freshness checks, all page queries, export preparation, and streaming. Maintenance cannot interleave.
- Unchanged ingestion snapshots are deduplicated by the latest content hash while `last_observed_at_utc` continues to record every sighting.

## Files

- `src/MostaqlK.Admin/Analytics/AnalyticsModels.cs`
- `src/MostaqlK.Admin/Analytics/ProjectionFactMapper.cs`
- `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.cs`
- `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.Archive.cs`
- `src/MostaqlK.Admin/Analytics/DashboardPageReader.cs`
- `src/MostaqlK.Admin/Services/DashboardQueryService.cs`
- `src/MostaqlK.Admin/Services/ExportService.cs`
- `tests/MostaqlK.Admin.Tests/AnalyticsTests.cs`

## Verification

- Full Admin suite: **107 passed, 0 failed** (`dotnet test tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj -c Debug --logger console;verbosity=detailed --blame-hang-timeout 60s`).
- Admin Release/Debug compile: **0 warnings, 0 errors**.
- Engine suite: **42 passed, 0 failed**.
- Package vulnerability audit: **no vulnerable packages**.
- `git diff --check`: clean.

## Remaining external evidence

Docker/container execution, Railway deployment, authenticated Mostaql ingestion, and Linux cgroup soak remain not executed in this environment.
