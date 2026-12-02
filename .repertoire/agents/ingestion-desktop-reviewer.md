# Ingestion / Desktop Independent Review

**Reviewer:** ingestion-desktop-reviewer  
**Worktree:** `D:\.Private\MostaqlK-Canary-Blazor`  
**Baseline:** `e5f71ae9877de4aa73b662d4c7f6ba4286b79ec1`  
**Skill used:** `code-review` (two-axis review workflow)  
**Scope:** uncommitted Admin ingestion/Hangfire/job changes, moved Engine pipeline/HTTP/database/security code, and desktop project-reference integration.  
**Result:** Not ready to merge: 1 Critical, 4 High, and 5 Medium findings.

## Findings

### 1. Critical — The shared Engine identifies the Windows desktop as Headless

**Locations:** `src/MostaqlK.Engine/MostaqlK.Engine.csproj:4`; `src/MostaqlK.Engine/Core/Platform/CurrentPlatform.cs:31-42`; `MostaqlK.csproj:141-144`; `MauiProgram.cs:302-318`.

The Engine is built as plain `net10.0`. Final compile constants for Engine contain no `WINDOWS`, while the desktop build does. Therefore the moved `CurrentPlatform` always takes its `Headless` fallback, including when the Engine assembly is loaded by the Windows MAUI app. `PlatformCapability<T>.WindowsOnly` then returns null.

**Reproduction/impact:** Resolve `TrayIconService` or `IStartupService` on Windows. The tray registration becomes null, `PlatformServiceRegistration` returns before wiring tray/close-to-tray behavior, startup registration falls back to `NullStartupService`, `PipelineRadar` disables Windows compositor rotation, and file reveal loses its Windows implementation. This breaks core desktop behavior despite a successful build.

**Recommended fix:** Make platform identity host-provided (for example, an `IPlatformIdentity` registered as Windows/mobile by MAUI and Headless by Admin), or build/reference a Windows-targeted Engine variant with the correct symbols. Add a desktop-host test proving `CurrentPlatform`/capability resolution is Windows inside the MAUI process.

### 2. High — Pause, disable, and cancellation can terminally fail work without executing it

**Locations:** `src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:317-355,650-735`; `src/MostaqlK.Admin/Ingestion/IngestionProcessor.cs:84-93,128-138,235-238`.

`ClaimNextAsync` increments `attempt_count` before any work. `MarkFailureAsync` then computes `terminal = terminal || lease.Attempt >= MaxAttempts` even when the caller explicitly requests a non-terminal release. Pause, disable, and cancellation all use that release path.

**Reproduction/impact:** Fail an item four times, then cancel or pause during the fifth claim. It is stored as terminal `failed` although no fifth network attempt occurred. Repeated pause/resume at the claim checkpoint can also exhaust all five attempts with zero requests, permanently losing actionable work.

**Recommended fix:** Separate “release without consuming an attempt” from “record an execution failure.” Do not increment the attempt until execution starts, or decrement/restore it on pre-execution cancellation/pause/disable. Apply the max-attempt terminal rule only to real failed attempts.

### 3. High — Discovery polls overwrite enriched project descriptions with listing excerpts

**Location:** `src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:1085-1097` (`UpsertSummaryAsync`), called from `SaveDiscoveryBatchAsync` at lines 159-280.

On conflict, every listing poll assigns `description = excluded.description` whenever the listing excerpt is non-empty. `CommitAsync` previously stored the full detail-page description.

**Reproduction/impact:** Enrich a project with its long detail description, then let the next one-minute discovery poll see the same project. `projects.description` is replaced by the shorter listing excerpt while `enrichment_status` remains `Enriched`; the UI/search index now presents corrupted “enriched” data.

**Recommended fix:** Do not overwrite detail-owned fields from a partial summary. Preserve the enriched description (and any other detail-owned fields), or store listing observations separately and only fill missing detail fields.

### 4. High — Attachment cookies are sent over plaintext HTTP and HTTPS downgrades

**Location:** `src/MostaqlK.Engine/Infrastructure/Http/AssetDownloadService.cs:63-69,94-115`; `MostaqlSource.cs:146-150`; `NafezlySource.cs:153-157`.

Approved URLs permit both HTTP and HTTPS. The downloader attaches the source cookie based only on host equality, not scheme. An initial `http://<approved-host>/...` asset or an HTTPS-to-HTTP same-host redirect therefore receives the session cookie.

**Reproduction/impact:** A parsed HTTP attachment URL or downgrade redirect exposes the encrypted-at-rest session cookie to network interception, enabling session reuse.

**Recommended fix:** Never attach cookies to HTTP. Reject HTTPS-to-HTTP redirects and require HTTPS for authenticated assets; public HTTP downloads may remain allowed without cookies.

### 5. High — Desktop discovery ignores durable-backlog persistence failures

**Location:** `src/MostaqlK.Engine/Services/Pipeline/PollService.cs:225-238`.

`AddToBacklogAsync` and `InsertSummaryAsync` return `Result<bool>`, but both results are discarded. In particular, a failed backlog insert does not stop the summary insert.

**Reproduction/impact:** `AddToBacklogAsync` returns an error (for example, transient SQLite lock contention), `InsertSummaryAsync` succeeds, and the process crashes before the in-memory queue is enriched. On restart the committed project is excluded by `SqliteCommittedProvider`, but no backlog row exists, leaving a permanently pending project.

**Recommended fix:** Check the backlog result before inserting the summary/enqueueing. On failure, release the in-flight marker and surface the error. A successful backlog insert may safely precede a failed summary insert because startup hydration can enrich by composite ID.

### 6. Medium — Manual Run Now silently reuses a completed run from the same minute

**Locations:** `src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:807-851`; `src/MostaqlK.Admin/Services/PipelineCoordinator.cs:124-168`.

Manual run keys have only minute resolution: `pipeline:manual:<source>:<yyyyMMddHHmm>`. `INSERT OR IGNORE` can return the prior completed/failed row, and `RunNowAsync` returns immediately when the status is not `queued`.

**Reproduction/impact:** Complete a manual poll, then click Run Now again within the same UTC minute. No Hangfire job is enqueued; the API simply returns the old operation as if the new request were accepted.

**Recommended fix:** Generate a unique invocation ID (GUID/sequence) for each explicit request. Use a client-supplied idempotency key for retries, not a time bucket; retain the active-run query for double-click coalescing.

### 7. Medium — Raising a source RPM does not raise its current work budget

**Location:** `src/MostaqlK.Admin/Ingestion/SourceRuntime.cs:57-74,124-176`.

`RefreshBase` only applies `Math.Min(_currentWorkRpm, next - 1)`, so increasing the configured RPM can never increase `_currentWorkRpm`.

**Reproduction/impact:** Raise Mostaql from 2 to 28 RPM. The work budget remains 1 RPM (effective 2), or remains frozen after a 429 until a delayed clean-window recovery. The explicit operator action has little or no immediate effect.

**Recommended fix:** Recompute the permitted work ceiling when the base rises, preserving any adaptive penalty explicitly and starting a clean recovery window. Add tests for 2→28 and frozen-budget increases.

### 8. Medium — Reopening a settled project retains deletion/lifecycle failure state

**Locations:** `src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:448-453,485-491,666-688,1133-1144`.

Reopen resets the enrichment work item but not `missing_count`, `close_reason`, or a failed lifecycle work item. Due-lifecycle queries permanently exclude lifecycle rows in `failed` status.

**Reproduction/impact:** After two 404/410 observations a project is settled with `missing_count = 2`. If it reappears, one later 404 marks it deleted again even though the missing observations are no longer consecutive. If the settling item was lifecycle work, its failed row also prevents all future lifecycle scheduling after reopen.

**Recommended fix:** On reopen, reset `missing_count` and `close_reason`, and reset/remove failed lifecycle work so a fresh lifecycle sequence can be scheduled.

### 9. Medium — Unchanged discovery observations grow SQLite without bound

**Locations:** `src/MostaqlK.Admin/Ingestion/IngestionSchema.cs:88-107`; `src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:214-227,583-596,1439-1461`; `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.Archive.cs:250-288`.

The snapshot uniqueness key includes `observed_at_utc`, so every unchanged poll inserts another row. At the 500-row discovery cap this is up to roughly 720,000 snapshot rows per source per day. The archive path deletes rows only from DuckDB’s projection; authoritative SQLite snapshots are never pruned.

**Recommended fix:** Deduplicate unchanged content according to the ADR and/or implement verified SQLite snapshot archival/deletion with retention. Add a growth test spanning repeated identical polls.

### 10. Medium — Desktop attachment requests bypass the shared rate limiter

**Location:** `src/MostaqlK.Engine/Services/Pipeline/EnrichmentService.cs:24-40`; `src/MostaqlK.Engine/Infrastructure/Http/AssetDownloadService.cs:92-129`.

The limiter is consumed once for the detail request. Each attachment request and each redirect is issued by `AssetDownloadService` without acquiring another token.

**Reproduction/impact:** With `IncludeAssets` enabled, one enrichment can generate many additional HTTP requests, exceeding the configured aggregate RPM and minimum-spacing policy.

**Recommended fix:** Pass the per-source limiter/request gate into attachment downloading and acquire a token immediately before every actual HTTP request, including each approved redirect.

## Positive observations

- Admin work claims, diff candidates, backlog queries, and commits consistently use composite `SourceProjectId`/`SourceId`; no bare-site-ID aliasing was found.
- Work commits and failure checkpoints verify fencing tokens before mutating state.
- `SourceReadiness` gates source fetchers and attachment downloads before cookie/network access.
- The extracted Engine contains no MAUI/Windows/Android using dependencies; the platform problem is identity propagation, not a platform API leak.
- Pause/resume status is derived from both the persisted setting and the work signal, rather than displaying the signal alone.

## Verification performed

- Read the mandatory base/V1 steering documents, `docs/UNITS.md` in full, all task-specific ADRs, worker-pool/rate-limiter and diff-engine docs.
- `dotnet test tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj --no-restore --verbosity minimal` — **17 passed**.
- `dotnet test tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj --no-restore --verbosity minimal` — **58 passed**.
- `dotnet build MostaqlK.csproj -f net10.0-windows10.0.19041.0 --no-restore --verbosity minimal` — **succeeded, 0 warnings, 0 errors**.
- `git diff --check e5f71ae9877de4aa73b662d4c7f6ba4286b79ec1` — clean.
- Final `dotnet msbuild ... -t:Compile -getProperty:DefineConstants` confirmed desktop has `WINDOWS` and Engine does not.
- No live network tests were run. No implementation code was modified; only this requested report was added.
