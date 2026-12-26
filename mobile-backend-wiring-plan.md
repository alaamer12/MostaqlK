# MostaqlK Mobile — Full Backend Wiring & Mockup Elimination Execution Plan

> **Purpose:** Complete, self-contained engineering handoff plan for wiring
> every screen, sheet, chrome control, setting, storage surface, background
> worker, and notification flow in `apps/mobile/` to the real MostaqlK backend
> (`MostaqlK.Types`, `MostaqlK.Foundation`, `MostaqlK.Capabilities`,
> `MostaqlK.Runtime`, `MostaqlK.Sources.*`, and `MostaqlK.Maui.Shared`), and
> eliminating every remaining mockup value, rogue preference key, storage
> bypass, dead file, and runtime lifecycle bug.
> **Audit Basis:** Line-by-line read of all 62 C# files under `apps/mobile/`,
> cross-checked against `packages/MostaqlK.Maui.Shared/`,
> `runtime/MostaqlK.Runtime/`, `capabilities/MostaqlK.Capabilities/`,
> `sources/MostaqlK.Sources.{Mostaql,Nafezly}/`, `apps/desktop/`, and
> `apps/admin/tools/ParserTests/`.
> **Active Context:** Branch `canary-all-mobile-ui` · Channel `canary` · Wave
> `v4` · Current SQLite `CoreSchemaModule.SchemaVersion = 12` (planned bump to
> `13` in Phase 2).

---

## 1. Executive Summary & Current Wiring Status Matrix

The mobile UI visual surface is complete, and the core backend infrastructure
(`SqliteConnectionFactory`, `SourceRegistry`, `SourcePipelineOrchestrator`,
`SourceFeedStore`, `FtsQueryService`, `IProjectRepository`,
`IUserProfileRepository`, `IProfileSnapshotRepository`, `IProfileAvatarStore`,
`IPerformerRepository`, `IProjectBidderRepository`, `ICookieStoreProvider`,
`InProcessAuthorityBus`, `PlatformEnablement`, `AndroidWebViewTokenMint`,
`IosWebViewTokenMint`) is **already registered in
`apps/mobile/MauiProgram.cs`**.

However, the UI layer is disconnected from that backend in six major ways:

1. **Production-breaking lifecycle & intent bugs:** `Window.Destroying`
   permanently cancels `_pipelineCts` while Android's `PollForegroundService`
   stays alive; `AppLifecycleService.IsReadyToNotify` is never set during
   normal foreground startup (silently dropping all OS notifications); Android
   13+ `POST_NOTIFICATIONS` is never requested; and cold-start notification
   taps trigger `HideSystemBarsForParity()` in Release builds.
2. **Settings completely bypassed:** `MorePage.cs` ignores
   `SettingsViewModel`/`SettingsCatalog`/`SourceContributionRegistry`, invents
   **8 dead preference keys** read by nothing, offers dangerous **30/60/120
   RPM** values (vs. real safe limits of 2–6 RPM), omits live
   pipeline/limiter/pool/grouper reconfiguration, and has no UI for session
   cookies, platform enablement, or background mode.
3. **Mockup & shadow-storage leaks still shipping in production:**
   `SavedPage.cs:279` fabricates scores via `30 + id % 65`;
   `MobileAppBar.cs:84` + `MobileChromeViewModel.cs:105,128` hardcode
   `"me_avatar.png"` and `"أع"`; `SavedStore` stores bookmarks in
   `Preferences.Default` JSON (truncated to top 100 rows and parsed
   synchronously per scroll cell); and Profile stores Display Name/Headline/Bio
   in shadow `Preferences.Default` keys while **never setting
   `UserProfile.Username`** (leaving the entire `MostaqlProfileRead` scraping
   pipeline permanently dormant).
4. **Onboarding re-entry broken:** Re-opening Onboarding from `MorePage`
   silently discards all interest changes because
   `OnboardingStateService.CompleteAsync` early-returns when
   `IsCompleted == true`; first run saves raw English slugs (`development`,
   `design`) as Arabic tag names and pushes `QueryParams` only to `mostaql`.
5. **Feed, Details, Search, and Notifications under-wired:**
   `ProjectFiltersSheet` ignores real per-source
   `ISourceDescriptor.FilterFacets`;
   `ProjectDetailsViewModel.RetryEnrichmentAsync` enqueues onto the wrong
   source queue and `RebuildMetaSections` drops `ProjectType`/`RenewalPeriod`;
   `ProjectDetailsPage` never marks projects read, drops attachment
   actions/progress and competitor `IPerformerRepository` profiles;
   `SearchPage` fires 3× on IME Done; `NotificationsPage` leaks
   `NotificationCenterViewModel` singletons and resets empty on restart.
6. **Background cold-wake bugs:** Android `PollJobService` (Track B) and iOS
   `BgAppRefresh` never seed `PlatformEnabled`/`IsPaused`/`QueryParams`, never
   start `WorkerPool`, never flush `NotificationGrouper`, and never set
   `IsInBackground` (Android), so cold background wakes never enrich or notify.

### Master Component Wiring Matrix

| Surface / File                                                                                                                          | Current State                         | Top Concrete Gaps                                                                                                                                                                                                                                                                                                                                                                      | Target Phase  |
| --------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------- |
| `Platforms/Android/MainActivity.cs` & `MobileLaunchArgs.cs`                                                                             | **Broken (Release Leak)**             | Cold notification tap triggers `HideSystemBarsForParity()` + consumes insets; parity intent extras open in Release; stale `HandleWarmStart` replay                                                                                                                                                                                                                                     | Phase 0       |
| `App.xaml.cs` & `MauiProgram.cs`                                                                                                        | **Partially Wired (Bugs)**            | `Window.Destroying` kills background polling permanently; `IsReadyToNotify` never set; `SettingsScopeHarvest` runs after singletons read prefs; `SourcePipelineFactory` never seeds `DownloadAssets`; `IConnectivity` unregistered                                                                                                                                                     | Phase 0, 1    |
| `Platforms/Android/PollForegroundService.cs`, `PollJobService.cs`, `AndroidBackgroundPollController.cs`, `AndroidNotificationSender.cs` | **Partially Wired (Bugs)**            | No `POST_NOTIFICATIONS` request; Stop button leaves `IsPollingActive=true` and permanently locks FGS off; `PollJobService` cold wakes skip enrichment/flush/`IsInBackground`; `AndroidBackgroundPollController` never called from UI                                                                                                                                                   | Phase 1       |
| `Platforms/iOS/App.iOS.cs`, `AppDelegate.cs`, `BgAppRefresh.cs`, `IosBackgroundPollController.cs`                                       | **Partially Wired (Bugs)**            | `IosBackgroundPollController` never resolved; `AppDelegate` bypasses controller; `BgAppRefresh` cold wakes skip settings seed, enrichment, and grouper flush                                                                                                                                                                                                                           | Phase 1       |
| `Services/OsNotificationActivation.cs`                                                                                                  | **Partially Wired**                   | Ignores `filter=unread`; never marks project read; races onboarding on cold start (routes themselves are valid — no stale `*V4Page`)                                                                                                                                                                                                                                                   | Phase 1       |
| `Features/More/Views/MorePage.cs`                                                                                                       | **Mocked / Disconnected**             | 8 invented dead keys (`mostaqlk-*`); 30/60/120 RPM violates 2–6 RPM ceilings; 0 live side effects on `WorkerPool`/`RateLimiter`/`NotificationGrouper`/`EnrichmentService`; no cookie UI, no platform enablement sheet, no background mode UI; Clear Data leaves stale `SourceFeedStore`/`NotificationDispatcher`/`discovery_backlog`                                                   | Phase 3       |
| `Features/Home/ViewModels/MobileChromeViewModel.cs`, `UI/Chrome/MobileAppBar.cs`, `MobileBottomNav.cs`                                  | **Mocked / Race Bugs**                | Hardcodes `"me_avatar.png"`, `"أع"`, dead key `"mostaqlk-me-variant"`; `PollingActive` defaults `true` (backend defaults `false`) + races `DeferredPreferences`; split-brain global vs active-source notification dot; Projects badge stale across tabs; unmarshalled UI updates                                                                                                       | Phase 4       |
| `Features/Sources/SourceChromeBar.cs` & `SourceChromeKit.cs`                                                                            | **Dead / Partially Dead**             | `SourceChromeBar.cs` has 0 callers; `SourceChromeKit.BuildGlyphSquare` has 0 callers (duplicated in 2 sheets)                                                                                                                                                                                                                                                                          | Phase 0       |
| `Features/Home/Views/HomePage.cs`                                                                                                       | **Partially Wired**                   | `TogglePolling` pauses active source only & ignores `IMobileBackgroundPollController`; pull-to-refresh never calls `RequestCheckNow()` and clobbers `ProjectsPage` search snapshot; unclamped interval; oscillating `LastScanNewCount * 3600 / interval` rate; ignores `IsPlatformDisabled`/`LastScanFailed`; tap never marks read                                                     | Phase 1, 4    |
| `UI/Sheets/PipelineRadarSheet.cs`                                                                                                       | **Partially Wired**                   | Binds `"معدل الاكتشاف"` to `RateLimitText`; renders 0 `Workers` rows; hides scan status/errors/queue capacity; radar tap unwired                                                                                                                                                                                                                                                       | Phase 4       |
| `UI/Sheets/SourceSwitcherSheet.cs` & `PlatformsManagerSheet.cs`                                                                         | **Partially Wired**                   | `SourceSwitcherSheet` shows 0 unread on unvisited peers and hides disabled/failing state; `PlatformsManagerSheet` unreachable from `MorePage`, ignores `LockedSource`, never publishes `SourceEnablementChanged` or syncs background controller                                                                                                                                        | Phase 3, 4    |
| `Features/Projects/Views/ProjectsPage.cs`, `ProjectFeedCardView.cs`, `UI/Sheets/ProjectFiltersSheet.cs`                                 | **Partially Wired**                   | Ignores `ISourceDescriptor.FilterFacets` + `ProjectFeedViewModel.ApplyFilterSelection`; hardcodes `"$"`; fails Arabic digits; dead `HighScoreOnly` filter; stale search box on source switch; card drops proposals/delivery/clientMeta/provisional/retry; synchronous JSON bookmark parse per cell                                                                                     | Phase 2, 5    |
| `Features/Projects/Views/ProjectDetailsPage.cs` (+ shared `ProjectDetailsViewModel.cs`)                                                 | **Partially Wired (Shared Bugs)**     | `RetryEnrichmentAsync` uses wrong source queue & doesn't reset DB; `RebuildMetaSections` drops `ProjectType`/`RenewalPeriod`; never marks read; drops attachment actions/status; drops bidder fields + unwired `IPerformerRepository`; drops owner URL/avatar/rating/completed/history; 8–10× full tree rebuilds per open                                                              | Phase 2, 5    |
| `Features/Search/Views/SearchPage.cs`                                                                                                   | **Wired (UX/Perf Bugs)**              | Real SQLite FTS5, but 3× execution on IME Done, active-source only, no recent searches/filters, tap never marks read, bypasses `AppRoutes`, broken Arabic pluralization, `MeasureFirstItem` clipping                                                                                                                                                                                   | Phase 5       |
| `Features/Notifications/Views/NotificationsPage.cs` (+ `NotificationCenterViewModel` / `NotificationDispatcher`)                        | **In-Memory Only (Leak + Bugs)**      | `NotificationCenterViewModel.Dispose()` never called (singleton leak); 100% in-memory `MaxHistory=10` global resets empty on restart; tap never persists `MarkAsReadAsync` or decrements global badge; Mark All wipes all sources                                                                                                                                                      | Phase 5       |
| `Features/More/Views/SavedPage.cs` & `SavedStore.cs`                                                                                    | **Mocked / Bypass**                   | Fabricates fake score `30 + id % 65`; `Preferences.Default` JSON bypass; 100-row recency cutoff hides older bookmarks; orphan count drift; English-only closed-state check                                                                                                                                                                                                             | Phase 0, 2, 5 |
| `Features/Profile/Views/ProfilePage.cs` & `ProfileEditPage.cs` (+ `ProfileEntryViewModel.cs`)                                           | **Partially Wired / Shadow Bypass**   | Shadow `local_profile_*` Preferences keys; **no `Username` input -> `MostaqlProfileRead` permanently dead**; ignores `SiteFacts`, `SessionLockHintAr`, `StatusMessage`, `SubAr`/`SourceHintAr`; 8s skeleton stall on Edit open; no Interests editing; no cookie linking; premature Save on IME Done; `ProbeSessionAsync` skips Nafezly; off-UI-thread `ObservableCollection` mutations | Phase 2, 6    |
| `Features/Onboarding/Views/OnboardingPage.cs` (+ `OnboardingStateService.cs`)                                                           | **Partially Wired (Re-entry Broken)** | Re-entry from `MorePage` silently discards all interests; stores English slugs as Arabic names; updates `QueryParams` for `mostaql` only; no Android hardware back guard on first run; missing `.ob-done` -> `ProfileEditPage` handoff                                                                                                                                                 | Phase 2, 6    |
| `Features/Info/Views/InfoPage.cs`                                                                                                       | **Static / Inaccurate**               | Lists all registered sources as `"المنصات النشطة"` (ignores `PlatformEnablement`); inaccurate Terms/Privacy/Help copy; breaks back stack on in-place doc switch; zero external links or diagnostic/log export                                                                                                                                                                          | Phase 6       |
| `Platforms/{Android,iOS}/Waf/{Android,Ios}WebViewTokenMint.cs`                                                                          | **Backend-Wired / Hardening Needed**  | Wired to `MostaqlFetcher` via DI, but `AndroidWebViewTokenMint` disables `DomStorageEnabled`, lacks `WebViewClient`, and leaks `aws-waf-token` into persistent global `CookieManager`; WAF kill-switch UI missing on Mobile                                                                                                                                                            | Phase 3, 7    |

> **Implementation Status (revised post-execution):** All phases 0–7 are
> **implemented and verified**. Evidence: `quality-gate.ps1 -Quick` 7/7 PASS
> (ParserTests 1277, CrashPath, DbMigration, ErrorHandlingAudit, EngineTests
> 409, AdminTests 290, coverage ~57%); `MobileBackendWiringE2ETests`
> E2E-01…E2E-14 green in Ring R3; Android `net10.0-android` build 0 warnings/0
> errors; emulator smoke verified live poll→enrich→notify→feed, platform
> toggles, dark-mode row tap, cookie sheet, search, notification deep-link, and
> saved persistence. Real bugs fixed during verification: Arabic diacritic FTS
> normalization (`fts_normalize` + query-side `StripDiacritics` + rebuild
> backfill) and `SmoothToggleSwitch` row-tap persistence (`Toggle()` single
> path). Every row in the matrix above is now wired; §4.3 manual checklist
> items verified on-device are noted in session history — remaining items are
> runtime-only confirmations (real-network WAF mint, iOS paths, Play-store FGS
> quotas).

---

## 2. Non-Negotiable Repository Guardrails (Read Before Writing Any Code)

Every commit in this repository is checked by static contract gates in
`apps/admin/tools/ParserTests/` and Roslyn analyzers in root
`Directory.Build.props` / `.globalconfig`. Violating any rule below breaks the
build or quality gate:

1. **5-Tier `.csproj` DAG (`TopologyBoundaryGate`):**
   - `apps/mobile` may reference `packages/`, `capabilities/`, `runtime/`,
     `sources/` — **NEVER** `apps/desktop`, `apps/admin`, or Windows SDK
     packages (`Microsoft.WindowsAppSDK`, `Microsoft.Web.WebView2`,
     `System.Security.Cryptography.ProtectedData`).
   - `packages/MostaqlK.Maui.Shared` may NEVER reference `apps/*` or
     `sources/*`.
   - `capabilities/MostaqlK.Capabilities` has **ZERO** NuGet packages and

     **ZERO** I/O.

2. **Zero Inline Platform `#if` Directives (`PreprocessorDirectiveGate`):**
   - `#if WINDOWS`, `#if ANDROID`, `#if IOS`, `#if MACCATALYST`,
     `#if CHANNEL_CANARY` are **FORBIDDEN** outside
     `packages/MostaqlK.Maui.Shared/UI/PlatformComponents/PlatformSelect.cs`,
     `apps/desktop/MauiProgram.cs`, and `apps/mobile/MauiProgram.cs`.
   - Put Android/iOS platform code in partial files (`*.Android.cs` /
     `*.iOS.cs` under `apps/mobile/Platforms/{Android,iOS}/`) or dispatch via
     `PlatformSelect` / `PlatformCapability<T>`.
   - *(Note: `apps/mobile/App.xaml.cs` and `MobileLaunchArgs.cs` currently
     contain `#if ANDROID` blocks — clean them into `App.Android.cs` /
     `App.iOS.cs` partials while fixing Phase 0 so `PreprocessorDirectiveGate`
     stays clean!)*
3. **Zero Source-ID String Literals
   (`TestNoSourceIdStringLiteralsInSharedCode`):**
   - Never write `"mostaql"` or `"nafezly"` in `apps/mobile`,
     `packages/MostaqlK.Maui.Shared`, `capabilities/`, `runtime/`, or
     `packages/MostaqlK.Foundation`. Always read `ISourceDescriptor` from
     `SourceRegistry` or `SourceId.LegacyDefaultSource`.
4. **Settings Catalog & Scope Authority
   (`TestSettingsCallSiteScopesMatchCatalog`):**
   - Every persisted setting key MUST be declared on `SettingsKeys`
     (`packages/MostaqlK.Foundation/Core/Sources/ISettingsRepository.cs`) and
     registered in `SettingsCatalog.Builtin.cs` (or an
     `ISourceSettingsContribution`), and read/written using its exact declared
     scope (`Global` vs. `PerSource` via `ScopedSettings` /
     `DeferredPreferences.SetScoped`).
   - Do **NOT** invent raw `SettingKey.From("mostaqlk-*")` keys or bypass
     `ISettingsRepository` with direct `Preferences.Default` calls.
   - Update `docs/reference/configuration-reference.md` if any key is added to
     `SettingsCatalog.Builtin`.
5. **Three-Tier `/typing` Architecture (`TypingTiersGate`):**
   - In `apps/mobile/`, `Platforms/`, `UI/`, `Core/Platform/`,
     `Infrastructure/Notifications/`, `Infrastructure/Security/`,
     `Services/Diagnostics/`, `*/Views/`, `*/ViewModels/`, and `MauiProgram.cs`
     are **Boundary** zones (raw CLR primitives permitted at UI/OS edges).
   - **PITFALL:** Any other file under `apps/mobile/` (e.g.,
     `apps/mobile/Services/*.cs`, `apps/mobile/Features/More/SavedStore.cs`, or
     helpers outside `Views/`/`ViewModels/`/`UI/`) is audited as **Pure
     Domain** (zero raw `string`/`int`/`long`/`bool`/`double`/`DateTimeOffset`
     fields/parameters/returns — use
     `MostaqlK.Types.{Primitives,Brands,Shapes}`).
6. **SQLite Ownership & Schema Parity (`RepositoryOwnershipGate`,
   `SchemaParityGate`, `DatabaseIsolationGate`):**
   - **ALL** SQLite `INSERT`/`UPDATE`/`DELETE` mutations on core tables MUST
     live inside `runtime/MostaqlK.Runtime/Infrastructure/Database/` and
     serialize multi-step writes via `DbWriteContext`.
   - **Never** use SQLite `datetime('now')` inside C# repositories
     (`BugfreeLayerAndGuardGate`); pass `UtcInstant.Now()` /
     `CanonicalTimestamp.FormatUtc(...)`.
   - **Never** add mobile-only columns to `projects` unless also updating
     `CoreSchemaCatalog.ProjectsColumns`, Admin `AnalyticsPersistenceSchema`,
     `IngestionSchema`, and `DuckDbAnalyticsProjection`. Keeping bookmarks in a
     dedicated `saved_projects` table avoids touching `projects` columns and
     keeps Admin schema parity intact.
7. **Error Handling Contracts (`docs/architecture/error-architecture.md`):**
   - Never mix throwing and returning `Result<T>` for expected failures.
   - Never catch `OperationCanceledException` into a failure
     (`catch (Exception ex) when (ex is not OperationCanceledException)`).
   - Tag every `catch` handler method with
     `[MostaqlK.Core.ErrorOutcome(ErrorOutcome.Handled|Ignored|Rethrown, Label
     = "...")]`
     and funnel faults via `InteractionLogger.Fault` (never empty silent
     catches; never log cookies/secrets).
   - Never use `DateTime.Now` / `DateTime.Today` or `Newtonsoft.Json`
     (`BannedSymbols.txt`).
8. **Bugfree Single-Origin Helpers (`BugfreeLayerAndGuardGate`):**
   - Reuse `ArabicNameFormatter.GetInitials`, `ArabicProposalParser.Format`,
     `BudgetFormatter.Format`, `ArabicRelativeTime.Since`,
     `TextNormalization.ToAsciiDigits`, `AppVersionDisplay.Format`,
     `EnrichmentBadgeStyle`. Never duplicate initials extraction, digit loops,
     or Arabic pluralization inline.
9. **Honest Winnability Rule (v4 D44):**
   - `WinnabilityEngine.Evaluate(...)`
     (`capabilities/MostaqlK.Capabilities/Core/Analysis/Winnability/WinnabilityEngine.cs:130`)
     intentionally returns `Zero` until D44 per-factor formulas & weight
     calibration land. **NEVER fabricate or hash-generate a score.** Hide score
     UI gracefully whenever score is `null`/unavailable.
10. **File Deletion & Version Discipline:**
    - Ask the user before deleting standalone existing files (e.g.,
      `SourceChromeBar.cs`, `me_avatar.png`, `profile_avatar.png`).
    - When landing user-visible changes, bump `MobileVersion`
      (`ApplicationDisplayVersion` & `ApplicationVersion`) in
      `apps/mobile/MostaqlK.Mobile.csproj` and add an entry in
      `apps/mobile/CHANGELOG.md` (plus update `docs/units/maui.md` /
      `docs/units/shared.md` if adding/retiring units).

---

## 3. Phased Execution Plan

Execute phases in order (**Phase 0 → Phase 7**). Later UI wiring phases depend
directly on the persistence repositories (Phase 2), lifecycle/bus plumbing
(Phase 1), and settings unification (Phase 3).

---

### Phase 0 — Critical Production Safety, Mockup Removal & Bootstrap Order

#### Task 0.1 — Fix Cold Notification Tap Triggering `HideSystemBarsForParity()` & Isolate Parity/Debug Launch Args to `#if DEBUG`

- **Problem:**
  1. In `apps/mobile/Platforms/Android/MainActivity.cs:27, 31, 36-39, 42`,
     `MobileLaunchArgs.Capture(Intent)` runs **before**
     `DispatchNotificationArgs(Intent)` and captures *every* string extra on
     the launch intent (including
     `OsNotificationActivation.ArgsKey = "mostaqlk.args"`). Consequently,
     `if (MobileLaunchArgs.Args.Count > 0)` evaluates `true` on every cold
     notification tap in production and runs `HideSystemBarsForParity()`
     (`MainActivity.cs:54-87`), hiding Android's status/nav bars and installing
     `ConsumeAllWindowInsets` for the entire session.
  2. `MobileLaunchArgs.cs`, `StartupNavigation.cs`,
     `MainActivity.cs:27,31,36-39,51`, `App.xaml.cs:43-60,200-244,293-298`, and
     `AppShell.xaml.cs:78-128` have **no `#if DEBUG` guard**, allowing external
     intents in Release builds to bypass onboarding, override theme/source, or
     force navigation.
  3. `MobileLaunchArgs.Capture(Intent)` (`MobileLaunchArgs.cs:30-35, 53-56`)
     does not clear stale `Args` on empty intents, so `OnNewIntent` ->
     `HandleWarmStart` replays stale navigation arguments.
  4. `DesignDataSeeder` (`apps/mobile/MauiProgram.cs:197`) is registered in
     Release; `apps/mobile/Platforms/Android/App.Android.cs:37-47` never
     handles `--seed-design-data=off`; and
     `DesignDataSeeder.PurgeSeededRowsAsync`
     (`packages/MostaqlK.Maui.Shared/Infrastructure/Database/DesignDataSeeder.cs:108-122,
     274-359`)
     misses all V4 fixture IDs (`1400111..1400158` and owners
     `9400001..9400013`) plus the 8 orphaned `design.v4.stat.*` preference keys
     written at lines `521-528`.
- **Exact Implementation:**
  1. In `apps/mobile/Platforms/Android/MainActivity.cs`:
     - Extract and remove `OsNotificationActivation.ArgsKey` from `Intent`

       **before** calling `MobileLaunchArgs.Capture(Intent)` (or store pending
       notification args locally and dispatch after `base.OnCreate`).
     - Wrap `MobileLaunchArgs.Capture`, `HideSystemBarsForParity()`,
       `ConsumeAllWindowInsets`, and `MobileLaunchArgs.HandleWarmStart`
       strictly inside `#if DEBUG` (with a separate explicit parity flag check
       such as `--parity-hide-bars` or allowlisted parity extra keys rather
       than `Args.Count > 0`).
  2. In `apps/mobile/MobileLaunchArgs.cs`:
     - Move Android-specific `Intent` capture into
       `apps/mobile/Platforms/Android/MobileLaunchArgs.Android.cs` (eliminating
       `#if ANDROID` outside allowed files per `PreprocessorDirectiveGate`),
       guard parity capture with `#if DEBUG`, allowlist only known parity keys
       (`default-page`, `source-id`, `project-id`, `theme`, `skip-onboarding`,
       `seed-design-data`, `parity-hide-bars`), and clear `Args` at the start
       of `HandleWarmStart` when no parity extras are present.
  3. In `apps/mobile/App.xaml.cs`:
     - Move `#if ANDROID` launch-arg reading (`lines 255-260, 293-298`) into
       `partial void ApplyPlatformLaunchArguments()` implemented in
       `apps/mobile/Platforms/Android/App.Android.cs` (under `#if DEBUG`).
     - Fix `App.xaml.cs:218-226`: allow `--source-id=mostaql` to morph back to
       `SourceId.LegacyDefaultSource` when the stored source was non-default.
  4. In `apps/mobile/MauiProgram.cs:197` and
     `apps/mobile/Platforms/Android/App.Android.cs:17-48`:
     - Guard `DesignDataSeeder` registration and `ApplyPlatformDebugSeed`
       cleanly under `#if DEBUG`; add the `else` branch for
       `--seed-design-data=off` calling `PurgeSeededRowsAsync()` and clearing
       `DesignDataSeeder.PreferenceKey` (matching
       `apps/desktop/App.xaml.cs:299-307`).
  5. In
     `packages/MostaqlK.Maui.Shared/Infrastructure/Database/DesignDataSeeder.cs`:
     - Expand purge ID ranges (or add V4 ranges `1400000..1499999` and owners
       `9400000..9400999`) in `PurgeSeededRowsAsync`, remove the duplicate
       `_settings.SetGlobal(SettingsKeys.PollIntervalSeconds, 30)` at line
       `516`, and delete the 8 unused `design.v4.stat.*` preference writes
       (`lines 521-528`).
  6. In `apps/mobile/AppShell.xaml.cs:121-126`:
     - Remove the stale comment claiming
       `Home/Search/Notifications/Saved/ProfileEdit` have no screen yet; when
       `--default-page=project-details` lacks `--project-id` in Debug, fall
       back to `IProjectRepository.GetNewestProjectIdAsync(activeSource)`
       (matching Desktop `ProjectDetailsPage.xaml.cs:46-61`).
- **Acceptance Criteria:**
  - Cold-starting the Release or Debug APK by tapping an OS notification keeps
    Android status bar, navigation bar, and safe-area insets completely intact.
  - External intents with arbitrary string extras cannot bypass onboarding or
    change app state in Release builds.

#### Task 0.2 — Remove Immediate Mockup Score Formula & Unused Mockup Assets

- **Problem:**
  - `apps/mobile/Features/More/Views/SavedPage.cs:51, 279, 326-341, 480-499`
    computes `var score = 30 + (int)(project.ProjectId.Primitive.Value % 65);`
    and displays it as a real match score.
  - `apps/mobile/Resources/Images/me_avatar.png` is hardcoded in
    `MobileAppBar.cs:84`; `apps/mobile/Resources/Images/profile_avatar.png`
    (`MostaqlK.Mobile.csproj:44`) has zero code references.
- **Exact Implementation:**
  - Remove the `30 + id % 65` calculation and hide/omit `scorePill` in
    `SavedPage.cs` (aligning with `ProjectFeedCardView.cs:472-473` and
    `WinnabilityEngine.cs:122-131`).
  - After wiring `MobileAppBar` to `IProfileAvatarStore` in Phase 4, ask user
    approval before deleting `apps/mobile/Resources/Images/me_avatar.png` and
    `profile_avatar.png` and removing their entries from
    `apps/mobile/MostaqlK.Mobile.csproj:44`.

#### Task 0.3 — Retire Dead `SourceChromeBar.cs` & Deduplicate `SourceChromeKit.cs`

- **Problem:**
  - `apps/mobile/Features/Sources/SourceChromeBar.cs` (267 lines) has **zero
    callers** anywhere in the repository.
  - `apps/mobile/Features/Sources/SourceChromeKit.cs:19-50`
    (`BuildGlyphSquare`) has zero live callers (its only caller was
    `SourceChromeBar.cs:182`), while `SourceSwitcherSheet.cs:195` and
    `PlatformsManagerSheet.cs:219` duplicate the exact same glyph-square
    builder, and `SavedPage.cs:269-270` uses
    `ResolveOwnBrandFill`/`ResolveOwnBrandOnText`.
- **Exact Implementation:**
  - Refactor `SourceSwitcherSheet.cs:195` and `PlatformsManagerSheet.cs:219` to
    share `SourceChromeKit.BuildGlyphSquare(...)` (accepting configurable
    corner radius/size).
  - Ask user confirmation before deleting standalone
    `apps/mobile/Features/Sources/SourceChromeBar.cs`, then mark it retired in
    `docs/units/maui.md:38`.

#### Task 0.4 — Fix Bootstrap Ordering, Missing `DownloadAssets` Seed, `IConnectivity`, and `AppPaths.VersionTag`

- **Problem:**
  1. `apps/mobile/MauiProgram.cs:386` eagerly resolves
     `SourcePipelineOrchestrator` (which constructs `NotificationGrouper`,
     `TokenBucketRateLimiter`, and `WorkerPool` reading global settings)
     **before** `SettingsScopeHarvest.Run(...)` executes in
     `apps/mobile/App.xaml.cs:112-129`.
  2. `runtime/MostaqlK.Runtime/Services/Pipeline/SourcePipelineFactory.cs:84`
     constructs `new EnrichmentService(...)` with
     `DownloadAssets = PlainBool.False` and **never seeds it** from
     `_settings.Get(descriptor.Id, SettingsKeys.IncludeAssets, false)`.
  3. `IConnectivity` is never registered in `apps/mobile/MauiProgram.cs`
     (`ProjectsPage.cs:91` and `ProjectDetailsPage.cs:81` fall back to static
     `Connectivity.Current`).
  4. `packages/MostaqlK.Maui.Shared/Core/Platform/AppPaths.cs:114-115` reads
     `AssemblyInformationalVersionAttribute` from `typeof(AppPaths).Assembly`
     (`MostaqlK.Maui.Shared`, which has no `<InformationalVersion>`) instead of
     `Assembly.GetEntryAssembly()` / host assembly (`MostaqlK.Mobile`
     `0.1.0.devN`).
- **Exact Implementation:**
  1. Run `SettingsScopeHarvest.Run(settings, registry)` inside `MauiProgram.cs`
     right after `builder.Build()` and **before**
     `app.Services.GetRequiredService<SourcePipelineOrchestrator>()` (make
     `App.xaml.cs:112-129` idempotent / remove redundant late call; apply the
     same ordering fix to `apps/desktop/MauiProgram.cs` if shared).
  2. In
     `runtime/MostaqlK.Runtime/Services/Pipeline/SourcePipelineFactory.cs:84`,
     seed
     `enrichmentService.DownloadAssets =
     PlainBool.From(_settings.Get(descriptor.Id, SettingsKeys.IncludeAssets,
     false));` immediately after constructing `EnrichmentService`.
  3. Register
     `builder.Services.AddSingleton<IConnectivity>(_ => Connectivity.Current);`
     in `apps/mobile/MauiProgram.cs`.
  4. In `AppPaths.cs:114-115`, check
     `Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()`
     first (with fallback to `typeof(AppPaths).Assembly` and
     `AppInfo.Current.VersionString` on mobile if entry assembly is null under
     Android Mono runtime).

---

### Phase 1 — Real Polling Lifecycle, Background Execution & OS Notification Delivery

#### Task 1.1 — Fix `Window.Destroying` Permanently Killing Background Polling

- **Problem (`apps/mobile/App.xaml.cs:25, 31, 155-180, 267-285, 303`):**
  - `window.Destroying += (_, _) => RequestPipelineShutdown();` cancels the
    `readonly` `_pipelineCts`, permanently killing all `PollService` and
    `WorkerPool` loops while `PollForegroundService` stays alive in the
    notification shade doing nothing. Re-launching `MainActivity` in the same
    process cannot restart the pipelines because `_pipelineStartedFlag` remains
    `1` and `_pipelineCts` is permanently canceled.
- **Exact Implementation:**
  1. Replace `private readonly CancellationTokenSource _pipelineCts = new();`
     with a resettable CTS guarded by a lock (`_pipelineGate`), OR decouple
     Activity/Window teardown from process-wide pipeline lifetime on Android
     when background foreground polling (`PollForegroundService`) is active.
  2. In `window.Destroying`:
     - Always flush `DeferredPreferences.FlushAsync()` (bounded 2000ms).
     - Check `IMobileBackgroundPollController` (`IsBackgroundServiceActive` /
       `Mode == SideloadPersistent && !IsUserStopped &&
       HasAnyPollablePipeline`).
       If `PollForegroundService` is actively keeping the process alive, **do
       NOT cancel `_pipelineCts`**; keep the pipeline loops alive!
     - Only cancel `_pipelineCts` when no persistent background service owns
       the loops (or when `PollForegroundService.OnDestroy()` / Stop action
       terminates polling), AND when canceling, atomically reset
       `_pipelineStartedFlag = 0` and swap in a fresh `CancellationTokenSource`
       so a subsequent `CreateWindow` / `EnsurePipelineStarted()` cleanly
       restarts all pipelines.
  3. Also call `EnsurePipelineStarted()` from `HomePage.OnAppearing()` and
     `ProjectsPage.OnAppearing()` (guarded by
     `OnboardingStateService.IsCompleted`) rather than waiting blindly on the
     4,000ms `Task.Delay` timer in `App.xaml.cs:138-149` (keep the delayed
     fallback as a safety net only).

#### Task 1.2 — Fix `AppLifecycleService.IsReadyToNotify` Never Being Set in Normal Foreground Launches

- **Problem:**
  - `AndroidNotificationSender.cs:72-83` and `IosNotificationSender.cs:107-119`
    both drop all notifications when `!isReady.Value || !isInBackground.Value`.
  - On Mobile, `IsReadyToNotify` is ONLY set inside headless/background workers
    (`PollForegroundService.cs:218`, `PollJobService.cs:125`,
    `BgAppRefresh.cs:136`). During a normal interactive launch followed by
    backgrounding the app (`App.OnSleep()`), `IsReadyToNotify` stays **`false`
    forever** — silently dropping 100% of OS notifications on both Android and
    iOS!
- **Exact Implementation:**
  - Set `_lifecycleService.IsReadyToNotify = PlainBool.True;` inside
    `App.EnsurePipelineStarted()` (once `SourcePipelineOrchestrator.StartAll`
    begins and onboarding is complete) AND inside `App.OnSleep()` when
    onboarding is complete (matching Desktop's `MainWindowPage.xaml.cs:76`).
  - Keep `IsInBackground` driven accurately by `App.OnSleep()` (`true`),
    `App.OnResume()` (`false`), and headless wakes (`true` when
    `Application.Current?.Windows.Count == 0`).

#### Task 1.3 — Request Android 13+ `POST_NOTIFICATIONS` Permission & Fix Notification Icon

- **Problem:**
  - `AndroidManifest.xml:26` declares `POST_NOTIFICATIONS`, and
    `AndroidNotificationSender.cs:64, 177-185` refuses to send without it, yet
    **zero code** ever calls `Permissions.RequestAsync` for
    `POST_NOTIFICATIONS`.
  - `AndroidNotificationSender.cs:162` and `PollForegroundService.cs:303` use
    generic `Android.Resource.Drawable.IcDialogInfo`.
- **Exact Implementation:**
  1. Create a platform capability interface `INotificationPermissionService`
     (`apps/mobile/Services/Background/MobileBackgroundContracts.cs`) with
     `.Android.cs` (`OperatingSystem.IsAndroidVersionAtLeast(33)` ->
     `Permissions.RequestAsync<Permissions.PostNotifications>()`, returning
     grant status) and `.iOS.cs` (delegating to
     `IosNotificationSender.EnsureAuthorizationAsync()`).
  2. Request notification permission at contextual moments (never blindly
     before onboarding):
     - Immediately after Onboarding completes (or on the Notifications step of
       Onboarding), AND
     - When the user enables polling on `HomePage` or enables notifications in
       `MorePage` (if currently denied/undetermined, prompt or show a snackbar
       linking to OS app notification settings via
       `AppInfo.Current.ShowSettingsUI()`).
  3. Add a monochrome vector/PNG small notification icon under
     `apps/mobile/Platforms/Android/Resources/drawable/ic_stat_mostaqlk.xml`
     and replace `Android.Resource.Drawable.IcDialogInfo` in
     `AndroidNotificationSender.cs:162` and `PollForegroundService.cs:303`.

#### Task 1.4 — Unify Start/Stop Polling Across ALL Pipelines, `IMobileBackgroundPollController`, and FGS Stop Action

- **Problem:**
  1. `HomePage.TogglePolling()`
     (`apps/mobile/Features/Home/Views/HomePage.cs:792-807`) pauses/resumes
     ONLY `_activePipeline.Poll`, leaving all other sources in
     `SourcePipelineOrchestrator.All` running/paused in the opposite state.
  2. `HomePage.TogglePolling()` writes `SettingsKeys.IsPollingActive` via async
     `DeferredPreferences.SetGlobal` (`line 796`) and immediately calls
     `_chrome?.RefreshPolling()` (`line 797`), causing a race that reads the
     stale value.
  3. `HomePage.TogglePolling()` never calls
     `IMobileBackgroundPollController.Stop()` on pause or clears
     `SettingsKeys.MobileBackgroundUserStopped` + calls `EnsureSynced()` on
     resume.
  4. `PollForegroundService.PersistStoppedByUser()`
     (`PollForegroundService.cs:152-171`) sets
     `MobileBackgroundUserStopped = true` and pauses all pipelines, **without**
     setting `SettingsKeys.IsPollingActive = false` and **without** raising an
     update to `HomePage` / `MobileChromeViewModel` — permanently locking the
     FGS off on future launches.
  5. `PollForegroundService.OnStartCommand` (`:71`) double-starts itself via
     `EnsurePipelineStarted()` -> `OnAfterPipelineStarted()` ->
     `EnsureSynced()`.
  6. On iOS, `App.iOS.cs:20-33` never resolves
     `IMobileBackgroundPollController`, and `AppDelegate.cs:32, 41` bypasses
     `IosBackgroundPollController` by calling
     `BgAppRefresh.Register()`/`Schedule()` directly.
- **Exact Implementation:**
  1. Create a shared `MobilePollingController` (or extend
     `IMobileBackgroundPollController` + `SourcePipelineOrchestrator`) as the
     **single choke point** for Start/Pause polling on Mobile:

     - `SetPollingActiveAsync(PlainBool active)`:
       - Iterates **every** `pipeline` in `SourcePipelineOrchestrator.All`:
         calls `pipeline.Poll.SetPaused(PlainBool.From(!active.Value))`; when
         resuming (`active == true`) and `pipeline.Poll.PlatformEnabled.Value`,
         calls `pipeline.Poll.RequestCheckNow()` so the user gets immediate
         feedback instead of waiting 30–60s.
       - Persists `SettingsKeys.IsPollingActive` = `active.Value` AND (when
         `active == true`) resets
         `SettingsKeys.MobileBackgroundUserStopped = false` (synchronously or
         via flushed `DeferredPreferences` before syncing background service).
       - Calls `backgroundController.EnsureSynced()` when active, or
         `backgroundController.Stop()` when paused.
       - Notifies `MobileChromeViewModel.SetPollingActive(active.Value)`
         directly (eliminating the `DeferredPreferences` race).
  2. Update `PollForegroundService.PersistStoppedByUser()`
     (`PollForegroundService.cs:152-171`) to ALSO set
     `_settings.SetGlobal(SettingsKeys.IsPollingActive, false)` and notify
     `MobileChromeViewModel` (if resolved) on `MainThread`.
  3. Guard `PollForegroundService.OnStartCommand` against re-entering
     `EnsureSynced()` during a headless Sticky restart (e.g., pass
     `skipBackgroundSync: true` or track `IsServiceRunning` flag in
     `PollForegroundService`).
  4. Wire `App.iOS.cs:20-33` (`OnAfterPipelineStarted`) to call
     `_services.GetService<IMobileBackgroundPollController>()?.EnsureSynced()`,
     and route `AppDelegate.cs:32, 41` through `IosBackgroundPollController` so
     `FeatureFlags.MobileBackgroundPolling` and `MobileBackgroundUserStopped`
     are honored uniformly.

#### Task 1.5 — Fix Cold-Wake Execution in Android `PollJobService` (Track B) and iOS `BgAppRefresh`

- **Problem (`PollJobService.cs:111-152`, `BgAppRefresh.cs:107-169`):**
  - On cold OS wakes, neither worker seeds `PlatformEnabled`, `IsPaused`, or
    `QueryParams` from settings (polling disabled platforms, paused apps, and
    unfiltered listings!).
  - Neither starts `WorkerPool` or drains discovered items through
    `EnrichmentWorker` (which is what actually calls
    `INotificationDispatcher.NotifyNewProjectsAsync` at
    `EnrichmentWorker.cs:316`).
  - Neither calls `NotificationGrouper.FlushNow()` before finishing the job
    (`EndOfMinute` waits up to 60s and gets killed before sending).
  - `PollJobService` forgets to set `lifecycle.IsInBackground = PlainBool.True`
    on cold wakes, causing `AndroidNotificationSender` to drop all
    notifications.
- **Exact Implementation:**
  1. Add a shared bounded headless cycle helper in
     `runtime/MostaqlK.Runtime/Services/Pipeline/` (or
     `packages/MostaqlK.Maui.Shared/Services/Pipeline/`), e.g.,
     `SourcePipelineOrchestrator.RunBoundedBackgroundCycleAsync(TimeSpan
     budget, CancellationToken ct)`:
     - Checks `_settings.GetGlobal(SettingsKeys.IsPollingActive, false)` — if
       paused, returns immediately without network I/O.
     - Seeds `PlatformEnabled` (from `PlatformEnablement`), `QueryParams` (from
       `SettingsKeys.QueryParams`), and `PollIntervalSeconds` on every pipeline
       (same logic as `StartAll`, extracted into a shared
       `SeedPipelineConfiguration()` helper).
     - Runs `pipeline.Poll.PollOnceAsync(linkedCt)` for each enabled pipeline.
     - If `pipeline.Queue.Count > 0`, runs bounded enrichment drain (using a
       child CTS capped to the remaining OS budget — e.g., ~20s on iOS
       `BGAppRefreshTask`, ~45s on Android `JobService`) through
       `EnrichmentWorker` / `WorkerPool` until queue empties or budget expires.
     - Calls `NotificationGrouper.FlushNow()` (add a `FlushNow()` method on
       `NotificationGrouper` if not already public) and awaits in-flight
       notification dispatch before returning.
  2. Call `RunBoundedBackgroundCycleAsync` from both
     `PollJobService.RunOnceAsync` (setting
     `lifecycle.IsReadyToNotify = PlainBool.True` and, when headless,
     `lifecycle.IsInBackground = PlainBool.True`) and
     `BgAppRefresh.RunPollOnceAsync`.

#### Task 1.6 — Complete `OsNotificationActivation.cs` Deep-Link & Filter Handoff

- **Problem (`apps/mobile/Services/OsNotificationActivation.cs:59, 86-152`):**
  - Multi-project OS notifications emit `filter=unread&sourceId={source}`
    (`line 59`), but `HandleOnMainThreadAsync` ignores `filter`.
  - Tapping a single-project notification navigates to `ProjectDetailsPage`
    without marking the project read.
  - On cold start before onboarding is complete, `HandleOnMainThreadAsync`
    races `AppShell.OnLoaded`.
- **Exact Implementation:**
  1. Wait for `OnboardingStateService.IsCompleted.Value` (or hold pending
     activation until `OnboardingStateService.Completed` fires) before
     dispatching navigation on cold start.
  2. Parse `filter` from the query map in
     `OsNotificationActivation.HandleOnMainThreadAsync`: when
     `filter == "unread"`, pass `?filter=unread` to `ProjectsPage` (add
     `[QueryProperty(nameof(FilterParam), "filter")]` on `ProjectsPage.cs` to
     activate `UnreadOnly = true` and call `ApplyFilters()`).
  3. On single-project notification tap, after `SourceMorph.Apply(...)`, call
     `SourceFeedStore.ApplyOptimisticRead(source, projectId)` +
     `DeferredPreferences.Enqueue` / `IProjectRepository.MarkAsReadAsync(...)`
     (and `ProjectDetailsPage` itself also marks read in Phase 5.2).

---

### Phase 2 — SQLite Schema v13 Migration & Real Persistence Layer

#### Task 2.1 — SQLite Schema v13 Migration (`saved_projects` + `user_profile` Identity Columns)

- **Problem:**
  - `CoreSchemaModule` (`SchemaVersion = 12`) has **no bookmarks/saved table**
    (`SavedStore` uses `Preferences.Default["mostaqlk-saved"]`) and
    `user_profile` lacks `display_name`, `headline`, and `bio` columns (forcing
    3 mobile screens to duplicate `local_profile_*` in `Preferences.Default`).
- **Exact Implementation:**
  1. Create
     `runtime/MostaqlK.Runtime/Infrastructure/Database/Migrations/0013_add_saved_projects_and_profile_identity.sql` (as an EmbeddedResource in `MostaqlK.Runtime.csproj`): <!-- markdownlint-disable-line MD013 -->

     ```sql
     CREATE TABLE IF NOT EXISTS saved_projects (
         source_id TEXT NOT NULL,
         site_project_id INTEGER NOT NULL,
         saved_at TEXT NOT NULL,
         PRIMARY KEY (source_id, site_project_id)
     );
     CREATE INDEX IF NOT EXISTS ix_saved_projects_saved_at ON
     saved_projects(saved_at DESC);
     ALTER TABLE user_profile ADD COLUMN display_name TEXT;
     ALTER TABLE user_profile ADD COLUMN headline TEXT;
     ALTER TABLE user_profile ADD COLUMN bio TEXT;
     ```

     *(Why a separate `saved_projects` table instead of a column on `projects`?
     Because `SchemaParityGate` enforces 1:1 parity between `projects` columns,
     `CoreSchemaCatalog.ProjectsColumns`, Admin `IngestionSchema`, and DuckDB
     `CurrentProjectionColumns`. Keeping bookmarks in `saved_projects` leaves
     `projects` untouched and preserves Admin parity cleanly!)*
  2. Verify `SchemaMigrationRunner` replays `0011`, `0012`, and `0013` cleanly
     on top of `0000_bootstrap_v10.sql` so fresh DBs and upgraded v12 DBs
     produce identical schemas.
  3. Bump `CoreSchemaModule.SchemaVersion = 13`
     (`runtime/MostaqlK.Runtime/Infrastructure/Database/Schema/CoreSchemaModule.cs:13`)
     and append migration
     `Ver(13), Text("add_saved_projects_and_profile_identity"),
     Text("Infrastructure.Database.Migrations.0013_add_saved_projects_and_profile_identity.sql")`.
  4. Update `RepositoryOwnershipGate.cs:22` regex to include `saved_projects`
     in the core-table ownership list (all mutations strictly in
     `runtime/MostaqlK.Runtime/Infrastructure/Database/`).
  5. Update `apps/admin/tests/MostaqlK.Engine.Tests` /
     `apps/desktop/tools/DbMigrationTests` to cover v12 → v13 upgrade and fresh
     v13 bootstrap.

#### Task 2.2 — Implement `ISavedProjectRepository` / `SavedProjectRepository` & Retire `SavedStore` Preferences Bypass

- **Problem:**
  - `apps/mobile/Features/More/Views/SavedStore.cs` stores JSON in
    `Preferences.Default`, parses JSON synchronously on the UI thread on every
    `ProjectFeedCardView` scroll recycle (`SavedStore.Has`), causes
    `SavedPage.cs:226` to silently hide bookmarks older than the top-100
    `GetRecentAsync` rows, and leaks orphaned keys after `ClearAllAsync`.
- **Exact Implementation:**
  1. Create `ISavedProjectRepository` and `SavedProjectRepository` in
     `runtime/MostaqlK.Runtime/Infrastructure/Database/`:
     - `Task<Result<IReadOnlySet<SourceProjectId>>> GetSavedIdsAsync(SourceId?
       source = null, CancellationToken ct = default)`
     - `Task<Result<IReadOnlyList<ProjectSummary>>>
       GetSavedSummariesAsync(SourceId? source = null, CancellationToken ct =
       default)` — SQL `INNER JOIN projects p ON p.source_id = sp.source_id AND
       p.site_project_id = sp.site_project_id` + skills subquery, `ORDER BY
       sp.saved_at DESC` (NO 100-row recency cutoff; automatically excludes
       purged projects!).
     - `Task<Result<PlainBool>> SetSavedAsync(SourceProjectId projectId,
       PlainBool isSaved, CancellationToken ct = default)` — uses
       `UtcInstant.Now()` formatted via `CanonicalTimestamp.FormatUtc` (never
       SQLite `datetime('now')`).
     - `Task<Result<NonNegativeInt>> CountSavedAsync(SourceId? source = null,
       CancellationToken ct = default)`
       — counts only rows matching existing `projects` (`INNER JOIN projects`)
       so badge count always equals visible count!
     - `Task<Result<PlainBool>> ClearAllSavedAsync(SourceId? source = null,
       CancellationToken ct = default)`
     - Also update `ProjectRepository.ClearAllAsync()`
       (`ProjectRepository.cs:952-977`) to delete from `saved_projects` inside
       the same transaction.
  2. Create a lightweight singleton cache service `SavedProjectsStore` (in
     `packages/MostaqlK.Maui.Shared/Services/` or
     `runtime/MostaqlK.Runtime/Services/`, registered in `MauiProgram.cs`)
     holding an in-memory `HashSet<SourceProjectId>` hydrated once at startup
     (plus a one-time idempotent migration importing any existing entries from
     legacy `Preferences.Default["mostaqlk-saved"]` into SQLite and clearing
     that key) and raising `event Action? Changed;`:
     - `IsSaved(SourceProjectId)` -> O(1) lock-free memory lookup (zero disk
       I/O or JSON parsing during `CollectionView` scroll!).
     - `ToggleAsync(SourceProjectId)` /
       `SetSavedAsync(SourceProjectId, PlainBool)` -> updates in-memory set
       optimistically, persists via `ISavedProjectRepository`, and raises
       `Changed`.
  3. Delete `apps/mobile/Features/More/Views/SavedStore.cs` (with user
     confirmation) and update `ProjectFeedCardView`, `ProjectsPage`,
     `ProjectDetailsPage`, `SavedPage`, and `MorePage` to inject and observe
     `SavedProjectsStore`.

#### Task 2.3 — Extend `UserProfile` & `UserProfileRepository` for `DisplayName`, `Headline`, `Bio`, & `Username`

- **Problem:**
  - `ProfilePage.cs:34-36`, `ProfileEditPage.cs:33-35`, and
    `OnboardingPage.cs:40-41` duplicate `local_profile_display_name:*`,
    `local_profile_headline:*`, and `local_profile_bio:*` in raw
    `Preferences.Default`, invisible to `UserProfile`,
    `ProfileCompletenessEngine`, and `MostaqlProfileRead`.
- **Exact Implementation:**
  1. Add nullable `DisplayName` (`NonEmptyString?`), `Headline`
     (`NonEmptyString?`), and `Bio` (`NonEmptyString?`) properties to
     `capabilities/MostaqlK.Capabilities/Models/UserProfile.cs` (strictly
     `MostaqlK.Types` — zero raw CLR strings per `TypingTiersGate`).
  2. Update
     `runtime/MostaqlK.Runtime/Infrastructure/Database/UserProfileRepository.cs`
     `GetAsync` and `UpsertAsync` to read/write `display_name`, `headline`,
     `bio` alongside `username`.
  3. Add a one-time idempotent migrator at startup (or on first
     `ProfileEntryViewModel.LoadAsync`) that imports any non-empty
     `local_profile_display_name:{source}`, `local_profile_headline:{source}`,
     `local_profile_bio:{source}` values from `Preferences.Default` into
     `user_profile` when the DB columns are null, then removes those legacy
     preference keys.
  4. Remove all `LocalNameKeyPrefix` / `LocalHeadlineKeyPrefix` /
     `LocalBioKeyPrefix` constants and `Preferences.Default` calls from
     `ProfilePage.cs`, `ProfileEditPage.cs`, and `OnboardingPage.cs`.

#### Task 2.4 — Add Missing Repository Queries Needed by Mobile UI

Add the following typed methods in
`runtime/MostaqlK.Runtime/Infrastructure/Database/` (following `/typing` Tiers
and `Result<T>` contracts):

1. **`IProjectRepository` / `ProjectRepository`:**
   - `Task<Result<PlainBool>> ResetEnrichmentToPendingAsync(SourceProjectId
     projectId, CancellationToken ct = default)` — resets
     `projects.enrichment_status = 'Pending'`, clears
     `enrichment_error`/`enrichment_error_at`, and resets
     `discovery_backlog.status = 'pending', retry_count = 0` inside a single
     `DbWriteContext` transaction (for Retry Enrichment).
   - `Task<Result<PlainBool>> MarkAsUnreadAsync(SourceProjectId projectId,
     CancellationToken ct = default)`
     — sets `is_unread = 1` (plus `SourceFeedStore.ApplyOptimisticUnread` for
     swipe actions).
   - `Task<Result<NonNegativeInt>> CountDiscoveredSinceAsync(SourceId source,
     UtcTimestamp sinceUtc, CancellationToken ct = default)` — computes real
     rolling discovery rate (e.g., last 24h / last 1h) for `HomePage` &
     `PipelineRadarSheet`.
   - `Task<Result<IReadOnlyList<ProjectSummary>>> GetByOwnerAsync(SourceId
     source, OwnerId ownerId, PositiveInt limit, CancellationToken ct =
     default)` — backs Owner Project History on `ProjectDetailsPage`.
   - `Task<Result<IReadOnlyList<ProjectSummary>>> GetRecentPageAsync(SourceId
     source, PositiveInt limit, NonNegativeInt offset, CancellationToken ct =
     default)` — backs pagination/load-more beyond the 100-row cap.
   - Update `ClearAllAsync()` (or add `ClearAllLocalDataAsync()`) to also clear
     `discovery_backlog`, `saved_projects`, `project_bidders`, `owners`, and
     `performers` inside one transaction so cleared data never resurrects from
     `discovery_backlog` on restart!
2. **`IOwnerRepository` / `OwnerRepository`:**
   - `Task<Result<Owner?>> GetByIdAsync(SourceId source, OwnerId ownerId,
     CancellationToken ct = default)`.
3. **`IProfileSnapshotRepository` / `ProfileSnapshotRepository`:**
   - `Task<Result<ProfileSnapshot?>> GetLatestAsync(SourceId source,
     CancellationToken ct = default)`
     — returns the most recent crawl attempt (ok OR failed) so `ProfilePage`
     can display `CrawledAt` and failed crawl `ErrorKind` (`waf_challenge`,
     `session_expired`, `not_found`, `network`, `parse_empty`).
4. **`FtsQueryService`
   (`runtime/MostaqlK.Runtime/Infrastructure/Database/SearchIndex/FtsQueryService.cs`):**
   - Add overload
     `SearchAsync(SourceId? source, PlainString query, PositiveInt? limit =
     null, NonNegativeInt? offset = null, CancellationToken ct = default)`
     where `source == null` searches across **all enabled sources** and returns
     total/has-more metadata so `SearchPage` supports cross-source search and
     load-more.

---

### Phase 3 — Settings Unification, Live `IAuthorityBus` Propagation & Session Cookie UI

#### Task 3.1 — Purge All 8 Rogue Keys & Rebind `MorePage.cs` to `SettingsViewModel` / Canonical `SettingsKeys`

- **Problem
  (`apps/mobile/Features/More/Views/MorePage.cs:44-51, 103-141, 220-260,
  715-774`):**
  - Deletes/replaces all 8 dead invented keys:
    1. `ScanQueryKey` (`"mostaqlk-scan-query"`) → **Replace with
       `SettingsKeys.QueryParams`** (`PerSource`, URL query text/facet editor,
       applied live to `ActivePipeline.Poll.QueryParams`).
    2. `SafeScanKey` (`"mostaqlk-safe-scan"`) → **Replace with
       `SettingsKeys.SafeRequests`** (`Global`, applied live via
       `TokenBucketRateLimiter.Reconfigure`).
    3. `IncludeAssetsKey` (`"mostaqlk-include-assets"`) → **Replace with
       `SettingsKeys.IncludeAssets`** (**`PerSource`** — NOT Global!, applied
       live to `ActivePipeline.Enrichment.DownloadAssets`).
    4. `InstantAlertsKey` (`"mostaqlk-ntf-instant"`) & `NewProjectAlertsKey`
       (`"mostaqlk-ntf-new"`) → **Replace with
       `SettingsKeys.EnableSourceNotifications`** (`PerSource`,
       `"تنبيهات هذه المنصة"`, applied live via
       `IAuthorityBus.Publish(new NotificationPolicyChanged(activeSource,
       PlainBool.From(!enabled)))`)
       - real `SettingsKeys.NotificationGroupingEnabled` (`Global`).
    5. `FailAlertsKey` (`"mostaqlk-ntf-fail"`) & `DailyAlertsKey`
       (`"mostaqlk-ntf-daily"`) → **REMOVE both dead toggles** (no backend
       notification channels exist for enrichment-failure alerts or daily
       digests; do not leave fake toggles in UI!).
    6. `HideScoresKey` (`"mostaqlk-hide-scores"`) → **REMOVE** until
       `WinnabilityEngine` computes real scores (D44), so Settings doesn't
       expose a switch that controls nothing.
- **Exact Implementation:**
  - Inject `SettingsViewModel` (already registered in
    `apps/mobile/MauiProgram.cs:382`) OR refactor `MorePage` to delegate every
    setting read/write/validation/live-apply through `SettingsViewModel`
    (calling `settingsVm.RefreshForActiveSource()` whenever `ActiveSource`
    changes or on `OnAppearing`).
  - Keep `MorePage`'s native mobile visual design (grouped cards,
    `SmoothToggleSwitch`, native sheets), while sourcing EVERY label, default,
    scope, min/max validation, and live mutation from `SettingsViewModel` +
    `SettingsCatalog` + `SourceContributionRegistry`!

#### Task 3.2 — Fix RPM Safe Ranges, Poll Interval Clamping, & Multi-Pipeline Global Propagation

- **Problem:**
  - `MorePage.cs:130, 138, 721-722` offers `[30, 60, 120]` req/min and falls
    back to `60`, violating Mostaql's default `2` RPM and Nafezly's hard
    ceiling `MaxRequestsPerMinute = 6` (Cloudflare 429/1015!).
  - `MorePage.cs:113` sets `PollIntervalSeconds` without
    `descriptor.ClampPollInterval(...)` (violating Nafezly's 60s minimum floor).
  - `SettingsViewModel.ApplyPollSettings()` (`SettingsViewModel.cs:1398-1416`)
    and `ApplyWorkerSettings()` (`:1433-1437`) only update
    `CurrentActivePipeline`, NOT all pipelines in
    `SourcePipelineOrchestrator.All`, when a **Global** (`System`) setting
    (`PollIntervalSeconds`, `SafeRequests`, `MaxConcurrentDetailFetches`)
    changes!
- **Exact Implementation:**
  1. In
     `packages/MostaqlK.Maui.Shared/Features/Settings/ViewModels/SettingsViewModel.cs`:
     - Resolve `SourcePipelineOrchestrator` via
       `_services.GetService<SourcePipelineOrchestrator>()` so:
       - `ApplyPollSettings()` updates `PollIntervalSeconds` (clamped via

         **each** `pipeline.Descriptor.ClampPollInterval(...)`) and
         `SafeRequests`
         (`pipeline.Limiter.Reconfigure(pipelineRpm, SafeRequests)`) across
         **all** pipelines in `orchestrator.All`, while updating `QueryParams`
         and `RequestsPerMinute` (clamped via
         `ActiveDescriptor.ClampRequestsPerMinute(...)`) ONLY on the active
         pipeline.
       - `ApplyWorkerSettings()` calls
         `pipeline.Pool.Reconfigure(MaxConcurrentDetailFetches)` across **all**
         pipelines in `orchestrator.All`.
       - `ApplyGroupingSettings()` updates singleton `NotificationGrouper`
         (`Enabled`, `Mode`, `AfterMinutesThreshold`/`AfterCountThreshold`);
         when disabling grouping (`Enabled = false`), flush any buffered
         pending notifications via `_grouper.FlushNow()` so items don't strand
         in memory.
  2. In `MorePage.cs`:
     - Replace hardcoded RPM segments `[30, 60, 120]` with descriptor-safe
       options derived from `ActiveDescriptor.DefaultRequestsPerMinute` and
       `ActiveDescriptor.MaxRequestsPerMinute` (e.g., numeric stepper/picker
       bounded `1 .. MaxRequestsPerMinute`, or safe presets filtered by
       `<= descriptor.MaxRequestsPerMinute`), defaulting to
       `descriptor.DefaultRequestsPerMinute`.
     - Clamp Poll Interval display/selection against
       `ActiveDescriptor.MinSafePollIntervalSeconds` and display an honest hint
       when the active source clamps a lower global cadence (e.g.,
       `"نفذلي يطبّق حدًا أدنى 60 ثانية"`).
     - Use `DeferredPreferences.SetScoped(...)` (never synchronous UI-thread
       `_settings.Set*`).

#### Task 3.3 — Surface Missing Real Settings & Source Contributions on Mobile

Add clean mobile rows in `MorePage.cs` (grouped under System, Active Platform,
Notifications, Background Service, and Data):

1. **System / Notifications:**
   - `SettingsKeys.GroupingMode` (`EndOfMinute` / `AfterMinutes` /
     `AfterCount`) via native action sheet/picker +
     `SettingsKeys.GroupingThreshold` (shown when mode != `EndOfMinute`).
   - `SettingsKeys.RememberLastSource` (`"تذكر آخر منصة مفتوحة"`).
2. **Active Platform (`SourceContributionRegistry` — source-blind, zero
   source-id `if`s!):**
   - `SettingsKeys.QueryParams` (`"معاملات الفحص"` — opens source facets sheet
     / custom query editor).
   - `SettingsKeys.IncludeAssets` (`"تنزيل مرفقات المشاريع"`, PerSource).
   - `SettingsKeys.EnableSourceNotifications` (`"تنبيهات هذه المنصة"`,
     PerSource).
   - Dynamically render contributed toggles from
     `SourceContributionRegistry.SettingsContribsFor(activeSource)` (honoring
     `VisibilityFlag` via `SettingsCatalog.Compose`), which automatically
     surfaces:
     - `MostaqlSettingsKeys.WafBootstrapEnabled`
       (`"تجاوز حماية الموقع تلقائيًا"`, `HasTokenMint`) on Mostaql.
     - `NafezlySettingsKeys.EnrichmentRetryEnabled`
       (`"إعادة محاولة إثراء نفذلي"`) on Nafezly.
3. **Platform Enablement (`MorePage.cs:254, 777-815` +
   `PlatformsManagerSheet.cs`):**
   - Change the `"المنصات"` row in `MorePage.cs:254` to open

     **`IMobileSheetService.ShowPlatformsManagerAsync(...)`** (NOT
     `SourceSwitcherSheet`!).
   - In `apps/mobile/UI/Sheets/PlatformsManagerSheet.cs:113-154`:
     - Bind `PlatformEnablement.LockedSource` to visually disable/lock the
       switch of the sole remaining enabled platform.
     - On toggle success, verify whether `PlatformEnablement.TrySetEnabled`
       already publishes `SourceEnablementChanged` on `IAuthorityBus` (if not,
       publish it cleanly once — never double-publish!), call
       `IMobileBackgroundPollController.EnsureSynced()`, and refresh `MorePage`
       counts.
     - Fix the typo `"غير مرقّبة"` (`PlatformsManagerSheet.cs:73, 99`) →
       `"متوقفة"`, and reflect real paused state when global polling is off.
4. **Mobile Background Execution Section (`IMobileBackgroundPollController`):**
   - Expose current mode (`SideloadPersistent` vs `StoreCompliant` via
     `SettingsKeys.MobileBackgroundMode` -> `controller.SetMode(...)`) on
     Android (respecting `controller.Capabilities`).
   - Show battery-optimization exemption row on Android when
     `!controller.IsBatteryOptimizationIgnored` calling
     `controller.RequestBatteryOptimizationExemptionAsync()`.
   - Show warning banner + `"استئناف"` CTA if
     `SettingsKeys.MobileBackgroundUserStopped == true`.

#### Task 3.4 — Build Native Session Cookie Management Sheet (`SessionCookieSheet`)

- **Problem:** `ICookieStoreProvider` / `CookieStore` +
  `DesktopSecretProtector` (Android Keystore / iOS Keychain AES-256-GCM) are
  fully implemented and initialized at startup (`MauiProgram.cs:267-269, 388`),
  but **zero mobile UI exists** to upload, paste, inspect, or clear session
  cookies.
- **Exact Implementation:**
  1. Add `Task ShowSessionCookieAsync(SourceId source)` to
     `IMobileSheetService` (`apps/mobile/UI/Sheets/IMobileSheetService.cs`) and
     implement `SessionCookieSheet.cs` over `Plugin.Maui.BottomSheet`
     (`MobileSheetHost`).
  2. Wire directly to `ICookieStoreProvider.For(source)` (or
     `SettingsViewModel` cookie commands):
     - Display status (`HasCookie`, `CookieCount`,
       `UpdatedAtUtc.ToLocalTime()`), descriptor-driven placeholder
       (`descriptor.SessionCookieName`).
     - Action 1: **Upload Netscape `.txt` cookie file** via
       `FilePicker.Default.PickAsync(...)` →
       `cookieStore.SaveFromFileContentAsync(PlainString.From(text))`.
     - Action 2: **Paste cookie header / value** via `AppEditor` + Save button
       → `cookieStore.SaveFromFileContentAsync(...)` (which delegates to
       `CookieParser` with domain filtering).
     - Action 3: **Clear / Unlink session** (with confirmation) →
       `cookieStore.ClearAsync()` (which publishes `SessionCookiesInvalidated`
       on `IAuthorityBus` so active HTTP jars evict stale headers immediately).
     - Never log or display raw cookie values in toasts or diagnostics!
  3. Surface entry points to `ShowSessionCookieAsync(activeSource)` from:
     - `MorePage` under Active Platform (`"ملف الجلسة (Cookies)"`, showing
       connected/disconnected status badge), AND
     - `ProfilePage` Session Status Card & `"تحتاج جلسة فعّالة"` gap pills
       (Phase 6.1).

#### Task 3.5 — Fix "Clear Local Data" & Refresh All `MorePage` Toggles on Source Change

- **Problem (`apps/mobile/Features/More/Views/MorePage.cs:695-700, 818-878`):**
  - `ConfirmClearLocalDataAsync` calls `_projects.ClearAllAsync()` and
    `SavedStore.Clear()`, leaving `SourceFeedStore`, `MobileChromeViewModel`,
    `NotificationDispatcher`, `GlobalAppStatusService`,
    `DiscoveryQueue`/`InFlightTracker`, `discovery_backlog`, and attachments on
    disk stale/populated.
  - All 8 `SmoothToggleSwitch` controls built in `BuildBody()` discard their
    field references and never re-sync on `OnAppearing` or `ActiveSource`
    change.
- **Exact Implementation:**
  1. In `ConfirmClearLocalDataAsync`:
     - Call `_projects.ClearAllAsync()` (now clearing `projects`,
       `project_skills`, `assets`, `projects_fts`, `saved_projects`,
       `discovery_backlog`, `owners`, `performers`, `project_bidders` inside
       one transaction).
     - Call `_savedStore.ClearCache()` + delete downloaded attachment files
       under `AppPaths.AttachmentsDirectory` (best-effort with
       `[ErrorOutcome(Handled)]`).
     - Add `INotificationDispatcher.ClearHistory()` (clears `_history`, resets
       `_globalStatus.ResetUnreadNotificationCount()`, raises `HistoryChanged`)
       and invoke it.
     - Refresh `SourceFeedStore` for EVERY registered source
       (`foreach (var src in _registry.All) await
       _feedStore.RefreshAsync(src.Id);`),
       reset `GlobalAppStatusService` today counts to 0, and sync
       `MobileChromeViewModel` badges (`UnreadProjectsCount = 0`,
       `UnreadNotificationsCount = 0`).
     - State clearly in confirmation sheet copy what is cleared (projects,
       bookmarks, attachments, notifications — preserving settings, profile,
       and cookies).
  2. Retain field references (or bind via `SettingsViewModel`) for EVERY
     toggle/picker/stat row in `MorePage` so `RefreshDynamicState()` and
     `OnActiveSourceChanged()` re-sync every control cleanly.

---

### Phase 4 — Mobile Chrome, Home Dashboard & Pipeline Sheets

#### Task 4.1 — Wire `MobileChromeViewModel`, `MobileAppBar`, and `MobileBottomNav` to Real Backend

- **Files:**
  - `apps/mobile/Features/Home/ViewModels/MobileChromeViewModel.cs`
  - `apps/mobile/UI/Chrome/MobileAppBar.cs`
  - `apps/mobile/UI/Chrome/MobileBottomNav.cs`
  - `apps/mobile/UI/Chrome/MobileBackBar.cs`
  - `apps/mobile/MauiProgram.cs`
- **Exact Implementation:**
  1. Inject `IProfileAvatarStore`, `IUserProfileRepository`, `SourceFeedStore`,
     `SourcePipelineOrchestrator`, and `INotificationDispatcher` into
     `MobileChromeViewModel` (all singletons already registered in
     `MauiProgram.cs`).
  2. **Real Avatar & Initials:**
     - Delete dead key `"mostaqlk-me-variant"` and hardcoded `"أع"`
       (`MobileChromeViewModel.cs:105, 124-129`).
     - Expose `string? AvatarPhotoPath` resolved from
       `_avatarStore.TryGetPhotoPath(_globalStatus.ActiveSource)`.
     - Compute `AvatarInitials` asynchronously from
       `IUserProfileRepository.GetAsync(activeSource)`
       (`DisplayName ?? Username`) through
       `ArabicNameFormatter.GetInitials(...)` (fallback `""` -> render user
       icon glyph `FaGlyph.User`, NEVER `"أع"` or `"me_avatar.png"`).
     - Expose `void NotifyAvatarChanged()` so `ProfilePage`/`ProfileEditPage`
       trigger immediate chrome refresh after photo pick/clear or display-name
       edit.
     - In `MobileAppBar.cs:82-89`, replace hardcoded `Source = "me_avatar.png"`
       with `ImageSource.FromFile(vm.AvatarPhotoPath)` when
       `!string.IsNullOrWhiteSpace(vm.AvatarPhotoPath)` and
       `File.Exists(vm.AvatarPhotoPath)`, otherwise show initials circle or
       user icon.
     - Bind `avatarOnlineDot` (`MobileAppBar.cs:110`) to a real status (visible
       & green only when `PollingActive && !ActivePlatformDisabled`, hidden or
       warning when paused/disabled — never permanently green!).
  3. **Real Polling State (Zero Race, Correct Default):**
     - Change `PollingActive` default (`MobileChromeViewModel.cs:89, 120`) from
       `true` to derive from live `ActivePipeline`
       (`!poll.IsPaused.Value && poll.PlatformEnabled.Value`), with fallback
       `_settings.GetGlobal(SettingsKeys.IsPollingActive, false)` (matching
       `SourcePipelineOrchestrator.StartAll:115`).
     - Add `SetPollingActive(bool isActive)` called directly by
       `MobilePollingController` (eliminating the `DeferredPreferences` race).
  4. **Unified Active-Source Badges Across All Tabs:**
     - Subscribe `MobileChromeViewModel` to `SourceFeedStore.SnapshotUpdated`
       -> when `snapshot.Source == ActiveSource`, set
       `UnreadProjectsCount = snapshot.Counts.Unread.Value` (so switching
       sources on `MorePage` immediately updates the Projects bottom-nav
       badge!).
     - Subscribe `MobileChromeViewModel` to
       `INotificationDispatcher.HistoryChanged` -> compute
       `UnreadNotificationsCount = _dispatcher.RecentHistory.Count(p =>
       p.Source == ActiveSource && p.IsUnread.Value)` (active-source scoped,
       eliminating the split-brain fight between `RefreshSource()` and
       `NotificationsPage`!).
     - Call `RefreshAvatar()`, `RefreshPolling()`, and badge recomputation
       inside `RefreshSource()`.
  5. **UI-Thread Safety:**
     - Marshal all UI property mutations inside `MobileAppBar`
       (`OnPaletteOrThemeChanged`, `OnViewModelPropertyChanged`) and
       `MobileBottomNav` (`OnViewModelChanged`, `RefreshAppearance`) via
       `MainThread.BeginInvokeOnMainThread` when `!MainThread.IsMainThread`.
     - Replace raw `"//MainWindowPage"` in `MobileBackBar.cs:193` with
       `AppRoutes.MainWindow.Primitive.Value`.

#### Task 4.2 — Wire `HomePage.cs` Completely to Real Pipeline & Repository Data

- **File:** `apps/mobile/Features/Home/Views/HomePage.cs`
- **Exact Implementation:**
  1. **Power Card State & Clamped Cadence
     (`lines 590-602, 677, 686-707, 792-807`):**
     - Route `TogglePolling()` through Task 1.4's
       `MobilePollingController.SetPollingActiveAsync(!IsPollingRunning)` (all
       pipelines + `IMobileBackgroundPollController` + direct chrome sync).
     - Compute `IsPollingRunning` as
       `!_activePipeline.Poll.IsPaused.Value &&
       _activePipeline.Poll.PlatformEnabled.Value`.
     - Observe `IsPlatformDisabled`, `IsScanning`, `LastScanFailed`,
       `LastScanErrorMessage`, `LastScanFixMessage` in `OnStatusChanged`:
       - When `IsPlatformDisabled`: show disabled state banner with tap action
         opening `PlatformsManagerSheet`.
       - When `LastScanFailed`: surface `LastScanErrorMessage` /
         `LastScanFixMessage` honestly in the status subtitle (warning/danger
         dot).
       - When `IsScanning`: show subtle scanning indicator.
     - Compute displayed cadence with
       `descriptor.ClampPollInterval(PollIntervalSeconds.From(PlainInt.From(_settings.GetGlobal(SettingsKeys.PollIntervalSeconds, SourceCadence.DefaultPollIntervalSeconds.Value))))` (matching `ProjectFeedViewModel.RefreshHeaderStatus:950-953`). <!-- markdownlint-disable-line MD013 -->
     - Add a lightweight 15-second `IDispatcherTimer` routed through

       **`TickerGuard.Run`** (started on `OnAppearing`, stopped on
       `OnDisappearing` / `Unloaded`) solely to keep
       `ArabicRelativeTime.Since(lastScanAt)` fresh while Home is visible.
  2. **Honest Discovery Rate (`lines 775-777`):**
     - Replace
       `_globalStatus.LastScanNewCount.Value * 3600.0 / intervalSeconds` with a
       real rolling query:
       `IProjectRepository.CountDiscoveredSinceAsync(source,
       UtcTimestamp.From(UtcInstant.Now().AddHours(-24)))` (displaying e.g.
       `"{count24h / 24.0:0.#}/ساعة"` or `"{countLastHour}/ساعة"` from a 1-hour
       window — stable, DB-backed, never oscillating to 240/ساعة on a single
       hit).
  3. **Pull-to-Refresh Without Clobbering `ProjectsPage`'s Search
     (`lines 620-675, 826-857, 1194-1208`):**
     - In `OnPullToRefresh()`, call `_activePipeline.Poll.RequestCheckNow()`
       (if polling enabled and online) AND refresh latest projects.
     - Read the top 2 latest projects directly via
       `_projectRepository.GetRecentAsync(source,
       PositiveInt.From(PlainInt.From(2)))`
       (or check `snapshot.Query is null` before reading
       `SourceFeedStore.Peek`) so `HomePage` NEVER renders or overwrites
       `ProjectsPage`'s active FTS search snapshot in `SourceFeedStore`.
  4. **Latest Project Cards & Read Persistence (`lines 1007-1192, 1248-1269`):**
     - Format budget via `BudgetFormatter.Format(...)` with
       `ISourceDescriptor.CurrencySuffix` and `CurrencyPlacement`, and set
       `FlowDirection` via `DetailSchemaRenderer.MoneyNeedsLtr` (never
       hardcoded LTR).
     - Use `EnrichmentBadgeStyle` for `Pending` / `Failed` / `Enriched` badges
       (never hardcoded `"فشل الجلب"`).
     - In `OpenProjectAsync`: mark the tapped project as read via
       `_feedStore.ApplyOptimisticRead(source, projectId)` +
       `IProjectRepository.MarkAsReadAsync(...)` before navigating via
       `AppRoutes.ProjectDetails(source, projectId)`.

#### Task 4.3 — Wire `PipelineRadarSheet.cs` to Full `PipelineDashboardViewModel`

- **File:** `apps/mobile/UI/Sheets/PipelineRadarSheet.cs`
- **Exact Implementation:**
  1. Fix stat card #3 (`line 85`): rename label from `"معدل الاكتشاف"` to
     `"حد الطلبات"` for `RateLimitText` (or add a separate real discovery-rate
     metric from `CountDiscoveredSinceAsync`), and display queue as
     `"{QueueCountText} / {QueueCapacityText}"` plus `OldestQueuedText`.
  2. Bind and render `viewModel.Workers`
     (`ObservableCollection<PipelineWorkerRow>`): render compact worker cards
     showing `Title`, colored status dot (`State`), `StateText`,
     `ProjectTitle`, and live `ElapsedText` (updated automatically by
     `viewModel.Start()`).
  3. Bind and render scan telemetry: `IsScanning`, `LastScanCompletedAt`
     (`ArabicRelativeTime.Since`), and `HasScanError` (`LastScanErrorMessage` +
     `HasScanFix` `LastScanFixMessage`).
  4. Bind header source chip reactively (not frozen once at constructor) and
     add a `"فحص الآن"` button calling `_activePipeline.Poll.RequestCheckNow()`.
  5. Wire `PipelineRadar.SelectionChanged` / `FocusedWorkerChanged` to
     highlight the tapped worker row below the radar dial.

#### Task 4.4 — Harden `SourceSwitcherSheet.cs`

- **File:** `apps/mobile/UI/Sheets/SourceSwitcherSheet.cs`
- **Exact Implementation:**
  1. Inject `PlatformEnablement`, `GlobalAppStatusService`, and
     `IProjectRepository`:
     - Show disabled badge (`"متوقفة"`) when
       `!enablement.IsEnabled(descriptor.Id).Value` and warning dot when
       `globalStatus.StatusFor(descriptor.Id).LastScanFailed.Value`.
     - When `feedStore?.Peek(id)` is `null`, load real unread count
       asynchronously from `IProjectRepository.CountTrackedAsync(id)` and
       update the tile's unread badge on `MainThread` (instead of permanently
       showing `0`).
  2. Guard the row tap handler (`lines 179-184`) with a single-flight
     `_isSelecting` boolean and `try/catch` (`[ErrorOutcome(Handled)]`) so
     rapid double-taps cannot double-dismiss or throw unhandled `async void`
     exceptions.

---

### Phase 5 — Projects Feed, Filters, Project Details, Search, Notifications & Saved

#### Task 5.1 — Wire `ProjectsPage.cs`, `ProjectFeedCardView.cs`, and `ProjectFiltersSheet.cs` to Real Facets & Feed Controls

- **Files:**
  - `apps/mobile/UI/Sheets/ProjectFiltersSheet.cs`
  - `apps/mobile/UI/Sheets/IMobileSheetService.cs`
  - `apps/mobile/Features/Projects/Views/ProjectsPage.cs`
  - `apps/mobile/Features/Projects/Views/Components/ProjectFeedCardView.cs`
- **Exact Implementation:**
  1. **Real Descriptor-Driven Filters (`ProjectFiltersSheet` +
     `ProjectFeedViewModel`):**
     - Pass `ProjectFeedViewModel.FilterDescriptor` (`ISourceDescriptor`) and
       `ProjectFeedViewModel.FilterStoredQuery` into `ProjectFiltersSheet`
       (mirroring Desktop `FilterModal.cs:242-389` +
       `MainWindowWindowsLayout.xaml.cs:99-128`).
     - Render real per-source `ISourceDescriptor.FilterFacets` (Mostaql's 9
       categories; Nafezly's 7 specialties + pricing range) pre-filled via
       `descriptor.ParseFacetSelection(storedQuery)`. On Apply, call
       `_viewModel.ApplyFilterSelection(selectedFacets)` which persists
       `SettingsKeys.QueryParams` via `DeferredPreferences.Set`, updates
       `CurrentPoll.QueryParams`, and triggers refresh!
     - Keep client-side quick filters (`UnreadOnly`, `MinBudget`, `MaxBudget`,
       and add a real **Sort** picker: الأحدث اكتشافاً / الأعلى ميزانية / الأقل
       عروضاً) clearly separated from server/polling facets.
     - Replace hardcoded `"نطاق الميزانية ($)"` (`ProjectFiltersSheet.cs:41`)
       with `descriptor.CurrencySuffix` (`$"نطاق الميزانية ({currency})"`), and
       normalize inputs via `TextNormalization.ToAsciiDigits` before
       `decimal.TryParse` so Arabic-Indic digits (`٠-٩`) work seamlessly.
     - **Remove or hide `HighScoreOnly`** (`ProjectFiltersSheet.cs:32-37`,
       `ProjectsPage.cs:641-644, 853-857`) until `WinnabilityEngine.Evaluate`
       computes real sub-scores (honest capability gating — zero 0-result
       traps).
  2. **Feed State & Source-Switch Sync (`ProjectsPage.cs`):**
     - In `OnGlobalStatusPropertyChanged` (`lines 504-515`), clear
       `_searchBox.Text = string.Empty` and reset source-specific client
       filters when `ActiveSource` changes.
     - Fix `OnSearchCompleted` (`line 544`) double-fire (don't call
       `_searchBox.FlushImmediate()` when `DebouncedEntry.OnCompleted` already
       flushed it).
     - In `RefreshFeedAsync` (`lines 577-611`), short-circuit when
       `_isOffline && _viewModel.Projects.Count == 0` instead of calling
       `_viewModel.RefreshAsync()` offline.
     - Replace manual `MarkCardReadOptimistic` (`lines 717-743`) with
       `_viewModel.SelectProjectAsync(card)` so whole-store `UnreadCount`
       (`snapshot.Counts.Unread`) is decremented accurately instead of
       overwritten by the 100-row slice count.
     - Make `_disabledBanner` (`lines 784-788`) tappable to open
       `IMobileSheetService.ShowPlatformsManagerAsync(...)`.
     - Subscribe `ProjectsPage` to `SavedProjectsStore.Changed` (Phase 2.2) to
       refresh visible card bookmark icons immediately on return from
       `ProjectDetailsPage`.
     - Wire `CollectionView.RemainingItemsThreshold` / Load More using
       `IProjectRepository.GetRecentPageAsync` (Task 2.4) when reaching the end
       of the 100-row window.
  3. **Card Parity (`ProjectFeedCardView.cs`):**
     - Bind `card.EnrichmentBadgeText` / `card.EnrichmentBadgeIcon` /
       `card.IsEnriching` (remove hardcoded `"تعذّر الإثراء"` / `"قيد التحليل"`
       at lines `496, 502`).
     - Render `card.ProposalCountText` (`ProposalFactLabel`), `card.Delivery`
       (when `card.ShowsDeliveryFact`), and `card.ClientMeta`.
     - Handle `card.IsProvisional` (shimmer placeholder) and on `card.IsBroken`
       wire a tappable retry button to `card.RetryCommand` (matching Desktop
       `ProjectCardWindowsLayout.xaml:72-117`).
     - Do not hide description/skills completely on read cards (render 1–2 line
       muted description + up to 3 skill chips + `+N` overflow badge).
     - Wire `SwipeView` read/unread dynamically: show `"مقروء"` when unread,
       `"غير مقروء"` (`MarkAsUnreadAsync`) when already read.
     - Replace `SavedStore.Has(...)` with O(1) in-memory
       `SavedProjectsStore.IsSaved(...)`.

#### Task 5.2 — Wire `ProjectDetailsPage.cs` & Fix Shared `ProjectDetailsViewModel.cs` Bugs

- **Files:**
  - `packages/MostaqlK.Maui.Shared/Features/Projects/ViewModels/ProjectDetailsViewModel.cs`
  - `packages/MostaqlK.Maui.Shared/Features/Projects/ViewModels/AttachmentItemViewModel.cs`
  - `capabilities/MostaqlK.Capabilities/Core/Sources/FieldCatalog.cs`
  - `apps/mobile/Features/Projects/Views/ProjectDetailsPage.cs`
- **Exact Implementation:**
  1. **Fix Shared `ProjectDetailsViewModel` Bugs (benefits Desktop + Mobile):**
     - Inject `SourcePipelineOrchestrator` (optional via DI, fallback to
       `_activePipeline`) into `ProjectDetailsViewModel` so
       `RetryEnrichmentAsync()` (`line 504`) calls
       `await _projectRepository.ResetEnrichmentToPendingAsync(sourceProjectId)`
       AND enqueues onto `_orchestrator.For(details.Source).Queue` (never the
       wrong source's queue!). Avoid toggling
       `Details = null; Details = details;` off the UI thread.
     - Fix `RebuildMetaSections()` / `RebuildDecisionStrip()` (`lines 772-865`)
       so `FieldKey.ProjectType` and `FieldKey.RenewalPeriod` (from
       `SectionKey.Project`) are rendered in `DecisionFacts` or
       `SchemaSections` instead of silently discarded!
     - Inject `IPerformerRepository` (already registered at
       `MauiProgram.cs:192`) into `ProjectDetailsViewModel`: after loading
       `ProjectBidder` rows via `IProjectBidderRepository.GetForProjectAsync`,
       hydrate resolved bidders (`IsResolvedIdentity == true`) with stored
       `Performer` metrics (`Rating`, `CompletedProjectsCount`,
       `CompletionRate`, `LivePresence`, `ProfileUrl`, `AvatarUrl`) into a
       dedicated `BidderItemViewModel` collection!
     - Expose `ClientMeta` (`ProjectDetails.ClientMeta`), `OwnerProfileUrl`,
       `OwnerAvatarUrl`, `OwnerRatingText`, `OwnerCompletedProjectsText`, and
       `OwnerRecentProjects` (loaded via Task 2.4
       `IProjectRepository.GetByOwnerAsync(details.Source, ownerId, 5)`,
       excluding the current project).
     - Add `FieldCatalog` entries for `Owner.CompletedProjectsCount` and
       `Owner.Rating` where appropriate so `OwnerStats` surfaces them cleanly.
     - In `AttachmentItemViewModel.ResolveAsync()` (`lines 119-143`), marshal
       `Launcher.Default.OpenAsync(...)` onto
       `MainThread.InvokeOnMainThreadAsync(...)`.
  2. **Wire `ProjectDetailsPage.cs` to Full Parity:**
     - **Mark read automatically on load:** Once `_viewModel.Details` loads and
       `Details.IsUnread.Value` is true, invoke `_viewModel.MarkAsReadAsync()`
       (updating SQLite + `SourceFeedStore.ApplyOptimisticRead` +
       `MobileChromeViewModel`).
     - **Live reload on enrichment completion:** Subscribe to
       `SourceFeedStore.SnapshotUpdated` /
       `GlobalAppStatusService.WorkerStateChanged` while on the page; when
       `Details.EnrichmentStatus != Enriched` and the worker finishes this
       `SourceProjectId`, reload `_viewModel.LoadAsync(...)` automatically.
     - **Fix Retry toast honesty (`lines 1143-1147`):** Only show
       `"أُعيدت جدولة تحديث تفاصيل المشروع"` when `RetryEnrichmentAsync()`
       actually enqueued (return `PlainBool` or inspect status).
     - **Attachments (`lines 1010-1078`):** Subscribe to each
       `AttachmentItemViewModel.PropertyChanged` (detached on rebuild/unload);
       render `item.Asset.RequiresAuth` lock icon, `item.IsDownloaded` check
       badge, `item.IsResolving` spinner, live `item.StatusMessage`, and action
       buttons for `item.ResolveCommand` (Download/Open), `item.BrowseCommand`
       ("تصفح"), and `item.RevealCommand` ("إظهار" when downloaded).
     - **Bidders (`lines 1080-1135`):** Render full bidder data: `DisplayName`,
       `"بلا معرّف"` badge when `!IsResolvedIdentity`, `BidAmount`,
       `DeliveredDays`, `State`, full expandable `BidText`, and hydrated
       `Performer` stats (`Rating`, `CompletedProjectsCount`, `CompletionRate`,
       `LivePresence`) + tap to open `ProfileUrl` via
       `Launcher.Default.OpenAsync` when present.
     - **Owner Card (`lines 850-953`):** Render `OwnerAvatarUrl` (fallback
       `ArabicNameFormatter.GetInitials`), `ClientMeta`, `OwnerRatingText`,
       `OwnerCompletedProjectsText`, tappable `"عرض ملف العميل"` when
       `OwnerProfileUrl` is present, and collapsible
       `"مشاريع أخرى لهذا العميل"` section (`OwnerRecentProjects`, each tapping
       into `ProjectDetailsPage`).
     - **Header, Clamp & Actions:**
       - Add `DiscoveredAtText` (`· اكتُشف ...`); remove duplicate
         `ProjectStatus` chip in Hero (already in `DecisionStrip`); use
         `_viewModel.EnrichmentBadgeText` / `_viewModel.EnrichmentBadgeIcon`
         instead of hardcoded strings (`lines 629-634`).
       - Align `SyncDescriptionClamp()` (`line 810`) clamp heuristic with
         actual `MaxLines = 5` (or set `MaxLines = 3` matching the VM check).
       - Add `"نسخ الرابط"` button (`Clipboard.Default.SetTextAsync(url)` +
         toast `"تم نسخ رابط المشروع"`).
       - In `ShareProjectAsync` (`lines 1199-1208`), remove the unconditional
         success toast (OS share sheet returns void on cancel — do not claim
         `"تمت مشاركة رابط المشروع"` unconditionally).
       - In `OpenOnSourceAsync` (`lines 1239-1250`), surface a toast on
         launcher failure instead of swallowing silently.
     - **Eliminate 8–10× Rebuild Storm (`lines 363-376`):** Coalesce
       `OnViewModelPropertyChanged` rebuilds with a single pending `MainThread`
       frame flag (`_renderQueued`), so `LoadAsync` triggers **one**
       `_bodyStack` build instead of 8–10!

#### Task 5.3 — Fix & Complete `SearchPage.cs`

- **File:** `apps/mobile/Features/Search/Views/SearchPage.cs`
- **Exact Implementation:**
  1. **Fix 3× Execution on IME Search & Double Clear (`lines 73, 199-211`):**
     - In `OnSearchCompleted`, do **NOT** call both
       `_searchBox.FlushImmediate()` AND `RunSearchAsync(query)` (since
       `DebouncedEntry.OnCompleted` already flushed). Guard `RunSearchAsync` by
       skipping if
       `_lastSubmittedQuery == normalizedQuery && _lastSubmittedSource == scope
       && !_hasError`.
     - In `ClearCommand`, cancel the pending debouncer inside
       `SearchInputBox.Clear()` so clearing doesn't re-fire
       `RunSearchAsync("")` 250ms later.
  2. **Cross-Source Scope & Recent Searches:**
     - Add a compact segmented chip bar below `_searchBox` allowing **`الكل`**
       (all enabled sources via Task 2.4
       `FtsQueryService.SearchAsync(source: null, ...)`) vs. **active source**
       (and individual enabled sources).
     - Persist last 8 recent search terms via a new `SettingKey`
       (`SettingsKeys.RecentSearchQueries`, Global) and render tappable
       recent-search pills + clear-history action in `ShowInitialHint()`
       (`lines 296-303`).
  3. **Read-State, Routes, Pluralization & Layout:**
     - When tapping a result (`lines 562-585`), mark read via
       `SourceFeedStore.ApplyOptimisticRead` +
       `IProjectRepository.MarkAsReadAsync`, update the row's `IsUnread` visual
       state, and navigate via
       `AppRoutes.ProjectDetails(item.Source, item.ProjectId)` (never
       hand-built strings).
     - Replace `"{ProposalCount} عروض"` (`line 604`) with
       `ArabicProposalParser.Format(...)` and fix `"{count} نتيجة"`
       (`line 272`) Arabic pluralization (1 نتيجة / نتيجتان / 3–10 نتائج / 11+
       نتيجة).
     - Change `ItemSizingStrategy.MeasureFirstItem` (`line 105`) to
       `ItemSizingStrategy.MeasureAllItems` so variable-height cards with
       descriptions/skills never clip.
     - Wire Load More / truncation footer when `results.Count == 50` using Task
       2.4 `offset`.

#### Task 5.4 — Fix `NotificationsPage.cs`, `NotificationCenterViewModel.cs` & `NotificationDispatcher.cs`

- **Files:**
  - `apps/mobile/Features/Notifications/Views/NotificationsPage.cs`
  - `packages/MostaqlK.Maui.Shared/Features/Notifications/ViewModels/NotificationCenterViewModel.cs`
  - `packages/MostaqlK.Maui.Shared/Services/NotificationDispatcher.cs`
  - `packages/MostaqlK.Maui.Shared/Services/GlobalAppStatusService.cs`
- **Exact Implementation:**
  1. **Fix Singleton Event-Handler Memory Leak (`NotificationsPage.cs`):**
     - Call `_viewModel.Dispose()` in `Unloaded` (and/or track disposal cleanly
       on page teardown) so every visit to `NotificationsPage` stops leaking a
       `NotificationCenterViewModel` subscribed to singleton
       `INotificationDispatcher` and `GlobalAppStatusService`.
  2. **Cold-Restart Hydration & Per-Source History Cap
     (`NotificationDispatcher.cs`):**
     - Raise in-memory cap from `MaxHistory = 10` globally to **per-source
       bounded buckets** (e.g., 25 per source) so high-volume activity on
       Nafezly never evicts Mostaql notifications!
     - On startup (or first `NotificationsPage` load when `_history` is empty
       for the active source), hydrate recent unread projects from
       `IProjectRepository.GetRecentAsync(source, 25)` filtered to
       `IsUnread == true` so `NotificationsPage` is **not empty after an app
       restart** when unread projects exist in SQLite!
     - Add `MarkItemAsRead(SourceProjectId)` and
       `MarkHistoryAsRead(SourceId source)` (source-scoped!) to
       `INotificationDispatcher` / `NotificationDispatcher`, plus
       `DecrementUnreadNotificationCount()` to `GlobalAppStatusService`, so
       marking notifications read on Mostaql never wipes Nafezly's unread
       notifications or desyncs the global counter.
  3. **Fix Tap, Mark-All, Pull-to-Refresh & Navigation
     (`NotificationsPage.cs`):**
     - In `OpenNotificationAsync` (`lines 363-396`):
       - Call `_notificationDispatcher.MarkItemAsRead(sourceProjectId)`,
         `SourceFeedStore.ApplyOptimisticRead(source, projectId)`, and
         `await _projectRepository.MarkAsReadAsync(sourceProjectId)`.
       - Do **NOT** call `_viewModel.SetInboxOpen(PlainBool.True)` right before
         `GoToAsync` (avoids synchronous `CollectionView` clear+rebuild thrash
         mid-navigation); instead make `NotificationItemViewModel.IsUnread`
         raise `PropertyChanged` (or update the single row's state on return).
       - Navigate via
         `AppRoutes.ProjectDetails(item.Source, item.Project.ProjectId)` (fixes
         missing `CultureInfo.InvariantCulture`).
     - In `MarkAllReadAsync` (`lines 220-242`): call source-scoped
       `MarkHistoryAsRead(activeSource)` AND
       `IProjectRepository.MarkAllAsReadAsync(activeSource)` +
       `SourceFeedStore.RefreshAsync(activeSource)` so read state persists
       across restarts.
     - In `_refreshView.Command` (`lines 125-136`): re-hydrate from
       `IProjectRepository` (unread rows) and trigger
       `_activePipeline.Poll.RequestCheckNow()` if online & running, instead of
       re-copying the same in-memory list.

#### Task 5.5 — Wire `SavedPage.cs` to SQLite `ISavedProjectRepository` / `SavedProjectsStore`

- **File:** `apps/mobile/Features/More/Views/SavedPage.cs`
- **Exact Implementation:**
  1. Replace `SavedStore` + `GetRecentAsync(source, 100)` (`lines 224-235`)
     with
     `ISavedProjectRepository.GetSavedSummariesAsync(selectedSourceFilter)` via
     `SavedProjectsStore`. This eliminates the 100-row cutoff and orphan badge
     mismatch permanently.
  2. Verify the fake score formula (`line 279`) and `scorePill`
     (`lines 480-499`) are removed (Task 0.2).
  3. Fix closed-status detection (`line 301`): instead of
     `state is "awarded" or "closed"`, derive closed status from
     canonical/source state vocabulary (`ISourceDescriptor` or `ProjectStatus`
     classifier covering Arabic `"مغلق"`, `"تم التوظيف"`, `"مكتمل"`, `"ملغي"`
     as well as English `"closed"`, `"awarded"`, `"completed"`).
  4. Add `RefreshView` (pull-to-refresh), optional source filter chips when
     bookmarks exist across `>= 2` platforms, a `"مسح الكل"` confirmation
     action, and move the RTL swipe-remove action to `RightItems` (matching
     `ProjectFeedCardView.cs:380`).
  5. Navigate via `AppRoutes.ProjectDetails(item.Source, item.ProjectId)` and
     mark read on open.

---

### Phase 6 — Profile, ProfileEdit, Onboarding & Info

#### Task 6.1 — Wire `ProfilePage.cs`, `ProfileEditPage.cs`, and Fix Shared `ProfileEntryViewModel.cs`

- **Files:**
  - `packages/MostaqlK.Maui.Shared/Features/Profile/ViewModels/ProfileEntryViewModel.cs`
  - `runtime/MostaqlK.Runtime/Services/Pipeline/SourcePipeline.cs` /
    `PollService.cs`
  - `apps/mobile/Features/Profile/Views/ProfilePage.cs`
  - `apps/mobile/Features/Profile/Views/ProfileEditPage.cs`
- **Exact Implementation:**
  1. **Unblock the Entire Profile-Scraping Pipeline (`Username` Field +
     On-Demand Crawl):**
     - Expose editable `Username` (`[ObservableProperty]`) on
       `ProfileEntryViewModel` and persist it in `BuildDraft()`
       (`ProfileEntryViewModel.cs:754-771`), accepting either a raw handle
       (`amr`) or full profile URL (`https://mostaql.com/u/amr`) normalized
       cleanly to the handle. Once `UserProfile.Username` is non-null,
       `MostaqlProfileRead.ReadOwnProfileAsync` (`MostaqlProfileRead.cs:46-57`)
       automatically activates!
     - Expose
       `Task<Result<ProfileSnapshot?>> SyncProfileNowAsync(CancellationToken
       ct)`
       on `SourcePipeline` / `PollService` (invoking `ProfileCrawlRunner`
       immediately on demand), wire a `SyncProfileCommand` on
       `ProfileEntryViewModel`, and read
       `IProfileSnapshotRepository.GetLatestAsync(source)` (Task 2.4) to
       surface last crawl timestamp (`CrawledAt`) and any failure `ErrorKind`
       (`waf_challenge`, `session_expired`, `not_found`, `network`,
       `parse_empty`) with actionable Arabic copy.
  2. **Fix Shared `ProfileEntryViewModel` Defects:**
     - **Thread safety (`lines 513-527, 639-648`):** Marshal all
       `ObservableCollection` (`Skills`, `Interests`, `MissingToEnter`,
       `MissingNeedsSession`, `SiteFacts`) mutations onto `MainThread` (remove
       `ConfigureAwait(false)` before UI collection updates or wrap in
       `MainThread.InvokeOnMainThreadAsync`).
     - **Nafezly session probe gate (`line 699`):** Remove the
       `descriptor.Capabilities.NeedsSessionForFullEnrichment.Value` gate when
       an `ISourceSessionProbe` exists and `cookieStore.HasCookie.Value` is
       true — so `NafezlySessionProbe` actually runs when a Nafezly cookie is
       stored!
     - **Interests editing:** Expose `AvailableInterests` (built from
       `SharedFilterVocabulary` / active descriptor facets) and
       `ToggleInterestCommand(ProfileTag)` on `ProfileEntryViewModel`,
       persisting into `UserProfile.Interests` and recomputing
       `SettingsKeys.QueryParams` on `SaveAsync()`.
     - **Identity fields:** Expose `DisplayName`, `Headline`, `Bio` backed by
       `UserProfile` (Phase 2.3) with fallback to scraped
       `ProfileSnapshot.FieldsJson` (`"name"`, `"title"`, `"bio"`) when
       user-entered values are empty!
     - **Save result contract:** Have `SaveAsync()` return `Task<PlainBool>`
       (or `Result<PlainBool>`) instead of relying on callers guessing failure
       from `_viewModel.IsDirty`.
     - **Single initials helper:** Replace `ProfileEntryViewModel.InitialsOf`,
       `ProfilePage.ExtractInitials`, `ProfileEditPage.ExtractInitials`, and
       `SourceRail.InitialsOf` with `ArabicNameFormatter.GetInitials(...)`.
  3. **Wire `ProfilePage.cs` Fully:**
     - Render `_viewModel.SiteFacts` (`HasSiteFacts`, `SiteFactsKickerAr`) from
       `profile_snapshots` (portfolio count, rating, reviews, completion rate).
     - Render `_viewModel.SessionLockHintAr` and wire a `"ربط الجلسة"` /
       `"إدارة الكوكيز"` CTA button on the session card opening
       `IMobileSheetService.ShowSessionCookieAsync(activeSource)` (Task 3.4).
     - Add a `"مزامنة الآن"` / pull-to-refresh action invoking
       `SyncProfileCommand` (showing last synced time or crawl error banner).
     - Render `_viewModel.StatusMessage` (`HasStatusMessage`) as an inline
       banner/toast (including avatar validation errors > 5 MB).
     - Render `ProfileEditCell.SubAr` (currency `"$"`, `"أيام"`) and
       `SourceHintAr` in `RenderFactsStrip()`.
     - Add a source switcher pill in the top bar (or make each platform row in
       `BuildPlatformRow` tappable to morph `ActiveSource` and reload
       `_viewModel.LoadAsync(tappedSource)`).
     - Make completeness gap pills interactive: `"يمكنك إكمالها الآن"` taps
       push `ProfileEditPage`; `"تحتاج جلسة فعّالة"` taps open
       `ShowSessionCookieAsync(activeSource)`.
     - Avatar tap opens a native bottom sheet with `"اختيار صورة"`
       (`ChoosePhotoCommand`) and `"حذف الصورة"` (`ClearPhotoCommand`, when
       photo exists) and calls `_chrome?.NotifyAvatarChanged()`.
     - Coalesce `OnViewModelPropertyChanged` (`lines 203-211`) to 1 `Render()`
       per frame instead of 21 rebuilds per load!
  4. **Wire `ProfileEditPage.cs` Cleanly:**
     - **Fix 8-second skeleton stall (`lines 455-484`):** Split
       `_viewModel.LoadAsync()` so UI unhides immediately once SQLite
       `UserProfile` + `ProfileSnapshot` load (`IsLoading == false`), while
       `ProbeSessionAsync` runs asynchronously in the background without
       blocking the edit form!
     - Add **Username / Profile Handle** input field (`_usernameField`) and

       **Interests chip selector** section (`_viewModel.AvailableInterests` +
       `ToggleInterestCommand`).
     - Remove shadow `Preferences.Default` writes; bind `_nameField`,
       `_headlineField`, `_bioField` directly to `_viewModel.DisplayName`,
       `Headline`, `Bio`, and check `bool saved = await _viewModel.SaveAsync()`
       before toasting success & popping (notify
       `_chrome?.NotifyAvatarChanged()` on save).
     - **Fix Availability control (`lines 556-590`):** Remove the conflicting
       binary `_availabilitySwitch` and keep ONLY the 3-option segmented chips
       (`"نعم"`, `"لا"`, `"بعد أسبوع"`) so UI state never contradicts itself.
     - **Fix Focus Chain & Premature Save (`lines 188-193`):** Set
       `_bioField.NextFocusTarget = _speedDaysField`, and remove
       `_speedDaysField.Completed += ... SaveAndCloseAsync()` (set
       `ReturnType = ReturnType.Done` to dismiss keyboard instead of submitting
       mid-form!).
     - Render `ProfileEditCell.SubAr` (`"$"` on budget chips) and
       `SourceHintAr`; surface avatar pick/clear errors via
       `_toastService.ShowAsync(_viewModel.StatusMessage)`; change fallback pop
       route (`line 1021`) from `"//MainWindowPage"` to `AppRoutes.Home`
       (`"//HomePage"`).

#### Task 6.2 — Fix `OnboardingPage.cs`, `OnboardingStateService.cs`, and `OnboardingViewModel.cs`

- **Files:**
  - `packages/MostaqlK.Maui.Shared/Services/Onboarding/OnboardingStateService.cs`
  - `packages/MostaqlK.Maui.Shared/Features/Onboarding/ViewModels/OnboardingViewModel.cs`
  - `apps/mobile/Features/Onboarding/Views/OnboardingPage.cs`
- **Exact Implementation:**
  1. **Fix Re-Entry from `MorePage` (`OnboardingStateService.cs:65-68`):**
     - Split first-run completion (`IsCompleted` preference latch + `Completed`
       event) from preference/profile application
       (`SaveSelectionsAsync(selectedInterests, displayName, headline)`).
     - When re-run after `IsCompleted == true`, STILL persist updated
       `UserProfile.Interests` (preserving existing
       skills/budget/availability/username!), update
       `SettingsKeys.QueryParams`, and push live `QueryParams` to running
       pipelines — just skip re-firing the first-run-only `Completed` startup
       latch!
  2. **Fix English Slugs Saved as Arabic Names
     (`OnboardingStateService.cs:79`):**
     - Pass localized `(Slug, LabelAr)` pairs (from `SharedFilterVocabulary` /
       `InterestChoiceItem`) so `UserProfile.Interests` stores
       `new ProfileTag(slug, labelAr)` instead of `new ProfileTag(slug, slug)`.
  3. **Multi-Source Query Propagation (`OnboardingStateService.cs:24, 91-94`):**
     - Inject `SourcePipelineOrchestrator` (optional, fallback to
       `_pollService`) and push the composed `SettingsKeys.QueryParams` to
       **every enabled source's** `pipeline.Poll.QueryParams` (respecting each
       source's facet translation via `OnboardingQueryComposer`).
  4. **Hydrate Existing Selections & Quick Profile on Re-Entry
     (`OnboardingViewModel.cs:237` + `OnboardingPage.cs`):**
     - Hydrate `InterestChoiceItem.IsSelected` from
       `IUserProfileRepository.GetAsync(activeSource)?.Interests` when opening
       Onboarding.
     - Pre-populate `_nameField` and `_headlineField` from
       `UserProfile.DisplayName` / `Headline` and persist them through
       `IUserProfileRepository` (Task 2.3) for all enabled sources (removing
       `local_profile_*` `Preferences.Default` writes).
  5. **UX, Concurrency & Hardware Back Safety (`OnboardingPage.cs`):**
     - Override `OnBackButtonPressed()`: when
       `!_onboardingState.IsCompleted.Value`, either step backward
       (`StepIndex > 0`) or block dismissal (`return true`) so Android Back
       cannot bypass mandatory first-run onboarding and leave the pipeline
       permanently unstarted!
     - Fix `JumpToStepAsync` (`lines 1025-1042`): set
       `_viewModel.IsTransitioning = true` inside
       `try { ... } finally { _viewModel.IsTransitioning = false; }`.
     - Marshal `OnOnboardingCompleted` (`line 728`) onto `MainThread` and guard
       `_completionHandled` with `Interlocked.Exchange`.
     - Fix broken Arabic pluralization at `line 963` (`$"{selected} مجالات"` →
       proper singular/dual/plural).
     - Add the `.ob-done` completion step matching
       `design/surfaces/mobile/pages/onboarding.html` with summary of enabled
       platforms/interests and two CTAs: `"إكمال ملفك الشخصي"` (`//HomePage`
       then push `ProfileEditPage`) and `"الانتقال إلى التطبيق"` (`//HomePage`).

#### Task 6.3 — Wire `InfoPage.cs` to Real Runtime Diagnostics, Active Platforms & External Links

- **File:** `apps/mobile/Features/Info/Views/InfoPage.cs`
- **Exact Implementation:**
  1. Inject `PlatformEnablement`, `IProjectRepository`,
     `GlobalAppStatusService`, and `SourcePipelineOrchestrator`.
  2. Display accurate version via `AppVersionDisplay.Format(...)` + build code
     (`AppInfo.Current.BuildString`) + channel
     (`ChannelIdentity.IsCanary ? "Canary" : "Stable"`) + DB schema
     (`sv{CoreSchemaModule.SchemaVersion}`).
  3. Fix `"المنصات النشطة"` (`lines 120-133, 198-199`) to filter
     `_registry.All` by `_enablement.IsEnabled(d.Id).Value`, with proper Arabic
     pluralization.
  4. Replace static `"استعلام دوري + إثراء متوازٍ"` (`line 200`) with real
     runtime state (active/paused, poll interval, worker count, total tracked
     projects from `CountTrackedAsync`).
  5. Update Terms, Privacy, and Help copy (`lines 221-295`) to accurately
     reflect real capabilities (removing false claims about daily summary
     reports or adaptive cadence), and make Help cards link directly to the
     real screens/sheets (`MorePage`, `SavedPage`, `PlatformsManagerSheet`,
     `SessionCookieSheet`).
  6. Add tappable external platform links (`ISourceDescriptor.Domain` via
     `Launcher.Default.OpenAsync`) and a Diagnostics section
     (`docs/pages/mobile/about.md:7, 13`): `"نسخ ملخص التشخيص"`
     (`Clipboard.Default.SetTextAsync` with version, channel, OS, schema
     version, tracked counts — **zero cookies/secrets!**) and
     `"مشاركة سجل التشخيص"`
     (`Share.Default.RequestAsync(new ShareFileRequest(AppPaths.LogFilePath))`).
  7. Fix in-place doc switching (`lines 347-351`): navigate via
     `Shell.Current.GoToAsync($"InfoPage?doc={targetDoc}")` (or register
     `OnBackOverride` to return from `terms`/`privacy`/`help` back to `about`
     before popping to `MorePage`).

---

### Phase 7 — WebView WAF Token Mint Hardening & Deferred Domain Boundaries

#### Task 7.1 — Harden `AndroidWebViewTokenMint.cs` & Fix Stale Docs Comment

- **Files:**
  - `apps/mobile/Platforms/Android/Waf/AndroidWebViewTokenMint.cs`
  - `sources/MostaqlK.Sources.Mostaql/MostaqlSettingsContribution.cs:50-51`
- **Exact Implementation:**
  1. In `AndroidWebViewTokenMint.cs:107-146`:
     - Set `settings.DomStorageEnabled = true;` (AWS WAF JS challenges rely on
       `localStorage`/`sessionStorage`).
     - Attach a custom `WebViewClient` overriding `ShouldOverrideUrlLoading` to
       keep same-host redirects inside the off-screen WebView instead of
       launching the external system browser.
     - Use `Platform.CurrentActivity ?? Platform.AppContext` when constructing
       the WebView (if an Activity is available), and after reading
       `aws-waf-token` from `CookieManager.Instance`, **remove** the minted
       cookie from the persistent global `CookieManager` (instead of calling
       `manager.Flush()` to persist a secret token to Android's disk WebView
       SQLite DB — matching `IosWebViewTokenMint`'s `NonPersistentDataStore`).
  2. Update the stale comment in
     `sources/MostaqlK.Sources.Mostaql/MostaqlSettingsContribution.cs:50-51`
     (iOS now ships `IosWebViewTokenMint`, not `UnavailableTokenMint`).

#### Task 7.2 — Explicitly Deferred / Out-of-Scope Milestones (Do NOT Mock or Improvise)

The executing agent must **NOT** fabricate implementations for these separate
architectural milestones (each has its own domain design/experiment gate):

- **`WinnabilityEngine.Evaluate` (v4 D44):** Per-factor sub-score formulas
  (A1..E3), per-source `WinnabilityProfileTable` weights, and `WinnableProject`
  projector require D44 experimental calibration. Mobile must honestly hide
  score pills and disable `HighScoreOnly` until `WinnabilityEngine` returns
  non-null calibrated scores.
- **`NafezlyProfileRead` & `NafezlyProfileParser`:**
  `sources/MostaqlK.Sources.Nafezly/` has no profile scraper yet (requires live
  HTML selector verification against real Nafezly pages).
- **`MostaqlProfileParser` remaining canon slots** (`category`, `badges`,
  `total_completed_projects`, `active_projects`, `received_projects`,
  `avatar_url`): requires live HTML fixture capture before adding selectors.
- **`IUserBidRepository` & own-bid scraping (`user_bids` table):** Separate v4
  competitor-analysis / bid-history milestone.
- **`IPushWakeHandler` (FCM / APNs server push):** Requires backend push-relay
  infrastructure.

---

## 4. Verification Plan

> **Note:** On this repo, check whether the user wants to run compilation/tests
> themselves or wants the executing agent to run them. When verification runs,
> execute in this exact order:

### 4.1 Static Contract Gates & Automated Tests

1. **Quick Gate (T0, ~12s):**

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1 -Quick
   ```

   **Must pass with 0 failures:** `TopologyBoundaryGate`,
   `PreprocessorDirectiveGate`, `TypingTiersGate`,
   `TestSettingsCallSiteScopesMatchCatalog`,
   `TestNoSourceIdStringLiteralsInSharedCode`, `SchemaParityGate`,
   `RepositoryOwnershipGate`, `BugfreeLayerAndGuardGate`, `FeatureFlagGate`,
   `DocsIntegrityGate`, `VersionContract`, `FaGlyphCmapGate`, `CrashPathTests`.
2. **Schema & Core Unit Tests (T1):**

   ```powershell
   dotnet test apps/admin/tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj
   dotnet run --project apps/desktop/tools/DbMigrationTests/DbMigrationTests.csproj
   ```

   **Must verify:** v12 → v13 migration (`saved_projects` +
   `user_profile.{display_name,headline,bio}`), fresh v13 bootstrap,
   `SavedProjectRepository` CRUD + `ClearAllAsync`, `UserProfileRepository`
   round-trip, `OnboardingStateService` re-entry update, `SettingsViewModel`
   multi-pipeline global apply, `NotificationDispatcher` per-source mark-read &
   history isolation.
3. **Android Build Check (T3):**

   ```powershell
   dotnet build apps/mobile/MostaqlK.Mobile.csproj -f net10.0-android -p:Channel=canary
   ```

   **Must produce:** 0 errors and 0 new warnings.

### 4.2 Headless Service-Boundary End-to-End Test Specification (No Appium — Final-Function Verification)

Because the executing agent cannot tap a physical/emulated Android screen with
Appium, it **MUST** prove every wired service and feature works end-to-end by
driving the **final C# entrypoint function that each mobile screen/button
calls** against **real managed collaborators** (real file-backed temp SQLite DB
at schema v13, real `InProcessAuthorityBus`, real `SourceFeedStore`, real
`SourcePipelineFactory` + `PollService` + `WorkerPool` + `EnrichmentWorker`,
real `FtsQueryService`, real `NotificationGrouper`, real `PlatformEnablement`,
real `CookieStoreProvider`, real repositories) with fakes **ONLY at unmanaged
external ports** (`FakeSourceDiscovery`, `FakeSourceEnrichment`, `StubClock`,
`FakeNotificationSender`, `MemorySettingsRepository`).

#### Mandatory Testing Architecture Rules (`docs/architecture/testing/testing-architecture.md`)

Violating any of these will fail `ParserTests` gates:

1. **Home & Ring Registration (`RingBudgetGate`):** Place the suite in
   `apps/admin/tests/MostaqlK.Engine.Tests/MobileBackendWiringE2ETests.cs` and
   register it in `docs/architecture/testing/test-ring-manifest.json` as Ring
   **`R3`** (real SQLite + multi-service orchestration).

2. **File-Backed Temp SQLite Only (`DatabaseIsolationGate`):** Use
   `MostaqlK.TestSupport.TestDatabase` (creates an isolated temp DB under
   `Path.GetTempPath()/mostaqlk-*-{guid}/`, runs `CoreSchemaModule` v13
   migrations, and disposes cleanly). **Never** use `:memory:`, `.data`, or
   relative `Path.GetFullPath(...)`.
3. **No-String Rule (`TestDataLiteralGate`):** **Zero** domain URLs, emails,
   hardcoded project IDs, or scraped strings inside the test file! Generate all
   domain objects through `MostaqlK.TestSupport.Generators`
   (`ProjectGenerator`, `EnrichmentDetailsGenerator`, `InertUrlGenerator`,
   `UrlFixtureGenerator`) and `MostaqlK.TestSupport.Seeding`.
4. **Managed Real, Unmanaged Fake (`MockFreeCoreGate`):** Never mock
   `IProjectRepository`, `ISavedProjectRepository`, `IUserProfileRepository`,
   `SourceFeedStore`, `InProcessAuthorityBus`, or `PollService`. Only double
   unmanaged boundaries (`FakeSourceDiscovery`, `FakeSourceEnrichment`,
   `MemorySettingsRepository`, `StubClock`, `RecordingNotificationSender`,
   `FakeBackgroundPollController`).
5. **Offline Determinism (`LiveLaneGate`):** Default E2E tests MUST run 100%
   offline with zero `Task.Delay`/`Thread.Sleep` flakiness (use
   `MostaqlK.TestSupport.Polling.WaitUntilAsync` or `TaskCompletionSource`
   signals). Any optional live-network probe MUST carry
   `[Trait("Lane", "live")]`.
6. **MAUI-Free Testability Seam:** For mobile-hosted orchestrators
   (`MobilePollingController`, `SavedProjectsStore`, `BoundedBackgroundCycle`),
   keep their orchestration logic free of concrete Android/iOS UI types (or
   inject `IMobileBackgroundPollController` / `INotificationPermissionService`
   / `ISettingsRepository` / `Action<Action> marshal`) so the exact same final
   functions can be invoked headlessly from `net10.0` tests with zero Appium
   dependency.

#### Test Composition Root (`MobileE2EHarness : IAsyncDisposable`)

Build one reusable per-test `MobileE2EHarness` inside
`MobileBackendWiringE2ETests.cs` wiring:

- `TestDatabase` (real migrated SQLite v13) → `ProjectRepository`,
  `SavedProjectRepository`, `OwnerRepository`, `PerformerRepository`,
  `ProjectBidderRepository`, `UserProfileRepository`,
  `ProfileSnapshotRepository`, `SecretRepository`, `FtsQueryService`.
- `SourceRegistry` with `MostaqlSource` + `NafezlySource` (real descriptors,
  real ID bands `0` and `1_000_000_000_000`, real `MinSafePollIntervalSeconds`,
  real `MaxRequestsPerMinute`, real `FilterFacets`).
- `MemorySettingsRepository` + `PlatformEnablement` + `InProcessAuthorityBus` +
  `CookieJarProvider` + `CookieStoreProvider` + `SourceReadiness`.
- `SourceFeedStore` with identity marshal (`action => action()`), `StubClock`,
  and `RepositorySourceFeedDataProvider`.
- `SourcePipelineFactory` with `FakeSourceDiscovery` + `FakeSourceEnrichment`
  per source, real `NotificationGrouper`, and a `RecordingNotificationSender`
  capturing every flushed OS notification batch.

#### Required 14 End-to-End Test Cases (Final-Function Verification Matrix)

| #          | Test Name                                                               | Final Mobile Entrypoint Exercised                                                                                                                                                                                                       | End-to-End Invariant Proven                                                                                                                                                                                                                                                                                                                                                                                                                                                                                          |
| ---------- | ----------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **E2E-01** | `SchemaV13_UpgradeFromV12_AndFreshBootstrap_MatchExactly`               | `SchemaMigrationRunner.ApplyAll` (`CoreSchemaModule` v13)                                                                                                                                                                               | Upgrading an existing v12 SQLite DB and bootstrapping a fresh v13 DB produce identical tables (`saved_projects`, `user_profile.{display_name,headline,bio}`), indexes, and `PRAGMA foreign_key_check` = 0.                                                                                                                                                                                                                                                                                                           |
| **E2E-02** | `PollAndEnrich_FullPipeline_PersistsAndRefreshesFeedStore`              | `PollService.PollOnceAsync` → `WorkerPool` (`EnrichmentWorker`) → `SourceFeedStore.RefreshAsync`                                                                                                                                        | A discovered project from `FakeSourceDiscovery` lands in `projects` (`Pending`), enters `discovery_backlog`, gets enriched by `FakeSourceEnrichment` (`Enriched`, owner + skills + bidders persisted), removes backlog row, and `SourceFeedStore.Peek(source)` exposes the confirmed `ProjectSummary` + accurate `CountsSnapshot`.                                                                                                                                                                                   |
| **E2E-03** | `SavedProjects_PersistsBeyondTop100_AndSyncsOnClearAll`                 | `ISavedProjectRepository.SetSavedAsync` / `GetSavedSummariesAsync` / `CountSavedAsync` + `IProjectRepository.ClearAllAsync`                                                                                                             | Bookmarking project #1 and inserting 120 newer projects still returns project #1 from `GetSavedSummariesAsync` (no 100-row recency cutoff); `CountSavedAsync` matches visible rows; `ClearAllAsync` clears `saved_projects`, `projects`, `discovery_backlog`, `owners`, `performers`, and `project_bidders` atomically so zero orphans survive.                                                                                                                                                                      |
| **E2E-04** | `Settings_GlobalAndPerSource_ClampAndPropagateLive`                     | Settings write (`SettingsKeys.PollIntervalSeconds`, `MaxRequestsPerMinute`, `SafeRequests`, `MaxConcurrentDetailFetches`, `IncludeAssets`, `QueryParams`, `NotificationGroupingEnabled`, `EnableSourceNotifications`) + `IAuthorityBus` | Setting global `PollIntervalSeconds = 15` keeps Mostaql at `15s` while clamping Nafezly to `60s`; `MaxRequestsPerMinute` clamps to descriptor ceiling (`<= 6` on Nafezly); `WorkerPool.Reconfigure` updates worker count live across all pipelines; `IncludeAssets` updates `EnrichmentService.DownloadAssets` per source and survives cold `SourcePipelineFactory.Create` startup seed; `EnableSourceNotifications = false` mutes that source's toast buffer via `NotificationMute` without muting the peer source. |
| **E2E-05** | `PlatformEnablement_LastLocked_AndAuthorityBusEnforcesNetworkSilence`   | `PlatformEnablement.TrySetEnabled` → `IAuthorityBus.Publish(SourceEnablementChanged)` → `SourcePipelineOrchestrator`                                                                                                                    | Disabling Nafezly sets `Poll.PlatformEnabled = false` and pauses Nafezly's `WorkerPool` while leaving Mostaql running; attempting to disable the sole remaining platform (`LockedSource`) is rejected cleanly; stored Nafezly rows remain readable in `IProjectRepository` and `SourceFeedStore`.                                                                                                                                                                                                                    |
| **E2E-06** | `SessionCookie_SaveAndClear_UpdatesJarAndPublishesInvalidation`         | `CookieStore.SaveFromFileContentAsync` / `ClearAsync` → `ICookieJarProvider` + `IAuthorityBus` (`SessionCookiesInvalidated`)                                                                                                            | Saving a Netscape cookie encrypts into `app_secrets` via `ISecretProtector`, installs the domain-filtered `Cookie:` header into that source's `ICookieJar` (without leaking to the peer source), and `ClearAsync()` removes the row, empties the jar, and emits `SessionCookiesInvalidated`.                                                                                                                                                                                                                         |
| **E2E-07** | `RetryEnrichment_EnqueuesIntoProjectsOwnSourceQueue_AndResetsDb`        | `IProjectRepository.ResetEnrichmentToPendingAsync` + `SourcePipelineOrchestrator.For(details.Source).Queue`                                                                                                                             | When Mostaql is active and the user retries a failed **Nafezly** project (opened from Saved/Notifications), DB status resets `Failed → Pending`, `discovery_backlog` resets to `pending`, and the item enters **Nafezly's** queue (never Mostaql's), then succeeds on the next worker pass.                                                                                                                                                                                                                          |
| **E2E-08** | `ProjectDetails_BiddersPerformerOwnerHistory_AndProjectType`            | `IProjectRepository.GetDetailsAsync` + `IProjectBidderRepository.GetForProjectAsync` + `IPerformerRepository.GetByKeyAsync` + `IProjectRepository.GetByOwnerAsync`                                                                      | Loading a project returns `ProjectType` & `RenewalPeriod` (not dropped), hydrates resolved bidders with stored `Performer` metrics (`Rating`, `CompletedProjectsCount`, `CompletionRate`), leaves unresolved bidders flagged `!IsResolvedIdentity`, and returns the owner's other projects via `GetByOwnerAsync`.                                                                                                                                                                                                    |
| **E2E-09** | `MarkAsRead_AndMarkAsUnread_PersistAcrossStoreAndRestart`               | `SourceFeedStore.ApplyOptimisticRead` + `IProjectRepository.MarkAsReadAsync` / `MarkAsUnreadAsync` / `MarkAllAsReadAsync`                                                                                                               | Marking a project read decrements `Counts.Unread` optimistically and persists `is_unread = 0` in SQLite; recreating a fresh `SourceFeedStore` over the same DB preserves the read state; `MarkAsUnreadAsync` restores `is_unread = 1`.                                                                                                                                                                                                                                                                               |
| **E2E-10** | `FtsSearch_ActiveSource_CrossSource_AndPagination`                      | `FtsQueryService.SearchAsync(sourceId, ...)` & `SearchAsync(source: null, ..., limit, offset)`                                                                                                                                          | Arabic diacritic-normalized prefix search finds matching projects by title/description/skills; single-source query isolates to one platform; `source: null` returns ranked matches across both Mostaql and Nafezly; `offset` paginates past 50 results with zero duplicates.                                                                                                                                                                                                                                         |
| **E2E-11** | `Notifications_PerSourceBuckets_MarkReadIsolation_AndGrouperFlush`      | `NotificationGrouper` + `NotificationDispatcher` (`NotifyNewProjectsAsync`, `MarkItemAsRead`, `MarkHistoryAsRead(source)`, `ClearHistory`)                                                                                              | Flooding 25 Nafezly projects never evicts Mostaql's notification bucket; marking one Mostaql notification read persists `MarkAsReadAsync` and decrements only Mostaql's unread count; `MarkHistoryAsRead(mostaql)` leaves Nafezly notifications unread; disabling grouping flushes buffered items immediately to `RecordingNotificationSender`.                                                                                                                                                                      |
| **E2E-12** | `UserProfile_AndProfileCrawl_EndToEndActivation`                        | `IUserProfileRepository.UpsertAsync` (with `Username`, `DisplayName`, `Headline`, `Bio`, `Interests`) → `ProfileCrawlRunner.RunIfDueAsync` → `IProfileSnapshotRepository.GetLatestAsync`                                                | Saving `Username` unblocks `ISourceProfileRead` (previously dormant when null); successful crawl persists `ProfileSnapshot` (`ok = 1`) and `GetLatestOkAsync` returns `SiteFacts`; failed crawl (`waf_challenge`/`session_expired`) persists `ok = 0` and `GetLatestAsync` surfaces the exact `ErrorKind` without overwriting the last good snapshot.                                                                                                                                                                |
| **E2E-13** | `Onboarding_FirstRunAndReEntry_PersistsArabicTagsAndMultiSourceQueries` | `OnboardingStateService` (first-run `CompleteAsync` + re-entry `SaveSelectionsAsync`)                                                                                                                                                   | First run persists localized Arabic tag `Name` (never raw English `Slug`), writes `DisplayName`/`Headline` to `user_profile`, sets `IsCompleted = true`, and updates `QueryParams` on **both** Mostaql and Nafezly pipelines; re-entry after `IsCompleted == true` updates interests & `QueryParams` while preserving existing `Username`/skills/budget and without re-firing the first-run startup latch.                                                                                                           |
| **E2E-14** | `BoundedBackgroundCycle_ColdWake_RespectsSettingsEnrichesAndFlushes`    | Headless cold-wake runner (`SeedPipelineConfiguration` → `PollOnceAsync` → bounded enrichment drain → `NotificationGrouper.FlushNow()`)                                                                                                 | When `IsPollingActive == false`, cold wake performs **zero** network calls; when `IsPollingActive == true` with Nafezly disabled, cold wake polls Mostaql only with its saved `QueryParams`, enriches discovered projects within budget, flushes `NotificationGrouper`, and delivers the batch to `RecordingNotificationSender` before returning.                                                                                                                                                                    |

#### Running the Headless E2E Suite

```powershell
dotnet test apps/admin/tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj --filter "FullyQualifiedName~MobileBackendWiringE2ETests"
powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1 -Quick
```

Both commands MUST exit `0` with zero skipped tests and zero `ParserTests` gate
violations before handoff.

### 4.3 Emulator / Device Smoke Checklist (Manual Final Check)

1. **Fresh install onboarding:** Launch clean install → Onboarding opens →
   press Android hardware Back (must NOT escape to Home) → enable Mostaql +
   Nafezly, pick 2 interests, enter name & headline → Done screen appears →
   verify `user_profile` row in SQLite has Arabic tag names (not English slugs)
   and `display_name`/`headline`.
2. **Re-entry onboarding from `MorePage`:** Open `"جولة البدء"` from `MorePage`
   → previously selected interests & name are pre-filled → change interests →
   complete → verify `user_profile_tags` and `SettingsKeys.QueryParams`
   actually updated on both pipelines.
3. **Power Start/Stop & Background FGS sync:** Tap Start on `HomePage` → verify
   `POST_NOTIFICATIONS` prompt appears on Android 13+, `PollForegroundService`
   notification appears, both pipelines unpause, and top-bar/bottom-nav green
   dots turn ON immediately. Tap Stop on FGS notification → return to
   `HomePage` → power button shows stopped & `IsPollingActive == false`. Tap
   Start again on `HomePage` → FGS restarts cleanly!
4. **Swipe-kill resilience:** With polling running in `SideloadPersistent`
   mode, back out of `MainActivity` so `Window.Destroying` fires → verify logs
   show pipelines keep running (not killed!) → reopen app → UI reconnects
   smoothly to live telemetry.
5. **Background OS Notification & Cold Tap:** Background app (`OnSleep`) → when
   a new project enriches, OS notification appears with monochrome icon → kill
   Activity and cold-tap notification → app opens `ProjectDetailsPage` directly
   with **status bar, navigation bar, and safe-area insets completely intact**,
   and the project is marked **read** in SQLite and feed.
6. **Settings Live Effects:** In `MorePage`: change Poll Interval to `15s` →
   verify Mostaql runs at `15s` while Nafezly stays clamped at `60s`; change
   Parallel Workers to `3` → open `PipelineRadarSheet` and confirm 3 live
   worker rows appear immediately without restart; switch source and verify
   per-source RPM (`<= 6`), `IncludeAssets`, `EnableSourceNotifications`, and
   contributed WAF/retry toggles update independently.
7. **Session Cookie Sheet:** Open Cookie sheet from `MorePage` or `ProfilePage`
   → paste/upload Netscape cookie → confirm `CookieCount > 0` and `ProfilePage`
   session probe transitions to Alive/Expired; clear cookie → confirm immediate
   unlink and zero secret leakage in `interaction-log.txt`.
8. **Profile Scraping & Edit:** Set Mostaql `Username` in `ProfileEditPage` →
   tap Save (confirm no 8s shimmer stall on open, no premature save on Done) →
   trigger `"مزامنة الآن"` on `ProfilePage` → verify `profile_snapshots` row
   populates `SiteFacts` and `MobileAppBar` displays real avatar/initials
   (never `"me_avatar.png"` or `"أع"`).
9. **Bookmarks (`SavedPage`):** Bookmark a project → confirm zero fake score
   pill, zero UI jank when scrolling `ProjectsPage`, bookmark persists across
   app restart and across >100 newer projects, and Clear Local Data clears
   `SourceFeedStore`, `NotificationDispatcher`, `SavedProjectsStore`, and
   SQLite cleanly.
10. **Project Details & Search:** Open a peer-source project from `SavedPage`
    and trigger Retry Enrichment → confirm it enqueues into the project's own
    source queue (not active source); confirm `ProjectType`/`RenewalPeriod`,
    attachment Browse/Download/Reveal, bidder details/Performer metrics, owner
    link/history, and Copy Link all work; confirm `SearchPage` fires only 1
    query on IME Done and supports cross-source search.

---

## 5. Pitfalls & Re-Plan Triggers

Stop execution and re-plan / ask the user if any of the following occurs:

- **Re-plan if** `SchemaParityGate` or `DbMigrationTests` fails on
  `0013_add_saved_projects_and_profile_identity.sql` (do NOT alter `projects`
  table columns or weaken gate assertions — verify `0000_bootstrap_v10.sql` vs.
  sequential migration replay in `SchemaMigrationRunner`).
- **Re-plan if** `TypingTiersGate` flags a new service/helper under
  `apps/mobile/Services/` — move pure domain models to `Capabilities`/`Types`
  or ensure every member uses `MostaqlK.Types` Brands/Primitives.
- **Re-plan if** `PreprocessorDirectiveGate` flags `#if ANDROID` or `#if IOS` —
  extract to `Platforms/Android/*.Android.cs` or `Platforms/iOS/*.iOS.cs`
  partials instead of suppressing the gate.
- **Re-plan if** real Android device testing of `AndroidWebViewTokenMint` still
  hits AWS WAF timeout after enabling `DomStorageEnabled` and `WebViewClient`
  (may require attaching a 1×1 transparent WebView to the active `DecorView`
  window hierarchy).
- **Re-plan if** deleting any standalone pre-existing file
  (`SourceChromeBar.cs`, `SavedStore.cs`, `me_avatar.png`,
  `profile_avatar.png`) has not yet been approved by the user — always get
  explicit confirmation before standalone file deletions.
- **Re-plan if** product scope changes on whether `NotificationsPage` should
  get its own persistent `notifications` SQLite table (with separate
  read/dismiss state from `projects.is_unread`) versus hydrating from unread
  `projects` rows.
