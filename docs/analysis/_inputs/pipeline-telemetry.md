# Input: `pipeline-telemetry` (operational entities)

Operational scrape health, parser provenance drift, and storage footprint
records.

**Basis:** `observed` for `FieldProvenance` (`structural`, confidence `1.0`),
`ISourceNormalizer` lineage (`RequiresDriftLog`,
`FailureCode = DRIFT_SHAPE_CHANGED`, currently logged to JSONL via
`FieldDriftLogger`), `projection_telemetry` (from SQLite `telemetry_events`),
and `storage-snapshot` (`observed` in DuckDB `projection_storage_history`);
`planned` for persisting `FieldProvenance`/`Lineage` into a
`parser_drift_events` DB table.

> **Implementation margin (remove once shipped):**
>
> - `storage-snapshot` is already persisted in DuckDB
> (`projection_storage_history` via `RecordStorageHistoryAsync`).
> - `FieldDriftLogger` writes `field-drift-*.jsonl` to disk; add a
> SQLite/DuckDB sink (`parser_drift_events`) so `telemetry/parser-dom-drift`
> can query field-level provenance and `DRIFT_SHAPE_CHANGED` directly.

## Clean entities

### A. `parser-drift-log` (one row per parsed field observation)

| field                 | type                                                                       | null when            |
| --------------------- | -------------------------------------------------------------------------- | -------------------- |
| `observed_at`         | UTC ISO-8601 timestamp                                                     | never                |
| `source_id`           | platform registry id                                                       | never                |
| `project_key`         | link to `project`                                                          | listing-page failure |
| `field_key`           | canonical field (`budget`, `hire_rate`, `proposal_count`, `duration`, ...) | never                |
| `extraction_source`   | `structural` · `inference_fallback` · `failed`                             | never                |
| `confidence`          | decimal `0..1`                                                             | never                |
| `drift_code`          | e.g., `DRIFT_SHAPE_CHANGED`, `SELECTOR_MISS`, `null`                       | clean                |
| `raw_variant_payload` | schema-less diagnostic payload (stored in analytical warehouse)            | clean                |

### B. `pipeline-health-window` (rolling per-platform status)

| field                         | type                 | note                                           |
| ----------------------------- | -------------------- | ---------------------------------------------- |
| `source_id`                   | platform registry id | never                                          |
| `is_paused`                   | boolean              | operator toggle                                |
| `current_rpm`, `max_rpm`      | decimals             | against per-source cap                         |
| `http_ok_pct`                 | decimal `0..100`     | rolling 24h HTTP 200 share                     |
| `dwrr_pressure`               | decimal `>= 1.0`     | adaptive scheduler interval stretch multiplier |
| `polls_24h`, `active_workers` | integers             | operational counters                           |
| `last_success_at`             | UTC timestamp        | drives `STALE` state (`_states.md`)            |

### C. `storage-snapshot` (periodic size ledger)

| field                | type          | note                                     |
| -------------------- | ------------- | ---------------------------------------- |
| `captured_at`        | UTC timestamp | daily/monthly rollup                     |
| `live_db_mb`         | decimal MB    | operational SQLite WAL database          |
| `analytics_db_mb`    | decimal MB    | analytical DuckDB store                  |
| `archive_parquet_mb` | decimal MB    | compressed cold Parquet archive          |
| `quota_mb`           | decimal MB    | disk guard threshold (`1024 MB` default) |
