# Engine Runtime Architecture Fixer Report

## Goal

Fix the assigned independent findings from `.repertoire/agents/final-architecture-reviewer-ro.md` without touching the reserved classifier/processor/store/coordinator scope.

## Skills used

- `fix`
- `refactor`
- `code-review`

The requested `.cursor/skills/` copies are absent from this worktree, so the available packaged skills with the same names were loaded and followed.

## Changes made

### H01 — request-boundary rate limiting and real per-source spacing

- Added a canonical `SourceHttpRequestExecutor` and `ISourceRequestGate` boundary in `src/MostaqlK.Engine/Infrastructure/Http/HttpClientPolicyFactory.cs`.
- Both source fetchers and `AssetDownloadService` now use that executor, so every redirect and Nafezly 429 retry asks the per-source gate for a permit immediately before the actual send.
- `SourceRateController` now keeps separate discovery/work token buckets but one shared per-source spacing clock. Discovery remains reserved at one request per 60 seconds; work spacing is at least 1.5 seconds with the existing ±10% jitter.
- Logical `WaitForDiscoveryAsync` / `WaitForWorkAsync` calls reserve a one-shot permit before existing pause/disable checks. The executor consumes that reservation for the first send; later sends acquire fresh permits. This preserves the caller's pre-network checks while preventing redirect/retry bursts from bypassing the budget.
- `SourceRuntimeCollection` registers each controller with the shared HTTP policy factory. The new factory constructor parameter is optional and DI-supplied in Admin.

### H03 — reopened-project Day-60 settling

- `LifecyclePolicy` now applies `CompletionMaxAge` to `ReopenedAtUtc ?? FirstObservedAtUtc`, so a recent reopen resets the 60-day active-age clock.

### H14 — last-enabled-source race

- `PlatformEnablement` now serializes the complete read-check-write operation and consistent reads with one instance lock.

### M02 — desktop preferences durability

- `FilePreferences` mutations now clone the container state, persist the candidate atomically, and publish it only after success.
- Failed `Set`, `Remove`, and `Clear` calls leave the last committed in-memory state intact and cannot leak into a later save.
- `LastError` now reports write failures as well as load failures and clears after a successful save.

### M05 — duplicated redirect handling

- Removed the three manual redirect implementations.
- `SourceHttpRequestExecutor` now owns exact-host HTTP(S) validation, user-info rejection, HTTPS-downgrade rejection, redirect limits, HTTPS-only cookie attachment, and per-send gate invocation.

### M10 — site-specific fixture code removed from shared Engine

- Moved `DesignDataSeeder.cs` from `src/MostaqlK.Engine/Infrastructure/Database/` to desktop-owned `Infrastructure/Database/`.
- Kept its namespace unchanged, so `App.xaml.cs` and `MauiProgram.cs` required no source changes.
- Added the single required compile include to `MostaqlK.csproj`.

### M11 — bounded Admin interaction logging

- `InteractionLogger` now rotates at 5 MiB, retains five rotated files, and bounds oversized individual lines/serialized payloads.
- Rotation and append remain best-effort and synchronized by the existing gate.

### M12 — WorkerPool retention

- Removed the forever-growing `_allWorkerTasks` bag.
- Active and stopping worker slots now remove themselves and dispose their CTS when their task completes.
- Shutdown awaits only tasks still tracked in the active/stopping dictionaries.

### M13 — explicit boundaries in owned files

- Added an explicit invalid-value guard for `SourceRequestKind`.
- Changed `DesignDataSeeder.SeedAsync` to enumerate both `SeedMode` values explicitly and throw on an unknown value.

## Files touched

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\SourceRuntime.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\LifecyclePolicy.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Engine\Sources\Mostaql\MostaqlFetcher.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Engine\Sources\Nafezly\NafezlyFetcher.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Engine\Infrastructure\Http\AssetDownloadService.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Engine\Infrastructure\Http\HttpClientPolicyFactory.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Engine\Core\Sources\PlatformEnablement.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Engine\Services\Pipeline\WorkerPool\WorkerPool.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Platform\FilePreferences.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Engine\Services\Diagnostics\InteractionLogger.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\DesignDataSeeder.cs` (moved from Engine)
- `D:\.Private\MostaqlK-Canary-Blazor\MostaqlK.csproj` (compile include only)
- `D:\.Private\MostaqlK-Canary-Blazor\docs\UNITS.md` (new HTTP boundary unit, rotation/copy-on-write notes, seeder path)
- New focused tests:
  - `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Engine.Tests\SourceHttpRequestBoundaryTests.cs`
  - `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Engine.Tests\InteractionLoggerRotationTests.cs`
  - `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Engine.Tests\PlatformEnablementConcurrencyTests.cs`
  - `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Engine.Tests\WorkerPoolRetentionTests.cs`
  - `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Engine.Tests\FilePreferencesDurabilityTests.cs`
  - `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Engine.Tests\FilePreferencesTestStubs.cs`
  - `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\EngineRuntimeArchitectureTests.cs`
  - `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Engine.Tests\MostaqlK.Engine.Tests.csproj` (links the desktop `FilePreferences.cs` for headless durability tests)

## Interface changes for parent integration

- `IHttpClientPolicyFactory` now has default no-op methods for:
  - `RegisterRequestGate`
  - `GetRequestGate`
  - `SetCurrentRequestKind`
  - `GetCurrentRequestKind`
- New public contracts: `ISourceRequestGate` and `SourceRequestKind`.
- `SourceRuntimeCollection` has a new optional trailing `IHttpClientPolicyFactory?` constructor parameter. Existing manual callers remain source-compatible; Admin DI supplies the registered factory automatically.
- `SourceRateController` implements `ISourceRequestGate`. Its existing `WaitForDiscoveryAsync` / `WaitForWorkAsync` signatures are unchanged.
- `DesignDataSeeder` kept its original namespace; no registration or caller changes were required.

No changes were made to `HttpFailureClassifier`, `AdminIngestionStore`, `IngestionProcessor`, `PipelineCoordinator`, `Program.cs`, Analytics, UI, CI scripts, versions, or CHANGELOG.

## Verification

- Engine build: succeeded, 0 warnings, 0 errors.
- Engine tests: **61 passed, 0 failed**.
- Windows desktop build (`net10.0-windows10.0.19041.0`): succeeded, 0 warnings, 0 errors.
- Isolated Admin architecture regression harness: **5 passed, 0 failed**; the temporary harness was deleted afterward.
- `git diff --check` on owned tracked files: passed.
- Full Admin build remains blocked by an unrelated concurrent error in `src/MostaqlK.Admin/Services/AnalyticsMaintenanceDispatcher.cs:100` (`DomainError` passed where `EventId` is expected). That file was not touched.
