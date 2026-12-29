# MostaqlK Mobile — Full Reactive UI & Live Data Propagation Execution Plan

> **Purpose:** Complete, self-contained engineering handoff plan to make
> **every data-driven surface** in `apps/mobile/` (KPI counters, unread badges,
> latest projects preview, projects feed, enrichment status transitions,
> project details, bookmarks, notifications, search results, settings/platform
> status, pipeline radar, and profile) **genuinely reactive** — updating
> automatically the moment backend data, pipeline state, SQLite rows, or
> settings change, with **zero manual pull-to-refresh required**.
> **Symptom That Triggered This Plan:** On live Android emulator runs,
> `HomePage` displayed `0` for all 4 KPI counters (`أُضيف اليوم`, `غير مقروء`,
> `متتبَّع حاليًا`, `معدل الاكتشاف`), an empty `أحدث المشاريع اليوم` list, and
> `0` on the bottom-nav Projects badge **even after `PollService` and
> `EnrichmentWorker` had already discovered and persisted 25 real projects to
> SQLite** — the numbers and cards only appeared after the user manually pulled
> to refresh.
> **Active Context:** Branch `canary-all-mobile-ui` · Channel `canary` · Wave
> `v4` · Runs on top of the Phase 0–7 backend wiring changes in
> `mobile-backend-wiring-plan.md`.

---

## 1. Root Cause Diagnosis (Why the Mobile UI Is Currently Non-Reactive)

Line-by-line inspection of the current working tree exposed **7 concrete
architectural breaks** in the reactive data chain:

### Break #1 (Primary Root Cause of the `0 / 0 / 0` HomePage Bug) — `SourceFeedStore` Has ZERO App-Wide Pipeline Trigger

- `SourceFeedStore` (`runtime/MostaqlK.Runtime/Services/SourceFeedStore.cs`) is
  a passive read-model cache: it **only** queries SQLite and raises
  `SnapshotUpdated` when someone explicitly calls `RefreshAsync(...)`.
- Currently, the **ONLY** code in the entire application that subscribes to
  pipeline discovery/enrichment events and calls `_store.RefreshAsync(...)` is

  #### `ProjectFeedViewModel`

  (`packages/MostaqlK.Maui.Shared/Features/Projects/ViewModels/ProjectFeedViewModel.cs:413-415`):

  ```csharp
  _globalStatus.ProjectDiscovered += OnProjectDiscovered;
  _globalStatus.WorkerStateChanged += OnWorkerStateChanged;
  _globalStatus.ProjectRemovedFromQueue += OnProjectRemovedFromQueue;
  ```

- **Why this worked on Desktop but fails catastrophically on Mobile:**
  - On Desktop, `MainWindowPage` (Projects) is the root window, so
    `ProjectFeedViewModel` is constructed at startup and stays alive forever.
  - On Mobile, **`HomePage` is Tab 0 (`//HomePage`)**, NOT `ProjectsPage`
    (`//MainWindowPage`). Until the user taps the Projects tab,

    ##### `ProjectFeedViewModel` is NEVER constructed

  - Therefore, while the user sits on `HomePage`, `PollService` writes 25
    projects to SQLite and `EnrichmentWorker` enriches them, **nobody calls
    `SourceFeedStore.RefreshAsync`**, `SourceFeedStore.SnapshotUpdated` **never
    fires**, `HomePage` stays stuck at `0 / 0 / 0` + empty latest projects, and
    `MobileChromeViewModel.UnreadProjectsCount` (bottom-nav badge) stays `0`!
- **Secondary defect in the same break:** Even after `ProjectsPage` is opened,
  `ProjectFeedViewModel` listens to `GlobalAppStatusService` — which ONLY
  re-raises events for the **active** source (`_globalStatus._active`).
  Background peer sources (e.g., `nafezly` while viewing `mostaql`) **never**
  refresh `SourceFeedStore`, leaving peer counts/cards stale when morphing or
  opening `SourceSwitcherSheet`.

### Break #2 — `HomePage` Split-Brain Counters, Missing Status Reactions & Unthrottled DB Queries

- `HomePage.OnStatusChanged`
  (`apps/mobile/Features/Home/Views/HomePage.cs:624-636`) listens only to
  `ProjectsAddedTodayCount`, `LastScanCompletedAt`, `LastScanNewCount`,
  `QueuePressure`, `QueueCount`, `WorkerStates`. It ignores:
  - `IsScanning`, `LastScanFailed`, `LastScanErrorMessage`,
    `IsPlatformDisabled` (power card never reacts live to scan
    start/failure/disablement).
  - External polling state toggles (e.g., Android `PollForegroundService` Stop
    button or `MobilePollingController` changes) — `HomePage` never subscribes
    to `MobilePollingController` or
    `MobileChromeViewModel.PropertyChanged(PollingActive)`.
- `HomePage.RefreshStats()` (`HomePage.cs:842`) fires an unawaited, unthrottled
  SQLite query (`RefreshDiscoveryRateAsync()` → `CountDiscoveredSinceAsync`) on
  **every** status tick, separate from `CountsSnapshot` — creating race
  conditions and redundant DB hits during discovery bursts.
- `HomePage` does NOT subscribe to `IAuthorityBus` (`SourceEnablementChanged`)
  or `SavedProjectsStore.Changed`.

### Break #3 — `MobileChromeViewModel` Misses Warm Peek on Source Switch & Platform Enablement Changes

- `MobileChromeViewModel.RefreshSource()`
  (`apps/mobile/Features/Home/ViewModels/MobileChromeViewModel.cs:246-260`)
  updates `ActiveSource`, `Avatar`, `Polling`, and `NotificationBadge`, **but
  NEVER peeks `_feedStore.Peek(active)` for `UnreadProjectsCount`**! Switching
  sources while on `MorePage` leaves the bottom-nav Projects badge stuck on the
  previous source's count until a new `SnapshotUpdated` fires.
- `MobileChromeViewModel` never subscribes to `IAuthorityBus`
  (`SourceEnablementChanged`) to immediately flip `PollingActive` when the
  active platform is toggled in `PlatformsManagerSheet`.

### Break #4 — `ProjectsPage` Local Filter Mode Breaks Live Updates

- In `apps/mobile/Features/Projects/Views/ProjectsPage.cs:477-481`, when
  `HasActiveLocalFilters` is `true` (`UnreadOnly`, `MinBudget`, `MaxBudget`, or
  `Sort != Recent`), `_collectionView.ItemsSource` switches to a local filtered
  list.
- When `ProjectFeedViewModel.ApplySnapshot` updates an existing
  `ProjectCardViewModel` **in-place** (e.g., `EnrichmentStatus` transitions
  `Pending → Enriched` and `Budget` arrives, or `IsUnread` flips
  `true → false`), `Projects.CollectionChanged` does **NOT** fire, so
  `ProjectsPage`'s filtered/sorted list never re-evaluates! A newly enriched
  project matching `MinBudget` stays hidden, and a newly read project stays
  stuck under `UnreadOnly`!
- `ProjectsPage` also never subscribes to `IAuthorityBus`
  (`SourceEnablementChanged`) to show/hide `_disabledBanner` immediately when
  the user toggles the active platform.

### Break #5 — `ProjectDetailsPage` Misses Live Enrichment for Older Projects & External Bookmark Changes

- `ProjectDetailsPage`
  (`apps/mobile/Features/Projects/Views/ProjectDetailsPage.cs:441`) listens
  only to `_feedStore.SnapshotUpdated`. If the user opened a project older than
  the top-100 `RecentPageLimit` (e.g., from `SearchPage` or `SavedPage`) and
  tapped Retry Enrichment, that project is NOT in `FeedSnapshot.Items`, so
  `ProjectDetailsPage` stays frozen on `"قيد الإثراء"` even after
  `EnrichmentWorker` completes!
- `ProjectDetailsPage` does not subscribe to `SavedProjectsStore.Changed`
  (stale bookmark icon if toggled from another surface or cleared).

### Break #6 — `SavedPage`, `MorePage`, `NotificationsPage`, `ProfilePage`, and `SearchPage` Still Rely on `OnAppearing` Pulls

- **`SavedPage`:** Reloads on `OnAppearing` and `SavedProjectsStore.Changed`,
  but never reacts to `SourceFeedStore.SnapshotUpdated` / `ProjectEnriched` —
  so a bookmarked `Pending` project stays stale until leaving and re-entering
  `SavedPage`.
- **`MorePage`:** Subscribes to `_saved.Changed` and
  `_globalStatus.PropertyChanged`, but does **NOT** subscribe to
  `INotificationDispatcher.HistoryChanged` (stale notification count badge),
  `IAuthorityBus` (`SourceEnablementChanged`, `SessionCookiesInvalidated`), or
  `MobilePollingController` state changes.
- **`NotificationsPage`:** When a project is marked read from `ProjectsPage`,
  `HomePage`, or `ProjectDetailsPage`, or enriched with its real title/budget,
  `NotificationDispatcher.RecentHistory` is never updated in place — leaving
  stale unread dots or un-enriched titles inside the notifications inbox.
- **`ProfilePage`:** `ProfileCrawlRunner` writes new `ProfileSnapshot` rows in
  the background during `PollService` cycles, but emits **no event** —
  `ProfilePage` never updates `SiteFacts` or `CrawledAt` live while open.
- **`SearchPage`:** Frozen after initial query — never reacts if an open result
  transitions `Pending → Enriched` or `IsUnread` flips to `false`.

### Break #7 — `SourceFeedStore` Search-Query vs. Recent-List Contention

- `SourceFeedStore` stores **one** `FeedSnapshot` per `SourceId`
  (`_states[source]`). When `ProjectsPage` runs an FTS search
  (`Query != null`), `_states[source]` holds the search snapshot (`50` max
  rows). If a background pipeline refresh arrives for `source`, it either
  overwrites the search snapshot or skips refreshing the recent snapshot that
  `HomePage` and `MobileChromeViewModel` depend on!

---

## 2. Target Reactive Architecture (2025/2026 .NET MAUI Best Practices Adapted to MostaqlK)

> **Dependency Discipline Rule:** Do **NOT** add `ReactiveUI` or `DynamicData`
> NuGet packages (`capabilities/` forbids NuGet; `MostaqlK.Maui.Shared` already
> uses `CommunityToolkit.Mvvm` + `InProcessAuthorityBus` + `SourceFeedStore`).
> Instead, implement the exact same industry-standard **Unidirectional
> Single-Source-of-Truth (SSOT) Reactive Store** pattern natively using
> zero-dependency C# primitives that are 100% AOT/trim-safe and
> headless-testable.

```mermaid
flowchart TD
    subgraph Producers["Layer 2: Background Producers & User Commands"]
        Poll["PollService (All Sources)"]
        Enrich["EnrichmentWorker (All Sources)"]
        Crawl["ProfileCrawlRunner"]
        Ctrl["MobilePollingController / SettingsViewModel / CookieStore"]
    end

    subgraph Bridge["App-Lifetime Singleton Reactive Bridge (NO UI/Tab Dependency!)"]
        PBridge["PipelineStoreBridge (Singleton, started in MauiProgram)"]
        Bus["InProcessAuthorityBus (SourceEnablement, NotificationPolicy, Cookies, ProfileSnapshot, PollingState)"]
    end

    subgraph Stores["Layer 2/3: Singleton SSOT Read-Model Stores"]
        FeedStore["SourceFeedStore (Immutable FeedSnapshot + CountsSnapshot incl. DiscoveredLast24h, 60ms CoalesceWindow, Generation Guard)"]
        SavedStore["SavedProjectsStore (O(1) HashSet + Changed)"]
        NotifDisp["NotificationDispatcher (Per-Source Buckets + HistoryChanged)"]
    end

    subgraph Views["Layer 3: Reactive UI Surfaces (Subscribe OnAppearing -> Unsubscribe OnDisappearing)"]
        Chrome["MobileChromeViewModel (AppBar + BottomNav Badges)"]
        Home["HomePage (4 KPI Cards + Latest 2 + Power + Pipeline Strip)"]
        Projects["ProjectsPage (Keyed In-Place Card Diffs + Live Local Filter Re-eval)"]
        Details["ProjectDetailsPage (Live Enrichment Reload + Bookmark Sync)"]
        Others["MorePage / SavedPage / NotificationsPage / ProfilePage / SearchPage"]
    end

    Poll --> PBridge
    Enrich --> PBridge
    Crawl --> Bus
    Ctrl --> Bus

    PBridge -->|"Coalesced RefreshAsync(source) for ALL sources"| FeedStore
    PBridge -->|"ProjectEnriched(SourceProjectId)"| Details
    PBridge -->|"ProjectEnriched(SourceProjectId)"| SavedStore
    PBridge -->|"SyncReadState / Enriched"| NotifDisp

    FeedStore -->|"SnapshotUpdated (MainThread)"| Chrome
    FeedStore -->|"SnapshotUpdated (MainThread)"| Home
    FeedStore -->|"SnapshotUpdated (MainThread)"| Projects
    FeedStore -->|"SnapshotUpdated (MainThread)"| Details
    SavedStore -->|"Changed (MainThread)"| Projects
    SavedStore -->|"Changed (MainThread)"| Details
    SavedStore -->|"Changed (MainThread)"| Others
    NotifDisp -->|"HistoryChanged (MainThread)"| Chrome
    NotifDisp -->|"HistoryChanged (MainThread)"| Others
    Bus -->|"Typed Signals (MainThread)"| Chrome
    Bus -->|"Typed Signals (MainThread)"| Home
    Bus -->|"Typed Signals (MainThread)"| Projects
    Bus -->|"Typed Signals (MainThread)"| Others
```

### Six Binding Reactive Laws (Enforced Across Every Phase)

1. **App-Lifetime Store Wiring, Never Tab-Lifetime:** Background pipelines
   (`PollService`, `EnrichmentWorker`, `ProfileCrawlRunner`) push invalidations
   into singleton stores (`SourceFeedStore`, `NotificationDispatcher`,
   `IAuthorityBus`) via an app-lifetime singleton (`PipelineStoreBridge`)
   initialized at boot — **never** gated on whether `ProjectsPage` or any other
   tab has been opened.
2. **Atomic Snapshot Projection (`CountsSnapshot`):** Every counter on
   `HomePage` (`Today`, `Unread`, `Tracked`, `DiscoveredLast24h`),
   `ProjectsPage` (`Tracked`, `Unread`), and `MobileBottomNav` (`Unread`)
   derives from the **same** immutable `FeedSnapshot.Counts` pointer swap —
   zero split-brain counters and zero ad-hoc UI-thread SQLite queries.
3. **All-Source Reactivity, Not Active-Source Only:** `PipelineStoreBridge`
   listens to **every** `SourcePipeline.Status` in
   `SourcePipelineOrchestrator.All`, so background discoveries on non-active
   platforms keep `SourceFeedStore` memory-hot and update `SourceSwitcherSheet`
   / instant morphs automatically.
4. **Coalesced Frame Batching & Keyed In-Place Diffing (Zero `CollectionView`
   Thrash):**
   - `SourceFeedStore` collapses 25-project bursts inside its `60ms`
     `CoalesceWindow` into **one** SQLite read + **one** `SnapshotUpdated`
     emission.
   - `CollectionView` surfaces NEVER `Clear()` + re-add on refine batches —
     update existing `ProjectCardViewModel` instances in place
     (`Apply(ProjectSummary)`) and apply minimal Insert/Move/Remove diffs.
   - Views with multi-property rebuilds (`HomePage`, `ProjectDetailsPage`,
     `ProfilePage`) coalesce via a single `_renderQueued` flag per UI frame
     (`MainThread.BeginInvokeOnMainThread`).
5. **Deterministic Subscription Lifecycle + Immediate Warm Paint:**
   - Every Page/Sheet subscribes in `OnAppearing()` (or `Loaded`) and
     unsubscribes in `OnDisappearing()` (or `Unloaded`) — **zero singleton
     leaks**.
   - On `OnAppearing()`, every Page paints **synchronously** from
     `Store.Peek()` (warm memory) on frame 1, so changes that arrived while
     off-screen appear instantaneously without flicker or manual
     pull-to-refresh.
6. **Headless-Testable Thread Marshalling:** Every store (`SourceFeedStore`,
   `SavedProjectsStore`, `NotificationDispatcher`, `PipelineStoreBridge`)
   accepts an injectable `Action<Action> marshal` (production:
   `MainThread.BeginInvokeOnMainThread`; tests: identity `a => a()`), enabling
   100% deterministic headless reactivity tests.

---

## 3. Phased Execution Plan

Execute in strict dependency order (**Phase R0 → Phase R5**). Respect all
repository guardrails in `mobile-backend-wiring-plan.md` §2
(`TopologyBoundaryGate`, `PreprocessorDirectiveGate`,
`TestNoSourceIdStringLiteralsInSharedCode`, `TypingTiersGate`,
`RepositoryOwnershipGate`, `BugfreeLayerAndGuardGate`, `[ErrorOutcome]`).

---

### Phase R0 — App-Lifetime `PipelineStoreBridge` & Atomic `CountsSnapshot` (Fixes the `0 / 0 / 0` Root Cause!)

#### Task R0.1 — Extend `CountsSnapshot` with `DiscoveredLast24h` (Atomic 4-KPI Snapshot)

- **Files:**
  - `runtime/MostaqlK.Runtime/Services/SourceFeedStore.cs` (`CountsSnapshot`,
    `ISourceFeedDataProvider`, `RepositorySourceFeedDataProvider`,
    `RunRefreshPassAsync`)
- **Problem:** `HomePage.RefreshStats()` fires a separate unthrottled SQLite
  query (`CountDiscoveredSinceAsync`) on every stat tick instead of receiving
  all 4 KPIs atomically with the snapshot.
- **Exact Implementation:**
  1. Add `NonNegativeInt DiscoveredLast24h` (default `NonNegativeInt.Zero` in
     backward-compatible overload/constructor if needed) to `CountsSnapshot`
     (`SourceFeedStore.cs:42-45`).
  2. Add
     `Task<Result<NonNegativeInt>> CountDiscoveredSinceAsync(SourceId source,
     UtcTimestamp sinceUtc, CancellationToken ct)` to `ISourceFeedDataProvider`
     (`SourceFeedStore.cs:129-138`) and forward it in
     `RepositorySourceFeedDataProvider` to
     `_projects.CountDiscoveredSinceAsync(source, sinceUtc, ct)`.
  3. Inside `SourceFeedStore`'s refresh pass, compute
     `since24h =
     UtcTimestamp.From(UtcInstant.From(_clock().Primitive.Value.AddHours(-24)))`,
     query `CountDiscoveredSinceAsync`, and populate
     `CountsSnapshot.DiscoveredLast24h` alongside `Tracked`, `Unread`, and
     `Today` in ONE atomic `FeedSnapshot` swap!
  4. Update any existing fake `ISourceFeedDataProvider` implementations in
     `apps/admin/tools/ParserTests` and
     `apps/admin/tests/MostaqlK.Engine.Tests` to implement
     `CountDiscoveredSinceAsync` (returning `NonNegativeInt.Zero` or test
     count).

#### Task R0.2 — Decouple Recent Snapshot from Search Snapshot Inside `SourceFeedStore`

- **File:** `runtime/MostaqlK.Runtime/Services/SourceFeedStore.cs`
- **Problem:** Storing one `_states[source]` slot means a `ProjectsPage` FTS
  search (`Query != null`) collides with background pipeline refreshes for
  `HomePage` and `MobileChromeViewModel` (`Query == null`).
- **Exact Implementation:**
  1. Keep `Peek(SourceId source)` returning the **recent** (`Query == null`)
     snapshot (always safe for `HomePage`, `MobileChromeViewModel`,
     `SourceSwitcherSheet`), and track an optional separate `SearchSnapshot`
     slot per `SourceState` when `query != null` (or key `_states` by
     `(SourceId, bool IsSearch)`).
  2. Pipeline background refreshes ALWAYS refresh the **recent**
     (`Query == null`) slot without clobbering an active search snapshot on
     `ProjectsPage`, while still emitting `SnapshotUpdated(recentSnapshot)` so
     `HomePage`, `MobileChromeViewModel`, and `ProjectsPage` (when not
     searching) update live!

#### Task R0.3 — Build App-Lifetime Singleton `PipelineStoreBridge` (All-Source Reactive Trigger)

- **Files:**
  - **NEW:**
    `packages/MostaqlK.Maui.Shared/Services/Pipeline/PipelineStoreBridge.cs`
    (note `TypingTiersGate`: use `MostaqlK.Types` Brands/Primitives for all
    fields/parameters/returns!)
  - `apps/mobile/MauiProgram.cs` (and `apps/desktop/MauiProgram.cs` if desired
    for parity)
  - `packages/MostaqlK.Maui.Shared/Features/Projects/ViewModels/ProjectFeedViewModel.cs`
- **Exact Implementation:**
  1. Create `public sealed class PipelineStoreBridge : IDisposable` taking:
     - `SourcePipelineOrchestrator orchestrator`
     - `SourceFeedStore feedStore`
     - `INotificationDispatcher? notifications = null`
     - `Action<Action>? marshal = null`
  2. Expose typed reactive events:
     - `public event Action<SourceProjectId>? ProjectDiscovered;`
     - `public event Action<SourceProjectId>? ProjectEnriched;` (fires whenever
       a worker reaches `WorkerState.Completed` or `WorkerState.Error` for a
       `SourceProjectId`)
     - `public event Action<SourceId>? ScanCompleted;`
  3. In constructor, iterate **EVERY** `pipeline` in `orchestrator.All` (NOT
     just `Active`!) and subscribe to `pipeline.Status`:
     - `pipeline.Status.ProjectDiscovered`: trigger
       `_ = _feedStore.RefreshAsync(pipeline.Source);` (coalesced automatically
       by `SourceFeedStore`'s 60ms `CoalesceWindow`!) and raise
       `ProjectDiscovered`.
     - `pipeline.Status.WorkerStateChanged`: when
       `state is WorkerState.Completed or WorkerState.Error`, trigger
       `_ = _feedStore.RefreshAsync(pipeline.Source);` and raise
       `ProjectEnriched(new SourceProjectId(pipeline.Source, projectId))`.
     - `pipeline.Status.ProjectRemovedFromQueue`: trigger
       `_ = _feedStore.RefreshAsync(pipeline.Source);`.
     - `pipeline.Status.PropertyChanged`: when
       `PropertyName == nameof(SourcePipelineStatus.LastScanCompletedAt)` and
       `pipeline.Status.LastScanNewCount.Value > 0`, trigger
       `_ = _feedStore.RefreshAsync(pipeline.Source);` and raise
       `ScanCompleted(pipeline.Source)`.
  4. **Initial Cold Warm-Up on Boot:** Expose `public void WarmAllSources()`
     which calls `_ = _feedStore.RefreshAsync(pipeline.Source)` for every
     registered source right after `SourceReadiness` finishes in
     `MauiProgram.cs` / `App.EnsurePipelineStarted()` — so `HomePage` and
     `MobileChromeViewModel` receive real persisted SQLite counts **immediately
     on launch**, even before the first poll cycle runs!
  5. Register `PipelineStoreBridge` as a Singleton in
     `apps/mobile/MauiProgram.cs` and resolve it eagerly right after
     `SourcePipelineOrchestrator` (so it is alive from frame 0, independent of
     whether `ProjectsPage` is ever opened!).
  6. Remove the redundant
     `_globalStatus.ProjectDiscovered / WorkerStateChanged /
     ProjectRemovedFromQueue`
     refresh triggers from `ProjectFeedViewModel.cs:413-415` (so
     `PipelineStoreBridge` is the **single** pipeline→store trigger with zero
     double-refresh storms).

#### Task R0.4 — Add Missing Domain Signals to `IAuthorityBus` (`AuthoritySignals.cs`)

- **Files:**
  - `packages/MostaqlK.Foundation/Authority/AuthoritySignals.cs`
  - `packages/MostaqlK.Foundation/PublicAPI.Unshipped.txt` (remember
    `PublicApiAnalyzers` RS0016 on `MostaqlK.Foundation`!)
  - `runtime/MostaqlK.Runtime/Services/Pipeline/ProfileCrawlRunner.cs`
  - `apps/mobile/Services/MobilePollingController.cs`
- **Exact Implementation:**
  1. Add two tiny immutable `IAuthoritySignal` structs to `AuthoritySignals.cs`
     (strictly `MostaqlK.Types` — zero raw CLR primitives):
     - `public readonly record struct PollingStateChanged(PlainBool IsActive) :
       IAuthoritySignal;`
     - `public readonly record struct ProfileSnapshotRecorded(SourceId Source,
       PlainBool Succeeded) : IAuthoritySignal;`
  2. Register both new public symbols in
     `packages/MostaqlK.Foundation/PublicAPI.Unshipped.txt`.
  3. Publish `PollingStateChanged(active)` from
     `MobilePollingController.SetPollingActive(...)` and from
     `PollForegroundService.PersistStoppedByUser(...)`.
  4. Inject optional `IAuthorityBus?` into `ProfileCrawlRunner` and publish
     `ProfileSnapshotRecorded(source, snapshot.Ok)` immediately after
     `_snapshotRepository.InsertAsync(snapshot)` succeeds.

---

### Phase R1 — Reactive `HomePage` & `MobileChromeViewModel` (AppBar + BottomNav)

#### Task R1.1 — Make `MobileChromeViewModel` 100% Reactive Across All Sources & Tabs

- **File:** `apps/mobile/Features/Home/ViewModels/MobileChromeViewModel.cs`
- **Exact Implementation:**
  1. Inject `IAuthorityBus` into `MobileChromeViewModel` and subscribe to:
     - `SourceEnablementChanged` → if `envelope.Signal.Source == ActiveSource`,
       call `RefreshPolling()` on UI thread.
     - `PollingStateChanged` → call
       `SetPollingActive(envelope.Signal.IsActive.Value)` on UI thread.
     - `ProfileSnapshotRecorded` → if
       `envelope.Signal.Source == ActiveSource &&
       envelope.Signal.Succeeded.Value`,
       call `RefreshAvatar()`.
  2. In `RefreshSource()` (`line 246`): immediately sync `UnreadProjectsCount`
     from `_feedStore.Peek(active)?.Counts.Unread.Value ?? 0` (warm memory
     paint on frame 1 when switching sources on `MorePage` or `HomePage`!) AND
     if `Peek(active)` is null, kick `_ = _feedStore.RefreshAsync(active)`.
  3. Ensure `OnFeedSnapshotUpdated` ignores `snapshot.Query is not null` so
     search result counts never overwrite the bottom-nav unread projects badge!

#### Task R1.2 — Make `HomePage` 100% Live-Reactive with Zero Extra DB Queries

- **File:** `apps/mobile/Features/Home/Views/HomePage.cs`
- **Exact Implementation:**
  1. **Remove unthrottled SQLite query from `RefreshStats()`
     (`line 842, 852-874`):**
     - Read `_rateValue.Text` directly from
       `snapshot.Counts.DiscoveredLast24h.Value / 24.0` (delivered atomically
       with `_todayCount`, `_unreadCount`, `_trackedCount` inside
       `ApplyFeedSnapshot(FeedSnapshot)`!).
     - Zero SQLite calls on `HomePage.RefreshStats()`!
  2. **Expand `OnStatusChanged` (`lines 624-636`):**
     - React to `IsScanning`, `LastScanFailed`, `LastScanErrorMessage`,
       `LastScanFixMessage`, `IsPlatformDisabled` → call `RefreshPower()` on
       `MainThread`.
  3. **Subscribe to `IAuthorityBus` (`SourceEnablementChanged`,
     `PollingStateChanged`) in `SubscribeEvents()` and dispose subscriptions in
     `UnsubscribeEvents()`:**
     - Immediately calls `RefreshPower()`, `RefreshPipelineStrip()`, and
       `UpdatePulseTimerState()` on `MainThread` whenever polling is toggled
       from Android's FGS Stop button or a platform is enabled/disabled in
       `PlatformsManagerSheet`!
  4. **Coalesce `HomePage` renders:** Add a `_uiRefreshQueued` coalescing flag
     (`Interlocked.Exchange`) so a burst of status + snapshot events in the
     same 16ms frame triggers **at most 1 UI repaint**.
  5. **Eliminate redundant `LoadLatestProjectsAsync` pull on `OnAppearing`:**
     - On `OnAppearing()`: `PaintFromPeek(source)` paints frame 1 synchronously
       from `SourceFeedStore`; only call `_feedStore.RefreshAsync(source)` if
       `Peek(source)` is `null` or `Freshness != SnapshotFreshness.Fresh`.
     - Manual pull-to-refresh (`OnPullToRefresh`) calls
       `_activePipeline.Poll.RequestCheckNow()` (if running) +
       `await _feedStore.RefreshAsync(source)` so manual refresh still works as
       an explicit "check now" without ever being *required* to see live
       updates!

---

### Phase R2 — Reactive `ProjectsPage`, Live Local Filters & Keyed Card Updates

#### Task R2.1 — Fix Live Filtering & Sorting During In-Place Card Refines (`ProjectsPage.cs`)

- **Files:**
  - `apps/mobile/Features/Projects/Views/ProjectsPage.cs`
  - `packages/MostaqlK.Maui.Shared/Features/Projects/ViewModels/ProjectFeedViewModel.cs`
- **Exact Implementation:**
  1. In `ProjectsPage.OnBatchApplied` (`line 522`): whenever
     `HasActiveLocalFilters` is `true`, re-apply the local filter/sort
     projection (`ApplyLocalFiltersAndSort()`) **using keyed incremental
     diffing** (update/insert/remove/move on a persistent
     `ObservableCollection<ProjectCardViewModel> _filteredProjects` rather than
     assigning a brand-new list or calling `Clear()` + `Add()`!) so newly
     enriched projects (new `Budget`, updated `EnrichmentStatus`) and newly
     read projects (`IsUnread` changed) immediately enter, exit, or re-rank
     smoothly without losing scroll position!
  2. Subscribe `ProjectsPage` to `IAuthorityBus` (`SourceEnablementChanged`) in
     `OnAppearing` → dispose in `OnDisappearing`, immediately updating
     `_viewModel.RefreshHeaderStatus()` and `_disabledBanner` visibility when
     the user toggles the active platform.
  3. Verify `ProjectFeedCardView.cs` (`OnCardPropertyChanged`) reacts cleanly
     to `EnrichmentStatus`, `EnrichmentBadgeText`, `Budget`,
     `ProposalCountText`, `Delivery`, `Description`, `Skills`, `IsUnread`,
     `IsStale`, `IsBroken`, and `IsProvisional` in place without rebuilding the
     card layout tree!

---

### Phase R3 — Reactive `ProjectDetailsPage` (Any Project Age + Live Bookmarks)

#### Task R3.1 — Subscribe `ProjectDetailsPage` to `PipelineStoreBridge.ProjectEnriched` & `SavedProjectsStore.Changed`

- **File:** `apps/mobile/Features/Projects/Views/ProjectDetailsPage.cs`
- **Exact Implementation:**
  1. Subscribe to `PipelineStoreBridge.ProjectEnriched` in `OnAppearing`
     (unsubscribed in `OnDisappearing`):
     - If `enrichedId == _currentIdentity` (works even for projects older than
       the top-100 `RecentPageLimit` opened from `SearchPage` or `SavedPage`!),
       immediately call `await _viewModel.LoadAsync(_currentIdentity)` on
       `MainThread` so the page transitions live from `"قيد الإثراء"` to full
       enriched details, skills, owner, bidders, and attachments!
  2. Subscribe to `SavedProjectsStore.Changed` in `OnAppearing` (unsubscribed
     in `OnDisappearing`) to keep the header bookmark button icon synchronized
     immediately if changed elsewhere.

---

### Phase R4 — Reactive `SavedPage`, `NotificationsPage`, `MorePage`, `ProfilePage`, `SearchPage` & Sheets

#### Task R4.1 — `SavedPage`: Live Enrichment & Read-State Sync

- **File:** `apps/mobile/Features/More/Views/SavedPage.cs`
- **Exact Implementation:**
  - Subscribe to `PipelineStoreBridge.ProjectEnriched` (in addition to
    `SavedProjectsStore.Changed`) in `OnAppearing` → unsubscribe in
    `OnDisappearing`: if `SavedProjectsStore.IsSaved(enrichedId).Value` is
    `true`, reload/patch that bookmarked row in place so budget, description,
    status, and enrichment badge update live without leaving `SavedPage`!

#### Task R4.2 — `NotificationsPage` & `NotificationDispatcher`: Live Cross-Surface Read & Enrichment Sync

- **Files:**
  - `packages/MostaqlK.Maui.Shared/Services/NotificationDispatcher.cs`
  - `packages/MostaqlK.Maui.Shared/Services/Pipeline/PipelineStoreBridge.cs`
  - `apps/mobile/Features/Notifications/Views/NotificationsPage.cs`
- **Exact Implementation:**
  1. Add
     `void SyncProjectReadState(SourceProjectId projectId, PlainBool isUnread)`
     and `void UpdateProjectSummary(ProjectSummary updated)` on
     `INotificationDispatcher` / `NotificationDispatcher` (updating any
     matching row in `_history` and raising `HistoryChanged` only if a row
     actually changed).
  2. Whenever `SourceFeedStore.ApplyOptimisticRead` /
     `IProjectRepository.MarkAsReadAsync` / `MarkAllAsReadAsync` runs from
     `HomePage`, `ProjectsPage`, `ProjectDetailsPage`, or `SearchPage`, call
     `_notificationDispatcher.SyncProjectReadState(...)` so the bell dot in
     `MobileAppBar`, the count badge on `MorePage`, and the rows in
     `NotificationsPage` stay 100% synchronized in real time!

#### Task R4.3 — `MorePage`: Live Notification Badge, Platform Enablement, Cookies & Polling Sync

- **File:** `apps/mobile/Features/More/Views/MorePage.cs`
- **Exact Implementation:**
  - In `OnAppearing` (disposed in `OnDisappearing`), subscribe to:
    - `INotificationDispatcher.HistoryChanged` → refresh `_alertsCountLabel` on
      `MainThread`.
    - `IAuthorityBus` (`SourceEnablementChanged`, `SessionCookiesInvalidated`,
      `PollingStateChanged`) → refresh platform count badge, session cookie
      status badge, and background polling banner live on `MainThread`.

#### Task R4.4 — `ProfilePage` & `SearchPage` & `SourceSwitcherSheet` Live Reactivity

- **Files:**
  - `apps/mobile/Features/Profile/Views/ProfilePage.cs`
  - `apps/mobile/Features/Search/Views/SearchPage.cs`
  - `apps/mobile/UI/Sheets/SourceSwitcherSheet.cs`
- **Exact Implementation:**
  1. **`ProfilePage`:** Subscribe to `IAuthorityBus`
     (`ProfileSnapshotRecorded`, `SessionCookiesInvalidated`,
     `SourceEnablementChanged`) in `OnAppearing` → dispose in `OnDisappearing`:
     when a background `ProfileCrawlRunner` crawl completes for the active
     source, automatically reload `_viewModel.LoadAsync(activeSource)` so
     `SiteFacts` and `CrawledAt` appear live!
  2. **`SearchPage`:** Subscribe to `PipelineStoreBridge.ProjectEnriched` in
     `OnAppearing` → unsubscribe in `OnDisappearing`: if the enriched
     `SourceProjectId` is currently displayed in `_results`, refresh that
     item's title/budget/enrichment status/read state in place via
     `INotifyPropertyChanged` (`SearchResultItem`).
  3. **`SourceSwitcherSheet`:** Subscribe to `SourceFeedStore.SnapshotUpdated`
     while the sheet is open (unsubscribed in `Closed` handler) so unread
     badges per platform update live even while the switcher sheet is open.

---

### Phase R5 — Headless Reactive End-to-End Verification Suite (Zero Appium, 100% Deterministic)

#### How Reactivity Is Proven Without Phone UI Automation (3-Layer Proof Model)

A reactive UI bug can fail in only three places: **(1) the backend/store never
emits**, **(2) the collection/filter diff wipes or drops the update**, or **(3)
the mobile page forgot to subscribe/unsubscribe**. Without touching Appium or a
live emulator, the executing agent proves all three layers deterministically:

1. **Layer A — Headless Runtime Reactive E2E
   (`MobileReactivePropagationTests.cs`, Ring `R3`):**
   - Wires real `TestDatabase` (file-backed temp SQLite v13) + real
     `PollService` + real `WorkerPool`/`EnrichmentWorker` + real
     `ProfileCrawlRunner` + real `InProcessAuthorityBus` + real
     `PipelineStoreBridge` + real `SourceFeedStore` (with identity marshal
     `_marshal = a => a()`) + real `NotificationDispatcher` + real
     `SavedProjectsStore`, with fakes **only** at unmanaged ports
     (`FakeSourceDiscovery`, `FakeSourceEnrichment`,
     `MemorySettingsRepository`, `StubClock`, `RecordingNotificationSender`).
   - Attaches event-recording spies (`ConcurrentQueue<FeedSnapshot>`,
     `PropertyChanged` counters, `ProjectEnriched` recorders) to the exact
     final streams that `HomePage`, `MobileChromeViewModel`, `ProjectsPage`,
     `ProjectDetailsPage`, `SavedPage`, `MorePage`, `NotificationsPage`,
     `ProfilePage`, and `SearchPage` bind to.
   - Injects real pipeline discoveries, enrichments, failures, bookmarks, read
     flips, profile crawls, and authority signals — then asserts every
     downstream store, counter, badge, and stream updates **automatically with
     ZERO manual `RefreshAsync()` calls**!
   - **Determinism Rule:** Use `TaskCompletionSource<T>` or
     `MostaqlK.TestSupport.Polling.WaitUntilAsync` — **NEVER** `Thread.Sleep`
     or fixed `Task.Delay`. Follow `TestDataLiteralGate` (No-String Rule via
     `MostaqlK.TestSupport.Generators`), `DatabaseIsolationGate`,
     `MockFreeCoreGate`, and register the file as Ring `R3` in
     `docs/architecture/testing/test-ring-manifest.json`.
2. **Layer B — Pure Keyed Collection-Diff Contract (`SyncFilteredCollection`):**
   - Drives the exact incremental diff helper used by `ProjectsPage` (Task
     R2.1) and inspects `NotifyCollectionChangedEventArgs.Action` on
     `ObservableCollection<T>`.
   - Proves that in-place enrichment (`Pending → Enriched` gaining a budget),
     unread flips, and sort re-ranking emit **only `Add`/`Remove`/`Move`**
     deltas and **ZERO `NotifyCollectionChangedAction.Reset` (`Clear()`)**
     events!
3. **Layer C — Static View-to-Store Subscription Gate (`ParserTests` /
   `MobileContractsGate.cs`):**
   - Because Layer A runs on `net10.0` (headless, without instantiating Android
     `ContentPage` widgets), a static `ParserTests` source scan proves
     structurally that:
     - `apps/mobile/MauiProgram.cs` registers AND eagerly resolves
       `PipelineStoreBridge` at startup.
     - Every mobile data screen (`HomePage`, `ProjectsPage`,
       `ProjectDetailsPage`, `MorePage`, `SavedPage`, `NotificationsPage`,
       `ProfilePage`, `SearchPage`, `SourceSwitcherSheet`) pairs every reactive
       subscription (`SnapshotUpdated +=`, `ProjectEnriched +=`,
       `HistoryChanged +=`, `Changed +=`, `Subscribe<...>`) with a matching
       detach/dispose in `OnDisappearing`/`UnsubscribeEvents`/`Closed`.
     - `HomePage.RefreshStats()` contains zero direct
       `_projects.CountDiscoveredSinceAsync` calls (all 4 KPIs read from
       `FeedSnapshot.Counts`).
4. **Honest Boundary (What Only a 60-Second Emulator Glance Verifies):**
   - Layers A + B + C prove **100% of reactive data propagation, coalescing,
     diffing, and subscription wiring**. The only thing headless tests cannot
     see is native Android/iOS pixel rendering (e.g., whether a specific label
     was visually clipped or hidden behind another layer), which is confirmed
     once by letting a real poll cycle land while watching `HomePage` on the
     emulator without touching the screen.

#### Required 12 Headless Reactive E2E Test Cases (`MobileReactivePropagationTests.cs` + `ParserTests`)

Place runtime tests `RX-01`–`RX-11` in
`apps/admin/tests/MostaqlK.Engine.Tests/MobileReactivePropagationTests.cs`
(Ring `R3`) and static gate `RX-12` in
`apps/admin/tools/ParserTests/MobileContractsGate.cs`:

| #         | Test Name                                                                                    | Scenario Simulated                                                                                                                                                                 | Reactive Assertion (With ZERO Manual `RefreshAsync()`!)                                                                                                                                                                         |
| --------- | -------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **RX-01** | `PipelineDiscovery_WithoutProjectsTabOpen_UpdatesFeedStoreAndAll4Counts`                     | Fresh `MobileE2EHarness` + `PipelineStoreBridge` (**NO `ProjectFeedViewModel` constructed!**). `PollService.PollOnceAsync` discovers 5 projects.                                   | `SourceFeedStore.SnapshotUpdated` fires automatically; `Peek(source).Counts` equals `Tracked=5, Unread=5, Today=5, DiscoveredLast24h=5`; `Peek(source).Items` contains all 5 projects.                                          |
| **RX-02** | `PipelineEnrichment_Burst25Projects_CoalescesAndUpdatesInPlace`                              | 25 projects discovered & enriched concurrently through `WorkerPool`.                                                                                                               | `SourceFeedStore.SnapshotUpdated` fires strictly fewer times than 25 (proving 60ms coalescing), and final `Peek(source)` shows all 25 projects `Enriched` with full budgets/skills.                                             |
| **RX-03** | `PeerSourceDiscovery_UpdatesBackgroundSourceSnapshot_WithoutMorphing`                        | Active source is Mostaql; Nafezly pipeline discovers 3 new projects.                                                                                                               | `SourceFeedStore.Peek(nafezly)` automatically reflects `Unread=3, Tracked=3` without ever switching `ActiveSource` to Nafezly or opening `ProjectsPage`.                                                                        |
| **RX-04** | `ActiveSearchSnapshot_NotClobberedByBackgroundPipelineRefresh`                               | `ProjectsPage` runs FTS search (`Query != null`); background `PollService` discovers a new project.                                                                                | Recent snapshot (`Peek(source)`) updates automatically with the new project and incremented counts, while the active search snapshot remains intact.                                                                            |
| **RX-05** | `ProjectEnriched_OlderThanTop100_NotifiesDetailsAndSavedSubscribers`                         | Project #1 is bookmarked and pushed past position #100 by 110 newer projects; `EnrichmentWorker` completes project #1.                                                             | `PipelineStoreBridge.ProjectEnriched` fires with project #1's exact `SourceProjectId` so `ProjectDetailsPage` and `SavedPage` react even though project #1 is outside the top-100 feed slice.                                   |
| **RX-06** | `MarkRead_PropagatesToFeedStore_AndNotificationDispatcher`                                   | Project is discovered → notified → marked read from feed/details.                                                                                                                  | `SourceFeedStore.Peek(source).Counts.Unread` decrements immediately AND `NotificationDispatcher.RecentHistory` marks the same item read + raises `HistoryChanged`.                                                              |
| **RX-07** | `AuthorityBus_PollingEnablementAndProfileCrawl_PropagateImmediately`                         | Publish `PollingStateChanged(false)`, `SourceEnablementChanged(nafezly, false)`, and run `ProfileCrawlRunner` (`ProfileSnapshotRecorded`).                                         | All subscribers receive exact typed envelopes immediately on the bus with zero polling/timers.                                                                                                                                  |
| **RX-08** | `SubscriptionLifecycle_NoLeaksAfterUnsubscribe`                                              | Subscribe and unsubscribe a consumer across 10 open/close cycles; fire pipeline events.                                                                                            | Detached handler invocation count stays `0`; no stale callbacks fire after `OnDisappearing`/`Dispose`.                                                                                                                          |
| **RX-09** | `KeyedFilterDiff_InPlaceEnrichmentAndReadFlip_ProducesMinimalDeltaZeroReset`                 | Filtered `ObservableCollection` (`UnreadOnly = true`, `MinBudget = 100`, `Sort = BudgetHigh`) receives an in-place enrichment (`Pending` → `$250`) and an `IsUnread = false` flip. | `CollectionChanged` emits exact `Add`/`Remove`/`Move` actions with **zero `NotifyCollectionChangedAction.Reset`** events, preserving scroll anchor stability.                                                                   |
| **RX-10** | `ColdBootWarmAllSources_PopulatesExistingDbRowsImmediatelyWithoutPull`                       | Pre-populate SQLite v13 with 12 Mostaql + 4 Nafezly projects, construct fresh stores + `PipelineStoreBridge`, call `WarmAllSources()` (no poll run, no manual pull).               | `SourceFeedStore.SnapshotUpdated` fires automatically for both sources and `Peek(mostaql).Counts` / `Peek(nafezly).Counts` reflect `12` and `4` immediately.                                                                    |
| **RX-11** | `BackgroundWorkerFailure_PropagatesFailedStatusToFeedStoreAndEnrichedEvent`                  | `FakeSourceEnrichment` returns terminal failure for a discovered project.                                                                                                          | `PipelineStoreBridge.ProjectEnriched` fires and `SourceFeedStore.Peek(source)` reflects `EnrichmentStatus.Failed` automatically so cards/details show the failed badge + retry CTA without refresh.                             |
| **RX-12** | `StaticReactiveWiringGate_AllMobilePagesSubscribeAndUnsubscribeCleanly` *(in `ParserTests`)* | Static source scan of `apps/mobile/MauiProgram.cs` and all 9 mobile data views/sheets.                                                                                             | Fails CI if `PipelineStoreBridge` is not eagerly resolved in `MauiProgram.cs`, if any page adds a store/bus subscription without a matching detach/dispose, or if `HomePage.RefreshStats()` regresses to direct SQLite queries. |

#### Verification Commands

```powershell
dotnet test apps/admin/tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj --filter "FullyQualifiedName~MobileReactivePropagationTests"
powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1 -Quick
```

Both commands MUST exit `0` with zero skipped tests and zero `ParserTests` gate
failures before handoff.

---

## 4. Pitfalls & Re-Plan Triggers

- **Re-plan if** `PublicApiAnalyzers` (RS0016/RS0017) fails after adding
  `PollingStateChanged` / `ProfileSnapshotRecorded` to
  `packages/MostaqlK.Foundation/Authority/AuthoritySignals.cs` — make sure both
  types and their constructors/properties are added to
  `packages/MostaqlK.Foundation/PublicAPI.Unshipped.txt`.
- **Re-plan if** `TypingTiersGate` flags `PipelineStoreBridge.cs` — ensure
  every field, property, parameter, and return type uses `MostaqlK.Types`
  (`SourceId`, `SourceProjectId`, `PlainBool`, etc.) with zero raw CLR
  primitives.
- **Re-plan if** `HomePage` or `ProjectsPage` shows UI stutter during a
  25-project enrichment burst — verify `SourceFeedStore.CoalesceWindow` (60ms)
  is collapsing bursts and that `HomePage` / `ProjectsPage` use single-frame
  `_uiRefreshQueued` coalescing without `CollectionView` `Clear()`+re-add.
- **Re-plan if** `SourceFeedStore` search-slot separation breaks any existing
  `SourceFeedStoreTests` in `ParserTests` or `Engine.Tests` — preserve exact
  `Peek(source)` and `RefreshAsync(source, query)` backward-compatible
  contracts.
