# Runtime settings lifecycle fixer

## Goal

Fix H09 (inert Admin runtime settings) and complete M06 (lifecycle audit/watcher states) without changing the existing reopen/Day-60 behavior or claiming unsupported live worker reconfiguration.

## Skills used

- `fix` (loaded in full; the requested `.cursor/skills/fix/SKILL.md` is absent in this worktree)
- `refactor` (loaded in full; the requested `.cursor/skills/refactor/SKILL.md` is absent in this worktree)

## What changed

- Added `AdminRuntimeSettingsState`, a validated process-wide snapshot loaded from `ISettingsRepository`. Successful saves publish a change event; unchanged reloads do not churn runtime consumers.
- Bound all exposed settings to runtime consumers:
  - steady RPM is a per-source cap: `min(saved source RPM, Admin cap)`;
  - P1 floor allocates part of that same cap to discovery, with work receiving the remainder, so lowering the floor cannot exceed the cap;
  - minimum spacing, jitter, and 429/403 cooldown configure `SourceRateController`;
  - cooldown also configures DWRR cold-lane freeze and `IngestionProcessor` retry/release behavior;
  - P2 start interval, active cutoff, auto-close check, post-close audit checkpoint, and jitter configure `LifecyclePolicy`;
  - saved worker count configures `SourceRuntimeCollection` at startup, while the running Hangfire worker count remains restart-only.
- Preserved `ReopenedAtUtc` as the lifecycle anchor and preserved `PostCloseAudit` → `CompletionWatcher` → `Settled`, with Day 60 remaining final.
- Updated Settings copy to state that rate/lifecycle changes apply to subsequent work and worker count requires an Admin host restart.
- Raised the minimum-spacing validation/UI floor to 1,500 ms per ADR-0005.
- Updated the existing Admin units row in `docs/UNITS.md` for the new state service.

## Files touched

- `src/MostaqlK.Admin/Components/AdminRuntimeSettings.cs`
- `src/MostaqlK.Admin/Components/SettingsEditor.razor`
- `src/MostaqlK.Admin/Ingestion/SourceRuntime.cs`
- `src/MostaqlK.Admin/Ingestion/LifecyclePolicy.cs`
- `src/MostaqlK.Admin/Ingestion/DwrrScheduler.cs`
- `src/MostaqlK.Admin/Ingestion/IngestionProcessor.cs`
- `tests/MostaqlK.Admin.Tests/RuntimeSettingsTests.cs` (new)
- `docs/UNITS.md`
- `.repertoire/agents/runtime-settings-lifecycle-fixer.md` (this report)

## Verification

- Focused compiled regression run: **20 passed, 0 failed**:
  - all new `RuntimeSettingsTests`;
  - all `EngineRuntimeArchitectureTests`;
  - existing SettingsEditor validation and runtime-settings validator component tests.
- Existing rate/scheduler unit tests: **4 passed, 0 failed**:
  - adaptive halve/recover;
  - RPM increase;
  - frozen-penalty recovery;
  - DWRR cold-lane reservation.
- `git diff --check` passed for the owned C#/Razor/test files.
- No full E2E host was run.

### Concurrent-worktree limitations

- The baseline focused run had 67 passes and 3 pre-existing/unrelated `ComponentTests` failures (two cascading-parameter failures and one scoring-copy assertion).
- A broader run containing `IngestionTests` reached 24 passes; all 28 failures were SQLite schema initialization failures (`index ix_ingestion_outbox_pending already exists`) from concurrent schema edits, not runtime-settings assertions.
- A later clean rebuild was temporarily blocked by concurrent Analytics edits (`ProjectionFactMapper` constructor drift). The last successful compiled test DLL contained these runtime-settings changes and passed the focused runs above.

## Required parent integration (Program.cs was not owned)

Add:

```csharp
using MostaqlK.Admin.Components;
```

Replace the current `Program.cs` line 90 registration:

```csharp
builder.Services.AddSingleton<ISettingsRepository>(_ => new JsonSettingsRepository(options.SettingsPath));
```

with:

```csharp
var settingsRepository = new JsonSettingsRepository(options.SettingsPath);
builder.Services.AddSingleton<ISettingsRepository>(settingsRepository);
var runtimeSettingsState = new AdminRuntimeSettingsState(settingsRepository);
builder.Services.AddSingleton(runtimeSettingsState);
if (runtimeSettingsState.HasSavedValue)
{
    options.HangfireWorkerCount = runtimeSettingsState.Current.WorkerCount;
}
```

This must remain before `AddHangfireServer` (currently `Program.cs:189`) so the saved worker count is applied at startup. It also ensures SettingsEditor and SourceRuntimeCollection share the same state instance.

## Consistency follow-up outside owned scope

`PipelineCoordinator` discovery still writes a hard-coded 10-minute source-policy cooldown at approximately `PipelineCoordinator.cs:678-683` and `:726-728`. The scheduler and enrichment processor now honor the configured cooldown, but the discovery telemetry timestamp should be changed to `runtime.Rate.Backoff` / `runtime.Rate.RateLimitedUntilUtc` for full consistency.
