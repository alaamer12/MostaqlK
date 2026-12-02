# Running the Admin on Railway

The Admin is one Linux x64 ASP.NET Core process: Blazor Server UI, ingestion workers, Hangfire
scheduling, SQLite persistence and the DuckDB analytics projection in the same container. It is
designed for exactly one replica, because SQLite and DuckDB are the authority and two writers would
corrupt them.

Everything below is what the code actually reads. Values quoted from settings files or docs that the
code never touches are not listed.

## Required configuration

| Setting | How to set it on Railway | Effect |
|---|---|---|
| `ADMIN_EMAIL` | service variable | Bootstrap administrator account, created on first boot. |
| `ADMIN_PASSWORD` | service variable, secret | Password for that account. Also accepted as `AdminBootstrap:Email` / `AdminBootstrap:Password`. |
| Volume | mount a Railway volume at `/data` | All state lives there. Without it, every redeploy starts from an empty database. |

If neither credential pair is set, the process deliberately starts in **health-only mode**: it serves
`/health/live`, answers `/health/ready` with `503`, and maps nothing else. Railway will fail the
deployment after the healthcheck timeout rather than route traffic to an unusable app. That is the
intended behavior for a misconfigured service.

## Optional configuration

| Setting | Default | Effect |
|---|---|---|
| `Admin__DataRoot` | `/data` | Root for `admin_live.db`, `identity.db`, `hangfire.db`, `analytics.duckdb`, `archive/`, `keys/`, `settings.json`, `attachments/`, `log/`. Must be an absolute path. |
| `Admin__HangfireWorkerCount` | `2` (clamped 1–4) | Concurrent ingestion workers. An explicitly configured value outranks the number saved by the settings UI. |
| `Admin__MaxAttachmentBytes` | `26214400` | Attachment size ceiling; larger downloads are refused. |
| `Admin__TrustedProxyCidrs` | loopback, RFC1918, CGNAT, IPv6 local ranges | Which proxies `X-Forwarded-Proto`/`X-Forwarded-For` may be trusted from, so secure cookies, HSTS and the real client scheme work behind Railway's proxy. The shipped default covers every private range, which is right for a self-hosted LAN and wrong on a shared mesh: any peer could forge the client IP and evade the per-IP login throttle. In Production the app logs a warning when the list is still the default — pin the platform gateway (for example `Admin__TrustedProxyCidrs__0=20.0.0.0/32`) and treat that warning as the signal to do so. |
| `PORT` | `8080` | Railway injects it; the app binds `http://0.0.0.0:$PORT`. |
| `ASPNETCORE_ENVIRONMENT` | `Production` in the image | `Development` additionally loads the build-time static-asset manifest. |

Diagnostic seams (unset in normal operation): `MOSTAQLK_MEMORY_LIMIT_BYTES`, `MOSTAQLK_DIAG_NET`,
`MOSTAQLK_DB_LATENCY`, `MOSTAQLK_TRACE_FEED`. The offline browser harness additionally sets
`MOSTAQLK_E2E_FIXTURE_PATH` (fixture dashboard payloads) together with `MOSTAQLK_E2E_ALLOW_FIXTURE=1`;
in `Production` the app refuses to start on the fixture path alone, so a deployment cannot serve
synthetic dashboard data by accident.

## Image and process model

`Dockerfile` publishes framework-dependent for `linux-x64` into the `aspnet:10.0` runtime image and
runs as the image's non-root `app` user (uid 1000). `RAILWAY_RUN_UID=1000` is set in the image so
Railway gives the mounted volume to the same uid the process runs as; without it the volume is
root-owned and the first `Directory.CreateDirectory` under `Admin:DataRoot` fails with a permission
error.

`railway.json` sets `healthcheckPath: /health/ready`, `healthcheckTimeout: 300`,
`drainingSeconds: "30"`, `restartPolicyType: ON_FAILURE`, `restartPolicyMaxRetries: 10`,
`numReplicas: 1`. Startup can legitimately take minutes on a large database because the analytics
projection is refreshed before the pipeline is mapped, so the timeout is the platform default rather
than a short local one. Shutdown allows 15 seconds (`HostOptions.ShutdownTimeout`), which fits inside
the 30-second drain window.

Note that Railway documents Config-as-Code as deprecated in favour of Infrastructure as Code, with
existing files honored until 2027-01-01. The same values must be re-applied in the IaC file when this
service migrates.

## First boot on an empty volume

1. `Admin:DataRoot` and its subdirectories are created.
2. The schema is installed once, awaited, before anything else touches the database (`AdminDatabaseMigrator.InstallAsync`), so the analytics outbox cannot race it.
3. The administrator account is created from the bootstrap variables.
4. Data Protection keys are written to `/data/keys` — cookie authentication survives a restart only if that directory is on the volume.
5. Recurring Hangfire jobs register; the first discovery pass runs on its own schedule.

## Exports while a rebuild runs

A projection rebuild drops and rewrites `projection_meta`, so for the duration of the job the export
endpoint answers `503` with `analytics.projection_stale` and dashboard reads wait behind the same gate.
No recurring job performs a full rebuild — the schedule covers parquet archiving, database maintenance,
rollup refresh and the health/disk guard — so this window only appears when an operator runs
**Rebuild projection** from Settings or seeds a fresh volume. Treat a sustained `503` on exports as
"a rebuild is in progress", not as an outage, and expect it to clear when the job finishes.

## What has not been proven here

The container was **not** built or run during this delivery: Docker is not installed on the build
machine, and no Railway project was deployed with these credentials. The statements above come from
reading the code that reads those settings, from the published output layout, and from the local
production-like loopback run (`tools/admin-e2e.ps1 -ProductionLike`). The first real Railway
deployment therefore still needs, in order: a volume attached at `/data`, the two bootstrap
variables, one replica, and a check that `/health/ready` goes green and `admin_live.db` grows.
