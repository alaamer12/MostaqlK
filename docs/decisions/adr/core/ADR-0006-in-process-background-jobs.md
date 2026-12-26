# ADR-0006 — In-Process Background Jobs and Shutdown

| Field          | Value                                                               |
| -------------- | ------------------------------------------------------------------- |
| Status         | Superseded                                                          |
| Date           | 2026-11-27                                                          |
| Deciders       | Implementation agent under the no-question continuation instruction |
| Technical area | Background processing, operations                                   |
| Supersedes     | —                                                                   |
| Superseded by  | ADR-0014                                                            |

This is a historical decision record. The owner selected Hangfire; see
`ADR-0014-hangfire-background-jobs.md` for the active scheduler design.

## Decision

Use in-process `BackgroundService` jobs with `PeriodicTimer` and Cronos. Do not
add Hangfire, Quartz, or an external cron dependency. Run one application
replica. A persisted job coordinator prevents scheduled and manual runs of the
same job from overlapping and records every run's start, finish, outcome, and
cancellation.

On shutdown, stop accepting new work and allow up to 15 seconds for active work
to reach a safe checkpoint. Persist completed units and lease state, then
cancel the remainder. Do not promise to finish all queued work.

## Context

The tech-stack document requires Hangfire, while the dedicated scheduled-jobs
document explicitly rejects it in favor of in-process jobs. The deployment
target is a small single-replica container with a persistent volume and
constrained memory. Adding a second job runtime and database would increase
operational surface without solving a stated requirement.

The requirements also conflict between finish-all shutdown and a 15-second
drain. A bounded drain is the only behavior compatible with container
termination deadlines.

## Options considered

- **Use Hangfire with SQLite storage.** This provides a dashboard and durable
  job queue, but contradicts the dedicated jobs specification and adds a
  storage/migration owner. It was rejected.
- **Use external cron.** This moves scheduling outside the application and
  complicates secure command authentication and single-replica coordination. It
  was rejected.
- **Use coordinated in-process jobs.** This keeps one deployment unit, one
  scheduler, and one operational model. It is the chosen option.

## Rationale

The application already needs durable lifecycle leases and job-run history in
SQLite. The same coordinator can provide retry, manual-run, and overlap
protection without another database or hosting process.

## Consequences

- The job set is: `PipelineBackgroundHost`, `LifecycleRePollerScheduler`,
  `DatabaseMaintenanceJob`, `ParquetArchiveJob`, `AnomalyAndRollupJob`, and
  `HealthAndDiskGuardJob`.
- Each job exposes next run, last run, last outcome, duration, and a manual Run
  Now command.
- Manual Run Now uses the same lock and idempotency rules as scheduled
  execution. A second request returns the active run rather than starting
  another.
- Exceptions are isolated per job and recorded with a safe error code. One
  failed job does not terminate the host or suppress unrelated jobs.
- Cancellation checkpoints occur between bounded batches. SQLite transactions
  commit each completed batch.
- Shutdown order is: readiness false, stop schedulers, stop HTTP intake, drain
  active jobs, checkpoint/cancel, flush logs, dispose stores.

## Reversal boundary

Jobs depend on `IJobCoordinator` and `IJob` contracts. A future external
scheduler can invoke the same job implementations, but adopting its storage or
dashboard would be a new ADR.
