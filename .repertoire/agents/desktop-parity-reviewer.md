# desktop-parity-reviewer

## Snapshot audited

- Worktree: `D:\.Private\MostaqlK-Canary-Blazor` (branch `feat/blazor-mostaql-scraper`)
- Baseline: `e5f71ae9877de4aa73b662d4c7f6ba4286b79ec1` ("docs: the feed postmortem's open crash…")
- State: **uncommitted working tree** — 166 staged files, all rename-only (`0 insertions, 0 deletions`), plus a large set of *untracked* new files, plus unstaged edits to 22 files
- Mode: READ-ONLY. No build, no test, no app launch (MAUI android workload absent on this machine; the main agent owns execution).
- Verdict headline: **the extraction itself is faithful — but the shipped desktop is NOT behaviour-identical to `e5f71ae9`.** 4 Critical + 5 Required findings below.

Docs read: `AGENTS.md`, `.repertoire/.steering/{base,v1}/{product,tech}/README.md` + `base/structure.md`, `v1/structure.md`, `v1/tech/cross-platform-ui-conventions.md`, `docs/UNITS.md`, `docs/adr/ADR-0001`, `ADR-0002`, `ADR-0013`, `ADR-0016` (the latter three exist on disk only — see R4), `CHANGELOG.md`, `MostaqlK.csproj`, `src/MostaqlK.Engine/MostaqlK.Engine.csproj`.

---

## Raw evidence

### E1 — Desktop-only surface actually changed (`git diff --stat e5f71ae9 -- <desktop paths>`)

151 files, `171 insertions(+), 15698 deletions(-)`. All but eight files are pure deletions of code that physically moved into `src/MostaqlK.Engine/`. The substantive desktop edits are exactly:

| File | Δ | Classification |
|---|---|---|
| `App.xaml.cs` | 6 | namespace/path + deferred-queue merge (dev88 CHANGELOG) |
| `MauiProgram.cs` | 66 | mixed — see E2 |
| `MostaqlK.csproj` | 34 | structural + version bump |
| `Core/Platform/FilePreferences.cs` | 100 | intended hardening (dev88) — incomplete sweep, **C4** |
| `Services/SourceMorph.cs` | 104 | deferred-queue merge (dev88) |
| `Features/Settings/ViewModels/SettingsViewModel.cs` | 6 | intended (dev88 "synchronous write failures surface") |
| `Infrastructure/Security/SecretProtector*.{cs,Android,MaciOS,_Mobile}` | 11 | intended (dev88 "mobile … no longer claims hardware-backed") |
| `Platforms/Windows/AppWatchdog.cs` | 1 | intended (`[SupportedOSPlatform("windows")]`, dev88) |

### E2 — Composition root (`MauiProgram.cs`) vs `git show e5f71ae9:MauiProgram.cs`

DI-set comparison (`Add{Singleton,Transient,Scoped}` token diff) — nothing silently disappeared, nothing Admin-only leaked (`grep -n Admin MauiProgram.cs` → 0 hits):

```
> AddSingleton                      x3   (SqliteConnectionFactory / AssetDownloadService / SourcePipelineFactory -> host lambdas)
> AddSingleton<ISecretProtector, DesktopSecretProtector>   (required by the new Engine SecretRepository ctor)
> AddSingleton<SourceReadiness>                            (new fail-closed gate)
< AddSingleton<AssetDownloadService>
< AddSingleton<SourcePipelineFactory>
< AddSingleton<SqliteConnectionFactory>
```

Lambda argument order matches the Engine ctor exactly (`SourcePipelineFactory.cs:27-34`: 6 baseline params + `Action<Action>? marshal` + `Action? maintenance`), and the marshal body is the baseline's own `SourcePipelineStatus.cs:51-58` dispatcher logic verbatim (`is null || IsDispatchRequired is false` → inline). Baseline `SqliteConnectionFactory()` was `: this(AppPaths.DatabasePath)` → `new SqliteConnectionFactory(AppPaths.DatabasePath)` is identical. `DesktopSecretProtector` is a pure passthrough to the same static `SecretProtector` (DPAPI/CurrentUser) → existing `app_secrets` blobs stay readable.

### E3 — Platform identity init (item 3)

`MauiProgram.cs:52-62` now runs **before** `AppPaths.Initialize()`:

```csharp
#if WINDOWS
        CurrentPlatform.Initialize(AppPlatform.Windows);
#elif ANDROID
… #else
        CurrentPlatform.Initialize(AppPlatform.Headless);
#endif
```

Engine default is headless (`src/MostaqlK.Engine/Core/Platform/CurrentPlatform.cs:31-37` → `_current ?? AppPlatform.Headless`), the Engine assumes Windows nowhere (`CurrentPlatform.` referenced by exactly one Engine file, `PlatformCapability.cs`, and only inside a doc comment otherwise), and the only writers of `_current` are `MauiProgram.cs:53/55/57/59/61`, `src/MostaqlK.Admin/Program.cs:43` (Headless) and `internal static SwapForTests` (Engine-internal, used only by `tests/MostaqlK.Engine.Tests/PlatformIdentityTests.cs`). Baseline was a compile-time `#if` ladder whose `#else` arm was **`AppPlatform.Windows`** — that is the regression dev88 fixed. No path resets it after init (`Initialize` throws on a conflicting second call).

### E4 — Data locations (item 5) — unchanged

- `git diff e5f71ae9 -- Core/Platform/AppPaths.cs` → **empty**. Byte-identical.
- `AppPaths.VersionTag` (`AppPaths.cs:110`) reads `AssemblyInformationalVersion` from **`typeof(AppPaths).Assembly`**, and `AppPaths.cs` is re-included into the desktop (`MostaqlK.csproj:152`), so the tag is still the desktop's `1.0.4.dev100`.
- `MigratePreviousVersionData` (`AppPaths.cs:289-315`) short-circuits when the shared root already holds `Data/mostaqlk.db` (`:298`), and otherwise picks the donor by `.OrderByDescending(d => Directory.GetLastWriteTimeUtc(d))` (`:303`) — **not** lexicographic, so the `dev85 → dev100` numeric regression in folder-name ordering cannot orphan an existing user's DB.
- The Engine contains **no** `AppPaths` type and no hardcoded app-data path (`grep -rn "class AppPaths"` → `./Core/Platform/AppPaths.cs` only; `grep -rn "LocalApplicationData|GetFolderPath" src/MostaqlK.Engine` → doc comments only). Paths reach the Engine through host seams, all wired to the same `AppPaths` members the baseline read directly: `AppPaths.DatabasePath` (E2), `AppPaths.AttachmentsDirectory` (`MauiProgram.cs:226`), `AppPaths.LogFilePath` (`:71`), `AppPaths.PurgeOldLogs(7)` (`:267`), `AppPaths.CacheDirectory` (`Infrastructure/Notifications/ToastBrandingResolver.cs:40`).
- `Infrastructure/Http/CookieJar.cs` path logic: 0 changed lines. `Services/CookieStore.cs`: 0 filesystem paths before or after (secrets live in `app_secrets`).

### E5 — Schema step 7 (item 6)

```
Engine SqliteConnectionFactory.cs:17   private const int CurrentSchemaVersion = 7;   (baseline: 5)
:152  if (currentVersion == 5) RunStep(Migration0006Sql); currentVersion = 6;
:158  if (currentVersion == 6) RunStep(Migration0007Sql);
:163  SetUserVersion(connection, CurrentSchemaVersion);
```

A dev85-era desktop DB sits at `user_version = 5` → runs 0006 then 0007 → lands at 7. The `currentVersion == 0` bootstrap (`InitialSchemaSql`) already carries the composite key (`:377-392` `PRIMARY KEY (source_id, owner_id)`), so fresh and upgraded installs converge — the risk I looked for and did not find. `0007_owners_composite_key.sql`'s `DROP TABLE owners` / `ALTER TABLE … RENAME TO owners` is safe because FK enforcement was never enabled, before or after (`PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 5000;` at `:89` is the only pragma; baseline `:93` identical). `OwnerRepository` diff is exactly ADR-0016:

```
-  ON CONFLICT(owner_id) DO UPDATE SET            +  ON CONFLICT(source_id, owner_id) DO UPDATE SET
-  WHERE owner_id = @owner_id;                    +  WHERE source_id = @source AND owner_id = @owner_id;
```

`admin_schema_migrations` appears **only** under `src/MostaqlK.Admin/` (`AdminDatabaseMigrator.cs:25,32,90`, `AdminDatabaseHealthCheck.cs:18`) — 0 hits in `src/MostaqlK.Engine`, `Core`, `Services`, `Infrastructure`. No leak into the desktop store.

### E6 — Per-platform conventions survived (item 4)

`MostaqlK.csproj:179-205` filename ladder untouched. Root still holds `UI/**/*.Windows.cs`, `Infrastructure/Notifications/*.Windows.cs`, `Infrastructure/Security/SecretProtector.{Windows,Android,MaciOS}.cs` + `_SecretProtector.Mobile.cs`, `Platforms/{Android,MacOS,Windows,Tizen}/`. Moved code had only three `#if` sites at baseline (`AppPaths` ×8 — stayed at root; `CurrentPlatform` ×2 — replaced by E3; `PlatformCapability` ×1 — a doc comment). The Engine has **0** `#if ANDROID/IOS/WINDOWS` bodies, **0** `Microsoft.Maui` references, **0** P/Invoke, **0** `[SupportedOSPlatform]` — no mobile body logic was lost and nothing Windows-shaped was smuggled into all-TFM compilation.

### E7 — UNITS (item: no duplicated units)

`docs/UNITS.md` diff is location-only (`Core/Platform/CurrentPlatform.cs` → `src/MostaqlK.Engine/…` etc., 139 changed lines, all path edits). No desktop UI unit was copied: `grep -rn "class AppButton|class AppCard|class ShimmerBox|class NavigationControl|class TrayIcon" src/` → 0 hits. `src/MostaqlK.Engine` and `Core/` have **zero** filename collisions (`comm -12` of the two tracked `.cs` basenames → empty), and each helper has exactly one home (`SanitizeFileName`, `LooksLikeHtml`, `IsSameSiteUrl`, `ToInternalId`, `PruneSiblingVersions`, `PurgeOldLogs` each resolve to one declaration outside `bin/obj`). **Item 7 finds no Engine↔Admin↔desktop triplicates.**

### E8 — Moved files that are byte-identical (parity proof for the bulk of the surface)

`diff --strip-trailing-cr baseline engine` changed-line counts:

```
0   Core/Notifications/ToastBranding.cs        0  Services/WorkerState.cs
0   Core/Notifications/ToastAssets.cs          0  Services/WorkerTelemetry.cs
0   Services/NotificationGrouper.cs            0  Infrastructure/Http/CookieJar.cs
0   Services/SourceFeedStore.cs                0  Infrastructure/Http/TokenBucketRateLimiter.cs
133 Infrastructure/Database/ProjectRepository.cs   (ADR-0016 source_id joins)
246 Infrastructure/Http/HttpClientPolicyFactory.cs (dev88 redirect/SSRF hardening)
49  Services/Pipeline/SourcePipelineStatus.cs      (marshal seam + EnsureWorkerCapacity)
7   Infrastructure/Database/RowMaps.cs             (new internal BacklogRow)
```

### E9 — The crash-reporting seam the desktop cannot rewire (C1)

`src/MostaqlK.Engine/Services/Diagnostics/EngineCrashReporter.cs` in full:

```csharp
namespace MostaqlK.Services.Diagnostics;

public static class EngineCrashReporter
{
    public static void Report(string checkpoint, Exception exception, object? data = null)
    {
        InteractionLogger.Fault(checkpoint, exception, data);
    }
}
```

Baseline sites (`git grep -c CrashReporter.Report e5f71ae9 -- Services Core`): `PollService.cs:1`, `WorkerPool/EnrichmentWorker.cs:4`, `WorkerPool/WorkerPool.cs:4`. Engine counterparts: `PollService.cs:150,161`, `EnrichmentWorker.cs:129,161,237,254`, `WorkerPool.cs:79,88,100,221`. Baseline `Services/Diagnostics/CrashReporter.cs:598-700` `Report(...)` wrote a full block (thread diagnostics `:611`, process/environment telemetry `:614`, exception tree `:620`) to **`AppPaths.CrashLogFilePath`** with a Temp fallback, then `SentrySdk.CaptureException(…, handled: !isFatal, terminal: isFatal, scope => scope.SetTag("fatal", …))`. `InteractionLogger.Fault` writes one `FAULT` line and reaches Sentry only through `FaultObserver` (documented at `InteractionLogger.cs:71` as set by `CrashReporter.RegisterGlobalHandlers()`), which forwards via `ReportHandled` → `CaptureException(exception, handled: true, terminal: false)` and **no `fatal` tag**. There is no `Sink`/`Action` seam on `EngineCrashReporter`, so the desktop has no way to restore the old call.

### E10 — Log retention became synchronous in the poll loop (R1)

```
baseline Services/Pipeline/PollService.cs:138-143
    if (DateTime.UtcNow - _lastLogRetentionCheckUtc >= TimeSpan.FromHours(12))
    { _lastLogRetentionCheckUtc = DateTime.UtcNow;
      _ = Task.Run(() => MostaqlK.Core.Platform.AppPaths.PurgeOldLogs(7)); }

engine   src/MostaqlK.Engine/Services/Pipeline/PollService.cs:141-152
    if (DateTime.UtcNow - _lastMaintenanceCheckUtc >= TimeSpan.FromHours(12))
    { _lastMaintenanceCheckUtc = DateTime.UtcNow;
      try { _maintenance?.Invoke(); } catch (Exception ex) { EngineCrashReporter.Report("PollService.Maintenance", ex); } }
```

`AppPaths.PurgeOldLogs` → `LogDirectoryPurger.PruneSiblingVersions(AppDirectory, VersionTag, …)` (`AppPaths.cs:516`) walks every sibling version folder — on the owner's machine that is dozens of `1.0.4.dev*` directories. `WorkerPool`'s call was already inside a `Task.Run` (`:74`/`:84`), so only the PollService leg changed cadence. No CHANGELOG/ADR entry covers it.

### E11 — `FilePreferences` durability sweep (C4)

```
Core/Platform/FilePreferences.cs:280-292  catch (Exception ex) { _containers.Clear(); _loadFailed = true; _lastError = ex; FaultSink?.Invoke(…); } finally { _loaded = true; }
Core/Platform/FilePreferences.cs:250      if (_loaded) return;          <- EnsureLoaded never retries
Core/Platform/FilePreferences.cs:300-303  if (_loadFailed) throw new IOException("The preferences file is corrupt or unreadable; refusing to overwrite it.", _lastError);
Core/Platform/FilePreferences.cs:325-327  catch (Exception ex) { _lastError = ex; FaultSink?.Invoke(...); throw; }   <- baseline: "catch { }  // Do not crash if disk write temporarily fails"
```

`FilePreferences.Install()` (`:66-98`) also repoints MAUI's static `Preferences`, so every `Microsoft.Maui.Storage.Preferences.Set` site inherits the throw. Sync write sites that were inert at baseline and are still unguarded or explicitly rethrown:

- `UI/PlatformComponents/AppSidebar/AppSidebar.cs:235` `[ErrorOutcome(Rethrown, "Sidebar_DarkModeToggle")]` → `:254 settingsRepository.SetGlobal(…)` → `catch { …; throw; }` on the click frame
- `Services/SourceMorph.cs:42` `settings?.SetGlobal(SettingsKeys.ActiveSource, …)` (source switch — the *other* morph write at `:76` was converted to `DeferredPreferences.SetGlobal`, this one was not)
- `Services/CloseBehaviorService.cs:62,63,67`
- `Services/Onboarding/OnboardingStateService.cs:63,64`
- `UI/PlatformComponents/PipelineDashboard/PipelineDashboardPanel.xaml.cs:198` (`PersistWidth`, drag path) and `:380`
- `App.xaml.cs:41`, `:314`, `Services/ParityLaunchFlags.cs:91` (startup; `App`'s ctor has no surrounding try)
- `src/MostaqlK.Engine/Features/Settings/SettingsScopeHarvest.cs:76,82` via `App.xaml.cs:107` (one-shot on a legacy store)

Only `SettingsViewModel.SaveAsync` was converted (`:1310` `Rethrown` → `Handled` + Arabic `ValidationMessage`).

### E12 — Package pins survived the move

`MostaqlK.csproj` removed `Dapper`, `HtmlAgilityPack`, `Microsoft.Data.Sqlite`, and the `SQLitePCLRaw.bundle_e_sqlite3 3.0.5` pin (with its NU1903/GHSA-2m69-gcr7-jv3q comment). All five reappear in `src/MostaqlK.Engine/MostaqlK.Engine.csproj:16-20` and flow transitively through the `ProjectReference` — the CVE pin is **not** lost. `CommunityToolkit.Mvvm 8.4.2` is version-identical on both sides. `Sentry.Maui`, `System.Security.Cryptography.ProtectedData`, and the Debug logging packages stay desktop-side.

---

## Findings

### Critical

**C1 — Every pipeline crash the desktop used to file in `crash.log` and tag as a Sentry crash is now a single interaction-log line (undocumented).**
10 Engine sites (E9) replaced `CrashReporter.Report` with `EngineCrashReporter.Report`, which only calls `InteractionLogger.Fault`. Lost per site: the `AppPaths.CrashLogFilePath` block with thread + environment telemetry and the exception tree, and the `terminal`/`fatal` Sentry classification. A `PollService.RunLoopAsync.Fatal` or `WorkerPool.WorkerTask` death now looks like a handled, non-fatal event and leaves no crash-log trace — the exact evidence the long-idle/dev69→dev85 postmortems are built from (ADR-0013). Not mentioned in the CHANGELOG ("Preserved Windows desktop capability resolution after Engine extraction" covers `CurrentPlatform` only). The class has no sink, so the desktop cannot restore parity without an Engine change.

**C2 — The whole OS/channel identity now lives in a separate assembly with no per-channel output path.**
`ChannelIdentity.{Stable,Canary}.cs` moved verbatim into the Engine, whose csproj switches the file on `Channel` (`MostaqlK.Engine.csproj:23-28`). Consequence: `AppPaths.AppName`, the singleton/wake/watchdog kernel object names, the AUMID, the startup Run value and the toast CLSID are now decided by whichever `bin/Debug|Release/net10.0/MostaqlK.Engine.dll` happens to sit on disk — `ChannelIdentity.Suffix` is a `const` **inlined into the desktop at compile time** from that dll, and `AppName`/`Aumid`/`ToastActivatorClsid` are read from it at runtime. `tools/quality-gate.ps1:201,204` builds the desktop `-p:Channel=canary` and then `-p:Channel=stable` against the *same* Engine output directory. If the Engine's up-to-date check ever skips a rebuild on that switch, the two channels collide on one data root and one singleton mutex — the failure ADR-0013's coexistence rule exists to prevent. `-p:Channel` itself does propagate correctly (`GlobalPropertiesToRemove` removes only the TFM properties), so this is a stale-artifact hazard, not a default misconfiguration.

**C3 — Nine build-critical files are untracked: the committed tree does not build the desktop at all.**
The staged set is 166 rename-only files. Untracked and required: `src/MostaqlK.Engine/MostaqlK.Engine.csproj` (the `ProjectReference` target at `MostaqlK.csproj:142`), `src/MostaqlK.Engine/Services/Pipeline/SourceReadiness.cs`, `src/MostaqlK.Engine/Services/Diagnostics/EngineCrashReporter.cs`, `src/MostaqlK.Engine/Infrastructure/Security/ISecretProtector.cs`, `src/MostaqlK.Engine/Infrastructure/Http/{HttpContentReader,PublicNetworkPolicy,SourceHttpClientOptions}.cs`, `src/MostaqlK.Engine/Infrastructure/Database/Migrations/{0006_add_backlog_outcome,0007_owners_composite_key}.sql`, `Infrastructure/Security/DesktopSecretProtector.cs` (`MauiProgram.cs:228`), `Infrastructure/Database/DesignDataSeeder.cs` (`App.xaml.cs:244-314`, re-included at `MostaqlK.csproj:156`, and *not* gitignored — `git check-ignore` exit 1). Parity is unprovable from a commit of this state because there is no desktop binary.

**C4 — `FilePreferences` went from "swallow every failure" to "throw on every write, forever", and only one of the desktop's synchronous write sites was converted.**
E11: `_loadFailed` is latched by a single failed read, `EnsureLoaded` early-returns once `_loaded` and no reload/repair API exists, so one transient sharing violation (AV scan, backup, indexer, the `File.Copy` in the first-launch version migration) disables all settings persistence for the process lifetime, and every subsequent write throws. Those throws land on UI click frames that are annotated `[ErrorOutcome(Rethrown)]` and rethrow (`AppSidebar.cs:235/254`) — the WinUI dispatcher fail-fast class documented in the long-idle postmortem — plus the source-morph, close-behaviour, onboarding and dashboard-drag paths. Intended direction (dev88 "corrupt preference files are preserved instead of overwritten with defaults"), incomplete execution: no recovery seam, no sweep of the other call sites.

### Required

**R1 — Poll-loop log retention became synchronous** (E10). Undocumented cadence change on the desktop's background thread.

**R2 — `tools/StressTest/StressTest.csproj:11-63` is dead**: ~50 `<Compile Include="../../{Core,Sources,Models,Features}/…">` entries point at files that now live under `src/MostaqlK.Engine/`. Every other tool (`CrashPathTests:14`, `DbMigrationTests:15`, `ParserTests:14`, `ToastLab:14`) was migrated to an Engine `ProjectReference`; StressTest was missed.

**R3 — `MostaqlK.csproj:150` mixes load-bearing exclusions with stale ones.** `Infrastructure\Security\ISecretProtector.cs`, `Services\Diagnostics\EngineCrashReporter.cs`, `Services\CookieStore*.cs`, `Services\INotification{Sender,Dispatcher}.cs`, `Services\NotificationGrouper.cs`, `Services\SourceFeedStore.cs`, `Services\Worker{State,Telemetry}.cs`, `Models\**`, `Sources\**`, `Features\Settings\SettingsCatalog*.cs`, `SettingsScopeHarvest.cs`, `SettingsValidator.cs`, `Features\Projects\ViewModels\DetailSchemaRenderer.cs` no longer exist at root (verified by `find`), so those entries are no-ops in exactly the item whose correctness the extraction depends on.

**R4 — The documents this parity claim cites are not in the repository.** Only `ADR-0001` is tracked; `ADR-0002` (shared engine, separate runtimes), `ADR-0013` (canary hardening) and `ADR-0016` (cross-source row identity) — plus `ADR-0003…0017` — are untracked, while `docs/toc.yml` (+36 lines) was edited to index them → broken DocFX links on a clean clone. `MostaqlK.Web.slnx` is untracked and omits `MostaqlK.csproj` entirely, so the desktop is not in the solution `dotnet format`/build tooling evaluates by default.

**R5 — Fail-closed readiness turns one cookie/schema init fault into permanent pipeline death.** `SourceReadiness.WaitAsync` (`src/MostaqlK.Engine/Services/Pipeline/SourceReadiness.cs:31`) awaits the raw `Task.Run(initialize)` and rethrows; `MauiProgram.cs:373-375` feeds it `ICookieStoreProvider.InitializeAllAsync()`. Baseline was fire-and-forget (`_ = …InitializeAllAsync()`), so polling continued regardless. The direction is documented ("fail-closed source readiness", dev88) but the desktop has no user-visible surface for it, and there is no timeout or retry.

### Nit

**N1** — `dev85 → dev100` (+ `ApplicationVersion` 90 → 105) mints 14 tags with no CHANGELOG entry; `AGENTS.md` ties one tag increment to one rebuild. `FileVersion`/`AssemblyVersion` correctly held at `1.0.4.43`.

**N2** — `SourcePipelineStatus.EnsureWorkerCapacity` (E8, `+94-119`) grows the arrays to 16, but every desktop unit still iterates `RadarPipelineState.WorkerCount` / `_workerDots.Length` (3) (`UI/PlatformComponents/PipelineRadar/PipelineRadar.xaml.cs:524`, `PipelineDashboard/PipelineDashboardPanel.xaml.cs:471`), so dev88's "worker telemetry supports configured counts" is invisible on the desktop. The getters (`:96,:98`) also read the rebindable fields without `_workerSync`. No index-out-of-range or stale-reference consequence exists today (baseline's `if (index >= 3) return` guard had the same effect, and no reader caches the array).

**N3** — `Infrastructure/Database/DesignDataSeeder.cs:197-199`: unknown `--seed-design-data=` mode now throws instead of falling back to `Mvp`. Dev harness only.

**N4** — `MostaqlK.csproj:150-159` re-includes 5 root files and `Core\Navigation\**`; the split is coherent (each keeps a MAUI coupling: `IPlatformApplication`/`Preferences`/`Application`), but it means `Core\**` in the Remove list is doing real work while the rest of that line is not (see R3).

**N5** — Stale cross-assembly doc crefs: `src/MostaqlK.Engine/Services/Pipeline/PollService.cs:338` → `MostaqlK.UI.TrayIcon.TrayIconState`, `DiscoveryQueue.cs:36` → `TrayIconService`, `Core/Platform/LogDirectoryPurger.cs:6` → `AppPaths.PurgeOldLogs`. Inert (the Engine does not set `GenerateDocumentationFile`, so CS1574 is never raised) but the contracts they name are now unverifiable from the Engine.

### Explicitly disproven as risks (negative findings)

Desktop data locations unchanged (E4) · migration ordering not lexicographic (E4) · DI list complete with no Admin leak (E2) · schema v5 → v7 path correct and bootstrap consistent (E5) · `admin_schema_migrations` confined to the Admin (E5) · no MAUI coupling in the Engine and no `#if` body lost (E6) · no duplicated UI units or triplicated helpers (E7) · CVE package pin preserved transitively (E12) · toast/notification/feed/rate-limiter code byte-identical (E8).

---

## Open questions / blockers

1. **Blocker — cannot prove anything about the shipped binary**: no desktop build was run (owned by the main agent; MAUI android workload absent). C1/C4 in particular need a runtime confirmation, not a compile check.
2. Does `Channel=canary` reach the Engine in *every* path that ships? `scripts/build.ps1:19` and `scripts/release-windows.ps1:69` pass `-p:Channel`, which propagates as a global property; `tools/quality-gate.ps1:201,204` reuses one Engine output folder for both channels (C2). Is the coexistence smoke sufficient to catch a stale-channel Engine dll?
3. Does the Admin open the desktop's `mostaqlk.db` at all? `Admin:DataRoot` is its own root per ADR-0003; I verified only that no `admin_schema_migrations` code is reachable from desktop paths.
4. Was dev88's "synchronous write failures surface" ever intended to include the `AppSidebar` toggle? `SourceRail.xaml.cs:436` says the rail row is the "behavior-identical relocation of the AppSidebar dark-mode row" — if `AppSidebar` is retired, C4's worst click path shrinks. UNITS.md status for `AppSidebar` was not conclusive in the diff I read.
5. `ToastBrandingResolver` is `internal` in the desktop and calls public Engine types; the reverse direction is clean. No `InternalsVisibleTo` for `MostaqlK` exists in the Engine — confirm nothing in the desktop relies on an Engine `internal` (my spot checks found none; a compiler pass would settle it).

## Suggested next actions

1. **C1**: add `public static Action<string, Exception?, object?>? Sink { get; set; }` to `EngineCrashReporter` and assign `CrashReporter.Report` in `MauiProgram.CreateMauiApp` before `RegisterGlobalExceptionLogging()`; keep the `InteractionLogger.Fault` line as the fallback. Then add one CHANGELOG line, because the desktop's crash evidence is a shipped feature.
2. **C2**: make the Engine's output channel-aware — `<BaseOutputPath>bin\$(Channel)\</BaseOutputPath>` / `<BaseIntermediateOutputPath>obj\$(Channel)\</BaseIntermediateOutputPath>` in `MostaqlK.Engine.csproj` — so a canary desktop can never link a stable-built identity table (or the reverse).
3. **C3**: `git add` the nine untracked build-critical files (plus the ADRs and `MostaqlK.Web.slnx`) before any commit; then run the real `dotnet build MostaqlK.csproj -f net10.0-windows10.0.19041.0 -p:Channel=canary`.
4. **C4**: give `FilePreferences` a public `TryReload()`/reset-on-next-read, route `AppSidebar`/`SourceMorph.MorphTo`/`CloseBehaviorService`/`OnboardingStateService`/`PipelineDashboardPanel` through `DeferredPreferences` (the merge dev88 already started), and confirm no `[ErrorOutcome(Rethrown)]` UI handler can reach a synchronous preferences write.
5. **R1**: wrap the PollService maintenance in `Task.Run` to restore the baseline cadence, or document it in the CHANGELOG if the synchronous call is deliberate.
6. **R2/R3**: repoint StressTest at the Engine `ProjectReference`; reduce `MostaqlK.csproj:150` to the exclusions that name files actually still on disk.
7. **R5**: surface a `SourceReadiness` failure in the desktop UI (status bar / tray) rather than letting every poll fail closed in silence.
8. Then re-run this comparison: the target state is a desktop diff whose only non-path changes are the eight rows of E1 plus a documented crash-report line.
