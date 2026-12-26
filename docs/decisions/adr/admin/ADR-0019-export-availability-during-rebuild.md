# ADR-0019 — Exports Refuse While a Projection Rebuild Runs

| Field          | Value                                                                                                    |
| -------------- | -------------------------------------------------------------------------------------------------------- |
| Status         | Accepted                                                                                                 |
| Date           | 2026-12-01                                                                                               |
| Deciders       | Agent, under the brief's §1 authority over implementation; found while diagnosing a failing browser test |
| Technical area | Analytics availability, concurrency, verification harness design                                         |
| Supersedes     | —                                                                                                        |
| Superseded by  | —                                                                                                        |
| Version        | 1.0.4.dev100 / build 105                                                                                 |

## Question the work asked

When a projection rebuild is in progress, what should an export request and a
dashboard read do: wait,
serve the previous snapshot, or refuse?

## Context

`DuckDbAnalyticsProjection.RefreshLocked(rebuild: true)` drops
`projection_meta` before rebuilding it
(`src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.cs:724-736`), and the
row is only re-stamped with
`last_success_utc` when the whole job succeeds (same file:867-882).
`ProjectionStatus.Lag` maps a missing
success stamp to `TimeSpan.MaxValue` (`AnalyticsModels.cs:85-86`), so
`ExportService` fails its freshness
check (`Services/ExportService.cs:178`) and answers
`analytics.projection_stale`, which the API maps to
HTTP 503 (`Api/DashboardEndpoints.cs:267`). Reads are not refused: they take
the projection gate and wait
behind the job.

This surfaced as a red browser test, not as a theory. The offline suite's
export test passed the overview
CSV and then got 503 on the economics CSV for four minutes: the readiness
helper had proven itself with one
successful export while the rebuild it had queued was still waiting for the
gate, and the job then dropped
`projection_meta` underneath the rest of the run.

## Options considered

- **Serve the previous snapshot during a rebuild.** Rejected: the projection is
  a single DuckDB file with one
  writer, so "previous snapshot" means keeping the old tables readable while
  the new ones are written — a
  second copy of the projection and a swap protocol, for a job that no
  recurring schedule runs. It would also
  let an admin export a file whose contents silently disagree with what the
  dashboard showed a minute earlier.
- **Queue the export behind the job and return it when ready.** Rejected: an
  export streams a response body;
  parking an HTTP request for the duration of a multi-minute rebuild trades a
  fast honest 503 for a request
  that will be killed by the platform's own timeout, with no cancellation
  semantics on the client side.
- **Refuse with 503 and make the caller retry.** Chosen. The refusal is
  specific
  (`analytics.projection_stale`), the audit trail records the rejection
  (`Services/ExportService.cs:180`), and the operator-facing meaning is now
  written down rather than
  discovered.
- **Loosen the browser test so it stops failing.** Rejected: the assertion (a
  200 with real rows) is the
  product claim; the environment was wrong about when readiness had actually
  been proven.

## Decision

Keep the refusal. Fix the two things that made it look like a defect:

1. `PopulatedAdminFixture.EnsureProjectionPopulatedAsync` now requires two
   consecutive overview exports
   reporting the seeded project count before it declares the projection ready,
   so a job still queued behind
   the gate cannot be mistaken for a completed one.
2. `AdminBrowserTests.GetExportAsync` waits 420s rather than 240s, because the
   correct bound is the rebuild
   job, not an arbitrary request timeout — and it still asserts a 200 with real
   content.

## Consequences

- Exports are unavailable for the duration of a rebuild, and dashboards wait
  behind it. That is a real
  availability cost, accepted deliberately, and it is documented for operators
  in
  `docs/deployment/railway.md` ("Exports while a rebuild runs").
- The window is bounded in practice: `JobRegistry.RegisterRecurringJobs`
  schedules parquet archiving,
  database maintenance, rollup refresh and the health/disk guard, but no
  recurring full rebuild. The job
  runs when an operator presses it or when a fresh volume is seeded.
- Browser tests that seed data must treat "an export succeeded" as insufficient
  proof of a settled
  projection, which is why the readiness check is now count-twice rather than
  count-once.
- `ProjectionStatus.Lag` still conflates "never succeeded" with "very old". A
  caller cannot distinguish a
  first-run volume from a decayed one; if that distinction ever matters, it
  belongs in the status record,
  not in a special case at the call site.

## Reversal boundary

Serving stale data during a rebuild requires the projection to keep a readable
previous generation and an
atomic swap — new tables plus a versioned meta row — and then moving the
freshness check in `ExportService`
ahead of the read lease. That is a storage-layout change (ADR-0003 and ADR-0010
territory), not a flag, so
reversing this decision should arrive as a superseding ADR rather than as a
conditional.
