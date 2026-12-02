# Final Test Readiness Review — Read-Only

- **Reviewer:** `final-test-readiness-reviewer-ro`
- **Worktree:** `D:\.Private\MostaqlK-Canary-Blazor`
- **Branch:** `feat/blazor-mostaql-scraper`
- **Mode:** static, read-only review. No builds, tests, formatters, hosts, database queries, network calls, or deployments were run.
- **Skill used:** `.junie/skills/code-review-and-quality/SKILL.md` (read in full).
- **Verdict:** **Request changes. The repository is not yet ready for an honest production-readiness claim.**

## Evidence boundary

Existing logs record useful historical results: ParserTests `663/663`, Engine `42/42`, Admin `108/108`, offline browser E2E `7 passed / 1 skipped`, and a separate anonymous Mostaql browser test passed. Those logs were inspected, not regenerated. Docker, Railway, authenticated Mostaql ingestion, container restart, and resource soak remain explicitly unexecuted.

## Prioritized findings

### R01 — Critical — Release jobs are not gated by the checks that can fail

**Evidence**

- `D:\.Private\MostaqlK-Canary-Blazor\.github\workflows\build-and-release.yml:28-43`
- `D:\.Private\MostaqlK-Canary-Blazor\.github\workflows\build-and-release.yml:45-102`
- `D:\.Private\MostaqlK-Canary-Blazor\.github\workflows\build-and-release.yml:95-102`

The CI `quality` job runs only ParserTests and CrashPathTests. Windows build/release has no `needs: quality`; Engine, Admin, DbMigrationTests, browser E2E, visual checks, and Linux/container checks are absent from CI. Required artifact upload uses `if-no-files-found: ignore`.

**Missing scenario:** an Admin/Engine/E2E/migration failure, or a missing publish output, while the release job still succeeds.

**Recommended fix:** make release/deploy jobs depend on an expanded required quality job; run all executable suites; use `if-no-files-found: error`; publish TRX/results and fail on missing artifacts.

### R02 — High — The local quality gate can report PASS on PowerShell errors

**Evidence**

- `D:\.Private\MostaqlK-Canary-Blazor\tools\quality-gate.ps1:35`
- `D:\.Private\MostaqlK-Canary-Blazor\tools\quality-gate.ps1:57-72`

`$ErrorActionPreference` is `Continue`, and `Invoke-Step` decides success only from `$LASTEXITCODE`. A missing command or a non-terminating PowerShell error can leave `$LASTEXITCODE` at zero, so the step is recorded as passed even though its log contains an error.

**Missing scenario:** `dotnet` is unavailable, a command name is wrong, or a step emits only a PowerShell error.

**Recommended fix:** set `ErrorActionPreference=Stop` inside each step, check `$?`/error records, or invoke each check through an explicit process wrapper and require a real exit code.

### R03 — High — A crash between durable Run Now creation and Hangfire enqueue can lose the request

**Evidence**

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Services\PipelineCoordinator.cs:154-163`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Services\PipelineCoordinator.cs:177-193`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\AdminIngestionStore.cs:896-940`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\AdminIngestionStore.cs:1068-1091`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\IngestionTests.cs:332-395`

`CreateManualRunAsync` commits a `queued` row before Hangfire enqueue/bind. After a crash in that window, the next `RunNowAsync` returns the existing queued row immediately and does not repair the missing job. Recovery only runs when another pipeline/lifecycle job executes and can mark the request failed rather than execute it.

**Missing scenario:** process crash after run insert, after enqueue, and after bind; restart and retry Run Now.

**Recommended fix:** reconcile queued/unbound runs on startup and Run Now, idempotently enqueue/bind exactly once, and add crash-point injection tests proving one effective execution.

### R04 — High — Readiness can falsely report healthy for missing SQLite stores

**Evidence**

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Health\AdminDatabaseHealthCheck.cs:25-35`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\AdminSecurityTests.cs:188-197`

The health check opens each SQLite path with default create semantics and runs `PRAGMA quick_check`. If `identity.db` or `hangfire.db` is deleted after startup, SQLite can create an empty database and quick-check returns `ok`. The bootstrap test only calls a helper with an empty service provider; it does not launch the host or verify health-only routing.

**Missing scenario:** delete, corrupt, lock, or make read-only each required store; break analytics; begin shutdown.

**Recommended fix:** open read-only, verify required schema/tables, and add host-level tests for liveness 200/readiness 503 across those faults and shutdown.

### R05 — High — No real restart, graceful-shutdown, or container persistence evidence

**Evidence**

- `D:\.Private\MostaqlK-Canary-Blazor\tools\admin-e2e.ps1:45-48`
- `D:\.Private\MostaqlK-Canary-Blazor\tools\admin-e2e.ps1:98`
- `D:\.Private\MostaqlK-Canary-Blazor\tools\admin-e2e.ps1:125-130`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\AdminSecurityTests.cs:62-85`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\AdminSecurityTests.cs:132-239`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\IngestionTests.cs:728-740`

The E2E host uses a fresh data root and is force-killed; it never restarts. DataProtection is tested with one provider instance, Hangfire tests cover lock heartbeat/registration rather than enqueue/execute/retry/recovery, and the shutdown test has no in-flight work.

**Missing scenario:** SIGTERM under ingestion/export load, then restart with the same volume; verify Identity, settings, encrypted cookie, key ring, SQLite/WAL, DuckDB/archive, and Hangfire jobs.

**Recommended fix:** add a Linux container integration suite with named-volume restart, graceful shutdown, key-ring recreation, and crash recovery assertions.

### R06 — High — Resource-bound tests do not measure resources

**Evidence**

- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\ResourceBoundTests.cs:11-38`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\AdminSecurityTests.cs:241-250`

The suite checks a canceled queue enqueue and fixed constants. The memory test only asks `CgroupMemoryReader` for a recommendation under an explicit limit. There is no 1x/4x workload, RSS/CPU/disk measurement, export stress, soak, governor hysteresis, or 512 MB/1 GB cgroup run.

**Missing scenario:** large ingestion/export workloads, 25k/100k export cases, slow clients, repeated maintenance, and memory-pressure recovery.

**Recommended fix:** add Linux load/soak tests with measured growth ratio `<1.30`, hard RSS/CPU/disk limits, no OOM, bounded queues/buffers, and 75/88 percent governor transition tests.

### R07 — High — Route/chart and browser tests are largely vacuous for data correctness

**Evidence**

- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\AnalyticsTests.cs:76-101`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\ComponentTests.cs:40-45`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.E2E\AdminBrowserTests.cs:101-167`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.E2E\AdminBrowserTests.cs:250-270`

The “complete empty envelope” test does not assert required cards/charts/tables; its card assertion is vacuous when no cards exist. The catalog test counts IDs but never renders 20 charts. Browser route tests wait only for a heading and visible `main`, so every route can pass while loading or showing a handled error. The export E2E explicitly asserts `sampleCount == 0` and accepts header-only CSV/empty Parquet.

**Missing scenario:** populated payloads for all 11 routes and 20 charts, plus loading/empty/error/stale/unavailable states and non-empty export readback.

**Recommended fix:** parameterize route/chart tests, assert terminal query status and actual series/table rows, and seed deterministic populated E2E data.

### R08 — High — “Visual comparison for every route” is not implemented

**Evidence**

- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.E2E\AdminBrowserTests.cs:313-357`
- `D:\.Private\MostaqlK-Canary-Blazor\docs\decisions\states.md:17`

The visual test compares nine computed shell tokens for one desktop overview. It captures screenshots but never compares pixels, and it has no mobile mockup comparison. The status file nevertheless marks visual comparison for every route complete.

**Missing scenario:** desktop/mobile structural, computed-style, and pixel diffs against approved baselines, with missing-state and threshold failures.

**Recommended fix:** add deterministic baseline/diff artifacts and CI failure thresholds for every route/breakpoint; correct the completion claim until that exists.

### R09 — High — Export/API failure and cancellation paths are not verified

**Evidence**

- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\AnalyticsTests.cs:340-437`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Api\DashboardEndpoints.cs:276-312`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.E2E\AdminBrowserTests.cs:231-271`

Tests cover invalid requests, formula escaping, Parquet signature/readback, and a second exclusive export. They do not cross row/byte caps, cancel mid-write, disconnect a slow client, fill the disk, fail audit persistence, verify temp cleanup, test duplicate query parameters, or exercise the browser download UI.

**Missing scenario:** bounded export under fault injection and client cancellation without orphaned files, leaked semaphores, or false success audit records.

**Recommended fix:** add API/host integration tests for each fault and assert status, cleanup, audit outcome, and subsequent export recovery.

### R10 — High — Attachment hardening coverage omits required failure injection

**Evidence**

- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Engine.Tests\HardeningTests.cs:41-277`
- `D:\.Private\MostaqlK-Canary-Blazor\docs\adr\ADR-0013-canary-hardening-and-safe-verification.md:43-48`

Tests cover host rejection, traversal, redirects, cookie behavior, and a small successful stream. They do not cover oversized chunked/false-length responses, cancellation mid-stream, disk/rename failure, an approved hostname resolving to a private address, or HTML-auth fallback.

**Missing scenario:** hostile or failing attachment download must leave no partial file, no cookie leakage, and no unbounded allocation.

**Recommended fix:** add streaming size, cancellation, atomic-write failure, DNS/private-destination, and auth-HTML tests with cleanup assertions.

### R11 — Medium — Browser E2E runs Development mode, not production behavior

**Evidence**

- `D:\.Private\MostaqlK-Canary-Blazor\tools\admin-e2e.ps1:73`
- `D:\.Private\MostaqlK-Canary-Blazor\tools\admin-e2e.ps1:98`
- `D:\.Private\MostaqlK-Canary-Blazor\tools\admin-e2e.ps1:125-130`
- `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\progress\admin-e2e-host-20261130-011949.log:50-70`

The script forces `ASPNETCORE_ENVIRONMENT=Development`; the host log confirms it and records an HTTPS-redirection configuration warning. Secure-cookie policy, HSTS, production forwarding, TLS termination, and graceful shutdown are not exercised.

**Missing scenario:** Production-mode request through a trusted proxy with HTTPS, secure cookies, HSTS, forwarded headers, and SIGTERM.

**Recommended fix:** add a production-like E2E profile and proxy/TLS integration test.

### R12 — Medium — E2E evidence can be missing or partial while exiting zero

**Evidence**

- `D:\.Private\MostaqlK-Canary-Blazor\tools\admin-e2e.ps1:118-138`
- `D:\.Private\MostaqlK-Canary-Blazor\docs\decisions\states.md:17,39,47`
- `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\progress\quality-gate-format-repo-wide-severity-warn-.log:1-6`

The script accepts an arbitrary `-Filter`, does not require an expected test count, and does not verify required screenshots/exports/logs before reporting evidence paths. A no-match or filtered run can be green without the expected artifacts. The only repo-wide format log present ends in `Restore operation failed`, and the status file still says the final Admin rerun is pending even though a later `108/108` log exists.

**Missing scenario:** filtered/no-test run, skipped required test, missing artifact, and stale status evidence.

**Recommended fix:** require expected test counts and an artifact manifest; emit TRX and separate passed/failed/skipped/not-executed categories; regenerate timestamped final status and format evidence.

### R13 — Medium — Valid JSON with wrong value types silently hides settings corruption

**Evidence**

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Persistence\JsonSettingsRepository.cs:121-130`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\AdminSecurityTests.cs:43-59`

`Read<T>` catches `JsonException` and returns the fallback. A file such as a string stored for an integer setting is treated as absent, and later writes can proceed, contrary to the corrupt-state requirement. Tests cover malformed JSON but not wrong types.

**Missing scenario:** syntactically valid settings with wrong types must fail closed and preserve the file.

**Recommended fix:** throw a surfaced `IOException` for type mismatch and add a regression test.

### R14 — Medium — Security/infrastructure integration paths lack failure tests

**Evidence**

- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\AuditTests.cs:14-50`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\AdminSecurityTests.cs:132-239`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\AdminSecurityTests.cs:199-211`

Audit tests cover only a successful insert. Hangfire tests do not execute/retry/recover jobs. Proxy tests validate CIDR defaults but not middleware behavior. Privileged audit failure, real Hangfire scheduling, and forwarded-header spoofing remain unverified.

**Missing scenario:** audit DB locked during a command/export; worker crash and retry; public client spoofing `X-Forwarded-*`; trusted proxy acceptance.

**Recommended fix:** add host-level fault tests for fail-closed interactive audit, non-rollback system audit, Hangfire execution/recovery, and proxy trust boundaries.

### R15 — Medium — Fixed-delay assertions create avoidable race/flake risk

**Evidence**

- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\IngestionTests.cs:610-624`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.E2E\LiveMostaqlTests.cs:59-101`

The readiness test sleeps 50 ms before asserting no network call; a slow scheduler can make it pass without exercising the intended ordering. The live test polls with fixed sleeps and a 90-second deadline, which is sensitive to CI/network scheduling.

**Missing scenario:** deterministic proof that readiness is entered before network and that live completion is observed without timing guesses.

**Recommended fix:** use explicit task gates/events and condition-based waits with injected clocks where possible.

## Clean areas

- Real temporary SQLite/DuckDB integration tests meaningfully cover source scoping, watermark precision and backfill, immutable snapshot rebuild, archive corruption fail-closed behavior, read leases, CSV formula escaping, and Parquet readback.
- Settings atomic-write failure, cookie-clear failure, backlog insert/summary/enqueue failure, cancellation lease release, and source redirect/cookie boundaries have concrete regression tests.
- The live Mostaql test is opt-in, and the documentation explicitly distinguishes anonymous discovery/projection from unexecuted authenticated ingestion.
- Docker, Railway, and authenticated ingestion are recorded as blocked/not executed rather than passed.
- E2E uses a fresh synthetic data root and PID-scoped host cleanup, although shutdown is currently forced rather than graceful.

## Recommended release decision

Do not label this production-ready. Resolve R01–R10 before release, regenerate final evidence for R11–R15, and keep Docker/Railway/authenticated Mostaql/container-resource results in the **not executed** category until actually run.
