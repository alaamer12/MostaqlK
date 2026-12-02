# Admin ingestion review fixer

## Goal

Fix verified findings (2), (6), (7), and (8) from `.repertoire/agents/ingestion-desktop-reviewer.md` without changing out-of-scope Admin, Engine, Hangfire, version, or documentation files.

## Skills used

- `fix` skill workflow.
- `.junie/skills/code-review-and-quality/SKILL.md` five-axis self-review. The requested `.cursor/skills/` copies are absent from this worktree.

## Behavior changes

### Attempt accounting (finding 2)

- `ClaimNextAsync` now acquires the fenced lease without consuming an attempt.
- New `StartWorkExecutionAsync` atomically increments `attempt_count` once, renews the lease, and returns the execution lease. An expected-attempt guard makes the transition idempotent and prevents double counting.
- `ReleaseLeaseAsync` is now a true pre-execution release: it records a retryable error and due time without changing attempts, missing evidence, close state, or terminal status.
- `IngestionProcessor` releases without an attempt for pause, disable, cancellation before execution, missing enrichment services, access/session gates, and exhausted rate budget. Only work that reached `StartWorkExecutionAsync` uses `MarkFailureAsync`, so max-attempt terminal logic applies to real failed executions.

### Manual Run Now (finding 6)

- Manual logical run keys now include a GUID invocation suffix, so every explicit request receives a distinct identity even within the same minute.
- `PipelineCoordinator.RunNowAsync` serializes manual create-and-enqueue operations with a semaphore. Concurrent double-clicks still coalesce onto the active queued/running run and enqueue one Hangfire job.

### Runtime RPM increases (finding 7)

- `RefreshBase` preserves the existing adaptive penalty as an RPM delta while recomputing against the new ceiling.
- A penalized increase starts a fresh five-minute clean-recovery window; an unpenalized increase immediately permits the full new budget.
- Raising an unpenalized 2 RPM source to 28 now yields 28 effective RPM. Raising a frozen 2 RPM source to 28 yields 27 effective RPM immediately, then 28 after the clean window.

### Reopen lifecycle reset (finding 8)

- Reopen now resets `missing_count`, `close_reason`, and the next lifecycle due time.
- Failed lifecycle work is reset to pending lane 1 with a two-minute interval, zero attempts, and cleared lease/error/completion state, allowing the fresh lifecycle sequence to resume.

## Files touched

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\AdminIngestionStore.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\SourceRuntime.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Services\PipelineCoordinator.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Ingestion\IngestionProcessor.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\IngestionTests.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\agents\admin-ingestion-review-fixer.md`

No new reusable unit was introduced, so `docs/UNITS.md` was not changed.

## Regression coverage added

- Pre-execution pause/disable/cancellation releases preserve the attempt budget and never terminally fail work.
- Execution start consumes exactly one attempt and the next real failure can terminally fail at the maximum.
- Pause after a claim releases before network access with zero attempts.
- Concurrent Run Now double-clicks enqueue once; completed and failed runs can be followed by a new same-minute invocation.
- RPM increases cover both 2-to-28 and frozen-budget recovery.
- Reopen clears deletion evidence and resets failed lifecycle work into a claimable pending state.

## Verification

- Temporary isolated xUnit harness linking the current ingestion sources, coordinator, and `IngestionTests.cs`: **22 passed, 0 failed**. The harness was removed afterward.
- Full Admin test project was attempted at the end. It could not compile because of out-of-scope concurrent errors in `src/MostaqlK.Admin/Api/DashboardEndpoints.cs:105` and `:123` (`CS8323`, named argument `payload` followed by an unnamed argument). The installed SDK also exposes a pre-existing `Program.cs` `IPNetwork` ambiguity; a temporary test-only alias was used to get past it, and no repository file was changed for that workaround.
- Whitespace/conflict checks were performed on the owned files. No live network tests were run.
