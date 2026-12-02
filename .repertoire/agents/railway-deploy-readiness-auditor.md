# Railway deploy-readiness audit — Blazor Admin (single Linux x64 container)

Agent: `railway-deploy-readiness-auditor`
Mode: READ-ONLY. No file in the worktree was modified except this report.
Worktree: `D:\.Private\MostaqlK-Canary-Blazor` (branch `feat/blazor-mostaql-scraper`, no upstream, remote `https://github.com/alaamer12/MostaqlK`)
Date: 2026-11-30

---

## 1. Goal

Verify the claim "the deliverable is genuinely Railway-ready for a single Linux x64 container running the Blazor Admin", across: container build, process model, persistence, configuration/secrets, first-run behaviour, HTTPS/reverse proxy, and doc-vs-code honesty. Report ready / missing / contradictory with file:line evidence. Nothing implemented.

## 2. What I inspected

**Deploy surface:** `Dockerfile`, `.dockerignore`, `railway.json`, `MostaqlK.Web.slnx`, `.github/workflows/build-and-release.yml`, `.gitignore`, `src/MostaqlK.Admin/MostaqlK.Admin.csproj`, `src/MostaqlK.Engine/MostaqlK.Engine.csproj`, `src/MostaqlK.Admin/appsettings.json`.

**Runtime:** `src/MostaqlK.Admin/Program.cs`, `Configuration/AdminOptions.cs`, `Health/AdminDatabaseHealthCheck.cs`, `Hangfire/HangfireStorageFactory.cs`, `Hangfire/JobRegistry.cs`, `Ingestion/*` (registration, background service, store, `IngestionSchema.cs`), `Jobs/*`, `Analytics/*` (projection + partials, `AnalyticsLimits.cs`, `AnalyticsResourceProbe.cs`, `AnalyticsOperationLog.cs`, `AnalyticsOutboxStore.cs`, `AnalyticsArchiveCatalog.cs`, `ExportQueryCatalog.cs`), `Infrastructure/Memory/*`, `Persistence/*`, `Security/*`, `Services/*`, `Api/DashboardEndpoints.cs`, `App.razor`, `Routes.razor`, `Pages/Account/Login.razor`; Engine: `Infrastructure/Http/CookieJar.cs`, `Infrastructure/Database/SqliteConnectionFactory.cs`, `SecretRepository.cs`, `Services/Diagnostics/*`, `Sources/*/*Source.cs`.

**Docs:** `docs/adr/ADR-0002/0003/0008/0011/0012/0014/0015`, `docs/requirements/mostaql-scraper/mostaqlk_admin_tech_stack.md` + `mostaqlk_scraper_consistency_hardening_playbook.md` + `mostaqlk_blazor_admin_refactoring_plan.md`, `docs/verification/blazor-admin-delivery.md`, `docs/decisions/states.md`, `.repertoire/progress/blazor-admin-production-plan.md`, `.repertoire/.steering/base|v1/**`, `README.md`, `tools/admin-e2e.ps1`, `tests/MostaqlK.Admin.Tests/*`.

**External truth checked (web):** Railway Volumes reference, Railway Config-as-Code reference, Railway Healthchecks reference, `api.nuget.org` flat index for `DuckDB.NET.Data.Full`, local NuGet cache contents, installed SDK (`10.0.404`, shared `Microsoft.AspNetCore.App/10.0.15`), and the .NET SDK's own `Microsoft.NET.Sdk.StaticWebAssets*.targets`.

## 3. Verdict

**Not Railway-ready today.** The app itself is genuinely container-shaped (PORT binding, `/data` under one knob, liveness/readiness split, forwarded headers, Data Protection on disk, single-replica Hangfire, SIGTERM-aware shutdown), but the delivery is blocked by one hard gap (nothing is committed), and a first boot on a real Railway volume has at least three plausible crash/crash-loop paths. Several documented knobs do not exist in code, and every container claim is unverified because Docker is absent locally and the CI container job is itself uncommitted.

---

## 4. Findings

### CRITICAL — would fail or be insecure on Railway

**C1. The entire deliverable is untracked; a Railway build would find no Admin at all.**
Evidence: `git ls-files --error-unmatch Dockerfile railway.json .dockerignore src/MostaqlK.Admin/Program.cs` → *"did not match any file(s) known to git"*; `git status --short` lists `?? Dockerfile`, `?? railway.json`, `?? .dockerignore`, `?? src/MostaqlK.Admin/`, `?? docs/adr/…`, `?? docs/verification/`; `git cat-file -p HEAD^{tree}` contains **no** `src`, `Dockerfile`, `railway.json`, `.dockerignore`, `MostaqlK.Web.slnx` or `tests`. Branch has *no upstream configured* (not pushed). `docs/decisions/states.md:25` still lists "Professional atomic commits" as open.
Consequence: Railway's Dockerfile builder pulls the connected repo/branch → build fails immediately (no Dockerfile at HEAD) or, worse, builds the old MAUI-only tree.
Smallest fix: commit `src/`, `Dockerfile`, `.dockerignore`, `railway.json`, `MostaqlK.Web.slnx`, `docs/`, and the workflow change on a pushed branch, then deploy that branch.

**C2. `USER app` + Railway volume = permission denied on `/data`, i.e. startup crash-loop.**
Evidence: `Dockerfile:20-21` (`RUN mkdir -p /data && chown -R app:app /data` / `USER app`) and `Dockerfile:33` (`VOLUME ["/data"]`); `Program.cs:56-68` calls `Directory.CreateDirectory` for every data folder **before** the host builds — an `UnauthorizedAccessException` there kills the process before any log or endpoint exists. Railway's own reference states: *"Docker images that run as a non-root UID by default will have permissions issues when performing operations within an attached volume… you can set `RAILWAY_RUN_UID=0`"* (docs.railway.com/reference/volumes, Caveats). A Railway volume is mounted over the image path and does **not** inherit the image's ownership, so the build-time `chown` is void at runtime. Nothing in `docs/`, `.repertoire/` or `railway.json` mentions this (`.repertoire/progress/blazor-admin-production-plan.md:505` claims only "Non-root user; `/data` owned by that user").
Smallest fix (pick one, then document it): (a) add `RAILWAY_RUN_UID=0` to the Railway variables list in a runbook; or (b) make the image root-at-start: `USER root`, `ENTRYPOINT ["sh","-c","chown -R app:app /data && exec gosu app dotnet MostaqlK.Admin.dll"]`; or (c) keep `USER app` and state in the runbook that the volume must be mounted at a sub-path pre-owned by UID 1000 (not possible on Railway) → so (a) or (b).

**C3. First-run schema-install race can crash a brand-new volume.**
Evidence: `Program.cs:227-232` starts `AdminDatabaseMigrator.InstallAsync` on a background task (`SourceReadiness.Initialize` → `Task.Run`, `src/MostaqlK.Engine/Services/Pipeline/SourceReadiness.cs:12`); `Program.cs:252` then awaits `projection.EnsureFreshAsync` **before** `SourceReadiness.WaitAsync` at `Program.cs:258`. `EnsureFreshAsync` → `EnsureFreshAsync` → `_outbox.HasPendingAsync` (`Analytics/AnalyticsOutboxStore.cs:43-48`) → `EnsureSchemaAsync` (`AnalyticsOutboxStore.cs:195-206`) → a **second concurrent** `AdminDatabaseMigrator.InstallAsync`. `InstallAsync` (`Persistence/AdminDatabaseMigrator.cs:21-81`) opens a deferred transaction, reads `MAX(version)`, then writes DDL; `SqliteConnectionFactory.CreateConnection` sets WAL + `busy_timeout = 5000` (`src/MostaqlK.Engine/Infrastructure/Database/SqliteConnectionFactory.cs:89`) — a write-upgrade conflict after a read snapshot yields `SQLITE_BUSY`/`BUSY_SNAPSHOT` that busy_timeout does not retry. Any throw surfaces as `projectionStatus.IsError` → `throw new InvalidOperationException` at `Program.cs:255` (or faults the readiness task → rethrown at `Program.cs:258`). Both are unhandled before `RunAsync` → process death.
Smallest fix: move `await …SourceReadiness.WaitAsync(…)` above the `EnsureFreshAsync` call, and guard `InstallAsync` with a `static SemaphoreSlim`.

**C4. Nothing listens on the port until full initialisation, and `healthcheckTimeout` is 30 s.**
Evidence: both health endpoints are mapped only at `Program.cs:283-284`, after `AdministratorBootstrap.InitializeAsync` (`:240`), `projection.EnsureFreshAsync` (`:252`) and `SourceReadiness.WaitAsync` (`:258`); `app.RunAsync()` is `:291`. `EnsureFreshAsync` performs a projection rebuild when lag > 5 min or the outbox has pending rows (`Analytics/DuckDbAnalyticsProjection.cs:164-169`) — on a restored volume that is minutes of DuckDB work with **no socket open**. `railway.json:8` sets `"healthcheckTimeout": 30`; Railway's default is 300 s and it polls the path on the injected `PORT` until 2xx (docs.railway.com/deployments/healthchecks). Result: Railway marks the deploy failed and rolls back.
Smallest fix: raise `healthcheckTimeout` to 300 in `railway.json:8` and/or map the health endpoints **before** the awaited initialization so `/health/live` answers during warm-up (readiness can still report 503).

### REQUIRED — needed for the delivery claim to be honest

**R1. The container publishes for no RID, so the image ships ~490 MB of foreign native libraries.**
Evidence: `Dockerfile:10-14` (`dotnet publish … -c Release --no-restore -o /app`, no `-r`). A framework-dependent RID-less publish copies the whole `runtimes/` tree; measured in this repo's own output: `src/MostaqlK.Admin/bin/Release/net10.0/runtimes` = **486 MB**, total output 677 MB, including `runtimes/linux-arm64/native/libduckdb.so` (100 MB), `runtimes/linux-x64/native/libduckdb.so` (96 MB), `runtimes/osx/native/libduckdb.dylib` (133 MB) plus android/ios/maccatalyst/browser-wasm variants (from `DuckDB.NET.Bindings.Full 2.0.1-preview.1` + `SQLitePCLRaw.lib.e_sqlite3`). Slower Railway builds/deploys, needless attack surface, and a >512 MB image on a 512 MB-budget host.
Smallest fix: `RUN dotnet publish src/MostaqlK.Admin/MostaqlK.Admin.csproj -c Release -r linux-x64 --self-contained false -o /app /p:UseAppHost=false` (Dockerfile:10-14).

**R2. No operator-facing deployment document exists, and the docs that do list knobs name variables the code never reads.**
Evidence: `README.md` (whole file) describes only the Windows desktop app — zero mentions of Admin/Docker/Railway; `docs/PRODUCT.md` likewise. The only deployment prose is `.repertoire/progress/blazor-admin-production-plan.md:500-520` and `docs/adr/ADR-0011:14,34-41`. Against the code (grep of every `GetEnvironmentVariable` / `Configuration[…]` in `src/`):
| Documented knob | Source | Read by code? |
|---|---|---|
| `AdminBootstrap__Email` / `__Password` | plan:514, ADR-0008:37 | yes — `Program.cs:48-49` (also `ADMIN_EMAIL`/`ADMIN_PASSWORD`) |
| `MostaqlK__DataDirectory` | plan:515 | **no** — the only knob is `Admin__DataRoot` (`AdminOptions.cs:9`, `appsettings.json:3`, `Program.cs:47`) |
| `ConnectionStrings__Hangfire` | plan:516 | **no** — path derives from `DataRoot` (`AdminOptions.cs:21`) |
| `Hangfire__WorkerCount` | plan:516 | **no** — it is `Admin__HangfireWorkerCount` (`AdminOptions.cs:12`), and see R3 |
| `MostaqlK__MemoryProfile=512mb/1024mb` | plan:517, ADR-0011:34 | **no** — profiles do not exist; only `MOSTAQLK_MEMORY_LIMIT_BYTES` (`CgroupMemoryReader.cs:13`) |
| `MOSTAQLK_COOKIE_{SOURCE}[_FILE]` | plan:518 | **DEBUG-only** (`src/MostaqlK.Engine/Infrastructure/Http/CookieJar.cs:110-143` inside `#if DEBUG`) — inert in the Release container |
| volume mount path `/data` | plan:508 | cannot be declared in `railway.json` (Railway Config-as-Code has no volume key) — dashboard-only |
Smallest fix: one `docs/deployment-railway.md` runbook (image, volume at `/data` + `RAILWAY_RUN_UID`, mandatory vars, replica=1, TLS/edge, backup of `/data/keys`), and correct the four dead variable names in plan §15.2.

**R3. `Admin__HangfireWorkerCount` is silently overridden by a persisted UI setting.**
Evidence: `Program.cs:95-98` — if `/data/settings.json` has a saved value, `options.HangfireWorkerCount` is replaced by `AdminRuntimeSettings.WorkerCount`, whose default is **4** (`Components/AdminRuntimeSettings.cs:10`) and whose cap is 4 (`AdminRuntimeSettings.cs:46`), while `appsettings.json:4` ships 2 and `AdminOptions.cs:35` clamps 1–4. So after the first settings save, an operator's `Admin__HangfireWorkerCount=1` does nothing, doubling memory/concurrency pressure versus the documented budget.
Smallest fix: make the env value win (or document precedence and log the effective worker count once at startup).

**R4. Disk-pressure guard measures the wrong filesystem, so it cannot protect the Railway volume.**
Evidence: `Analytics/AnalyticsResourceProbe.cs:23-31` → `Path.GetPathRoot(Path.GetFullPath(dataRoot))` = `/` on Linux, then `new DriveInfo("/")`. On Railway the volume is a **separate mount** at `/data`, so `DiskFreeBytes`/`DiskFreeRatio` (and hence `CriticalDiskPressure`, `AnalyticsResourceProbe.cs:43`) reflect the container root overlay, never the volume. Consumers that shed work — `Services/ExportService.cs:152-156`, `Analytics/DuckDbAnalyticsProjection.cs:376-379`, `Analytics/DuckDbAnalyticsProjection.Archive.cs:104-107` — therefore never fire, and a full volume surfaces as raw SQLite/DuckDB I/O errors. Railway volume quota is plan-dependent (0.5 GB on Free/Trial, 5 GB Hobby — docs.railway.com/reference/volumes).
Smallest fix: `new DriveInfo(Path.GetFullPath(dataRoot))` (statvfs resolves the containing mount), plus assert `DiskTotalBytes > 0` before trusting the ratio.

**R5. Readiness runs `PRAGMA quick_check` over three stores on every probe.**
Evidence: `Health/AdminDatabaseHealthCheck.cs:66` inside the loop at `:50`; includes `admin_live.db` with its FTS5 table. On a populated store that is an O(size) scan per probe, competing with ingestion writers. Mitigating facts: Railway only polls during deployment and does **not** continuously monitor (docs.railway.com/deployments/healthchecks), and `DefaultTimeout = 1` at `:62` bounds a lock wait, but a long `quick_check` can still blow the 30 s window from C4.
Smallest fix: gate `quick_check` behind a cached result with a TTL (e.g. 60 s) or use `PRAGMA integrity_check(1)`/`user_version`+table-presence only, and keep `quick_check` in the 6-hourly `MaintainDatabaseAsync` (`Analytics/DuckDbAnalyticsProjection.cs:390-397`) where it already lives.

**R6. First-run with no bootstrap variables is a permanent 503 for Railway's healthcheck.**
Evidence: `Program.cs:240-249` — when `ADMIN_EMAIL`/`ADMIN_PASSWORD` are absent the host starts in health-only mode, Hangfire server + ingestion are not registered (`Program.cs:204-214`) and `/health/ready` is hard-wired to 503 (`:246`), which is exactly the path `railway.json:7` probes → the deploy is marked failed instead of reporting the real cause. `AdministratorBootstrap.cs:19-22` additionally throws for a password < 12 chars (fail-fast, correct, but before any log message beyond `Program.cs:239`).
Smallest fix: keep the behaviour (it is the right fail-closed design) but make it legible — log the reason at startup and have `/health/ready` return 503 with a body/`HealthCheckData` naming `ADMIN_EMAIL`/`ADMIN_PASSWORD`; document both variables as mandatory in the runbook (R2).

**R7. Nested 15-second shutdown budgets exceed each other and Railway's drain.**
Evidence: host `ShutdownTimeout = 15 s` (`Program.cs:46`); `IngestionBackgroundService.StopAsync` waits its own 15 s (`Ingestion/IngestionBackgroundService.cs:55`); Hangfire `ShutdownTimeout = 15 s` and `ServerTimeout = 1 min` (`Program.cs:210-211`). The outer budget fires first, so the ingestion drain is truncated by the host, and the 1-minute `ServerTimeout` means a replacement replica will not pick up Hangfire work for up to a minute. `railway.json` sets neither `drainingSeconds` nor `overlapSeconds` (both exist in the Railway schema — docs.railway.com/config-as-code/reference), so the SIGTERM→SIGKILL window is Railway's default (10 s), which is shorter than every budget in code.
Smallest fix: make the inner timeouts fractions of the outer (e.g. host 30 s, Hangfire/ingestion 20 s) and set `"drainingSeconds": "35", "overlapSeconds": "0"` in `railway.json:deploy` (overlap 0 also matches the single-writer volume constraint Railway already enforces).

**R8. `builder.WebHost.UseStaticWebAssets()` is called unconditionally, but the runtime manifest is never published.**
Evidence: `Program.cs:45`. SDK fact: `C:\Program Files\dotnet\sdk\10.0.404\Sdks\Microsoft.NET.Sdk.StaticWebAssets\targets\Microsoft.NET.Sdk.StaticWebAssets.targets:596-605` adds `$(TargetName).staticwebassets.runtime.json` with `CopyToPublishDirectory="Never"`; the publish manifest written to the output is `*.staticwebassets.endpoints.json` (`Microsoft.NET.Sdk.StaticWebAssets.Publish.targets:269-273`). So the image contains only the endpoints manifest, while the loader resolves `…staticwebassets.runtime.json` from `AppContext.BaseDirectory` (string present in `Microsoft.AspNetCore.Hosting.dll`). Local runs never catch this because the build output has both files (`src/MostaqlK.Admin/bin/Debug/net10.0/MostaqlK.Admin.staticwebassets.runtime.json`, `bin/Release/net10.0/linux-x64/…`). If the loader throws on a missing manifest, the container dies at line 45 before any log; if it no-ops, the call is simply dead (package assets are physically copied to `wwwroot/_content/**` by publish, and `App.razor:15` needs `_content/MudBlazor/MudBlazor.min.js`).
Smallest fix: delete `Program.cs:45` (or gate on `builder.Environment.IsDevelopment()`), and prove in the running container that `/css/app.css` and `/_content/MudBlazor/MudBlazor.min.js` return 200.

**R9. The documented memory profile does not match the shipped image.**
Evidence: `Dockerfile:28` sets `DOTNET_GCHeapHardLimit=0x6400000` = **100 MiB**; `docs/adr/ADR-0011:36` states "the Docker image defaults to the 512 MB profile with a **160 MB** managed heap hard limit" and `ADR-0011:34` a 1 GB profile at 384 MB; the playbook (`docs/requirements/mostaql-scraper/mostaqlk_scraper_consistency_hardening_playbook.md:33,694-697`) says 180 MB (`0xB400000`) soft / 380 MB hard. There is no profile switch in code at all (`AnalyticsLimits.cs:20-22` hard-codes DuckDB 128 MB / 2 threads / 256 MB temp; `MemoryGovernor.cs:5-8` hard-codes 75/70/88/80 %), so ADR-0011's "Configuration profiles are explicit" and its reversal-boundary claim "memory profiles and thresholds are configuration" are not true of the code. 100 MiB of managed heap is also tighter than the 128 MB DuckDB budget it is meant to coexist with.
Smallest fix: pick one number, set `Dockerfile:28` to it (`0xA000000` = 160 MB for the 512 MB profile), and either implement the profile or delete the profile language from ADR-0011:34-36 and plan §15.3.

**R10. Claims in docs with no code behind them (delivery-claim honesty).**
- Parquet/CSV exports and archive: real (DuckDB `COPY … (FORMAT PARQUET, COMPRESSION ZSTD)` — `Analytics/DuckDbAnalyticsProjection.Archive.cs:378-379`, `DuckDbAnalyticsProjection.cs:340`), but no `LOAD parquet` anywhere and extension autoload/autoinstall are disabled (`DuckDbAnalyticsProjection.cs:514-516`), so parquet support depends entirely on the statically-linked extension in `libduckdb.so` — only provable by running the container.
- FusionCache: `MostaqlK.Admin.csproj:33` references `ZiggyCreatures.FusionCache` and `mostaqlk_admin_tech_stack.md:47` credits it with "Eager Refresh, Fail-Safe, Stampede Protection" for DuckDB queries; there are **zero** uses in `src/` (grep `fusioncache|IFusionCache|AddFusionCache` → no hits).
- Humanizer / TimeZoneConverter: `MostaqlK.Admin.csproj:22,32` + `mostaqlk_admin_tech_stack.md:58` claim relative timestamps and IANA↔Windows mapping; no `Humanize`/`TZConvert`/`FindSystemTimeZoneById` call exists in `src/`. The Timing page is UTC-only (`Analytics/DashboardPageReader.cs:452-485`, `ExportQueryCatalog.cs:80-85`), contradicting "IANA timezone heatmap" in `docs/verification/blazor-admin-delivery.md:25`.
- Graceful-shutdown hygiene: `mostaqlk_scraper_consistency_hardening_playbook.md:729` promises SIGTERM deletes orphaned `/data/tmp/export_*`, checkpoints DuckDB + `wal_checkpoint(TRUNCATE)` and evicts file caches. Code: `Dispose()` only closes the DuckDB connection (`DuckDbAnalyticsProjection.cs:476-494`); `CHECKPOINT`/`wal_checkpoint`/`CleanupTemporaryFiles` run only from the 6-hourly maintenance job (`:382-401`), and no cache-eviction API is used anywhere.
- Disk guard behaviour: playbook:730 promises an 80 % warning and early `ParquetArchiveJob` from `HealthAndDiskGuardJob`; `CheckHealthAsync` (`:418-451`) only writes an audit row, and the temp sweep uses a **2-hour** cutoff (`:1372`), not 1 hour, and runs from maintenance, not the guard.
- `SingleReplicaHangfireConnection.AcquireDistributedLock` returns a no-op (`Hangfire/HangfireStorageFactory.cs:44`) — correct for `numReplicas: 1` (`railway.json:10`) but silently double-executes jobs if anyone ever scales out; must be stated in the runbook.
Smallest fix: implement or delete each claim; the dead package references should come out of `MostaqlK.Admin.csproj:22,32,33`.

**R11. Container execution is unverified and the only CI evidence path is itself uncommitted.**
Evidence: `docs/verification/blazor-admin-delivery.md:71-74` and `docs/decisions/states.md:22-23,49` correctly record "Docker not installed / Railway not deployed — not executed". `.github/workflows/build-and-release.yml:17-39` adds a `build-linux-container` job that only runs `docker build` + `docker image inspect` (no `docker run`, no `/health/ready` probe, no SIGTERM, no volume restart), and that whole job is an **uncommitted** local modification (`git status` → ` M .github/workflows/build-and-release.yml`; the committed job was the ubuntu `quality` suite, per the diff). Workflow triggers are `push: branches [main, canary]` / `pull_request: branches [main]` (lines 4-6), so the current branch would not run it at all. `tools/admin-e2e.ps1:693` explicitly disclaims Docker/Railway/SIGTERM coverage.
Things that can **only** be proven by running docker/Railway: build success under `EnforceCodeStyleInBuild` (`MostaqlK.Admin.csproj:8`) with the root `.editorconfig` absent from the context (`Dockerfile` copies only `src/` + the slnx), native `libduckdb.so`/`libe_sqlite3.so` loading on Debian, static-asset serving (R8), `/data` writability as `app` (C2), graceful shutdown, and volume-restart persistence.

### NIT

- **N1.** `railway.json` has no `"$schema": "https://railway.com/railway.schema.json"`, and Railway flags Config-as-Code as **deprecated** with a 2027-01-01 sunset in favour of Infrastructure-as-Code — the repo's only Railway settings live there (keys used are all valid: `build.builder`, `build.dockerfilePath`, `deploy.healthcheckPath/healthcheckTimeout/restartPolicyType/numReplicas`).
- **N2.** `Dockerfile:4` copies `MostaqlK.Web.slnx`, which references `tests/**` and `tools/**` projects that `.dockerignore:8-10` excludes; nothing restores the solution, so it is dead (and misleading) — drop the line.
- **N3.** No `HEALTHCHECK` in the Dockerfile (fine for Railway, which uses `healthcheckPath`; wrong for "comparable Linux hosts" per ADR-0011:14). No `apt-get clean`/layer squash, no `DOTNET_CLI_TELEMETRY_OPTOUT=1` in the build stage.
- **N4.** `Dockerfile:23` sets `ASPNETCORE_URLS=http://0.0.0.0:8080`, which `Program.cs:70-71` always overrides with `http://0.0.0.0:${PORT}`; `EXPOSE 8080` (`Dockerfile:32`) is therefore decorative. Harmless, but the runbook should say "PORT is the only port knob; ASPNETCORE_URLS is ignored".
- **N5.** `MostaqlK.Admin.csproj:29-30` pins `SQLitePCLRaw.lib.e_sqlite3 3.50.3` while `bundle_e_sqlite3/core/provider` resolve to `3.0.5` (confirmed in `src/MostaqlK.Admin/obj/project.assets.json`) — provider and native library from different release series; fine only because the SQLite C API is stable. Drop line 30 and let the bundle decide.
- **N6.** `Program.cs:273-278`: `UseHsts()` is registered after `UseHttpsRedirection()`, so the 301s carry no HSTS header; and in health-only mode (`:244-246`) HSTS/HTTPS-redirect are skipped entirely while `/health/ready` answers 503.
- **N7.** `Program.cs:75-82` trusts `X-Forwarded-For/Proto/Host` from the RFC1918+CGNAT+ULA defaults (`Configuration/AdminOptions.cs:14-17`) with `ForwardLimit = 1`, and `appsettings.json:15` keeps `"AllowedHosts": "*"` (host filtering is not in the pipeline). Railway healthchecks arrive with `Host: healthcheck.railway.app`, which is why the wildcard matters; narrow `Admin__TrustedProxyCidrs` once the real edge range is known.
- **N8.** `InteractionLogger` writes an unconditional plaintext rolling log (`/data/log/interaction-log.txt`, `Program.cs:54`; 5 MB × 5 rotation, `src/MostaqlK.Engine/Services/Diagnostics/InteractionLogger.cs:16-20,208-221`) with no off switch, unlike `MOSTAQLK_TRACE_FEED` (`FeedTrace.cs:46-51`, correctly Release-off). Titles/ids land in it from 26 call sites; ADR-0008:16 asks for "never … personal database rows in logs".
- **N9.** `.repertoire/.steering/base/structure.md` and `README.md` still describe the pre-extraction MAUI layout (`Core/`, `Features/`, `Infrastructure/`, `Services/` at the root) and never mention `src/MostaqlK.Admin`, although the renames into `src/MostaqlK.Engine/` are staged. The mandatory steering docs therefore give an agent no path to the Admin or to deployment.
- **N10.** `docs/requirements/mostaql-scraper/mostaqlk_blazor_admin_refactoring_plan.md:235` still proposes cookie auth with `ADMIN_PASSWORD_HASH`; superseded by Identity/PBKKDF2-style hashing per ADR-0008, and `Program.cs:145-158`. Track as a superseded line, not an open decision.

### Verified-good (ready as claimed)

- Image/runtime pairing: `Dockerfile:1,16` `sdk:10.0`/`aspnet:10.0` vs `net10.0` (`MostaqlK.Admin.csproj:4`, `MostaqlK.Engine.csproj:4`); local shared framework 10.0.15 matches the `Microsoft.EntityFrameworkCore.Sqlite`/Identity 10.0.15 pins. Entry point `dotnet MostaqlK.Admin.dll` with `WORKDIR /app` and `-o /app` is self-consistent; `/p:UseAppHost=false` is right for a container.
- Single restore source is nuget.org (`dotnet nuget list source`), no `nuget.config`/`global.json`/`Directory.Build.props` to break in-image restore, and `DuckDB.NET.Data.Full 2.0.1-preview.1` really exists on nuget.org (`api.nuget.org/v3-flatcontainer/duckdb.net.data.full/index.json`).
- `.dockerignore:1-16` excludes `bin/`, `obj/`, `.repertoire/`, `docs/`, `tests/`, `tools/`, `.env*` — and `.gitignore:11-12` keeps `bin/`/`obj/` and `cookies.txt` (`:9`) out of the commit that will be deployed. No `.db`/`.duckdb`/`cookies.txt`/`.env` file exists under `src/` (image contains no credentials, matching plan:510).
- Port binding honours Railway's injected `PORT` (`Program.cs:70-71`) — the documented Railway requirement.
- One knob for all state: `Admin:DataRoot` (`AdminOptions.cs:9-26`) → `admin_live.db`, `identity.db`, `hangfire.db`, `analytics.duckdb`, `archive/`, `keys/`, `settings.json`, `attachments/`, `tmp/analytics`, `tmp/exports`, `log/`. No runtime writes outside it (only design-time `Path.GetTempPath()` at `Persistence/AdminIdentityDbContextFactory.cs:10-11`, which is EF-tool-only). DuckDB temp/spill is redirected into the volume (`DuckDbAnalyticsProjection.cs:117-118,511`) instead of `/tmp`. Release builds cannot pick up a plaintext cookie (`CookieJar.cs:110-143` is `#if DEBUG`).
- Concurrency-safety posture for a single container: WAL + `busy_timeout` (`SqliteConnectionFactory.cs:89`), Hangfire on its own file with `FullMutex` (`HangfireStorageFactory.cs:11-17`), atomic settings writes with fsync + temp+rename (`JsonSettingsRepository.cs:137-164`), serialized DuckDB access behind one gate (`DuckDbAnalyticsProjection.cs:94`), recurring jobs idempotent and `MisfireHandlingMode.Ignorable` (`Hangfire/JobRegistry.cs:24-28`).
- Secrets posture: no hardcoded secret or default credential anywhere in `src/` (bootstrap requires both values, `AdministratorBootstrap.cs:14-17`, minimum length 12, `:19-22`); cookies/secrets are Data-Protection-encrypted at rest (`Security/DataProtectionSecretProtector.cs:13`, `Program.cs:85-90`, keys in `/data/keys`) and no log line emits a password/cookie/token/authorization value (grep across `src/`). Interactive audit records never carry the uploaded cookie (`Components/CookieVault.razor:156-170`).
- HTTPS/edge: `Cookie.SecurePolicy = Always` outside Development and `SameSite=Strict`, `HttpOnly` (`Program.cs:159-168`), `UseHttpsRedirection` + HSTS in Production (`:273-278`), `/api` returns 401/403 instead of redirecting (`:170-194`), Hangfire dashboard behind the Administrator policy (`:285-288`), `/api/v1` group requires `"Administrator"` (`Api/DashboardEndpoints.cs:18-22`).
- Liveness vs readiness split with fail-closed readiness (missing/empty/corrupt/locked/read-only store, missing keys dir, projection unavailable, `ApplicationStopping`) — `Health/AdminDatabaseHealthCheck.cs:36-131`, and it is covered by tests (`tests/MostaqlK.Admin.Tests/HealthTests.cs:25-162`, `HostSecurityTests.cs:16`, `AdminHostSmokeTests.cs:16-33`).

## 5. Complete runtime configuration inventory (from code, not docs)

| Key | Read at | Mandatory for Railway boot | Notes |
|---|---|---|---|
| `Admin:DataRoot` (env `Admin__DataRoot`) | `Program.cs:47` + `AdminOptions.cs:9` | no (defaults to `/data`) | must stay absolute — `AdminOptions.cs:30-33` |
| `ADMIN_EMAIL` / `AdminBootstrap__Email` | `Program.cs:48` | **yes** | without it: health-only, `/health/ready` 503 |
| `ADMIN_PASSWORD` / `AdminBootstrap__Password` | `Program.cs:49` | **yes** | ≥12 chars — `AdministratorBootstrap.cs:19` |
| `PORT` | `Program.cs:70` | provided by Railway | overrides `ASPNETCORE_URLS` |
| `Admin:HangfireWorkerCount` | `AdminOptions.cs:12` (clamped 1–4, `:35`) | no | silently overridden — R3 |
| `Admin:MaxAttachmentBytes` | `AdminOptions.cs:13` | no | `appsettings.json:5` = 25 MiB |
| `Admin:TrustedProxyCidrs` | `AdminOptions.cs:14-17`, used `Program.cs:79-82` | no | empty/invalid value aborts startup `:41-49` |
| `MOSTAQLK_MEMORY_LIMIT_BYTES` | `CgroupMemoryReader.cs:13` | no | cgroup read is preferred |
| `DOTNET_RUNNING_IN_CONTAINER` | `CgroupMemoryReader.cs:35` | set by image (`Dockerfile:25`) | container flag only |
| `MOSTAQLK_E2E_FIXTURE_PATH` | `Program.cs:130` | **must be unset in prod** | swaps in the fixture dashboard service |
| `Logging:LogLevel:*`, `AllowedHosts` | `appsettings.json:7-15` | no | |
| `MOSTAQLK_TRACE_FEED`, `MOSTAQLK_DIAG_NET` | `FeedTrace.cs:46-51`, `InteractionLogger.cs:62-63` | no | Release = opt-in (`=1`) |
| `MOSTAQLK_DB_LATENCY` | `SqliteConnectionFactory.cs:25-26` | no | `#if DEBUG` only |
| `MOSTAQLK_COOKIE_{SOURCE}[_FILE]`, `MOSTAQL_COOKIE[_FILE]` | `CookieJar.cs:117,127` | no | `#if DEBUG` only — **inert in the image** |
| `ASPNETCORE_ENVIRONMENT` | `Dockerfile:22` | yes (=Production) | drives cookie policy `Program.cs:163` |
| `DOTNET_gcServer`, `DOTNET_GC*`, `MALLOC_*` | `Dockerfile:26-31` | image-set | glibc vars must be env, not code — matches playbook:697-703 |

No secret is read from a file or hardcoded; the only credential inputs are `ADMIN_EMAIL`/`ADMIN_PASSWORD`, and the session cookie can only enter a Release container through the authenticated Settings UI (encrypted into `admin_live.db`).

## 6. Verification performed

- `git ls-files` / `git ls-tree HEAD` / `git status` / `git remote -v` / `git log -- <paths>` / `git diff` for the tracking and CI claims (C1, R11).
- `dotnet --version` → 10.0.404; shared framework list → `Microsoft.AspNetCore.App/10.0.15`; `dotnet nuget list source` → nuget.org only.
- Filesystem measurement: `du -sh …/bin/Release/net10.0/runtimes` → 486 MB; per-RID `libduckdb` sizes from `~/.nuget/packages/duckdb.net.bindings.full/2.0.1-preview.1/runtimes`.
- Dependency resolution read from `src/MostaqlK.Admin/obj/project.assets.json` (SQLitePCLRaw version split, N5).
- Static asset publish behaviour read from the installed SDK targets (R8) and UTF-16 string probe of `Microsoft.AspNetCore.Hosting.dll`.
- Web verification of Railway behaviour only (volumes/UID caveat, config-as-code schema + deprecation, healthcheck semantics/PORT/`healthcheck.railway.app`) and of `DuckDB.NET.Data.Full` package availability. **No Docker command was run** (not installed); no build, test, publish or long gate was executed; nothing in the worktree was modified except this file.
