# MostaqlK Admin — Scheduled & Background Jobs Architecture

> **Target Runtime:** .NET 10 with Hangfire, ASP.NET Core hosted services, and one Linux container replica.
> **Decision authority:** `docs/adr/ADR-0014-hangfire-background-jobs.md`.
> **Reconciliation:** The owner selected Hangfire on 2026-11-27. This document supersedes the earlier `BackgroundService` + `PeriodicTimer` + Cronos-only proposal.

## 1. Runtime ownership

Hangfire is the authoritative recurring scheduler and durable job queue. It uses `Hangfire.AspNetCore` and `Hangfire.Storage.SQLite` with its own `/data/hangfire.db`. It does not share the Identity or operational schemas.

ASP.NET Core `BackgroundService` owns only process lifetime, the continuous bounded pipeline loop, and graceful shutdown. There is no second recurring timer scheduler. Recurring cron expressions are UTC, and the deployment remains single-replica because SQLite, DuckDB, DataProtection keys, and the persistent `/data` volume are node-local.

The Hangfire dashboard is available only to the authenticated single administrator. Public access is not configured.

## 2. Job inventory

| Job | Schedule / trigger | Queue | Responsibility |
| --- | --- | --- | --- |
| `PipelineDispatcher` | Every minute and manual Run Now | `pipeline` | Lease and enqueue one bounded discovery/enrichment batch according to DWRR. |
| `LifecycleRePollerDispatcher` | Every minute | `pipeline` | Lease due lifecycle rechecks and enqueue bounded P3 work without replaying missed intervals. |
| `DatabaseMaintenance` | Every six hours and shutdown when safe | `maintenance` | Checkpoint SQLite/DuckDB, run integrity checks, and apply bounded retention. |
| `ParquetArchive` | Daily at 03:00 UTC (`0 3 * * *`) | `analytics` | Verify and atomically archive eligible snapshots older than 90 days. |
| `AnomalyAndRollup` | Hourly at minute 5 (`5 * * * *`) | `analytics` | Refresh idempotent rollups and anomaly baselines. |
| `HealthAndDiskGuard` | Every 30 minutes | `maintenance` | Record memory/disk pressure and stop optional work at configured thresholds. |

The continuous pipeline loop consumes only bounded batches. It does not create one Hangfire job per project, which would grow the job store and make shutdown unbounded.

## 3. Durable execution and idempotency

- Hangfire owns enqueue, retry, recurrence, execution state, and dashboard data in `hangfire.db`.
- `admin_live.db` remains authoritative for projects, snapshots, lifecycle events, leases, and the application `job_runs` audit table.
- A `job_runs` row records the logical run key, Hangfire job id, fencing token, start, finish, outcome, and safe error code.
- Scheduled and manual Run Now calls invoke the same application job method.
- Manual Run Now uses a stable logical run key. If the run is active, the API returns that run instead of enqueueing a duplicate.
- Hangfire retry counts are bounded. Exhausted or permanent failures stay visible; no failure path deletes committed source data.
- Ingestion workers commit only while their SQLite fencing token still matches. Hangfire completion never substitutes for that business transaction check.
- DuckDB work passes through one bounded analytics gate. Hangfire workers cannot create unrestricted DuckDB connections.

## 4. Registration and bounded workers

```csharp
builder.Services.AddHangfire(config => config
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UseSQLiteStorage(configuration.GetConnectionString("Hangfire")));

builder.Services.AddHangfireServer(options =>
{
    options.WorkerCount = configuration.GetValue("Hangfire:WorkerCount", 2);
    options.Queues = ["pipeline", "analytics", "maintenance"];
    options.ServerTimeout = TimeSpan.FromMinutes(1);
    options.ShutdownTimeout = TimeSpan.FromSeconds(15);
});
```

Worker count is clamped to 1–4. Under hard memory or disk pressure, analytics and maintenance jobs are not enqueued; already committed data remains intact.

Recurring jobs are registered through an idempotent startup registrar that adds or updates the named recurring job without creating duplicates.

## 5. Shutdown and failure isolation

1. Set readiness false and stop new HTTP work and job enqueueing.
2. Stop recurring dispatch.
3. Allow up to 15 seconds for active jobs to reach a safe checkpoint.
4. Cancel remaining work; leave SQLite leases and Hangfire state recoverable.
5. Flush logs and dispose owned stores.

Each job catches non-cancellation exceptions at its execution boundary and records a safe error code. One failed job does not terminate unrelated jobs. Cancellation checkpoints occur between bounded batches, and each completed batch commits independently.

## 6. Operational rules

- Keep exactly one replica. Horizontal scaling requires a new architecture decision for SQLite, DuckDB, Identity keys, archive concurrency, and Hangfire storage.
- Use an always-on Railway service so recurring jobs are not suspended by idle hosting.
- Persist `hangfire.db` with the rest of `/data`; include it in backups when queued/recurring-job continuity is required.
- Monitor queue depth, oldest job age, retry count, execution duration, failure rate, and Hangfire database growth.
- Run the dashboard only behind administrator authorization; do not expose it through a separate public listener.
- Test schedules, retries, manual idempotency, crash recovery, shutdown drain, memory pressure, and database growth against real temporary SQLite/Hangfire storage.
