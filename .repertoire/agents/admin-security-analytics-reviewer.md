# Admin security, persistence, analytics, export, archive, health, and deployment review

- Reviewer: `admin-security-analytics-reviewer`
- Worktree: `D:\.Private\MostaqlK-Canary-Blazor`
- Fixed point: `e5f71ae9877de4aa73b662d4c7f6ba4286b79ec1` (current HEAD; Admin implementation is uncommitted/untracked)
- Scope: `src/MostaqlK.Admin`, its tests, directly used Engine cookie/HTTP/storage code, ADRs, Dockerfile, and Railway configuration
- Result: **Request changes**

## Context and skill

Read the mandatory base/V1 steering indexes, `docs/UNITS.md` in full, all task-specific ADRs, the complete relevant implementation/test files, and the available `code-review` skill workflow. The specifically requested `.cursor/skills/code-review-and-quality/SKILL.md` is absent from this worktree and from the baseline commit, so the available `code-review` skill was used instead. No implementation code was modified; temporary probes were removed.

## Prioritized findings

### 1. Critical — source session cookies are forwarded across cross-host redirects

**Files**

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Engine\Infrastructure\Http\SourceHttpClientOptions.cs:4`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Engine\Sources\Mostaql\MostaqlFetcher.cs:44-53`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Engine\Sources\Nafezly\NafezlyFetcher.cs:57-66`

`AllowAutoRedirect` defaults to `true`; both fetchers attach the decrypted source `Cookie` header before `SendAsync` and never validate redirect destinations. A source open redirect, compromised page, or hostile redirect response can therefore send the uploaded session to another host.

**Reproduction:** a temporary .NET 10 probe issued a request with `Cookie: session=secret` to a loopback endpoint that returned `302` to a second loopback host/port. The second request contained the cookie (`COOKIE_PRESERVED`). The probe was deleted afterward.

**Fix:** disable automatic redirects for source page fetches and implement bounded manual redirects that require HTTP(S), reject non-public destinations, and reattach the cookie only after validating the new origin. Reuse the existing safe pattern in `AssetDownloadService`.

### 2. High — administrator login has no effective throttling or lockout

**File:** `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Pages\Account\Login.razor:58`

`PasswordSignInAsync(..., lockoutOnFailure: false)` prevents failed attempts from incrementing Identity lockout state, despite lockout being configured in `Program.cs:122-124`. No ASP.NET rate limiter exists. The single administrator account can be subjected to unlimited online password guesses.

**Fix:** enable `lockoutOnFailure: true` and add a per-IP/per-account login rate limiter with a safe `429` response and audit event.

### 3. High — projection rebuild ignores authoritative snapshot history and resets observation time

**Files**

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Analytics\DuckDbAnalyticsProjection.cs:597-613`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Analytics\DuckDbAnalyticsProjection.cs:628-679`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Analytics\ProjectionFactMapper.cs:43-97`

`AdminIngestionStore` durably writes `project_snapshots`, but the projector never reads that table or an outbox. Refresh/rebuild scans only current `projects` rows and stamps every observation with the projector's current time (`observedAt`). Consequently, changes that occur between refreshes are absent, rebuild cannot reconstruct longitudinal lifecycle history, and rebuilding old projects gives them new observation timestamps that evade the 90-day archive policy.

**Reproduction:** a temporary probe created two current projects plus a third historical `project_snapshots` row, then called `RebuildAsync`. `analytics_observations` contained 2 rows (the two current rows), not 3; the authoritative snapshot was omitted.

**Fix:** project immutable `project_snapshots`/outbox events by stable event ID, preserve `observed_at_utc`, and rebuild from those records plus verified archives. Add a regression test with multiple historical snapshots and a rebuild.

### 4. High — watermark comparison causes full refreshes and is not source-scoped

**Files**

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Analytics\DuckDbAnalyticsProjection.cs:94-105`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Analytics\DuckDbAnalyticsProjection.cs:559-565`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Analytics\DuckDbAnalyticsProjection.cs:1013-1060`

`EnsureFreshAsync` compares one global maximum timestamp. SQLite timestamps retain 100 ns ticks while DuckDB `TIMESTAMP` stores microseconds, so a normal source watermark is rounded down and the next request sees `currentWatermark > projectedWatermark`. The probe observed SQLite `...5999808` versus DuckDB `...5999800`, `compare=False`, and a full refresh on `EnsureFreshAsync`. Every dashboard/export can therefore serialize a complete projection scan behind `_gate`. Once precision is normalized, the single global max can still miss a new/backdated row from a non-max source because per-source watermarks and row counts are ignored.

**Fix:** use a per-source monotonic outbox sequence or compare each source's normalized watermark plus row count. Store watermarks at an explicit precision or as integer ticks/sequence values. Test sub-microsecond timestamps and multi-source backfills.

### 5. High — archive startup excludes live rows before verifying Parquet integrity

**Files**

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Analytics\DuckDbAnalyticsProjection.Archive.cs:217-247`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Analytics\DuckDbAnalyticsProjection.cs:445-458`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Analytics\DuckDbAnalyticsProjection.Archive.cs:250-287`

Manifest reload checks only metadata and file existence. Startup then builds the archive view and deletes live projection rows covered by manifest ranges without verifying every partition's checksum/readability. `RecoverArchivedRangesLocked` verifies only the last partition before range-based deletion. A corrupted older partition is still reported as a verified archive and can make analytics unavailable after duplicate live rows have been excluded.

**Fix:** verify every manifested file (checksum, schema, row count, readability) before creating the view or deleting any live rows. Fail closed and retain live data on any mismatch. Report partitions as verified only after that check.

### 6. High — dashboard/export reads are not snapshot-isolated from projection maintenance

**Files**

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Services\DashboardQueryService.cs:41-45`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Services\ExportService.cs:185-187`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Services\ExportService.cs:204-247`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Analytics\DuckDbAnalyticsProjection.cs:205-243`

The DuckDB gate is held per query, not per dashboard/export operation. A Hangfire refresh/archive can run between sample count and page queries, or between export estimation and streaming. The export mutex excludes other exports only. Results can be internally inconsistent; count verification catches only some cases.

**Fix:** execute all reads for one dashboard/export against one DuckDB snapshot/transaction, or introduce a projection read lease that blocks maintenance for the operation.

### 7. Medium — privileged operations are not audited as required

**Files**

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Persistence\AdminSchemaInstaller.cs:53-62`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Analytics\AnalyticsOperationLog.cs:27-50`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Components\TelemetryControls.razor:183-275`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Components\CookieVault.razor:119-227`

`audit_log` is created but never written. Pause/resume, source enablement, settings changes, job runs, cookie upload/clear/test, and lifecycle actions have no actor/action/target/outcome/correlation audit record. Export records go to a separate JSONL log without an administrator identity, and audit IO failures are silently swallowed.

**Fix:** add one audit service used by every privileged command and export, with actor, action, target, outcome, timestamp, correlation ID, and safe error code. Make audit failure visible and define an explicit fail-open/fail-closed policy.

### 8. Medium — failed settings saves leave memory diverged from disk and are not crash-durable

**File:** `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Persistence\JsonSettingsRepository.cs:119-154`

`SetValue` mutates `_values` before `Save`. If temp-file write or atomic move fails, callers see an error but subsequent reads use the unsaved value; a later unrelated save can persist it. `File.WriteAllText` plus `File.Move` also lacks the ADR-required flush/fsync sequence.

**Fix:** write and flush/fsync a same-directory temp file, atomically replace, then publish the new in-memory dictionary; on failure retain/reload the last committed state.

### 9. Medium — manual runs can remain permanently queued; skipped polls can be reported as succeeded

**Files**

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Services\PipelineCoordinator.cs:138-161`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Services\PipelineCoordinator.cs:285-295`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Services\PipelineCoordinator.cs:411-420`

If the process crashes after creating a queued `job_runs` row but before enqueueing/binding Hangfire, the next `RunNowAsync` returns the active queued row immediately and never repairs the missing job. Separately, `ReserveDiscoveryAsync` returning null because another lease is active is treated as a successful attempt, so the durable run can say `succeeded` although no poll ran.

**Fix:** recover queued/unbound runs by enqueueing them idempotently; distinguish `busy`/`skipped` from `succeeded` in run status.

### 10. Medium — forwarded headers are trusted from every network peer

**File:** `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Program.cs:68-73`

Clearing both `KnownIPNetworks` and `KnownProxies` makes `UseForwardedHeaders` trust any client. A direct client can spoof `X-Forwarded-Proto`, `X-Forwarded-Host`, and `X-Forwarded-For`, bypassing HTTPS redirection and poisoning host/client identity.

**Fix:** configure the actual Railway/proxy address ranges or use a trusted-proxy allowlist; do not clear both trust lists in production.

### 11. Medium — clearing a session reports success even when database deletion failed

**Files**

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Components\CookieVault.razor:204-218`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Engine\Services\CookieStore.cs:120-132`

`CookieStore.ClearAsync` logs repository failure and returns normally after clearing memory. `CookieVault` therefore always displays “Session cleared,” although the encrypted row can survive and reappear after restart.

**Fix:** return a `Result<bool>`/outcome from `ClearAsync`; show success only after committed deletion and keep failure state visible.

### 12. Medium — documented bootstrap configuration does not match the implementation

**Files**

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Program.cs:43-46`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Security\AdministratorBootstrap.cs:12-22`
- `D:\.Private\MostaqlK-Canary-Blazor\docs\adr\ADR-0008-admin-security-and-audit.md:37`

The ADR names `AdminBootstrap__Email` and `AdminBootstrap__Password`; code reads only `ADMIN_EMAIL`/`ADMIN_PASSWORD`. Following the ADR leaves the options null and startup throws. The ADR also requires health-only startup with Admin routes inaccessible when bootstrap config is absent, while implementation throws.

**Fix:** support the documented configuration keys (or update all docs/scripts together) and start in a health-only/unconfigured state instead of crashing.

### 13. Medium — readiness and container resource policy are incomplete

**Files**

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Program.cs:185-187`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Program.cs:219-220`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Health\AdminDatabaseHealthCheck.cs:14-35`
- `D:\.Private\MostaqlK-Canary-Blazor\Dockerfile:20-27`

Readiness checks SQLite, key directory, and source readiness, but not analytics readiness, and no shutdown flag makes readiness false before drain. The Docker image also omits the ADR-required `DOTNET_gcServer=0`, `DOTNET_GCConserveMemory=9`, `DOTNET_GCHeapHardLimit`, `MALLOC_ARENA_MAX`, and malloc thresholds. Orchestrators can route traffic to an instance with broken analytics, and the 512 MB profile lacks its documented hard heap policy.

**Fix:** add analytics readiness plus a shutdown readiness gate, and set/document the memory profile environment in the image.

### 14. Medium — Admin operational schema is neither versioned nor transactional

**File:** `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Persistence\AdminSchemaInstaller.cs:8-77`

The installer executes multiple `CREATE TABLE/INDEX` statements without an explicit transaction or schema version. A mid-run failure can leave a partially upgraded schema, and a newer database cannot be rejected as ADR-0007 requires.

**Fix:** use the same transactional, ordered, versioned migration model as `IngestionSchema`, with a newer-version guard.

### 15. Low — login return URL validation can be bypassed with backslash normalization

**File:** `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Pages\Account\Login.razor:43-48,61-68`

The check rejects `//` but accepts values such as `/\attacker.example`, which browsers may normalize to a scheme-relative external URL during redirect.

**Fix:** use ASP.NET Core `LocalUrl.IsLocalUrl` (or equivalent strict local-path validation) before redirecting.

## Verification performed

- `dotnet test tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj --no-restore -c Release`: **57 passed, 0 failed**.
- `dotnet publish src/MostaqlK.Admin/MostaqlK.Admin.csproj -c Release --no-restore -p:UseAppHost=false`: **passed**.
- `git diff --check`: **passed**.
- Temporary .NET probes confirmed cross-host cookie preservation, watermark precision causing refresh, and rebuild omission of authoritative snapshot history.
- Docker execution, Railway deployment, and live authenticated Mostaql ingestion were not run.

## Files reviewed

Complete relevant files under `src/MostaqlK.Admin/Analytics`, `Api`, `Configuration`, `Health`, `Hangfire`, `Infrastructure/Memory`, `Ingestion`, `Jobs`, `Persistence`, `Security`, `Services`, `Program.cs`, key Razor components/pages, all `tests/MostaqlK.Admin.Tests` files, E2E tests, `Dockerfile`, `railway.json`, `scripts/run-admin.ps1`, `docs/UNITS.md`, and the specified ADRs. Direct dependencies reviewed included `SqliteConnectionFactory`, `SecretRepository`, `CookieStore`, `CookieParser`, `CookieJar`, `HttpClientPolicyFactory`, `MostaqlFetcher`, `NafezlyFetcher`, and `AssetDownloadService`.
