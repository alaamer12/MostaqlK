# Admin ingestion implementation

## Goal

Implement the Admin's bounded, source-neutral ingestion pipeline over `admin_live.db`, including per-source DWRR scheduling, fenced SQLite leases, lifecycle re-polling, durable failure retention, pipeline commands/status, and the two Hangfire dispatcher jobs.

## Skills used

- `implement` (coding brief, toolchain/document grounding, then implementation)
- `.junie/skills/code-review-and-quality/SKILL.md` (five-axis self-review)
- `.junie/skills/using-agent-skills/SKILL.md` (skill selection)

## What was implemented

- `AdminIngestionStore` and additive Admin schema:
  - source-scoped atomic `UPDATE ... RETURNING` work claims;
  - two-minute fencing-token leases, renewal, stale-result rejection, and crash recovery;
  - idempotent project/owner/skill/asset writes in the Admin's separate database;
  - immutable normalized snapshots and append-only lifecycle events;
  - durable pending/retryable/processing/completed/failed work states;
  - terminal enrichment failures retain the summary and honest `Failed` state;
  - bounded discovery batches (500), lifecycle batches (100), and work batches (100).
- Per-source scheduling:
  - `DwrrScheduler` with 6:3:2 hot/warm/cold quanta, idle-deficit reset, and cold-lane freeze;
  - a dedicated one-token-per-minute discovery bucket plus a detail/lifecycle bucket, using the Engine `TokenBucketRateLimiter`;
  - 28 RPM ceiling, minimum 1.5-second work spacing, ±10% jitter, adaptive 403/429 reduction and five-minute clean-window recovery.
- `IngestionProcessor` and `IngestionBackgroundService`:
  - one to four workers, defaulting to the clamped `AdminOptions.HangfireWorkerCount`;
  - continuous bounded-batch consumption with no second recurring scheduler;
  - pause/disable checks before and after rate waits;
  - readiness/session checks before network and lease renewal immediately before network;
  - cancellation checkpoints leave work retryable and leases recoverable.
- `PipelineCoordinator`:
  - truthful configured/active workers, queue depth, effective RPM, last success/error, and per-source state;
  - durable manual Run Now references using the same `PipelineDispatcher` Hangfire method;
  - minute-stable logical run keys and active-run coalescing for idempotency;
  - pause/resume and source enablement persisted through `ISettingsRepository`/`PlatformEnablement`;
  - source discovery uses the Engine `DiffEngine`, registry, descriptor settings, source services, cookie stores, and `SourceReadiness`.
- Hangfire:
  - stable `PipelineDispatcher` and `LifecycleRePollerDispatcher` methods;
  - stable recurring keys, `pipeline` queue, UTC `* * * * *` cron, and `MisfireHandlingMode.Ignorable`;
  - `job_runs` stores logical key, Hangfire job id, fence token, timestamps, outcome, error code, and item count.
- Authentication/privacy:
  - anonymous mode is persisted in `admin_source_state.auth_mode`, logged without cookie values, and exposed by `PipelineCoordinator.GetSourceOperationalSnapshotsAsync`;
  - sources requiring full-enrichment sessions are blocked before network when no authorized cookie is configured;
  - no test uses real network, cookies, databases, or user data.

## Files touched

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\AdminIngestionRegistration.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\AdminIngestionStore.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\AdminWorkKnownStateProvider.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\DwrrScheduler.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\HttpFailureClassifier.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\IngestionBackgroundService.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\IngestionModels.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\IngestionProcessor.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\IngestionSchema.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\LifecyclePolicy.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\SourceAccessPolicy.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\SourceRuntime.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Services\PipelineCoordinator.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Jobs\PipelineJobs.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Hangfire\JobRegistry.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\IngestionTests.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\agents\admin-ingestion-implementer.md`

No Engine, frozen contract, Program, persistence, analytics, UI, csproj, package, or shared test files were edited. No commit was created.

## Parent integration

Add after Hangfire registration:

```csharp
builder.Services.AddAdminIngestion(options);
```

Add after `builder.Build()` and before `app.RunAsync()`:

```csharp
MostaqlK.Admin.Hangfire.JobRegistry.RegisterRecurringJobs();
```

Required usings:

```csharp
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Hangfire;
```

The extension registers the operational store, enablement, runtimes, access policy, processor, coordinator, job dispatcher, jobs, and hosted continuous worker. Existing Engine source-module registrations supply `ISourceDiscovery`/`ISourceEnrichment`; existing Hangfire registration supplies `IBackgroundJobClient`.

## Verification performed

- Authored 14 xUnit tests covering:
  - source-scoped claims and stale fencing tokens;
  - retryable-to-terminal failure retention;
  - DWRR 6:3:2 fairness and cold-lane protection;
  - disabled-source network silence;
  - bounded batch behavior;
  - Run Now idempotency and truthful status;
  - persisted pause/source enablement;
  - cancellation lease release;
  - lifecycle dispatch and append-only snapshots;
  - readiness-before-network;
  - anonymous labeling and session-required blocking;
  - incomplete details stored as terminal failure;
  - adaptive rate reduction/recovery;
  - shutdown state.
- Static checks passed for delimiter balance, trailing whitespace, final newlines, TODO/stub scans, and source-literal branches in shared ingestion code.
- Build/test were **not run**, per the parent-agent instruction reserving .NET build/test/publish validation.

Exact parent commands:

```bash
dotnet build src/MostaqlK.Admin/MostaqlK.Admin.csproj --no-restore
dotnet test tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj --no-restore
```

Optional solution-level compile after integration:

```bash
dotnet build MostaqlK.Web.slnx --no-restore
```

## Decisions and blockers

1. **Admin schema version ownership:** Engine `SqliteConnectionFactory` owns `PRAGMA user_version = 6` and rejects newer versions. To keep existing Engine repositories usable in the separate Admin database, Admin ingestion uses an additive `admin_schema_migrations` version-1 table and leaves Engine `user_version` untouched. Parent/persistence owner should reconcile this with ADR-0007's dedicated operational `PRAGMA user_version` migrator before production.
2. **Canonical lifecycle vocabulary missing in Engine:** `ProjectDetails.ProjectStatus` is raw source text and `ParseProfile` only exposes completed-status text. The implemented source-neutral policy handles completion, aging, dormant tail, reopening from listing presence, missing-404/410 retirement, and generic re-polling, but it deliberately does not guess closed/in-progress/cancelled vocabulary. Full state-machine semantics need an Engine-owned canonical lifecycle classifier/descriptor vocabulary and parser population.
3. **Source event timestamps are not exposed:** current models expose relative publish text but no authoritative UTC publish timestamp. Lifecycle age therefore uses first-observed time (and reopened time after re-admission), never claiming it is the source event time. Full age-accurate lifecycle/cohort semantics require an Engine model/parser extension.
4. **Existing Engine fetchers still buffer whole responses:** `MostaqlFetcher` uses `ReadAsStringAsync`, and `NafezlyFetcher` uses `ReadAsByteArrayAsync`. Admin orchestration is bounded, but production memory hardening requires Engine-owned `ResponseHeadersRead`, a hard HTML byte cap, and pooled streaming reads. Engine was not edited.
5. **Frozen UI status contract has no auth-mode field:** anonymous/authenticated mode is durable and available through `GetSourceOperationalSnapshotsAsync`, but `Contracts/PipelineContracts.cs` cannot display it without a parent-owned contract/UI change.

## Suggested UNITS entries for parent

These are backend reusable units rather than UI units; add equivalent rows to `docs/UNITS.md` if the catalog is extended beyond UI/pipeline units:

| Unit | Type | Purpose | Status |
| --- | --- | --- | --- |
| `AdminIngestionStore` | SQLite operational repository | Fenced work leases, idempotent project/owner writes, snapshots, lifecycle events, durable failures, job runs | Implemented |
| `DwrrScheduler` | pure scheduling policy | Per-source 6:3:2 deficit-weighted lane selection with idle reset and cold freeze | Implemented |
| `SourceRateController` | Engine token-bucket adapter | Reserved P1 discovery budget plus adaptive detail/lifecycle budget, spacing, jitter, backoff/recovery | Implemented |
| `IngestionProcessor` / `IngestionBackgroundService` | bounded worker pair | Continuous bounded-batch consumption, cancellation checkpoints, graceful shutdown | Implemented |
| `PipelineCoordinator` | Admin application service | Truthful pipeline status, durable Run Now, pause/resume, source enablement, dispatch | Implemented |
| `PipelineJobs` / `JobRegistry` | Hangfire adapter | Stable UTC recurring dispatchers and idempotent manual enqueue path | Implemented |
