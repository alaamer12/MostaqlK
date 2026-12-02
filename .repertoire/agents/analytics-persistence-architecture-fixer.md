# Analytics Persistence Architecture Fixer

**Agent:** analytics-persistence-architecture-fixer (master completed integration and verification after the background slice reached its turn limit)

## Goal

Replace broad analytics refreshes with a durable, source-scoped incremental outbox while preserving immutable snapshot facts, authoritative Parquet archives, late historical rows, and rebuildability.

## Changes

- Added the monotonic `ingestion_outbox.sequence` contract, stable event IDs, per-source `projection_watermarks`, one-time legacy backfill, and snapshot fact capture/immutability triggers.
- Added transactional outbox events for project, snapshot, relation, owner, Admin work-item, and discovery-backlog changes.
- Added incremental DuckDB application of pending batches, changed-date rollups, relation rewrites, owner/backlog updates, project deletion, and accurate projected-row metadata.
- Preserved full-history rebuilds for explicit maintenance and recovery.
- Kept archive exclusion exact by `(source_id, site_project_id, observed_at, content_hash)` so late rows in archived periods remain visible.
- Consolidated Admin schema migration under `AdminDatabaseMigrator` and kept desktop schema ownership separate.

## Files

- `src/MostaqlK.Admin/Analytics/AnalyticsPersistenceSchema.cs`
- `src/MostaqlK.Admin/Analytics/AnalyticsOutboxStore.cs`
- `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.Incremental.cs`
- `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.cs`
- `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.Archive.cs`
- `src/MostaqlK.Admin/Persistence/AdminDatabaseMigrator.cs`
- `src/MostaqlK.Admin/Persistence/AdminSchemaInstaller.cs`
- `src/MostaqlK.Admin/Ingestion/IngestionSchema.cs`
- `tests/MostaqlK.Admin.Tests/AnalyticsPersistenceTests.cs`
- `tests/MostaqlK.Admin.Tests/SchemaMigrationTests.cs`
- `tests/MostaqlK.Admin.Tests/SnapshotFactsTests.cs`
- `tests/MostaqlK.Admin.Tests/ArchiveLateRowTests.cs`

## Verification

- Complete Admin suite on the integrated build: **217 passed, 0 failed**.
- Analytics persistence/archive/snapshot focused run: **45 passed, 1 failed**; the failure exposed a project-delete observation cleanup gap.
- Project-delete regression after cleanup and rollup-date remediation: **1 passed, 0 failed**.
- Final full-suite, format, publish, browser, and package results are recorded in `docs/verification/blazor-admin-delivery.md`.

## Remaining external evidence

Docker/container execution, Railway deployment, authenticated Mostaql ingestion, and Linux cgroup/SIGTERM soak remain not executed in this environment.
