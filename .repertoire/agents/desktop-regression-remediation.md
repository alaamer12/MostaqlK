# desktop-regression-remediation

Remediation agent for the MAUI desktop regressions proven by
[`desktop-parity-reviewer.md`](desktop-parity-reviewer.md).

- Worktree: `D:\.Private\MostaqlK-Canary-Blazor` (branch `feat/blazor-mostaql-scraper`)
- Baseline: `e5f71ae9877de4aa73b662d4c7f6ba4286b79ec1`, version `1.0.4.dev100` / build `105`
- Mode: implementation. No commit, no push, no app launch, no Admin/E2E work.
- Skill used: `fix` (root cause already established by the read-only audit; scope held to the six
  named findings plus the artifacts each one invalidates).

---

## Status

| # | Finding | Status |
|---|---------|--------|
| 1 | C1 — crash reporting downgraded to one log line | **done** |
| 2 | C2 — `ChannelIdentity` const inlined across assemblies | **done** (one residual site outside ownership: see Follow-up) |
| 3 | C4 — `FilePreferences` latches a permanent read failure | **done** for the seam + recovery path; the deferred-write sweep is **outside ownership** (see Follow-up) |
| 4 | R1 — poll-loop log purge became synchronous | **done** |
| 5 | R5 — one readiness fault poisons every later fetch | **done** |
| 6 | R2/R3 — stale build inputs | **done** |

---

## 1 — Crash sink seam (C1)

`src/MostaqlK.Engine/Services/Diagnostics/EngineCrashReporter.cs` now owns a host-settable
`Sink` (`Action<string, Exception, object?>?`), the same injection pattern the Engine already uses
for `InteractionLogger.LogFilePathResolver`, `InteractionLogger.FaultObserver` and
`DeferredPreferences.FaultSink`. `Report` calls the sink first (it is the path that owns the
`crash.log` block and the Sentry classification), then always writes the local FAULT line, and never
lets a throwing sink become the crash it reports. With no sink installed the behavior is exactly
what it was — `InteractionLogger.Fault` — so the Admin and every harness stay untouched. The
Engine stays platform-neutral: no MAUI type, no Windows type, no `#if`.

`MauiProgram.CreateMauiApp` installs the desktop's real reporter after `AppPaths.Initialize()` and
before `RegisterGlobalExceptionLogging()`:

```csharp
EngineCrashReporter.Sink = static (checkpoint, exception, data) =>
    CrashReporter.Report(checkpoint, exception, data);
```

The call uses `CrashReporter.Report`'s own defaults, matching each baseline site verbatim (the
baseline pipeline sites never passed `isFatal`; `Program.cs:302` and the unhandled paths still own
the fatal classification). `HandledReportingPolicy.TryMarkExceptionForwarded` keeps the FAULT line's
observer from producing a second Sentry event for the same exception object, so one crash still
means one event. All ten Engine sites
(`PollService.cs:154,166`, `EnrichmentWorker.cs:129,161,237,254`, `WorkerPool.cs:79,88,100,221`) plus
the new `SourceReadiness` site route through the seam without any call-site edit.

Tests: `tests/MostaqlK.Engine.Tests/EngineCrashReporterSinkTests.cs` — sink receives each fault
exactly once; no sink → the FAULT line still reaches the interaction log; throwing sink → the fault
is still logged locally and nothing escapes.

## 2 — Host-authoritative channel identity (C2)

`ChannelIdentity.Suffix` was a `const`, and a `const` is copied into every assembly that reads it.
The desktop read it at `MauiProgram.cs:112`, `AppSidebar.cs:71/76` and
`AboutPageWindowsLayout.xaml.cs:13/17`, so it baked in whichever channel the Engine dll on disk
exported at desktop-compile time while everything derived inside the Engine (data root, AUMID,
mutex names) came from the loaded assembly — one binary split across two channels. Chosen fix
(the smaller of the two the brief allowed; the alternative needs `MostaqlK.Engine.csproj` output
paths, which are outside ownership):

- `src/MostaqlK.Engine/Core/Platform/ChannelIdentity.cs` — `Suffix` is now a runtime read
  (`_hostSuffix ?? BuildSuffix`) and **every derived name became a computed property**: `AppName`,
  `Aumid`, `SingletonMutexName`, `WakeEventName`, `AppInstanceKey`, `WatchdogMutexName`,
  `StartupRunValueName`, `TrayIconTempDirectoryName`. `IsCanary` is derived from `Suffix` so a host
  override can never leave the probe pointing at a different channel than the names it guards.
- `ChannelIdentity.{Stable,Canary}.cs` — the variant seam is `static readonly string BuildSuffix`
  (`""` / `".Canary"`), no longer a const; `IsCanary`'s separate seam is gone.
- `ChannelIdentity.SetHostChannel(string?)` — the host seam; returns the override it replaced so a
  host or test can restore it, `null` hands the decision back to the compiled variant.
- `MauiProgram.cs` pins the channel from **the executable's own build stamp** before
  `AppPaths.Initialize()`: MAUI writes the desktop's `ApplicationTitle` (`MostaqlK` /
  `MostaqlK.Canary`, i.e. `MostaqlK$(ChannelSuffix)` from `MostaqlK.csproj:42,45`) into the desktop
  assembly's `Microsoft.Maui.ApplicationModel.AppInfo.Name` metadata, which cannot disagree with the
  binary being run. Absent metadata → `null` → the Engine's compiled variant decides (today's
  behavior). Verified: the canary Release build's generated
  `obj/Release/.../MostaqlK.AssemblyInfo.cs` carries `AppInfo.Name", "MostaqlK.Canary"`.

Because the override lives in the Engine's own static, it is process-wide: the Engine's internal
readers (`WatchdogPolicy.cs:38`, `LayerContext.cs:13`) resolve to the host's channel too.

Tests: `tests/MostaqlK.Engine.Tests/ChannelIdentityHostTests.cs` — a Theory asserting none of the
identity members is a literal field (fails the moment anyone re-declares one `const`), a fact
asserting that a host-installed channel drives all eight names plus the `IsCanary` probe regardless
of which variant the Engine was built from, and a fact for the fallback/restore contract.

## 3 — `FilePreferences` reload/repair seam (C4)

`Core/Platform/FilePreferences.cs`:

- `EnsureLoaded` no longer early-returns on `_loaded` alone. A failed read is retried on the next
  access once `LoadRetryDelay` (1 minute) has elapsed, so a transient sharing violation — AV scan,
  backup, indexer, the `File.Copy` in the first-launch version migration — cannot disable settings
  persistence for the process lifetime. The throttle exists so a genuinely corrupt store costs one
  parse and one `FaultSink` report per window, not one per settings read.
- `TryReload()` is the explicit repair seam: it forces the re-read now and returns whether the store
  is writable again.
- `Load()` is split out of `EnsureLoaded`, resets the container map before parsing (so a retry can
  not merge a partial parse with the old view), clears the latch on success, and clears `LastError`
  when the file reads again.
- Atomic-write guarantees unchanged: copy-on-write candidate, unique same-directory temp file,
  `File.Move(overwrite: true)`, temp cleanup, candidate visible only after a durable write, and —
  still — a write refuses to run while the file is unreadable, so a repair can never overwrite
  settings the user could still recover.

Test: `tests/MostaqlK.Engine.Tests/FilePreferencesRecoveryTests.cs` — unreadable store → reads fall
back, writes throw, the file stays byte-identical, exactly one parse per window; after the file is
readable again `TryReload()` restores durable writes; and an expired retry window heals the next
access with no host call at all (the assertion that fails against the old latch).

**The deferred-write sweep could not be done here**: `AppSidebar.cs`, `SourceMorph.cs`,
`CloseBehaviorService.cs`, `OnboardingStateService.cs` and `PipelineDashboardPanel.xaml.cs` are not
in this agent's ownership list. Exact changes listed under Follow-up.

## 4 — Off-thread log purge in the poll loop (R1)

`src/MostaqlK.Engine/Services/Pipeline/PollService.cs:141-158` — the 12-hour maintenance step is
handed to the thread pool again (`_ = Task.Run(...)`, fault reported as `PollService.Maintenance`),
restoring the baseline `PollService.cs:138-143` cadence. The pool token is passed so a shutdown does
not leave a directory walk racing teardown; `WorkerPool.cs:71-90` already used that shape. Retention
semantics are untouched — the host still supplies `() => AppPaths.PurgeOldLogs(7)`
(`MauiProgram.cs:294`), which keeps the 7-day rule and `LogDirectoryPurger.PruneSiblingVersions`
exactly as AGENTS.md documents.

Test: `tests/MostaqlK.Engine.Tests/PollServiceMaintenanceSchedulingTests.cs` — maintenance blocks on
a gate and the loop must still take the next "check now" cycle. Confirmed to fail against the inline
call (see verification), so it is a real behavioral guard rather than a compile guard.

## 5 — Readiness fault surfaces once without poisoning later waits (R5)

`src/MostaqlK.Engine/Services/Pipeline/SourceReadiness.cs` keeps the initialization factory, not only
its task. A failed `WaitAsync` reports through `EngineCrashReporter.Report("SourceReadiness.Initialize", ex)`
once per faulted attempt (keyed by task instance, so N concurrent fetches on one fault produce one
report) and then drops the cached task, so the next wait starts a fresh attempt instead of replaying
the same exception forever. It stays fail-closed for the fetch that hit the fault, and caller
cancellation is not mistaken for an initialization fault.

Tests: `tests/MostaqlK.Engine.Tests/SourceReadinessRecoveryTests.cs` — fault → rethrow once, retry on
the next wait, no second report; three concurrent waiters share one report; the uninitialized gate
still throws `InvalidOperationException`. Confirmed to fail against the pre-fix class.

## 6 — Stale build inputs (R2/R3)

- `MostaqlK.csproj:153` — the `Compile Remove` list is reduced to the five entries that still name
  real paths (`Core\**`, `Infrastructure\Database\**`, `Services\Pipeline\**`, `src\**`, `tests\**`).
  Nineteen dead entries were dropped (`Models\**`, `Sources\**`, `Infrastructure\Http\**`,
  `Infrastructure\Security\ISecretProtector.cs`, `Services\CookieStore*.cs`,
  `Services\INotification{Sender,Dispatcher}.cs`, `Services\NotificationGrouper.cs`,
  `Services\SourceFeedStore.cs`, `Services\Worker{State,Telemetry}.cs`,
  `Services\Diagnostics\{InteractionLogger,FeedTrace,TraceInteractionAttribute,EngineCrashReporter}.cs`,
  `Features\Settings\{SettingsCatalog*.cs,SettingsScopeHarvest.cs,SettingsValidator.cs}`,
  `Features\Projects\ViewModels\DetailSchemaRenderer.cs`), each verified absent from disk; the
  load-bearing re-includes at `:154-162` are unchanged. Version fields untouched.
- `tools/StressTest/StressTest.csproj` — all 51 `<Compile Include="../../…">` globs repointed to
  `../../src/MostaqlK.Engine/…` (path edits only, no shape change). Every one of the 51 targets was
  verified to exist under the Engine before and after the change.

---

## Verification (real output)

Environment note: only the `maui-windows` workload is installed (`dotnet workload list`), so the
literal brief command cannot run as written — the outer build dispatches a `net10.0-android` inner
build and fails with `NETSDK1147`. The repo's own `tools/quality-gate.ps1:197-205` solves this by
pinning the TFM list (`-p:TargetFrameworks=$target`) and restoring the desktop `--no-dependencies`
plus the Engine separately. Same commands, same flags, with those two environment workarounds.

1. `dotnet build tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj -c Debug --nologo -v q`
   (baseline, before any edit) → **`Build succeeded. 0 Warning(s) 0 Error(s)`**, 20.23 s
   → after all edits → **`Build succeeded. 0 Warning(s) 0 Error(s)`**, 20.66 s
2. `dotnet test tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj -c Debug --nologo -v q --no-build`
   → first run: **`Failed: 1, Passed: 92, Skipped: 0, Total: 93`** (my own test had a truncated JSON
   literal, fixed) → final run: **`Passed! - Failed: 0, Passed: 93, Skipped: 0, Total: 93, Duration: 20 s`**
3. Negative checks (temporarily reverted, then restored):
   - inline `_maintenance?.Invoke()` → `PollServiceMaintenanceSchedulingTests.Maintenance_does_not_hold_the_poll_loop [FAIL]`
     (`Failed: 1, Passed: 0`)
   - cached-task `SourceReadiness.WaitAsync` → `SourceReadinessRecoveryTests`
     `Initialization_fault_is_surfaced_once_and_the_next_wait_retries [FAIL]` and
     `Concurrent_waiters_share_one_report_for_one_faulted_attempt [FAIL]` (`Failed: 2, Passed: 1`)
4. `dotnet restore src/MostaqlK.Engine/MostaqlK.Engine.csproj` → `Restored … (in 699 ms)`
   (needed after one accidental build leaked `-p:TargetFrameworks` into the Engine assets)
5. `dotnet restore MostaqlK.csproj --no-dependencies -p:TargetFrameworks=net10.0-windows10.0.19041.0`
   → `Restored D:\.Private\MostaqlK-Canary-Blazor\MostaqlK.csproj (in 3.12 sec)`
6. `dotnet build MostaqlK.csproj -f net10.0-windows10.0.19041.0 -c Release --nologo -v q -p:Channel=canary -p:TargetFrameworks=net10.0-windows10.0.19041.0 --no-restore`
   → **`Build succeeded. 0 Warning(s) 0 Error(s)`**, 5:26 min (first attempt after the two builds
   above hit a self-inflicted `WMC9999` file lock from overlapping runs; retried serially, clean)
7. Same command with `-p:Channel=stable` → **`Build succeeded. 0 Warning(s) 0 Error(s)`**, 1:27 min —
   proves the stable `ChannelIdentity` arm still compiles, and the Engine dll was rebuilt on the
   switch (`13:40 → 13:49`, and back to a canary dll containing the `.Canary` literal at `13:53`).
8. `grep -o 'AppInfo.Name", "[^"]*"' obj/Release/net10.0-windows10.0.19041.0/win-x64/MostaqlK.AssemblyInfo.cs`
   → `AppInfo.Name", "MostaqlK.Canary"` — the host stamp the desktop pins its identity from.
9. Final tree, after the last (comment-only) edit: `dotnet test …` → **`Passed! - Failed: 0, Passed:
   93, Skipped: 0, Total: 93, Duration: 10 s`**; the canary Release desktop build above →
   **`Build succeeded. 0 Warning(s) 0 Error(s)`**, 32.10 s.

## Files touched

Engine (`src/MostaqlK.Engine/`): `Services/Diagnostics/EngineCrashReporter.cs`,
`Core/Platform/ChannelIdentity.cs`, `Core/Platform/ChannelIdentity.Stable.cs`,
`Core/Platform/ChannelIdentity.Canary.cs`, `Services/Pipeline/PollService.cs`,
`Services/Pipeline/SourceReadiness.cs`.
Desktop: `MauiProgram.cs`, `Core/Platform/FilePreferences.cs`, `MostaqlK.csproj`.
Tools: `tools/StressTest/StressTest.csproj`.
Docs: `docs/UNITS.md` (rows `FilePreferences`, `CrashReporter` + new `EngineCrashReporter`,
`SourceReadiness`, `ChannelIdentity`) — AGENTS.md requires the unit table to stay true.
New tests: `EngineCrashReporterSinkTests.cs`, `ChannelIdentityHostTests.cs`,
`FilePreferencesRecoveryTests.cs`, `PollServiceMaintenanceSchedulingTests.cs`,
`SourceReadinessRecoveryTests.cs`.
Not touched: `App.xaml.cs` (no host-wiring change was needed — the crash sink, readiness and identity
all install in `MauiProgram` before any `App` code runs), `EnrichmentWorker.cs`, `WorkerPool*.cs`,
`SourceReadiness` call sites, anything under `src/MostaqlK.Admin`, `tests/MostaqlK.Admin.Tests`,
`tests/MostaqlK.E2E`, `wwwroot`, `tools/quality-gate.ps1`, `tools/admin-e2e.ps1`. No commit, no push.

## Decisions

- Sink replaces nothing: the local FAULT line stays, so the seam is strictly additive over the
  degraded behavior and headless hosts are unchanged.
- `CrashReporter.Report` is wired with its own defaults rather than `isFatal: true` — parity with the
  baseline sites, and it keeps Release Health's crash-free-session math honest.
- Identity: runtime reads + host pin, not a per-channel Engine output path (that file is not owned
  here). `IsCanary` is derived from the suffix so the two halves cannot disagree.
- `FilePreferences` retries on a throttle instead of unconditionally: an unthrottled retry would
  re-parse and re-report a corrupt store on every settings read.
- `SourceReadiness` stays fail-closed per attempt (ADR-0013 item 3) — the fix removes the permanent
  poisoning, not the gate.

---

## Follow-up: files outside this agent's ownership

1. **`Infrastructure/Notifications/ToastActivator.Windows.cs:28`** — `public const string ClsidString
   = ChannelIdentity.ToastActivatorClsid;` is the last compile-time-inlined identity value; paired
   with the Engine side, make it `public static readonly string ClsidString = …` and change
   `ChannelIdentity.{Stable,Canary}.cs`'s `ToastActivatorClsid` from `const` to `static readonly`.
   Left `const` here deliberately so this change compiles without touching the file; the CLSIDs
   themselves must not change (stable's keeps installed users' toast clicks working).
2. **`Platforms/Windows/Program.cs:25-27`** — `static readonly` fields capture
   `ChannelIdentity.{SingletonMutexName,WakeEventName,AppInstanceKey}` at type init, i.e. before
   `MauiProgram.CreateMauiApp` pins the host channel. Either call
   `ChannelIdentity.SetHostChannel(...)` (the same helper) as the first statement of `Main`, or read
   the properties at the use sites (`:97`, `:550`). Same pattern at
   `Platforms/Windows/AppWatchdog.cs:30-31` and `Infrastructure/Notifications/ToastAumidRegistrar.Windows.cs:23`
   (harmless there — those types initialize well after startup).
3. **Deferred-write sweep (C4, remaining synchronous UI-frame writers)** — route each through
   `MostaqlK.Core.Platform.DeferredPreferences` so no `[ErrorOutcome(Rethrown)]` click frame can
   reach a synchronous preferences write:
   - `UI/PlatformComponents/AppSidebar/AppSidebar.cs:254` (`settingsRepository.SetGlobal(SettingsKeys.IsDarkMode, …)`
     inside the handler annotated `Rethrown` at `:235/:237`) →
     `DeferredPreferences.SetGlobal(settingsRepository, SettingsKeys.IsDarkMode, e.Value)` and drop
     the click-frame rethrow, as `SettingsViewModel.SaveAsync` already did. (Open question 4 from the
     audit still applies: if `SourceRail.xaml.cs:436` retired this row, delete the duplicate instead.)
   - `Services/SourceMorph.cs:42` → `DeferSet(settings, SettingsKeys.ActiveSource, source.Value)`
     using the helper in the same file at `:47` (the sibling morph write at `:76` already defers).
   - `Services/CloseBehaviorService.cs:62-63` and `:67` → `DeferredPreferences.SetGlobal(...)`;
     `RememberAction` runs from the close dialog, so pair it with the existing
     `SourceMorph.FlushDeferredPersistence`/`DeferredPreferences.FlushAsync` on the exit path instead
     of relying on the "written synchronously" comment at `:56-58`.
   - `Services/Onboarding/OnboardingStateService.cs:63-64` → `DeferredPreferences.Enqueue(CompletionPreferenceKey,
     () => Preferences.Set(...))` + `DeferredPreferences.SetGlobal(_settings, SettingsKeys.IsPollingActive, true)`.
   - `UI/PlatformComponents/PipelineDashboard/PipelineDashboardPanel.xaml.cs:198` (`PersistWidth`, on
     the drag frame) and `:380` (panel toggle, inside a `catch { …; throw; }`) →
     `DeferredPreferences.Enqueue(KeyWidth/KeyIsExpanded, () => Preferences.Set(...))`.
   - Also unguarded per the audit's E11 list: `App.xaml.cs:41`, `:314`, `Services/ParityLaunchFlags.cs:91`
     (startup writes, before any handler can show a validation message) and the one-shot
     `src/MostaqlK.Engine/Features/Settings/SettingsScopeHarvest.cs:76,82`.
4. **`Core/Platform/FilePreferences` repair caller** — a UI/host surface should call the new
   `TryReload()` when the settings page reports a blocked store (the throttled retry already heals it
   within a minute, so this is polish, not a gap).
5. **`CHANGELOG.md`** — the desktop's crash evidence is shipped behavior and needs a line, plus the
   identity and retention changes: e.g. `Engine crash reports route to the desktop CrashReporter again
   (crash.log + Sentry) through a host-installed sink; OS/channel identity is now read at runtime and
   pinned by the host instead of inlined from the Engine build; a transient preferences read failure
   heals instead of blocking every write for the process lifetime; the poll loop's log retention ran
   inline on the poll thread and is back on the thread pool; one cookie-initialization fault no longer
   fails every later fetch.` Also note the AGENTS.md version rule: this is a rebuild, so the tag and
   `ApplicationVersion` should advance (`dev100`/`105` → `dev101`/`106`) — deliberately not done here
   because the brief forbade touching version fields.
6. **`src/MostaqlK.Admin/Program.cs`** — no change required: with no sink installed the Admin keeps
   the `InteractionLogger.Fault` path. If Admin crashes should reach its own log, assign
   `EngineCrashReporter.Sink` there the same way.
7. Audit findings not in this brief and untouched: **C3** (nine build-critical files still untracked
   — including all five new test files and every Engine file edited here, so parity cannot be proven
   from a commit until they are staged), **R4** (ADRs + `MostaqlK.Web.slnx` untracked), **N1-N5**.
