# Running the Admin on Railway

> Production deployment and container runbook for `apps/admin` (`linux-x64`
> single-replica container).
> Stack overview: [`admin-stack.md`](admin-stack.md).

The Admin is one Linux x64 ASP.NET Core process: Blazor Server UI, ingestion
workers, Hangfire scheduling, SQLite persistence, and the DuckDB analytics
projection in the same container. It is designed for **exactly one replica**,
because SQLite and DuckDB are the local authority and two writers would corrupt
them.

## Required Configuration

| Setting          | How to set on Railway     | Effect                                                                              |
| ---------------- | ------------------------- | ----------------------------------------------------------------------------------- |
| `ADMIN_EMAIL`    | service variable          | Bootstrap administrator account, created on first boot                              |
| `ADMIN_PASSWORD` | service variable (secret) | Password for that account (also `AdminBootstrap:Email` / `AdminBootstrap:Password`) |
| Volume           | mount at `/data`          | Persistent storage for DBs, archive, Data Protection keys, attachments, logs        |

If neither credential pair is set, the process starts in **health-only mode**
(`/health/live` -> 200, `/health/ready` -> `503`), failing deployment safely
rather than exposing an unconfigured host.

## Optional Configuration

| Setting                      | Default                              | Effect                                                                                                                                            |
| ---------------------------- | ------------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Admin__DataRoot`            | `/data`                              | Absolute root for `admin_live.db`, `identity.db`, `hangfire.db`, `analytics.duckdb`, `archive/`, `keys/`, `settings.json`, `attachments/`, `log/` |
| `Admin__HangfireWorkerCount` | `2` (clamped 1–4)                    | Concurrent ingestion workers (outranks UI setting)                                                                                                |
| `Admin__MaxAttachmentBytes`  | `26214400`                           | Attachment download size cap                                                                                                                      |
| `Admin__TrustedProxyCidrs`   | loopback, RFC1918, CGNAT, IPv6 local | Trusted reverse proxies for `X-Forwarded-*`; pin gateway CIDR in Production                                                                       |
| `PORT`                       | `8080`                               | Container HTTP listen port (`http://0.0.0.0:$PORT`)                                                                                               |
| `ASPNETCORE_ENVIRONMENT`     | `Production`                         | `Development` loads build-time static-asset manifest                                                                                              |

Diagnostic / test seams (unset in Production): `MOSTAQLK_MEMORY_LIMIT_BYTES`,
`MOSTAQLK_DIAG_NET`, `MOSTAQLK_DB_LATENCY`, `MOSTAQLK_TRACE_FEED`,
`MOSTAQLK_E2E_FIXTURE_PATH`, `MOSTAQLK_E2E_ALLOW_FIXTURE`.

## Image & Boot Sequence

- `apps/admin/Dockerfile` publishes framework-dependent `linux-x64` into
  `aspnet:10.0` running as non-root `app` (`RAILWAY_RUN_UID=1000`).
- `apps/admin/railway.json` sets `healthcheckPath: /health/ready`,
  `healthcheckTimeout: 300`, `drainingSeconds: "30"`, `numReplicas: 1` (note
  Railway deprecates Config-as-Code in favor of IaC after 2027-01-01).
- First boot creates `/data/*`, awaits `AdminDatabaseMigrator.InstallAsync`,
  creates the admin user, persists Data Protection keys to `/data/keys`, and
  registers recurring Hangfire jobs.
- Container runtime on Railway itself remains unverified until an actual
  Railway deployment environment and Docker host are exercised
  (`apps/admin/Dockerfile` builds in CI `build-linux-container`).
