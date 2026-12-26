# ADR-0011 — Linux Deployment, Memory Limits, and Health

| Field          | Value                                                                                         |
| -------------- | --------------------------------------------------------------------------------------------- |
| Status         | Accepted                                                                                      |
| Date           | 2026-11-27                                                                                    |
| Deciders       | Owner's deployment requirements; implementation agent selected the resource and health policy |
| Technical area | Deployment, reliability, resource bounds                                                      |
| Supersedes     | —                                                                                             |
| Superseded by  | —                                                                                             |

## Decision

Deploy one Linux container from a multi-stage .NET 10 build. Bind to the
platform-provided `$PORT`, honor forwarded headers from the trusted proxy,
persist all state under `/data`, and run a 15-second graceful shutdown. Provide
separate liveness and readiness endpoints. Size the default 512 MB container
with a 128 MB DuckDB limit, a 160 MB managed heap hard limit, bounded
SQLite/HTTP buffers, and a cgroup-aware governor that throttles at 75 percent
and sheds optional work at 88 percent.

## Context

Railway is the primary deployment target. The container also remains portable
to comparable Linux hosts, but Render is not a required validation target. The
budget is 512 MB–1 GB swapless. Native libraries, managed heap, SQLite page
caches, Hangfire polling/workers, sockets, and DuckDB all consume memory. The
supplied documents contain inconsistent DuckDB limits and optimistic
working-set test claims.

Docker is not installed in the current environment, so container execution is a
blocked validation step, not a passed one.

## Options considered

- **Deploy multiple replicas for zero downtime.** This conflicts with the
  single-replica Hangfire/SQLite/DuckDB decision and would require distributed
  storage and a different data model. It was rejected.
- **Rely on working-set observations without a hard heap limit.** This does not
  protect a swapless container from native and GC spikes. It was rejected.
- **Use one replica, explicit memory budgets, and a governor.** This matches
  the selected job model and makes pressure behavior testable. This is the
  chosen option.

## Rationale

A small single-replica service is appropriate for the expected workload if
every memory consumer is bounded. Readiness must reflect the stores required to
serve Admin requests, while liveness must remain simple enough not to restart
the process during recoverable analytics lag.

## Consequences

- A 1 GB profile uses a 256 MB DuckDB limit and a 384 MB managed heap hard
  limit. Configuration profiles are explicit rather than auto-detected from
  host memory.
- Hangfire uses a dedicated bounded SQLite connection pool and defaults to two
  workers, clamped to 1–4. Its database growth and polling contribution are
  included in resource tests.
- Runtime settings include `DOTNET_gcServer=0`, `DOTNET_GCConserveMemory=9`,
  the selected `DOTNET_GCHeapHardLimit`, `MALLOC_ARENA_MAX=2`, and documented
  malloc thresholds. The Docker image defaults to the 512 MB profile with a 160
  MB managed heap hard limit.
- The governor uses cgroup current/max values when available. Its soft
  threshold is 75 percent with recovery below 70 percent; hard is 88 percent
  with recovery below 80 percent.
- Hard pressure pauses new ingestion and exports, cancels optional cache
  warming, and returns 503 for optional work. It does not discard committed
  data.
- Forwarded headers are accepted only from configured trusted proxy CIDRs.
  Defaults cover loopback and private/RFC1918/CGNAT/ULA ranges used by
  container and Railway networking; deployments can narrow
  `Admin__TrustedProxyCidrs` to their actual proxy ranges.
- `/health/live` checks only process responsiveness. `/health/ready` checks
  required SQLite, Identity, configuration, analytics readiness, and source
  readiness. The host stopping token makes readiness false before shutdown
  drain.
- Disk warning begins at 80 percent. At 90 percent, the host stops optional
  exports and ingestion, then runs bounded archive/rotation work if safe.
- Docker build, image size, startup, restart persistence, memory soak, SIGTERM,
  and Railway deployment remain required release evidence when their execution
  environments are available.

## Delivered state

The image ships one profile: the 512 MB numbers above
(`DOTNET_GCHeapHardLimit=0xA000000` = 160 MiB).
The 1 GB profile is a documented intent, not a switch — moving a deployment to
it means editing those
constants in `Dockerfile`, because no `MostaqlK__MemoryProfile` selector was
implemented and the
governor reads the limits the process actually has (cgroup max, then
`GC.GetGCMemoryInfo`). Disk
pressure is measured on the mount that holds `Admin:DataRoot`, so a container
with `/data` on a
separate volume sees the volume's free space, not the image layer's.

## Reversal boundary

Memory profiles and thresholds are configuration. Moving to multiple replicas
requires revisiting ADR-0014, Hangfire storage, lease ownership, Identity key
storage, and archive concurrency as one architectural change.
