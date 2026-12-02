# Final Architecture / Code-Quality Review — Read-Only

- **Reviewer:** `final-architecture-reviewer-ro`
- **Worktree:** `D:\.Private\MostaqlK-Canary-Blazor`
- **Branch:** `feat/blazor-mostaql-scraper`
- **Baseline:** `e5f71ae9877de4aa73b662d4c7f6ba4286b79ec1`
- **Skill used:** `.junie/skills/code-review-and-quality/SKILL.md` (read in full; the requested `.cursor/skills/` copy is absent in this worktree).
- **Mode:** static, read-only review of the current tracked and untracked diff. No builds, tests, formatters, publishes, hosts, network calls, database operations, or deployments were run. This report is the only file written.
- **Verdict:** **Request changes.** The extraction and many hardening fixes are substantively improved, but the current diff still has high-impact correctness, persistence-ownership, scheduler, and resource-boundary defects.

## Prioritized findings

### High

#### H01 — Rate limiting is per logical operation, not per actual HTTP request

**Locations:** `src/MostaqlK.Admin/Ingestion/SourceRuntime.cs:94-138`; `src/MostaqlK.Admin/Services/PipelineCoordinator.cs:531-557`; `src/MostaqlK.Admin/Ingestion/IngestionProcessor.cs:125-163`; `src/MostaqlK.Engine/Sources/Mostaql/MostaqlFetcher.cs:59-80`; `src/MostaqlK.Engine/Sources/Nafezly/NafezlyFetcher.cs:53-113`.

The Admin acquires one discovery/work token before calling a source service. The source fetchers can then issue up to three redirect requests, and Nafezly can issue three 429 retries, without acquiring another token. In addition, `SourceRateController._requestGate` is released before the caller sends the HTTP request; discovery and work use separate token buckets, so their actual requests are not globally spaced.

**Impact:** the configured RPM ceiling, 1.5-second minimum spacing, and reserved P1 discovery budget are not real guarantees. A redirect/retry burst can exceed the source budget and trigger blocking.

**Fix:** move permit acquisition to the actual HTTP send boundary (for example, a per-source delegating handler or explicit request executor). Acquire one permit for every redirect and retry, and hold a per-source spacing permit across the send decision.

#### H02 — Substring HTTP classification can falsely mark projects deleted

**Locations:** `src/MostaqlK.Admin/Ingestion/HttpFailureClassifier.cs:16-19`; `src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:670-695`.

`HttpFailureClassifier` treats any error message containing `"404"` or `"410"` as definitive missing evidence. `AdminIngestionStore.MarkFailureAsync` settles a project after two such observations.

**Impact:** a project whose ID or URL contains `404`/`410` can be marked `Deleted`/`Settled` after two ordinary transport failures, despite no 404/410 response. This violates ADR-0003's “two consecutive definitive 404/410 observations” rule.

**Fix:** classify missing state only from a typed `HttpRequestException.StatusCode` or a dedicated not-found/gone error code. Never infer HTTP status from message text.

#### H03 — Reopened projects older than 60 days are immediately re-settled

**Location:** `src/MostaqlK.Admin/Ingestion/LifecyclePolicy.cs:44-50`.

`CompletionMaxAge` is checked against `FirstObservedAtUtc` even when `ReopenedAtUtc` is recent.

**Impact:** a project first seen more than 60 days ago, then legitimately reopened, is returned to `Settled` on its next detail commit as `Expired_60d`. This directly contradicts ADR-0003's requirement that later reopen evidence prevent Day-60 settling.

**Fix:** base expiry on the active/reopen anchor, or explicitly skip 60-day settling when reopen evidence is newer. Add a regression test for an old project reopened today.

#### H04 — Work leases are not renewed during long enrichment

**Locations:** `src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:15,322-359,742-790`; `src/MostaqlK.Admin/Ingestion/IngestionProcessor.cs:151-163`.

Work leases last two minutes and expired processing rows are immediately reclaimable. `RenewWorkLeaseAsync` exists but is never called. The processor starts execution and then awaits enrichment, which may include rate waits, redirects, 429 backoff, and attachment downloads.

**Impact:** a second worker can reclaim the same project while the first is still running, causing duplicate source requests and fenced/discarded commits.

**Fix:** renew the lease on a bounded heartbeat while execution is active, or derive a lease duration from the maximum bounded operation time and make reclaim conditional on worker liveness.

#### H05 — Analytics freshness and refresh scale with total history

**Locations:** `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.cs:159-163,743-827,965-1147,1150-1221,1326-1338`.

Every dashboard/export freshness check runs `COUNT(*)`/`MAX()` over all projects and snapshots. Every refresh scans all snapshots and current projects, rewrites all skill/asset/backlog relations, and recreates the full daily rollup.

**Impact:** dashboard latency and CPU grow with retained history, and the single DuckDB gate is held during this work. The implementation does not meet the bounded-resource intent of ADR-0010/0011.

**Fix:** use the durable outbox/monotonic event sequence for O(1) watermarks and incremental projection. Update only changed relations and maintain rollups incrementally; reserve full scans for explicit rebuilds.

#### H06 — Archive range exclusion can hide unarchived late rows

**Locations:** `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.Archive.cs:102-107,272-293,423-444`.

An existing monthly partition is never updated. Recovery and the observation view exclude every live row in the archived time range whose `observed_at <= created_at_utc`, rather than excluding only keys actually present in Parquet.

**Impact:** a late-arriving historical observation in an archived month disappears from analytics even though it is not in the partition. Rebuild repeats the same exclusion, so the row remains hidden.

**Fix:** anti-join exact archived event keys, or persist a high-water event/snapshot ID and never range-delete unarchived rows. Update or rewrite partitions when late rows are accepted.

#### H07 — The Admin live database has three migration owners and depends on the desktop schema

**Locations:** `src/MostaqlK.Engine/Infrastructure/Database/SqliteConnectionFactory.cs:17,96-165,301-385`; `src/MostaqlK.Admin/Ingestion/IngestionSchema.cs:10-47`; `src/MostaqlK.Admin/Persistence/AdminSchemaInstaller.cs:10-63`; `src/MostaqlK.Admin/Program.cs:88-110,205-212`.

`admin_live.db` is migrated by the Engine desktop `PRAGMA user_version` runner, `admin_schema_migrations`, and `admin_operational_schema_migrations`. Admin lifecycle tables have foreign keys to the Engine-created desktop `projects` table, and `PipelineCoordinator` injects the desktop `IProjectRepository` for known-state queries.

**Impact:** this violates ADR-0007's one-migration-owner-per-store rule and couples Admin upgrades, backups, and lifecycle persistence to the desktop write-once schema.

**Fix:** give Admin an owned connection/migrator for `admin_live.db`. Define neutral persistence/known-state ports and implement them over the Admin store; keep the Engine SQLite factory desktop-only.

#### H08 — The export UI bypasses the streaming API and sends bulk data over the Blazor circuit

**Locations:** `src/MostaqlK.Admin/Components/DashboardPage.razor:464-489`; `src/MostaqlK.Admin/Services/ExportService.cs:89-106`; `src/MostaqlK.Admin/Components/AdminInterop.cs:9-21`; `src/MostaqlK.Admin/wwwroot/admin-interop.js:129-137`.

The UI calls `ExportService.ExportAsync`, materializes a `byte[]`, base64-encodes it, and sends it through JS interop to create a browser Blob.

**Impact:** up to 16 MB is buffered and serialized over SignalR, increasing memory pressure and bypassing the authenticated streaming endpoint's backpressure and response path. This directly violates ADR-0010's “never send bulk exports over a Blazor circuit” rule.

**Fix:** have the browser download from `/api/v1/exports/{page}` with the current query. Remove or restrict the byte-array path to tests.

#### H09 — Runtime settings controls are inert

**Locations:** `src/MostaqlK.Admin/Components/SettingsEditor.razor:14-26,84-112`; `src/MostaqlK.Admin/Components/AdminRuntimeSettings.cs:3-18`; `src/MostaqlK.Admin/Ingestion/SourceRuntime.cs:274,305-309`; `src/MostaqlK.Admin/Ingestion/LifecyclePolicy.cs:12-21`.

The Settings page persists `AdminRuntimeSettings`, but no runtime consumer reads that blob. Actual RPM comes from per-source `SettingsKeys.MaxRequestsPerMinute`, worker count comes from `AdminOptions.HangfireWorkerCount`, and lifecycle/spacing values are static constants.

**Impact:** an operator can save RPM, worker, spacing, P1, and lifecycle values that have no effect, while the UI reports a successful configuration save.

**Fix:** bind the controls to the typed options actually consumed by the runtime and apply them deterministically, or remove/disable the controls until implemented. Add a test that changes each value and observes the runtime behavior.

#### H10 — Manual analytics maintenance bypasses Hangfire

**Locations:** `src/MostaqlK.Admin/Components/MaintenanceJobs.razor:28-34,55-68`; `src/MostaqlK.Admin/Jobs/AnalyticsJobs.cs:8-43`; `src/MostaqlK.Admin/Program.cs:121`.

The Settings page invokes `IAnalyticsMaintenanceService` directly inside the Blazor event. Hangfire queue/retry attributes are ignored and no durable `job_runs` record is created.

**Impact:** rebuild/archive/maintenance can hold the DuckDB gate for minutes on an interactive circuit, with no durable queue, retry, cancellation checkpoints, or operational status.

**Fix:** enqueue the stable Hangfire job method with an idempotency key and return an operation reference, matching the pipeline Run Now pattern.

#### H11 — The production memory governor is incomplete and not connected to ingestion

**Locations:** `src/MostaqlK.Admin/Analytics/AnalyticsResourceProbe.cs:45-70`; `src/MostaqlK.Admin/Ingestion/IngestionProcessor.cs:7-16`; `src/MostaqlK.Admin/Infrastructure/Memory/CgroupMemoryReader.cs:10-82`; `tests/MostaqlK.Admin.Tests/AdminSecurityTests.cs:241-249`.

Production uses `AnalyticsResourceProbe`, which exposes only a hard boolean at 88%. It has no 75% soft throttle or 70/80% recovery hysteresis and is not injected into ingestion. The separate `CgroupMemoryReader` is unused, yet the memory test targets that unused class.

**Impact:** ingestion continues through memory pressure, and tests give false confidence that the production governor is covered.

**Fix:** implement one governor abstraction and inject it into ingestion, exports, and maintenance with the ADR-0011 thresholds/hysteresis. Test the production path.

#### H12 — Authoritative snapshots are not immutable full facts

**Locations:** `src/MostaqlK.Admin/Ingestion/IngestionSchema.cs:88-104`; `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.cs:71-85,748-756`; `src/MostaqlK.Admin/Analytics/ProjectionFactMapper.cs:72-126`.

`project_snapshots` stores status, proposal count, budget, and hashes, but not title, description, delivery, owner, skills, or assets. Snapshot projection joins the current mutable `projects` row and current relation tables for those fields.

**Impact:** later changes rewrite historical observation facts. Lifecycle exports can label current description/owner/skill values as immutable history.

**Fix:** persist normalized snapshot facts or versioned foreign keys, and project only immutable columns. Clearly separate any current-only fields.

#### H13 — Readiness can recreate missing SQLite stores and report healthy

**Location:** `src/MostaqlK.Admin/Health/AdminDatabaseHealthCheck.cs:25-35`.

The health check opens each SQLite path with default create semantics and runs `PRAGMA quick_check`. A deleted `identity.db`, `hangfire.db`, or `admin_live.db` can be recreated as an empty file and still return `ok`.

**Impact:** readiness can report healthy while required schemas are absent.

**Fix:** open read-only, verify required tables/schema, and add host-level tests for missing, corrupt, locked, and read-only stores.

#### H14 — Concurrent source disablement can violate the last-enabled invariant

**Location:** `src/MostaqlK.Engine/Core/Sources/PlatformEnablement.cs:63-86`.

`TrySetEnabled` performs an unlocked read-modify-write of the global disabled set.

**Impact:** two concurrent requests can each observe one enabled source and both disable, leaving zero enabled sources.

**Fix:** serialize the complete read-check-write operation or use a compare-and-swap settings primitive.

#### H15 — Authoritative SQLite snapshots are never archived or pruned

**Locations:** `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.Archive.cs:53-212`; `src/MostaqlK.Admin/Ingestion/IngestionSchema.cs:88-107`.

The archive job archives and deletes DuckDB projection rows only. SQLite `project_snapshots` remains authoritative and grows forever.

**Impact:** `admin_live.db` and backups grow without bound despite the 90-day retention policy, and the full-count/full-scan freshness problem worsens over time.

**Fix:** archive authoritative snapshot rows with stable ID/high-water metadata, verify Parquet, rebuild from archive plus delta, and prune SQLite only after verification.

### Medium

#### M01 — Attachment downloads create and dispose a new HTTP handler/client per file

**Locations:** `src/MostaqlK.Engine/Infrastructure/Http/AssetDownloadService.cs:110`; `src/MostaqlK.Engine/Infrastructure/Http/HttpClientPolicyFactory.cs:28-62`.

Every attachment resolution creates and disposes a `SocketsHttpHandler`/`HttpClient`.

**Impact:** connection-pool churn, latency, and socket/port pressure under attachment-heavy enrichment; contrary to the pooled-handler ADR intent.

**Fix:** reuse long-lived per-source clients or `IHttpClientFactory` while preserving the safe redirect/private-network options.

#### M02 — Desktop preferences mutate memory before durable save

**Location:** `Core/Platform/FilePreferences.cs:153-205,273-304`.

`Set`, `Remove`, and `Clear` mutate `_containers` before `SaveToFile`. A write failure leaves the unsaved value active, and a later unrelated successful save can persist it.

**Impact:** runtime settings diverge from disk after a reported failure.

**Fix:** use copy-on-write candidate state, persist and flush, then publish; reload or retain the last committed state on failure.

#### M03 — Admin FTS is refreshed before skills are replaced

**Locations:** `src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:583-584,1453-1463,1466-1517`.

`UpsertDetailsProjectAsync` rewrites `projects_fts` using existing `project_skills`; `ReplaceSkillsAndAssetsAsync` runs afterward and does not refresh FTS.

**Impact:** newly enriched projects can retain empty or stale skill search terms until another discovery write happens.

**Fix:** move FTS synchronization after skill replacement in the same transaction, or write the new skill text directly.

#### M04 — Interactive audit records can lack an actor or failure outcome

**Locations:** `src/MostaqlK.Admin/Security/AdminAuditService.cs:41-45`; `src/MostaqlK.Admin/Services/PipelineCoordinator.cs:231-269,272-319`.

`RecordAsync` silently falls back to `"system"` when no HTTP principal is available. Pause/resume and source-enable persistence catches return errors without writing a failure outcome.

**Impact:** privileged actions may be audited without the administrator identity or with an attempt but no terminal outcome.

**Fix:** separate interactive and system audit APIs, require an authenticated actor for interactive calls, and always record terminal outcomes.

#### M05 — Security-critical redirect handling is triplicated

**Locations:** `src/MostaqlK.Engine/Sources/Mostaql/MostaqlFetcher.cs:101-143`; `src/MostaqlK.Engine/Sources/Nafezly/NafezlyFetcher.cs:136-178`; `src/MostaqlK.Engine/Infrastructure/Http/AssetDownloadService.cs:139-158`.

Three near-identical manual redirect implementations own exact-host, scheme, user-info, and limit checks.

**Impact:** a future security fix can land in two of three paths; the duplication already makes behavior harder to audit.

**Fix:** extract one canonical safe request/redirect executor into Engine HTTP infrastructure and parameterize it by descriptor and cookie policy.

#### M06 — Lifecycle state machine is incomplete relative to ADR-0003

**Locations:** `src/MostaqlK.Admin/Ingestion/IngestionModels.cs:12-19`; `src/MostaqlK.Admin/Ingestion/LifecyclePolicy.cs:39-67`.

`PostCloseAudit` and `CompletionWatcher` are never returned. A completed status settles immediately rather than entering the documented post-close/Day-60 audit path.

**Impact:** the implementation cannot produce the longitudinal lifecycle evidence the ADR says will be stored.

**Fix:** implement the documented states and transitions, or explicitly amend the ADR and product claims if the source facts cannot support them.

#### M07 — Production depends on a preview DuckDB package

**Location:** `src/MostaqlK.Admin/MostaqlK.Admin.csproj:19`.

`DuckDB.NET.Data.Full` is pinned to `2.0.1-preview.1`, while the repository's C# conventions prohibit preview packages in production.

**Impact:** API/native behavior and security fixes can change under a preview dependency.

**Fix:** move to an approved stable package or record a formal exception and pin/verify the exact native runtime.

#### M08 — Large classes concentrate multiple responsibilities

**Locations:** `src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs` (1,766 lines); `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.cs` (1,423 lines) plus `DuckDbAnalyticsProjection.Archive.cs` (516 lines); `src/MostaqlK.Admin/Analytics/DashboardPageReader.cs` (752 lines).

These files mix schema, leases, persistence, lifecycle, projection, archive, maintenance, and query concerns.

**Impact:** changes require holding many invariants at once; several findings above are symptoms of this concentration.

**Fix:** split by owned responsibility (lease store, project store, lifecycle store, projector, archive manager, page readers) behind narrow interfaces.

#### M09 — Dead schema and duplicate authorities create false compliance

**Locations:** `src/MostaqlK.Admin/Persistence/AdminSchemaInstaller.cs:65-129`; `src/MostaqlK.Admin/Infrastructure/Memory/CgroupMemoryReader.cs`; `src/MostaqlK.Admin/Components/AdminRuntimeSettings.cs`.

`project_bids`, `telemetry_events`, SQLite `projection_watermarks`, SQLite `archive_manifest`, and `ingestion_outbox` are created but unused. The outbox table is especially misleading because projection scans snapshots directly. `CgroupMemoryReader` and `AdminRuntimeSettings` are additional unused/duplicate authorities.

**Impact:** schema and tests suggest capabilities that production does not use.

**Fix:** remove unused tables/classes or wire them to the owning runtime; keep one authority per concern.

#### M10 — Shared Engine contains site-specific fixture code

**Location:** `src/MostaqlK.Engine/Infrastructure/Database/DesignDataSeeder.cs`.

The development seeder contains Mostaql/Nafezly literals, URLs, IDs, and mockup copy inside the shared Engine.

**Impact:** it violates the source-neutral shared-layer rule and ships fixture knowledge to the Admin runtime.

**Fix:** move the seeder to the Desktop/test harness or a explicitly development-only project.

#### M11 — Admin interaction logging has no rotation or size bound

**Locations:** `src/MostaqlK.Engine/Services/Diagnostics/InteractionLogger.cs:193-202`; `src/MostaqlK.Admin/Program.cs:52`.

The Admin points `InteractionLogger` at `/data/log/interaction-log.txt`, and writes append indefinitely.

**Impact:** a long-running server can fill its persistent volume.

**Fix:** add size/time rotation and retention, or use the host structured logging pipeline for Admin.

#### M12 — Worker reconfiguration retains completed tasks indefinitely

**Location:** `src/MostaqlK.Engine/Services/Pipeline/WorkerPool/WorkerPool.cs:23-25,137-194,235-269`.

Every spawned worker task is added to `_allWorkerTasks` and never removed; stopped slots also remain in `_stoppingWorkers` unless the count is raised again.

**Impact:** repeated worker-count changes retain task/CTS references for the life of the pool.

**Fix:** remove completed tasks/slots and keep only active or shutting-down workers.

#### M13 — Error and boundary conventions have drifted

**Locations:** `src/MostaqlK.Admin/Api/DashboardEndpoints.cs:117-120`; `src/MostaqlK.Engine/Services/CookieStore.cs:138-144`; `src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:379-389,413-415`.

Ad-hoc `DomainError` construction bypasses module error factories, and DB enum strings use `Enum.Parse` despite the explicit boundary rule.

**Impact:** codes/messages can drift and corrupt database values can escape as unstructured exceptions.

**Fix:** add factory methods and explicit enum switch parsing; keep the safe external taxonomy.

## Clean areas

- The extracted Engine has no MAUI, Windows UI, or Admin project references. `CurrentPlatform` is host-initialized correctly for MAUI and Headless.
- Shared runtime code is descriptor-driven; no Mostaql/Nafezly branches were found in shared Admin/Engine runtime paths outside the source modules and the development seeder.
- Composite `SourceProjectId` identity, source-scoped known-state queries, bounded discovery batches, and fenced work claims are present.
- Previously critical fixes are real in the current source: exact-host/public-network redirect validation, HTTPS-only authenticated cookies/attachments, readiness-before-network, durable backlog outcomes, bounded HTML/attachment streams, login lockout/throttle, DataProtection-backed Admin secrets, and cookie-clear durable-first behavior.
- Admin settings use copy-on-write atomic persistence; the operational schema installer is transactional and downgrade-guarded.
- Analytics has a single serialized DuckDB connection/gate, operation read leases, verified archive manifests, bounded export row/byte limits, CSV injection escaping, and temp-file ownership cleanup.
- API failures use safe `ProblemDetails`; SQL values are parameterized; source cookies are not returned by APIs.
- Regression tests cover many fixed defects, including redirects/cookies, backlog persistence, lease release, attempt accounting, same-minute Run Now, RPM increases, reopen reset, snapshot deduplication, archive corruption fail-closed behavior, read leases, and settings/cookie failure paths.

## Fixed findings deliberately not repeated

This review does not re-raise the resolved Windows-as-Headless identity bug, cross-host redirect cookie leak, HTTPS-to-HTTP cookie downgrade, desktop backlog deletion after failed enrichment, pre-execution attempt consumption, same-minute manual-run collision, RPM-increase no-op, reopen deletion-state reset, unchanged-snapshot growth, archive verification-before-trust defect, or missing operation read lease. H03 is a distinct remaining lifecycle bug after the reopen reset.

## Verification limits

No build, test, formatter, host, database, network, container, or deployment command was executed. Existing pass claims in prior reports were treated as historical evidence only. The current worktree also contained concurrent final UI/test review reports; those were read to avoid duplicating their scope.
