# Input: `status-log` (clean entity, append-only)

Time-ordered lifecycle observations captured by the background re-poller.

**Basis:** `observed` in Admin
(`apps/admin/src/MostaqlK.Admin/Ingestion/IngestionSchema.cs`:
`project_snapshots` + `lifecycle_events` -> DuckDB `projection_observations` +
`projection_lifecycle_events`).

> **Implementation margin (remove once shipped):** The Stage 4 console probe
> only queried the 4 core `CoreSchemaModule` tables and missed Admin's
> `IngestionSchema` tables (`project_snapshots` and `lifecycle_events`). Ensure
> `DashboardPageReader` queries `projection_observations` and
> `projection_lifecycle_events` directly for survival, velocity, funnel, and
> Day-45 latent hire audit.

## Raw

At each scheduled re-poll of an active project, the collector fetches the
detail page and records the localized status label (`مفتوح`, `قيد التنفيذ`,
`مغلق`, `ملغى`, `مكتمل`), current `proposal_count`, and
`ongoing_communications_count`.

## Clean (canonical row)

| field                          | type                                                                                                          | null when             |
| ------------------------------ | ------------------------------------------------------------------------------------------------------------- | --------------------- |
| `project_key`                  | link to `project`                                                                                             | never                 |
| `source_id`                    | platform registry id                                                                                          | never                 |
| `observed_at`                  | UTC ISO-8601 fetch timestamp                                                                                  | never                 |
| `status`                       | shared status vocabulary (`open`, `awarded`, `in_progress`, `completed`, `closed`, `auto_closed`, `vanished`) | never                 |
| `proposal_count`               | non-negative integer at `observed_at`                                                                         | `bidVelocity = false` |
| `ongoing_communications_count` | non-negative integer at `observed_at`                                                                         | hidden                |

## Derived per project

| field                | rule                                                                                                                       |
| -------------------- | -------------------------------------------------------------------------------------------------------------------------- |
| `exit_open_at`       | `observed_at` of the **first** snapshot with `status != open`; `null` if never seen non-open                               |
| `last_seen_open_at`  | `observed_at` of the **last** snapshot with `status = open`                                                                |
| `poll_gap_hours`     | `(exit_open_at - last_seen_open_at)` in hours = upper bound on exit-time measurement error                                 |
| `is_coarse_exit`     | `true` when `poll_gap_hours > 24 h`                                                                                        |
| `is_auto_closed_21d` | `true` on Mostaql when status transitions `open -> closed` between `20.5 d` and `21.5 d` without an award                  |
| `is_latent_hire_45d` | `true` on Mostaql when a project transitions to `awarded`/`in_progress`/`completed` between `21 d` and `45 d` post-publish |

## Cleaning rules

| #  | rule                                                                                                                                                                                             | surfaced as            |
| -- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ---------------------- |
| S1 | **Successful fetches only:** HTTP errors, timeouts, or parse failures never write a `status-log` row                                                                                             | poll-failure telemetry |
| S2 | **First-exit immutability:** if a project later re-opens (`awarded -> open`), retain all rows in the log but keep `exit_open_at` at the first exit for survival curves (track reopen separately) | reopen rate            |
| S3 | **Coarse exit flagging:** rows with `poll_gap_hours > 24 h` are tagged `is_coarse_exit = true` and counted under `PARTIAL_COVERAGE`                                                              | coarse-exit share %    |
| S4 | **Vanished listings (404/deleted):** record `status = vanished` and treat as right-censored at `last_seen_open_at` for survival, never as awarded                                                | vanished share %       |
