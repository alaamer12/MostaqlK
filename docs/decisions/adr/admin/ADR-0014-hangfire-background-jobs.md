# ADR-0014 — Hangfire Background Jobs and Shutdown

| Field          | Value                                                                                 |
| -------------- | ------------------------------------------------------------------------------------- |
| Status         | Accepted                                                                              |
| Date           | 2026-11-27                                                                            |
| Deciders       | Owner selected Hangfire; implementation agent selected the bounded integration design |
| Technical area | Background processing, scheduling, operations                                         |
| Supersedes     | ADR-0006                                                                              |
| Superseded by  | —                                                                                     |

## Decision

Use Hangfire with `Hangfire.AspNetCore` and `Hangfire.Storage.SQLite` as the
authoritative recurring-job scheduler and durable job queue. Store its schema
in `/data/hangfire.db`, separate from `identity.db` and `admin_live.db`, and
run one application replica with a bounded Hangfire worker count. Expose the
Hangfire dashboard only through the single-administrator authorization policy.

Use `BackgroundService` only for process lifetime, the continuous bounded
pipeline loop, and graceful shutdown. Do not maintain a second recurring
scheduler based on `PeriodicTimer` or Cronos. Hangfire cron expressions use
UTC. Continuous ingestion processes bounded batches rather than creating one
Hangfire job per project.

## Context

The imported tech-stack specification requires Hangfire, while the earlier jobs
document rejected it. The owner resolved that conflict in favor of Hangfire on
2026-11-27. The Admin runs on one persistent Linux replica with constrained
memory, SQLite operational leases, and a 15-second shutdown target.

Hangfire adds a dedicated database and managed polling workers, but provides
durable enqueueing, retries, recurring schedules, job state, and an operational
dashboard without a second hosting process.

## Options considered

- **Keep the ADR-0006 in-process scheduler.** This has a smaller dependency
  footprint but rejects the owner's explicit Hangfire choice and duplicates
  durable job behavior already needed by the Admin. It was rejected.
- **Use an external cron process.** This complicates deployment,
  authentication, cancellation, and operational evidence. It was rejected.
- **Use Hangfire with bounded workers and a dedicated SQLite store.** This
  preserves one deployment unit while giving durable scheduling and observable
  execution. It is the chosen option.

## Rationale

Hangfire owns scheduling and retry state; `admin_live.db` remains authoritative
for projects, observations, leases, and business audit records. Separating the
Hangfire schema avoids its polling writes competing directly with ingestion
transactions. Bounded batches keep queue depth, transaction duration, memory,
and shutdown work controlled.

## Consequences

- Persistent state includes `/data/hangfire.db`; backups include it when
  queued/recurring-job continuity is required.
- The SQLite provider opens connections with `FullMutex`. Its distributed-lock
  heartbeat and scheduler/job operations share connection instances; the
  provider default `NoMutex` can corrupt a fresh database under that
  concurrency (upstream issue #79). Because this deployment is explicitly
  single-replica, `SingleReplicaSQLiteStorage` replaces only the provider
  distributed-lock acquisition with a no-op disposable while retaining the
  durable queue/recurring schema. A regression test exercises concurrent
  heartbeat/writes with `FullMutex`, and another registers recurring jobs
  through the single-replica storage. Moving to multiple replicas requires a
  new locking/storage ADR.
- Hangfire worker count defaults to two and is configurable from one to four.
  Queue names separate pipeline, analytics, and maintenance work; optional
  analytics work is skipped under hard memory or disk pressure.
- Recurring jobs are `PipelineDispatcher` every minute,
  `LifecycleRePollerDispatcher` every minute, `DatabaseMaintenance` every six
  hours, `ParquetArchive` daily at 03:00 UTC, `AnomalyAndRollup` hourly at
  minute 5, and `HealthAndDiskGuard` every 30 minutes.
- Scheduled and manual invocations use the same job methods. `job_runs` in
  `admin_live.db` records the logical run key, Hangfire job id, fencing/lease
  token, start, finish, outcome, and safe error code.
- Manual Run Now is idempotent by logical run key. If that run is active, the
  API returns the active run instead of enqueueing duplicate work.
- Hangfire retries are bounded. Permanent failures remain visible and do not
  cause unbounded replay or delete committed data.
- DuckDB access remains serialized behind the analytics connection gate;
  Hangfire concurrency cannot open unrestricted analytical connections.
- Shutdown sets readiness false, stops new enqueueing and HTTP intake, waits up
  to 15 seconds for active jobs to checkpoint, then cancels remaining work.
  Hangfire and application leases are left safe for recovery.
- Dashboard access requires the administrator policy and antiforgery-protected
  actions. It is never exposed as a public operations endpoint.
- Resource tests include Hangfire database growth, polling frequency, worker
  count, retry backlog, and contribution to container memory.

## Reversal boundary

Jobs implement application-owned `IJob` contracts and receive their
dependencies through DI. Replacing Hangfire would require a new ADR, migration
of queued/recurring state, and updated scheduling, retry, shutdown, dashboard,
and evidence tests. Business ingestion and lifecycle semantics remain
independent of the scheduler implementation.
