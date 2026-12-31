# MostaqlK — Structural Maintainability Refactor & Local-First ML Readiness Plan (`ADR-0025`)

> **Status:** Draft Master Execution Plan — **Zero production code, docs, or tests modified yet.**
> **Date:** 2026-12-31 · **Base branch:** `canary-all` (HEAD `a961524`)
> **Scope:** All 5 `.NET 11` tiers (`packages/`, `capabilities/`, `sources/`, `runtime/`, `apps/{desktop,mobile,admin,telegram}`). `apps/web` (Astro + Bun + PocketBase) remains isolated with zero `.NET` dependencies.
> **Methodologies Applied:** `/refactor` (surgical green-to-green smell elimination + Quick Diagnostic scoring), `/clean-architecture` (dependency rule, seams/Date-Don't-Marry, actor SRP, balanced coupling, locked-oracle testing), 5-Tier Topology ADR, `/typing`, `/bugfree`, `/ff` × `/fc` × Access Vessel (`ADR-0021`), Flow Control (`ADR-0024`), and Medallion Bronze/Silver (`ADR-0023`).

---

## 1. Executive Summary & Dual-Track Strategy

MostaqlK has **strong architectural seams** (`ITransportPlugin` + host-sealed `ICffiHttpEngine`, `IFlowGovernorPlugin`, `IHostResourceProbePlugin`, 6-soul `AccessPipelineComposition`, `IAuthorityBus`, scale-tier `/ff` × `/fc`, and 3NF Medallion Bronze/Silver persistence), **but two gaps prevent cleanly shipping local-first (cloud-optional) ML intelligence today:**

1. **Structural Debt (Track I):** Across **964 scanned production `.cs` files (`178,383` LOC)**, the codebase carries **22 classes ≥ 1,000 LOC** (peak `3,424` LOC across 3 partials), **323 methods ≥ 60 LOC** (`190` ≥ 80 LOC), **40 constructors ≥ 7 parameters** (peak `19`), **67 methods ≥ 7 parameters** (peak `22`), **28 mega-records ≥ 10 positional parameters** (peak `45`), **~2,450+ LOC of duplicated composition-root and source-adapter code**, **>100 Service Locator calls** in `apps/mobile/Features/`, and **zero** complexity, size, or parameter-count gates in `ParserTests`.
2. **ML Functional Readiness (Track II — currently Stage 0):** `WinnabilityEngine.Evaluate(...)` unconditionally returns `0.0` for all 26 v4 factors; **0 of 4 sources** supply `ISourceDescriptor.Winnability`; Admin computes a separate hardcoded DuckDB SQL score; Telegram runs static binary string matching (`ProjectMatchPolicy`); `EnrichmentWorker.ToSummary(...)` discards skills, owner stats, bidders, canonical budgets, and attributes before handing every project unconditionally to `NotificationDispatcher`; **9 core user-feedback signals** are missing; `user_bids` has zero repository wiring; and several active v4 policy rulings (`R4.1/D15`, `R4.3/D17/D44`, `R4.8/D21`, `R4.12/D42`, `ADR-0017`, `ADR-0019`) formally forbid learned weights and persisted scores.

### Structural Quality Score (`/refactor` Quick Diagnostic)

| Row | Quick Diagnostic Question | Current | Target |
| --- | --- | :---: | :---: |
| 1 | Do tests pass before starting? | **Yes** (`ParserTests`, `Engine.Tests`, `Admin.Tests`, `Telegram.Tests` green at `a961524`) | **Yes** |
| 2 | Are smells named before editing? | **Yes** (cataloged below with exact file:line citations) | **Yes** |
| 3 | Is each method concise & single-purpose (~≤ 60–80L cap, ≤ 6 params)? | **No** (`323` methods ≥ 60L, `190` ≥ 80L, `67` methods ≥ 7 params) | **Yes** (ratcheted) |
| 4 | Does each class have one reason to change (≤ 600L non-partial, ctor ≤ 7 params)? | **No** (`22` classes ≥ 1,000L, `40` ctors ≥ 7 params, peak `19`) | **Yes** (ratcheted) |
| 5 | Are duplicated blocks eliminated? | **No** (`~450` LOC Desktop/Mobile/Admin roots + `~2,000` LOC cloned `sources/*`) | **Yes** |
| 6 | Do type/page switches use polymorphism? | **Partial** (`DashboardPageReader` 11-way string switch, `AdminChartPanel` 3 switches, `InfoPage` 11-arm switch) | **Yes** |
| 7 | Are changes committed green-to-green in small atomic units? | **Planned** (Waves 0–7 disjoint ownership) | **Yes** |
| 8 | Are names intention-revealing with zero dead params / primitive obsession leaks? | **Partial** (6 dead params, `ProjectionFact` 38 magic ordinals, `HumanizeKey` drift) | **Yes** |
| **Score** | `round(passed / 8 × 10)` adjusted for severe God-class/over-injection bloat | **`4 / 10`** | **`9 / 10`** |

### Four Strategic Decisions Requiring User Confirmation Before Execution

| # | Decision | Recommended Choice | Alternatives & Trade-offs | Why It Matters |
| --- | --- | --- | --- | --- |
| **D1** | **ML Execution Runtime Architecture** | **Two-Tier Local-First:** (1) Pure zero-NuGet managed C# inference engine (`ManagedLocalModelScorer`: linear/logistic/ridge/GBDT/small-MLP + Arabic/English lexical features) in `MostaqlK.Capabilities` running on **every** host at **0 MB binary overhead**; (2) Optional host-sealed native `IInferenceEnginePort` (ONNX Runtime / CoreML / NNAPI) wired at host composition roots behind `MlVendorImportWallGate`. **Explicitly reject reflection-heavy `ML.NET`.** | *ML.NET everywhere* breaks iOS full AOT + IL trimming (`EnableTrimAnalyzer=true`) and balloons APK/IPA. *Native ONNX-only* adds 15–40 MB per APK/IPA, fails MacCatalyst plain-dylib codesign, and risks OOMing Admin's 160 MiB managed GC / 512 MB swapless container. | Guarantees 100% cross-platform AOT/trim/store compliance (iOS Guideline 2.5.2) and zero OOM risk on Admin while still keeping ONNX/CoreML/NNAPI pluggable per host. |
| **D2** | **Reconciling Active v4 Scoring Policy (`ADR-0025`)** | Author **`ADR-0025`** scoping `R4.1/D15`, `R4.3/D17/D44`, `ADR-0017`, `ADR-0019` strictly to the **deterministic heuristic fallback rung**, while authorizing: (a) signed, SHA-256-verified **data-only** model artifacts (no downloaded executable code); (b) explicit `ScoreSemantics` (`RelativeIndex` vs `CalibratedProbability`); (c) versioned prediction cache (`ml_predictions_cache` with read-time decay overlay — **zero columns added to `projects`**); and (d) explicit user-selected `"Recommended"` sort/tab preserving `R4.8/D21` A5 non-vanishing live feed cards. | Leaving `ADR-0017`/`ADR-0019`/`R4.12` unamended legally blocks learned weights, online personalization, and cached ML inference. Mutating `projects` triggers `SchemaParityGate` churn across outbox/ingestion/DuckDB. | Preserves v4 trust guarantees for users on the heuristic rung while cleanly unlocking real ML scoring, recommendations, and fast UI reads. |
| **D3** | **Cloud-Optional ML & Privacy Boundary** | **Default OFF, strictly opt-in** behind `rel.ml.cloud_inference.enabled` + `AccessPipelineComposition` Tier 50/60 (`EntitlementPlanSoul` / `UsageQuotaSoul`) + explicit user consent flag + PII/cookie/credential redaction (`R6.7`). No silent fallback to cloud; no `PrivacyInfo.xcprivacy` change required while running local-only. | Enabling cloud telemetry/inference by default violates `R6.7`, triggers iOS `PrivacyInfo.xcprivacy` & Play Data Safety updates before launch, and burns bandwidth on metered mobile connections. | Keeps the product local-first, privacy-preserving, monetizable via existing Access Vessel souls, and App-Store-safe. |
| **D4** | **Two-Track Execution Order** | **Track I first (Waves 0–3: refactor + maintainability ratchet), then Track II (Waves 4–7: ML persistence, engines, smart triage, gates).** | Building ML directly on top of `EnrichmentWorker` (18 params), `SettingsViewModel` (15 params + direct mutations), `AdminIngestionStore` (2,300L), and `MauiProgram.cs` (620L duplicated) multiplies bugs and blocks clean composition. | Makes every ML insertion point shallow, typed, single-responsibility, and protected by green tests + `MaintainabilityBudgetGate`. |

---

## 2. Forensic Baseline Audit (Verified Metrics & Evidence)

> **Static Scan Scope:** Note a slight count difference between the two audit passes due to test/tool filtering: Python metric scan scanned `974` `.cs` files (including 10 extra generated/platform files), while the maintainability subagent scanned `964` production `.cs` files (`178,383` LOC) across `apps/{admin/src,desktop,mobile,telegram}`, `packages/MostaqlK.{Maui.Shared,Foundation,Types}`, `runtime/MostaqlK.Runtime`, `capabilities/MostaqlK.Capabilities`, and `sources/MostaqlK.Sources.{Mostaql,Nafezly,Upwork,Elharefa}`.

### 2.1 Headline Structural Metrics

| Metric | Observed Baseline | Target After Plan |
| --- | ---: | ---: |
| Production `.cs` files / LOC | `964` files (`178,383` LOC) | Modularized; `~2,450+` dup LOC eliminated |
| Non-partial classes ≥ 1,000 LOC | **`22`** (peak: `DuckDbAnalyticsProjection` `3,424` LOC across 3 partials) | **`0`** (ceiling `≤ 600` LOC, ratcheted) |
| Types ≥ 300 LOC | **`137`** | Only cohesive facades/catalogs with justification |
| Methods ≥ 60 LOC / ≥ 80 LOC | **`323`** / **`190`** (peak `Main` `620`L, `CreateMauiApp` `619`L/`613`L) | **`0`** new > `80`L (ratcheted shrink) |
| Constructors ≥ 7 params | **`40`** (peak `SourcePipelineFactory` **`19`**, `EnrichmentWorker` **`18`**) | **`≤ 7`** params (ratcheted) |
| Methods ≥ 7 params | **`67`** (peak `DesignDataSeeder.BuildV3` **`22`**, `BuildFactsAsync` **`17`**) | **`≤ 6`** params (ratcheted) |
| Records ≥ 10 positional params | **`28`** (peak `ProjectionFact` **`45`**, `SelectorMap` **`30`**) | Grouped domain sub-records |
| Mobile Service Locator calls (`apps/mobile/Features/`) | **`> 100`** (`MorePage` 18, `HomePage` 13, `ProjectsPage` 11, …) | **`0`** outside composition roots |
| Static maintainability/complexity gates in `ParserTests` | **`0`** (`MA0051`/`MA0048` demoted to `suggestion`; `S107`/`CA1502`/`CA1505`/`CA1506` off) | `MaintainabilityBudgetGate` + `.globalconfig` ratchet |

### 2.2 Top God Classes (Exact Locations & Responsibility Counts)

| Class | File(s) | LOC | Ctor | Primary Tangled Responsibilities |
| --- | --- | ---: | ---: | --- |
| `DuckDbAnalyticsProjection` | `apps/admin/src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.cs` (`1,949L`), `.Archive.cs` (`969L`), `.Incremental.cs` (`592L`) | **`3,424`** | 7 | Path registry/lock, 246L DDL, full ETL rebuild, 116L CDC replay, 289L Parquet archive + SHA-256 + pruning, query/export, rollups/health |
| `AdminIngestionStore` | `apps/admin/src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:24-2323` | **`2,300`** | **9** | Leases, retention pruning, discovery batch, work queue/backoff, enrichment commit (`InsertSnapshotAsync` 16p, `InsertLifecycleEventAsync` 12p), domain budget normalization (`L1855-1943`), `JobRun` CRUD, expedite requests, telemetry |
| `ProjectDetailsPage` | `apps/mobile/Features/Projects/Views/ProjectDetailsPage.cs:40-1998` | **`1,959`** | 0 (SL) | Imperative UI tree, 56 methods, 8 SL calls, DB/store subscriptions, formatting |
| `ProjectRepository` | `runtime/MostaqlK.Runtime/Infrastructure/Database/ProjectRepository.cs:14-1637` | **`1,624`** | 2 | Core write path (`InsertSummaryAsync` 149L, `UpsertDetailsAsync` 193L), child graph writers, read/feed queries, backlog queue ops (`L972-1198`), read/unread + cleanup |
| `SettingsViewModel` | `packages/MostaqlK.Maui.Shared/Features/Settings/ViewModels/SettingsViewModel.cs:35-1597` | **`1,563`** | **15** | Catalog binding, platform toggles, cookie vault UI, direct live mutation of `IPollService`/`WorkerPool`/`NotificationGrouper`/`IEnrichmentService` + `_services` lookups, theme/startup, raw `IFeatureFlagEvaluator` (sole `FacadeBoundaryGate` allowlist!) |
| `DashboardPageReader` | `apps/admin/src/MostaqlK.Admin/Analytics/DashboardPageReader.cs:22-1556` | **`1,535`** | 2 | 11-way raw string `switch` (`L46`) dispatching 11 private 56–205L DuckDB SQL builders mutating 4–5 `List<>` args; contains inline SQL evidence score (`L1204-1211`) |
| `HomePage` / `MorePage` / `OnboardingPage` / `ProfilePage` / `SearchPage` / `ProjectsPage` / `ProfileEditPage` / `InfoPage` / `SavedPage` | `apps/mobile/Features/*Page.cs` | **`11,452`** (9 files) | 0 (SL) | Giant imperative code-behind pages (`OnboardingPage` **567L ctor**, `ProfilePage.BuildBody` **350L**, `ProfileEditPage` **302L ctor**, `ProjectsPage` **293L ctor**, `SavedPage.BuildSwipeRow` **205L**, `InfoPage` 11-arm `switch`); zero VMs for `Home`, `More`, `Search`, `Saved`, `Info` |
| `DesignDataSeeder` | `packages/MostaqlK.Maui.Shared/Infrastructure/Database/DesignDataSeeder.cs:21-1395` | **`1,375`** | 7 | CLI parsing, purge, MVP/v3/v4 seeding, `BuildV3` (**22 params**), `Build` (**16 params**) |
| `AccessApiModule` / `FlagsApiModule` | `apps/admin/src/MostaqlK.Admin/Api/Platform/{AccessApiModule.cs,FlagsApiModule.cs}` | **`1,101` / `903`** | **9** / 5 | Fuse Consumer API + Admin CRUD planes, duplicated JSON/ETag helpers, `PatchFlagAsync` **161L**, `ILogger` SL, dead `consumers` param (`AccessApiModule.cs:42,58`) |
| `ProjectFeedViewModel` | `packages/MostaqlK.Maui.Shared/Features/Projects/ViewModels/ProjectFeedViewModel.cs:40-1130` | **`1,091`** | **8** | **329L** `ApplySnapshot` (`L547-875`) + static `IPlatformApplication.Current?.Services` fallback (`L53,56`) |
| `ProjectDetailsViewModel` | `packages/MostaqlK.Maui.Shared/Features/Projects/ViewModels/ProjectDetailsViewModel.cs:244-1249` | **`1,006`** | 7 | Nested `AttachmentItemViewModel` + `BidderItemViewModel`, 109L `LoadAsync`, 84L `RebuildMetaSections`, 97L `RebuildDecisionStrip`, drifting `HumanizeKey` (`L1125`) |
| `SqliteEntitlementRepository` | `apps/admin/src/MostaqlK.Admin/Persistence/SqliteEntitlementRepository.cs:23-949` | **`927`** | 3 | Implements 3 interfaces + all admin CRUD writes (8–9 scalar params) + 7 row records + calendar math |
| `ProfileEntryViewModel` | `packages/MostaqlK.Maui.Shared/Features/Profile/ViewModels/ProfileEntryViewModel.cs:208-1105` | **`898`** | **8** | Nested `ProfileEditCell` (7p ctor), avatar picker, tag editing, session probe (`L950` SL), crawl trigger, completeness |
| `SourceFeedStore` | `runtime/MostaqlK.Runtime/Services/SourceFeedStore.cs:202-1073` | **`872`** | **8** | Public DTOs, coalescing queue, optimistic read overlay, **165L** `RunPassAsync` |
| `PipelineCoordinator` | `apps/admin/src/MostaqlK.Admin/Services/PipelineCoordinator.cs:29-882` | **`854`** | **13** | Implements 3 interfaces + `PipelineCoordinatorHostingStartup`, status aggregation, Hangfire manual runs, 144L `DiscoverOnceAsync`, 125L `ExecutePipelineAsync`, 101L `ExecuteLifecycleAsync` |
| `SqliteBotStores` | `apps/telegram/Infrastructure/Persistence/SqliteBotStores.cs:19-848` | **`830`** | 2 | Implements 3 unrelated ports (`ICachedProjectRepository`, `IDeliveryLedgerRepository`, `IFeedCursorRepository`), 136L `ClaimDueAsync`, 108L `ListActiveSubscribersBatchedAsync` |
| `SourceTransportPipeline` | `runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/SourceTransportPipeline.cs:74-865` | **`791`** | 7 | 188L `SendAsync`, **`BuildFactsAsync` (17p)**, `Finish` (9p), embedded DNS/SSRF cache, retry ring buffer |

### 2.3 Worst Over-Injection, Parameter Bloat, Dead Params & Mega-Records

- **Constructors ≥ 8 params:**
  `SourcePipelineFactory` (**19**, `L55`) · `EnrichmentWorker` (**18**, `L53`) · `SettingsViewModel` (**15**, `L711`) · `PipelineCoordinator` (**13**, `L47`) · `WorkerPool` (**13**, `L50`) · `IngestionProcessor` (**12**, `L11`, + **321L** `ProcessOneAsync`) · `PollService` (**12**, `L56`, + **218L** `PollOnceAsync`) · `SavedQueryPoller` (**11**, `L26`) · `FlowExecutionKernel` (**11**, `L140`) · `MobileChromeViewModel` (**10**, `L48`) · `AccessApiModule` (**9**, `L40`) · `AdminIngestionStore` (**9**, `L43`) · `SourceRuntimeCollection` (**9**, `L548`) · `SourcePipelineOrchestrator` (**9**, `L25`) · `RuntimeFeatureFlagEvaluator` (**9**, `L42`) · `SourceHttpRequestExecutor` (**9**, `L207`) · `AdminScrapingStageExecutor`, `ProfileEntryViewModel`, `ProjectFeedViewModel`, `NotificationDispatcher`, `FlowCoordinator`, `SourcePipeline`, `SourceFeedStore` (**8 each**).
- **Dead / Unused Parameters Verified:**
  1. `EnrichmentWorker.cs:64-65` — `CancellationToken dequeueToken`, `CancellationToken processingToken` (never stored; re-passed to `RunAsync` at `L110`).
  2. `SettingsViewModel.cs:713,731` — `TokenBucketRateLimiter rateLimiter` (`_ = rateLimiter;`).
  3. `AccessApiModule.cs:42,58` — `ApiConsumerStore consumers` (`_ = consumers;`).
  4. `UpworkFetcher.cs:48`, `ElharefaFetcher.cs:48`, `NafezlyFetcher.cs:48` — unused `_ = clock;`.
- **Methods ≥ 8 params (Top offenders):**
  `DesignDataSeeder.BuildV3` (**22**) · `SourceTransportPipeline.BuildFactsAsync` (**17**) · `DesignDataSeeder.Build` (**16**) · `AdminIngestionStore.InsertSnapshotAsync` (**16**) · `AdminIngestionStore.InsertLifecycleEventAsync` (**12**) · `DashboardPageReader.Point` (**11**) · `SqliteFeatureFlagRepository.UpdateDefinitionAsync` (**11**) · `ExportService.WriteAuditAsync` (**11**) · `SourceSwitcherSheet.{Populate,BuildRow}` (**11** each) · `ISourceNormalizer.NormalizeBudget` (**10**) · `UpworkNuxtJobDetails.EmitPayloadAttributes` (**10**) · `SqliteFeatureFlagRepository.UpsertOverrideAsync` (**10**) · `SourceTransportPipeline.Finish` (**9**) · `SqliteEntitlementRepository.{UpsertPlanBoundAsync,AddBoundParameters}` (**9** each) · `SqliteEntitlementRepository.{UpsertSubscriptionAsync,RecordUpgradeIntentAsync}` (**8** each) · `ISourceNormalizer.NormalizeDuration` (**8**) · `PlatformsManagerSheet.Populate` (**8**).
- **Mega-Records (Fragile Positional Constructors):**
  `ProjectionFact` (**45 params**, `ProjectionFactMapper.cs:17`, read from **38 raw numeric `SqliteDataReader` indices `0..37`**!) · `SelectorMap` (**30**) · `CachedProject` (**22**) · `FeedRow` (**21**) · `TransportLadderFacts` (**21**).
- **Top Long Methods (`Program`/`CreateMauiApp` & UI):**
  `Admin/Program.cs:Main` (**620L**) · `Desktop/MauiProgram.cs:CreateMauiApp` (**619L**) · `Mobile/MauiProgram.cs:CreateMauiApp` (**613L**) · `OnboardingPage..ctor` (**567L**) · `ProjectFeedCardView..ctor` (**393L**) · `ProfilePage.BuildBody` (**350L**) · `ProjectFeedViewModel.ApplySnapshot` (**329L**) · `IngestionProcessor.ProcessOneAsync` (**321L**) · `ProfileEditPage..ctor` (**302L**) · `AnalyticsPersistenceSchema.CreateTriggersAsync` (**299L**) · `ProjectsPage..ctor` (**293L**) · `DuckDbAnalyticsProjection.ArchiveMonthLocked` (**289L**) · `ExportService.PrepareAsync` (**271L**) · `DetailParser.Parse` (**267L**) · `ConfigureWindowsLifecycleEvents` (**254L**) · `NafezlyDetailParser.Parse` (**229L**).

### 2.4 Cross-Surface Duplication, Drift & OCP Leaks

1. **Composition Root Duplication (~450 LOC):**
   - `HostChannelSuffix()` / `MOSTAQLK_CHANNEL` parsing duplicated **4×** (`Desktop L75-86`, `Mobile L65-76`, `Admin L74-84`, `Telegram L29-33`).
   - Teardown-guarded UI marshal lambda copy-pasted **8×** across Desktop (`L367-386, 484-500, 517-534, 606-623`) & Mobile (`L403-420, 498-515, 532-549, 593-610`) — **with live drift**: 3 copies omit `!dispatcher.IsDispatchRequired`.
   - `FlowCoordinator` 35-line registration duplicated **3×** (`Desktop L216-250`, `Mobile L215-250`, `Admin L337-376`) — **with drift** in `DiscoveryCadenceFloorMs` and `CreditCeiling`.
   - Transport ladder + `AssetDownloadService` duplicated **3×** (`Desktop`, `Mobile`, `Admin`).
   - `AccessPipelineComposition` duplicated **3×** (`Desktop L308-332`, `Mobile L327-351`, `AccessApiModule.cs:64-102`) — **with drift**: `"cap.unknown"` vs `"cap.ungated"` and `FeatureFlagKey.TryFrom` vs `CapabilityFlagBindings.ResolveGateFlag`.
   - `Desktop/App.xaml.cs` vs `Mobile/App.xaml.cs`: **live bug** — Desktop `L90-91` skips `SwapTo` when `activeSource == LegacyDefaultSource` even if `--source-id=` was explicit (Mobile `L111` fixed it).
   - Naming leak: `apps/mobile/MauiProgram.cs:459` registers `DesktopSecretProtector` as `ISecretProtector`!
   - **Bronze OCP violation across 4 roots:** None of `MostaqlModule`/`NafezlyModule`/`UpworkModule`/`ElharefaModule` registers its `*BronzeSchemaModule`, `*BronzeStore`, `*Projector`, or `SourceMedallionBinding` — hardcoded across `Desktop MauiProgram.cs:187-195,447-470`, `Mobile MauiProgram.cs:172-179,465-484`, `Admin Program.cs:176-187,219-237`, and `MedallionReprojectCli.cs:58`.
2. **4-Way Cloned `sources/*` Code (~2,000+ LOC):** `MostaqlBronzeStore` (`480L`) ↔ `NafezlyBronzeStore` (`480L`) ↔ `UpworkBronzeStore` (`624L`) ↔ `ElharefaBronzeStore` (`657L`); all 4 `*BronzeSchemaModule.cs` (`160–182L` each); `UpworkFetcher`/`ElharefaFetcher`/`NafezlyFetcher` (`196–205L` clones); 8+ helpers duplicated between `DetailParser.cs` & `NafezlyDetailParser.cs`.
3. **Config/Bugfree/Gate Drift:**
   - `new ConfigResolutionRequest(...)` 8-arg boilerplate repeated **8× across 4 files**.
   - `ResolveSurface()`/`ResolveFeatureSurface()` duplicated instead of `SurfaceMapper.ToFeatureSurface` (`Foundation/Core/Platform/SurfaceMapper.cs:21`).
   - `ProjectDetailsViewModel.HumanizeKey` (`Title Case`) drifts from `ProjectRepository.HumanizeAttributeKey` (`Sentence case`).
   - `ProviderLiteralGate.cs:19` regex omits **`Elharefa`** (and raw string literals).
   - `apps/telegram/MostaqlK.Telegram.csproj` is the **only** production `.csproj` missing `<EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>`.

### 2.5 ML Readiness, Feedback Signals & Per-Host Constraint Matrix

**Six ML Architectural Gaps:**
1. No pluggable `IProjectScorer`, `IProjectRecommender`, `INotificationTriageEngine`, `ILocalModelEngine`, or `ICloudInferenceClient` contracts; no `ModelRoutingLadderPolicy`.
2. No canonical `ProjectFeatureContext` extractor (`WinnableProject` only holds `Dictionary<FieldKey, FiniteDouble>`; `FieldKey` only has 18 scraped fields; `BudgetBandProfile` is currency-blind between `USD` and `EGP`!).
3. Zero feedback log & orphaned `user_bids` table (plus Mobile-only `saved_projects`).
4. Notification pipeline loses all predictive features at `EnrichmentWorker.ToSummary(details)` (`L458-478`), sends failed/closed projects unconditionally (`L410-431`), has no urgency/suppression seam in `INotificationDispatcher`/`INotificationSender`/`NotificationGrouper` (which uses `DateTimeOffset.UtcNow` instead of `TimeProvider`), hardcodes Android `isCritical: false` despite already having `projects_critical` channel (`L65`), hardcodes iOS `UNNotificationInterruptionLevel.Active2` (`L243`), leaves Admin `IPushChannelAdapter` + Mobile `IPushWakeHandler` with **0 callers/impls**, and uses static FIFO `ProjectMatchPolicy` in Telegram.
5. No model artifact lifecycle (SHA-256 verification, versioned storage, atomic swap/rollback, offline/thermal/metered gates).
6. Policy/governance gaps: `ADR-0025` needed for v4 `D15/D17/D21/D42/D44`; no `ml_predictions_cache` module; no `ops.ml.*`/`rel.ml.*` flags or `IMlFeatureFacade`; Admin `DashboardPageReader` SQL score (`L1204-1211`) & `StubAbuseDashboardReader` disconnected from shared `Capabilities`.

**Nine Missing User Feedback Signals:**
1. Feed impressions & rank position (propensity / exposure logs).
2. Detail clicks, description expand, attachment preview, owner view, dwell time (`InteractionLogger` is ephemeral rotating text only).
3. External apply click-through (`OpenOnSourceAsync`, `CopyProjectLinkAsync`, `ShareProjectAsync`, toast `openUrl`).
4. Explicit negative feedback (`dismiss`, `not_interested`, `mute_owner`, `mute_skill`, `report_spam`).
5. Persisted notification lifecycle (`notification_sent`, `notification_tapped`, `notification_dismissed`, time-to-open — `RecentHistory` is 100% in-memory today!).
6. Structured search & filter intent events (`FtsQueryService`, `ProjectFilterResult`).
7. Bid & conversion outcomes (`user_bids` — zero repository/UI/scraper wiring).
8. Telegram per-project inline feedback callbacks (`BotCallbackKind` has zero save/hide/applied/relevant buttons).
9. Opt-in cloud feedback consent & anonymization seam.
*(Plus existing noise bug: `MarkAllAsReadAsync` writes identical `read_at_utc` rows to `project_read_state`, indistinguishable from organic single-project reads; `MarkAsUnreadAsync` & un-save hard-delete rows!)*

**Per-Host Hardware, AOT, Packaging & Store Constraints:**

| Host | Runtime / Publish | Hard Memory / Compute Cap | AOT / Trim / Native Constraints | ML Implication |
| --- | --- | --- | --- | --- |
| **`apps/admin`** | `net11.0` `linux-x64`, framework-dependent Docker (512 MB swapless) | **`DOTNET_GCHeapHardLimit=0xA000000` (160 MiB)** + DuckDB `128MB` / 2 threads; Soft RAM `75%/70%`, Hard `88%/80%` | `libstdc++6` available; `CgroupMemoryReader` + `AnalyticsResourceProbe` | Tiny pure-C# / lightweight quantized inference (<20–32 MB RSS) only; **heavy training/LLMs MUST run out-of-process / offline** (`tools/ml_train_baseline.py` or external worker). |
| **`apps/desktop`** | Windows `win-x64` Directory publish (R2R, unpackaged); MacCatalyst sandbox | `GcHostResourcePressureProvider` (75/70, 88/80) | `EnableTrimAnalyzer=true`; MacCatalyst **rejects plain `osx-arm64` dylibs** (needs Catalyst XCFramework/CoreML or managed C#) | Pure C# works everywhere; optional ONNX/DirectML on Windows, CoreML or managed C# on MacCatalyst. |
| **`apps/mobile`** | Android (Min API 24; `sideload` vs `store` tracks); iOS (Min 15.0 `arm64`) | `DeviceHealthProbe.{Android,iOS}` (RAM + LowPower + Thermal + TrimMemory; *gap:* iOS `IsMeteredNetwork` hardcoded `False` — wire `NWPathMonitor`!) | **Full iOS AOT + IL trimming** (no `ML.NET` / `Reflection.Emit`!); **Guideline 2.5.2** (build-time DI engines, data-only artifacts OK); `PrivacyInfo.xcprivacy` (`CrashData` + `OtherDiagnosticData` only); Play Store bans `specialUse` FGS (`WorkManager` charging+idle+unmetered; iOS `BGProcessingTask`). | Zero-MB managed C# default; optional CoreML/NNAPI/ONNX only behind `MlVendorImportWallGate`; local online updates gated by `Level == Normal`, `!IsLowPowerMode`, `!IsThermalThrottled`, `!IsMeteredNetwork`. |
| **`apps/telegram`** | `net11.0` headless bot (`RPM=0` scraping) | `GcHostResourcePressureProvider` | Only refs `Mostaql` & `Nafezly` source descriptors; no `Maui.Shared` | Consumes shared pure C# `Capabilities` scorer/triage or Admin API scores. |

---

## 3. Target ML Intelligence Architecture (`ADR-0025` Blueprint)

### 3.1 Four-Rung Hybrid ML Execution Ladder (Mirroring `AutoTransportLadderPolicy`)

```text
Caller: ProjectCard / Details / RecommendedTab / EnrichmentWorker / CloudPush / Telegram
                                     │
                                     ▼
        [IMlFeatureFacade (/ff) + AccessPipelineComposition (Tier 10–60)]
                                     │
                                     ▼
        [IntelligencePipelineCoordinator (runtime/)]
        1. Check ml_predictions_cache (model_version + feature_hash + read-time decay)
        2. Build canonical ProjectFeatureContext (Silver + EAV + UserProfile + MissingnessMask)
        3. Consult pure ModelRoutingLadderPolicy (capabilities/) with HostResourcePressureSnapshot
                                     │
        ┌────────────────────────────┼────────────────────────────┐
        ▼                            ▼                            ▼
[Rung 1: NativeLocalMl]    [Rung 2: ManagedLocalMl]     [Rung 3: CloudMl (Opt-In)]
Host-sealed adapter        0-NuGet pure C# in           InternalApiHttpClientBuilder
(ONNX / CoreML / NNAPI)    MostaqlK.Capabilities        (Polly v8 + RFC 9111 cache,
via IInferenceEnginePort   (Linear/GBDT/SmallMLP +      0 hedging, consent + Tier 50/60
(auto-skip on Hard/        Arabic/EN lexical +          entitlement/quota; auto-skip
Thermal/missing artifact)  LocalOnlinePersonalizer)     when offline/metered/denied)
        │                            │                            │
        └────────────────────────────┼────────────────────────────┘
                                     ▼  (on any failure / timeout / corrupt artifact / flag OFF)
                   [Rung 4: DeterministicHeuristicFallback]
                   Pure zero-I/O HeuristicProjectScorer (v4 A–F +
                   unified EvidenceScore + Abuse/Spam signals)
                   ScoreSemantics = RelativeIndex (0–100)
                                     │
                                     ▼
                   [ProjectScoreEnvelope + ScoringAuditTrail]
                   (winner rung, model_id/version, ScoreSemantics,
                    confidence/attributions, fallback reason, latency)
                                     │
                   ┌─────────────────┴─────────────────┐
                   ▼                                   ▼
   [ml_predictions_cache]              [SmartNotificationTriageEngine]
   (SqliteWriteBarrier;                (CriticalSniper | Normal | Digest |
    never touches `projects`)           SilentInbox | Suppress + reasons)
```

### 3.2 Exact 5-Tier Placement & Gate-Compliance Matrix

| Tier | New Contracts / Modules (All Zero-Violation Against Existing Gates) | Key Gates Satisfied |
| --- | --- | --- |
| **`packages/MostaqlK.Types`** *(0 refs, 0 NuGets)* | `Brands/MlBrands.cs` (`ModelId`, `ModelVersion`, `ArtifactSha256`, `FeatureHash`, `InteractionEventId`, `MlConfidence`, `MlRawScore`), `Shapes/MlShapes.cs` (`ScoringExecutionTier`, `ScoreSemantics`, `NotificationUrgency`, `InteractionEventKind`, `InteractionOrigin`, `ModelFallbackReason`) + `docs/TYPES_CATALOG.md` + `PublicAPI.Unshipped.txt` | `TypingTiersGate`, `TopologyBoundaryGate`, `PublicApiAnalyzers` |
| **`packages/MostaqlK.Foundation`** *(Types + Dunet only, zero product literals)* | `Core/Ml/IInferenceEnginePort.cs` (with `UnavailableInferenceEngine`), `Core/Ml/IModelArtifactVerifier.cs`, `Authority/AuthoritySignals.cs` (+ `MlPolicyChanged`, `MlModelActivated`, `NotificationTriagePolicyChanged`, `UserFeedbackRecorded`, `FlowPolicyChanged`, `PollCadenceChanged`, `AssetDownloadPolicyChanged`) | `FoundationPurityGate`, `TopologyBoundaryGate`, `BugfreeLayerAndGuardGate` |
| **`capabilities/MostaqlK.Capabilities`** *(0 NuGets, 0 I/O)* | `Core/Ml/Features/` (`ProjectFeatureContext`, `FeatureExtractor` over Silver + v15 EAV + `BudgetBandProfile` currency normalization + missingness masks), `Core/Ml/Scoring/` (`IProjectScorer`, `HeuristicProjectScorer` completing v4 A–F + shared `EvidenceScore` + spam heuristics, `ManagedLocalModelScorer` [linear/GBDT/small-MLP], `LocalOnlinePersonalizer` [SGD/contextual bandit]), `Core/Ml/Routing/` (`ModelRoutingLadderPolicy`), `Core/Ml/Recommendations/` (`IProjectRecommender`, `HybridProjectRecommender`), `Core/Ml/Triage/` (`INotificationTriageEngine`, `SmartNotificationTriageEngine`, `IProjectMatchEvaluator`), `Core/FeatureFlags/` (`IMlFeatureFacade`, `INotificationFeatureFacade`, new `ops.ml.*` / `rel.ml.*` / `rel.notifications.smart_triage.enabled` flags) | `TopologyBoundaryGate` (0 NuGets!), `ProviderLiteralGate`, `FeatureFlagGate`, `FacadeBoundaryGate` (G10), `AccessVesselGate` |
| **`runtime/MostaqlK.Runtime`** *(platform-neutral, 0 native RID binaries)* | `Infrastructure/Database/Schema/MlIntelligenceSchemaModule.cs` (additive, depends on `core` v16), `Infrastructure/Database/Ml/` (`MlInteractionRepository`, `MlPredictionCacheRepository`, `MlArtifactRepository`, `UserBidRepository` — all via `SqliteWriteBarrier`), `Services/Ml/` (`IntelligencePipelineCoordinator`, `ModelArtifactManager` using `PooledStreamFactory`, `CloudInferenceClient` via `InternalApiHttpClientBuilder`), `Services/Notifications/` (enriched `NotificationEnvelope`, priority-aware `NotificationGrouper` w/ `TimeProvider`), `Services/FlowControl/FlowControlServiceCollectionExtensions.cs`, `Infrastructure/Http/Transport/TransportServiceCollectionExtensions.cs`, `Infrastructure/Database/Medallion/CanonicalBronzeStoreBase.cs` & `CanonicalBronzeSchemaModuleBase.cs`, `Services/Http/StandardSourceHttpFetcher.cs` | `MedallionBoundaryGate`, `SchemaParityGate`, `RepositoryOwnershipGate`, `FlowControlGate` (`FLW-W07..W10`), `BugfreeLayerAndGuardGate` |
| **`sources/MostaqlK.Sources.*`** | Source-owned Bronze DI registration inside each `XxxModule.Register(...)`; inherit `CanonicalBronzeStoreBase` / `CanonicalBronzeSchemaModuleBase` / `StandardSourceHttpFetcher`; populate `ISourceDescriptor.Winnability` heuristic profile + fix `MostaqlSource.Capabilities` flags (`HasOwnProfileRead`, `HasWafTokenPath`, `HasBidderRows` where supported); optional `ISourceFeatureContributor` hook for extra canonical attributes | `TopologyBoundaryGate`, `MedallionBoundaryGate`, `ProviderLiteralGate` (incl. `Elharefa`) |
| **`apps/admin`** | `Ml/AdminMlPushTriageOrchestrator.cs` (wires `IPushChannelAdapter`!), `Ml/AdminTrainingDatasetExporter.cs` (DuckDB→Parquet export for `tools/ml_train_baseline.py`), `Api/Platform/MlInferenceApiModule.cs` (optional server-side scoring endpoint, gated by `AccessPipelineComposition`), vertical `Program.cs` extensions, decomposed `DashboardPageReader` (`IDashboardPageQueryHandler` using shared `HeuristicProjectScorer` + wired `IAbuseDashboardReader`), decomposed `AdminIngestionStore` & `DuckDbAnalyticsProjection` | `AccessVesselGate`, `FlowControlGate`, 160 MiB GC heap safety |
| **`apps/desktop` & `apps/mobile`** | Shared `MauiSharedCompositionExtensions` + `MauiUiThreadMarshal` in `MostaqlK.Maui.Shared`; Desktop `ISavedProjectRepository` registration parity + score pill + `"Recommended"` sort/tab; Mobile `HomeViewModel`/`SearchViewModel`/`SavedProjectsViewModel`/`MoreViewModel` + DI pages; `PushWakeHandler` impl; Android `projects_critical` & iOS `TimeSensitive`/`Passive` urgency routing + `NWPathMonitor` for iOS `IsMeteredNetwork`; `BGProcessingTask` (iOS) & charging+idle+unmetered `WorkManager` (Android Store) local online update jobs; optional host-sealed `OnnxLocalInferenceEngine` / `CoreMlInferenceEngine` / `NnapiInferenceEngine` behind `MlVendorImportWallGate` | `MobileStoreComplianceGate`, `MobileContractsGate` (RX-12), `NativeSdkWallGate`, `MlVendorImportWallGate` |
| **`apps/telegram`** | `IProjectMatchEvaluator` replacing static `ProjectMatchPolicy`; priority-ordered `ClaimDueAsync` for `CriticalSniper`; digest integration (`RelTelegramDigestBatching`); inline feedback callbacks (`save`, `hide`, `applied`, `spam`) in `TelegramCallbackCodec`; split `SqliteBotStores` into 3 port-aligned repos; add `<EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>` | `TelegramSdkImportWallGate`, `FeatureFlagGate` |

### 3.3 Additive 3NF ML Persistence Schema (`MlIntelligenceSchemaModule`)

Never mutate `projects` columns (`SchemaParityGate`). Register a new additive `ISchemaModule` (`runtime.ml_intelligence`, `dependsOn: ["core"]`):

1. **`ml_interaction_events`** (append-only, TTL-prunable 90d, zero bulk-read pollution):
   - `event_id TEXT PRIMARY KEY`, `source_id TEXT NOT NULL`, `site_project_id TEXT NOT NULL`, `event_kind TEXT NOT NULL CHECK (...)`, `origin TEXT NOT NULL CHECK (origin IN ('feed','notification','search','details','bulk_action','telegram'))`, `rank_position INTEGER NULL`, `dwell_ms INTEGER NULL`, `model_version TEXT NULL`, `score_at_event REAL NULL`, `metadata_key TEXT NULL`, `occurred_at_utc TEXT NOT NULL`.
   - Solves `MarkAllAsReadAsync` label noise (`origin='bulk_action'`) and hard-delete loss on `MarkAsUnread`/`Unbookmark`.
2. **`ml_predictions_cache`** (versioned inference cache with read-time decay overlay, TTL-prunable 30d):
   - `(source_id, site_project_id, model_id, model_version)` PRIMARY KEY, `feature_hash TEXT NOT NULL`, `execution_tier TEXT NOT NULL`, `score_semantics TEXT NOT NULL`, `raw_score REAL NOT NULL`, `confidence REAL NULL`, `urgency TEXT NOT NULL`, `top_reasons_compact TEXT NOT NULL`, `scored_at_utc TEXT NOT NULL`.
3. **`ml_model_artifacts`** (data-only artifact ledger, rollback-safe):
   - `(model_id, model_version)` PRIMARY KEY, `format TEXT NOT NULL CHECK (format IN ('managed_linear_v1','managed_gbdt_v1','managed_mlp_v1','onnx','coreml'))`, `sha256_hex TEXT NOT NULL`, `local_path TEXT NOT NULL`, `byte_size INTEGER NOT NULL`, `is_active INTEGER NOT NULL CHECK (is_active IN (0,1))`, `is_fallback_pinned INTEGER NOT NULL CHECK (is_fallback_pinned IN (0,1))`, `schema_version INTEGER NOT NULL`, `installed_at_utc TEXT NOT NULL`.
4. **`ml_user_online_weights`** (per-host tiny online personalization deltas, never uploaded without explicit opt-in):
   - `(model_id, feature_key)` PRIMARY KEY, `weight_delta REAL NOT NULL`, `sample_count INTEGER NOT NULL`, `updated_at_utc TEXT NOT NULL`.

---

## 4. Eight-Phase Detailed Implementation Roadmap (Phases 0–7)

> **Discipline:** Every phase runs **Green → Single Named Transformation → Green → Atomic Commit**. Never mix structural refactoring and new ML behavior in the same commit.

### Phase 0 — Governance (`ADR-0025`) & Zero-Risk Quick Wins
- **Docs:** Create `docs/decisions/adr/core/ADR-0025-local-first-ml-and-scoring-evolution.md` (amending `R4.1/D15`, `R4.3/D17/D44`, `R4.8/D21`, `R4.12/D42`, `ADR-0017`, `ADR-0019`), update `docs/decisions/adr/core/index.md` and `docs/features/personalization-and-competitor-analysis.md`.
- **Dead Parameters & Trivial Fixes:**
  - `EnrichmentWorker.cs:64-65` — remove unused `dequeueToken`, `processingToken`.
  - `SettingsViewModel.cs:713,731` — remove dead `rateLimiter` param.
  - `AccessApiModule.cs:42,58` — remove dead `consumers` param.
  - `UpworkFetcher.cs:48`, `ElharefaFetcher.cs:48`, `NafezlyFetcher.cs:48` — remove dead `_ = clock;`.
  - `apps/telegram/MostaqlK.Telegram.csproj` — add `<EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>`.
  - `apps/admin/tools/ParserTests/ProviderLiteralGate.cs:19` — add `Elharefa` to provider regex and explicitly allowlist `PlaywrightElharefaBrowserFallback.cs`.
  - Unify `ProjectDetailsViewModel.HumanizeKey` (`L1125`) and `ProjectRepository.HumanizeAttributeKey` (`L686`) into one `Foundation` helper.
  - Replace duplicate `ResolveSurface`/`ResolveFeatureSurface` (`SourcePipelineOrchestrator.cs:171`, `SettingsViewModel.cs:1453`) with `SurfaceMapper.ToFeatureSurface`.
  - Fix `apps/mobile/MauiProgram.cs:459` naming leak (`DesktopSecretProtector` → platform-neutral alias/factory name).
  - Fix `apps/desktop/App.xaml.cs:90-91` `--source-id=` `SwapTo` drift bug (matching `Mobile/App.xaml.cs:111`).
- **Source-Owned Bronze DI (True 1-Line OCP):** Move `*BronzeSchemaModule`, `*BronzeStore`, `*Projector`, and `SourceMedallionBinding` registration into each `sources/MostaqlK.Sources.*/XxxModule.Register(...)`; inject `IEnumerable<ISchemaModule>` and `IEnumerable<SourceMedallionBinding>` across Desktop, Mobile, Admin, and `MedallionReprojectCli`.
- **Verify:** `ParserTests` + `Engine.Tests` + `Admin.Tests` + `Telegram.Tests` green. **Commit:** `docs(ml): add ADR-0025` + `refactor(cleanup): drop dead params and restore bronze OCP`.

### Phase 1 — Composition Root Unification & 4-Way Source Deduplication
- **Composition Roots (`~450` LOC removed):**
  - `packages/MostaqlK.Foundation/Core/Platform/ChannelIdentity.cs` — absorb 4× duplicated `HostChannelSuffix()` / `MOSTAQLK_CHANNEL` parsing.
  - `packages/MostaqlK.Maui.Shared/Core/Platform/MauiUiThreadMarshal.cs` — single teardown-guarded marshal helper fixing the 3× `!dispatcher.IsDispatchRequired` drift.
  - `packages/MostaqlK.Maui.Shared/Core/Platform/MauiSharedCompositionExtensions.cs` — extract `AddMostaqlKSharedMauiCore`, `RunSharedPostBuildStartup`, `MauiAppStartupOrchestrator` (`Desktop/MauiProgram.cs` `715L → ~220L`, `Mobile/MauiProgram.cs` `704L → ~240L`).
  - `runtime/MostaqlK.Runtime/Services/FlowControl/FlowControlServiceCollectionExtensions.cs` (`AddMostaqlKFlowControl`, resolving `DiscoveryCadenceFloorMs` & `CreditCeiling` drift across Desktop/Mobile/Admin).
  - `runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/TransportServiceCollectionExtensions.cs` (`AddMostaqlKTransportPipeline`).
  - Unify `AccessPipelineComposition` evaluator lambda across Desktop, Mobile, and `AccessApiModule.cs:64-102` (standardize `"cap.ungated"` + `CapabilityFlagBindings.ResolveGateFlag`).
  - Split `apps/admin/src/MostaqlK.Admin/Program.cs` (`Main` `620L → ~80L`) into `AddAdminPersistence`, `AddAdminAuth`, `AddAdminPlatformApi`, `AddAdminAnalytics`, `AddAdminHangfire`, `UsePlatformApiPipeline`, `MapAdminEndpoints`.
- **4-Way Source Deduplication (`~2,000` LOC removed, 5-tier safe via `sources/* → runtime/`):**
  - `runtime/MostaqlK.Runtime/Infrastructure/Database/Medallion/CanonicalBronzeStoreBase.cs` & `CanonicalBronzeSchemaModuleBase.cs` (parameterized by table prefix — zero source literals in `runtime/`!).
  - `runtime/MostaqlK.Runtime/Services/Http/StandardSourceHttpFetcher.cs` (shared by `Nafezly`, `Upwork`, `Elharefa`).
  - `runtime/MostaqlK.Runtime/Core/Parsing/HtmlDetailParsingHelpers.cs` (deduplicate 8+ helpers across `DetailParser.cs` & `NafezlyDetailParser.cs`).
- **Verify:** Full test suite + `MedallionBoundaryGate` + `TopologyBoundaryGate`. **Commit:** 3 atomic commits (shared runtime extensions, Maui/Admin composition roots, source base abstractions).

### Phase 2 — Core, Runtime, Admin & Telegram God Class & Over-Injection Decomposition
- **Pipeline Constructor Bundles (`runtime/`):**
  - Extract `PipelinePersistenceServices`, `PipelineHostContext`, `IWorkerPoolCoordinator` (`SourcePipelineFactory` **19 → 6**, `EnrichmentWorker` **18 → 4**, `WorkerPool` **13 → 5**, `PollService` **12 → 6**).
  - Fold `sourceIdResolver` & `onOutcome` into `FlowExecutionKernelOptions` (`FlowExecutionKernel` **11 → 6**).
  - Extract `OptimisticReadOverlay` from `SourceFeedStore` (`872L → ~380L`) and split `RunPassAsync` (`165L`).
  - Add `EffectiveConfigResolver.ResolveForCurrentHost(...)` eliminating 8× duplicated 8-arg `ConfigResolutionRequest` blocks.
- **`SourceTransportPipeline` (`791L`):** Extract `TransportAttemptSession` + `DestinationSecurityGuard` (`BuildFactsAsync` **17 → 2**, `Finish` **9 → 2**, `SendAsync` **188L → ~45L**).
- **`ProjectRepository` (`1,624L`):** Extract `ProjectBacklogRepository` & `ProjectChildGraphWriter` behind `IProjectRepository` facade (`ProjectRepository` → `~450L`).
- **`AdminIngestionStore` (`2,300L`, 9p):** Split into `AdminDiscoveryLeaseStore`, `AdminWorkQueueStore`, `AdminEnrichmentCommitStore` (Parameter Objects for `InsertSnapshotAsync` **16 → 3**, `InsertLifecycleEventAsync` **12 → 2**), `AdminJobRunStore`; move `ResolveNormalizedBudget` (`L1855-1943`) to pure helper in `capabilities/`.
- **`AdminIngestionContext` & Long Methods:** Bundle 5 shared services (`PipelineCoordinator` **13 → 5**, `IngestionProcessor` **12 → 5** + split `ProcessOneAsync` **321L → 3 helpers**, `SavedQueryPoller` **11 → 5**).
- **`DuckDbAnalyticsProjection` (`3,424L`):** Split into `DuckDbConnectionGate`, `DuckDbSchemaInitializer`, `DuckDbFullRebuilder`, `DuckDbIncrementalApplier`, `DuckDbParquetArchiver` (`ArchiveMonthLocked` **289L → 4 helpers**), `DuckDbReadExecutor`. Fix `ProjectionFact` (**45 positional params → 5 nested sub-records** + cached `ColumnOrdinals` via `reader.GetOrdinal`).
- **`DashboardPageReader` (`1,535L`):** Replace 11-way string `switch` with `IDashboardPageQueryHandler` strategies (`1,556L → ~120L` dispatcher); fix `Point` **11p** helper.
- **`AccessApiModule` (`1,101L`) / `FlagsApiModule` (`903L`) / `SqliteEntitlementRepository` (`927L`):** Split Consumer vs Admin modules, inject `ILogger<T>`, extract `PlatformApiJsonParsing` + `PlatformApiEtagHelper`, Parameter Objects for 8–11p CRUD writes.
- **`SqliteBotStores` (`830L`):** Split into `SqliteCachedProjectRepository`, `SqliteDeliveryLedgerRepository`, `SqliteFeedCursorRepository` + `SqliteBatchQueryHelper`.
- **Verify:** Full test suites green; `Admin.Tests` & `Engine.Tests` verify identical observable behavior. **Commit:** 1 atomic commit per bounded module.

### Phase 3 — MAUI Shared ViewModels & Mobile Imperative Page Decomposition
- **`SettingsViewModel` (`1,563L`, 15p → `~450L`, 6p):** Extract `SessionCookieSettingsController` & `SettingsCatalogRowBinder`; replace direct `IPollService`/`WorkerPool`/`NotificationGrouper`/`IEnrichmentService` mutations & `_services` lookups with `IAuthorityBus` signals (`FlowPolicyChanged`, `PollCadenceChanged`, `AssetDownloadPolicyChanged`, `NotificationPolicyChanged`); inject `IAccessVerdictFacade` (removing the sole `FacadeBoundaryGate` allowlist entry!).
- **`ProjectFeedViewModel` (`1,091L`, 8p):** Extract `FeedSnapshotDiffer`, split `ApplySnapshot` (**329L → 3 helpers**), remove static `IPlatformApplication.Current?.Services` fallback (`L53,56`).
- **`ProjectDetailsViewModel` (`1,006L`):** Move nested `AttachmentItemViewModel` & `BidderItemViewModel` to sibling files; extract `ProjectDetailsPresentationMapper`.
- **`ProfileEntryViewModel` (`898L`, 8p):** Split `ProfileEditCell`, extract `ProfileSessionProbeCoordinator` & `ProfileTagEditor`.
- **`DesignDataSeeder` (`1,375L`):** Split `V3DesignFixtures`/`V4DesignFixtures` + `SeedProjectSpec` record (**22p/16p → 1 param**).
- **Mobile Code-Behind Pages (`13,411L`):** Add DI ViewModels for `HomePage`, `SearchPage`, `MorePage`, `SavedPage`, `InfoPage`; replace parameterless Service Locator constructors with constructor injection (zero `GetService` calls in `apps/mobile/Features/`); extract focused `ContentView` sub-components (`ProjectOwnerCardView`, `ProjectDecisionStripView`, `HomePowerStatusCardView`, etc.) and replace `InfoPage` 11-arm `switch` with a data dictionary/strategy; fix `SourceSwitcherSheet.{Populate,BuildRow}` (11p) & `PlatformsManagerSheet.Populate` (8p) with Parameter Objects; split `AdminChartPanel.razor` (`791L`) into `IAdminChartRenderer` strategies.
- **Verify:** `ParserTests` + `Engine.Tests` + `ErrorHandlingAudit`. *(Full MAUI compilation left to user unless requested.)*

### Phase 4 — Additive ML Persistence, Feedback Loop & Offline Training Pipeline
- **Schema (`runtime/MostaqlK.Runtime/Infrastructure/Database/Schema/MlIntelligenceSchemaModule.cs`):** Implement the 4 3NF tables (`ml_interaction_events`, `ml_predictions_cache`, `ml_model_artifacts`, `ml_user_online_weights`) with TTL pruning & `SqliteWriteBarrier` enforcement.
- **Repositories (`runtime/MostaqlK.Runtime/Infrastructure/Database/Ml/`):** `MlInteractionRepository`, `MlPredictionCacheRepository`, `MlArtifactRepository`, **`UserBidRepository`** (wiring orphaned `user_bids` table and removing `"user_bids"` from `SchemaParityGate.PlannedOrFlaggedTables`).
- **Desktop Bookmark Parity:** Register `ISavedProjectRepository` + `SavedProjectsStore` in Desktop DI (matching Mobile).
- **Close All 9 Feedback Gaps:** Wire `origin='bulk_action'` in `MarkAllAsReadAsync`; record `open`, `dwell_ms`, `apply_click`, `bookmark`/`unbookmark`, `dismiss`/`not_interested`, `mute_owner`/`mute_skill`, `impression` + `rank_position`, `search_query`, `notif_sent`/`notif_open`/`notif_dismiss` (persist notification history instead of in-memory-only `RecentHistory`!), and `bid_outcome`. Wire `NWPathMonitor` for iOS `IsMeteredNetwork` in `DeviceHealthProbe.iOS.cs`.
- **Offline Admin Training Pipeline:** `AdminTrainingDatasetExporter` (DuckDB `project_snapshots` + `lifecycle_events` + `project_bid_observations` → Parquet) + stdlib/documented Python script `tools/ml_train_baseline.py` outputting SHA-256-signed `managed_linear_v1` / `managed_gbdt_v1` JSON data artifacts.
- **Verify:** New `MlPersistenceTests` (write barrier, TTL pruning by key, bulk-read separation, round-trip artifact verification) + `SchemaParityGate` + `RepositoryOwnershipGate`.

### Phase 5 — Canonical Features, Pure & Managed ML Engines, Routing Ladder & Seams
- **Types & Flags:** Add `MlBrands.cs`, `MlShapes.cs`, `docs/TYPES_CATALOG.md`, `PublicAPI.Unshipped.txt`; add `ops.ml.scoring.enabled`, `rel.ml.managed_local.enabled`, `rel.ml.native_onnx.enabled`, `rel.ml.cloud_inference.enabled`, `rel.notifications.smart_triage.enabled` + 17-field dossiers + `IMlFeatureFacade` / `INotificationFeatureFacade` (`Capabilities`).
- **Feature Extraction (`capabilities/MostaqlK.Capabilities/Core/Ml/Features/`):** Canonical `ProjectFeatureContext` + `ProjectFeatureExtractor` reading Silver + v15 `project_attributes`/`owner_attributes` + `UserProfile` + `ProjectBidders` + explicit missingness masks; fix currency-blind `BudgetBandProfile` (`USD`/`EGP` FX profile table, never hardcoded `if source == "elharefa"`!).
- **Pure Scorers (`capabilities/`):**
  - `HeuristicProjectScorer` implementing all 26 v4 factors (A1–E3 + F1–F3) using source-supplied `ISourceDescriptor.Winnability` profiles, plus unified `EvidenceScore` (replacing Admin SQL `L1204-1211`) and `ProjectRiskEvaluator` (backing `IAbuseDashboardReader`).
  - `ManagedLocalModelScorer` (`managed_linear_v1`, `managed_gbdt_v1`, `managed_mlp_v1` — 0 NuGets, 100% iOS AOT/trim safe, Arabic/English lexical overlap via `Foundation` normalizers).
  - `LocalOnlinePersonalizer` (bounded online SGD / contextual bandit updating `ml_user_online_weights` only when `IHostResourceProbePlugin.Level == Normal && !IsLowPowerMode && !IsThermalThrottled`).
  - `HybridProjectRecommender` (explicit user-selected `"Recommended"` sort/tab without altering default live feed `R4.8/D21`).
- **Routing & Runtime (`capabilities/` + `runtime/`):**
  - Pure `ModelRoutingLadderPolicy` (`NativeLocalMl → ManagedLocalMl → CloudMl [opt-in] → HeuristicFallback`) consuming `HostResourcePressureSnapshot`, latency budgets, and circuit-breaker state.
  - `IntelligencePipelineCoordinator` + `ModelArtifactManager` (using `PooledStreamFactory`, SHA-256 verification, atomic swap + rollback to fallback-pinned artifact) + `CloudInferenceClient` (via `InternalApiHttpClientBuilder`, zero hedging, strict PII/cookie redaction).
  - Host-sealed `IInferenceEnginePort` (`UnavailableInferenceEngine` default) + optional compile-time `OnnxLocalInferenceEngine` / `CoreMlInferenceEngine` / `NnapiInferenceEngine` scaffolding sealed behind `MlVendorImportWallGate`.
- **Admin Integration:** Replace inline SQL score in `DashboardPageReader` scoring handler with `HeuristicProjectScorer`; wire `IAbuseDashboardReader`; add optional `MlInferenceApiModule` gated by `AccessPipelineComposition` Tier 50/60.
- **Verify:** Deterministic unit + property tests (`MlRoutingLadderTests`, `ManagedScorerParityTests`, `CurrencyBudgetBandTests`, `ArtifactIntegrityRollbackTests`, `CloudRedactionTests`).

### Phase 6 — Smart Notification Triage, Multi-Channel Delivery & Surface Parity
- **Fix Feature Stripping (`EnrichmentWorker.cs:410-431, 458-478`):** Pass full `ProjectDetails` + `Owner` + `Bidders` + `UserProfile` into `IntelligencePipelineCoordinator` **before** dispatching notifications; explicitly gate failed/closed/stale projects.
- **Triage & Enriched Contract:**
  - `SmartNotificationTriageEngine` (`capabilities/`) outputting `NotificationTriageDecision` (`CriticalSniper` | `Normal` | `Digest` | `SilentInbox` | `Suppress`, score, reasons, audit trail).
  - Replace bare `IReadOnlyList<ProjectSummary>` in `INotificationDispatcher` / `INotificationSender` with `NotificationEnvelope`.
  - Priority-aware `NotificationGrouper` (injected `TimeProvider`; `CriticalSniper` bypasses batch window; `SilentInbox` skips toast & sound; `Suppress` skips toast & unread badge).
- **Platform Senders:** Wire Android `projects_critical` (`AndroidNotificationSender.cs:65`) & iOS `UNNotificationInterruptionLevel.TimeSensitive`/`Passive` (`IosNotificationSender.cs:243`) + configurable foreground toast policy.
- **UI Parity:** Wire Desktop & Mobile score pills (`>=75 / 45–74 / <45` matching v4 spec, removing Mobile's hardcoded `ApplyScore(null)` and `>=75 / >=50` drift), factor explanation drawer, and opt-in `"Recommended"` sort/tab; add `IAuthorityBus`-backed Settings rows (`EffectiveConfigResolver` bounds + local/cloud consent toggles).
- **CloudPush & Telegram:** Implement Admin `AdminMlPushTriageOrchestrator` (calling `IPushChannelAdapter`) + Mobile `PushWakeHandler` + `CloudPushSyncPlugin.TriggerSyncAsync` delta sync + iOS `BGProcessingTask` & Android Store `WorkManager` local update jobs; replace Telegram static `ProjectMatchPolicy` with injectable `IProjectMatchEvaluator`, priority-ordered `ClaimDueAsync`, `RelTelegramDigestBatching`, and inline feedback buttons (`TelegramCallbackCodec`).
- **Verify:** End-to-end headless tests (`SmartTriagePipelineTests`, `GrouperUrgencyTests`, `TelegramMatchEvaluatorTests`, `MobilePushWakeTests`).

### Phase 7 — Mechanical Quality Gates & Full Verification Suite
- **New `MaintainabilityBudgetGate.cs` in `apps/admin/tools/ParserTests/`** (baseline + shrinking ratchet modeled on `RingBudgetGate`):
  - Enforces non-growing baseline & target ceilings: ctor params (`≤ 7`), method params (`≤ 6`), method length (`≤ 80L`), non-partial class length (`≤ 600L`), `0` new `GetService`/`GetRequiredService`/`IPlatformApplication.Current?.Services` outside composition roots.
  - Enable `S107` and `CA1502` in `.globalconfig` with explicit baseline budgets; elevate `MA0051`/`MA0048` back from `suggestion` for new files.
- **New `MlVendorImportWallGate.cs` in `ParserTests/`** (modeled on `TransportVendorImportWallGate`): seals `Microsoft.ML`, `Microsoft.ML.OnnxRuntime`, `TorchSharp`, `LLamaSharp`, `CoreML`, `Android.NeuralNetworks` strictly to declared per-host adapter files (and adds them to `TopologyBoundaryGate.FoundationForbiddenPackages`), with fired-fixture self-tests.
- **Extended Gates:** Update `RepositoryOwnershipGate` (`ml_*`, `user_bids`), `FlowControlGate` (`AuditedMemoryStreamHotPaths` + `MlIntelligenceSchemaModule` write-barrier checks), `TypingTiersGate` (`AuditedPureDomainTypes`), and `MobileStoreComplianceGate` (RX-12 unsubscribe checks + zero banned permissions).
- **Full Deterministic E2E Verification Suite:** Fault-injection tests proving `100%` graceful fallback under simulated OOM/Hard RAM pressure, thermal throttle, metered network, cloud HTTP 500/timeout, corrupt SHA-256 artifact, disabled `/ff` kill switch, and missing bidder rows.

---

## 5. Parallel Subagent Execution Wave Matrix

Every wave assigns **strictly disjoint file ownership** (zero two subagents edit the same file in the same wave):

| Wave | Phase(s) | Parallel Subagent Slices (Disjoint Files) | Barrier Gate Before Next Wave |
| --- | --- | --- | --- |
| **W0** | Phase 0 | **A:** `docs/` (`ADR-0025`, v4 record, index) · **B:** Dead params + `Telegram.csproj` + `ProviderLiteralGate` + `Desktop/App.xaml.cs` · **C:** `sources/*/XxxModule.cs` Bronze DI + `HumanizeKey`/`SurfaceMapper` | `ParserTests` + `Engine.Tests` + `Admin.Tests` + `Telegram.Tests` |
| **W1** | Phase 1 | **A:** `Foundation/ChannelIdentity` + `Maui.Shared` shared startup/marshal + `Desktop/Mobile MauiProgram.cs` · **B:** `Runtime` Flow/Transport DI extensions + `Admin/Program.cs` vertical splits · **C:** `Runtime` Bronze/Fetcher/Parser bases + `sources/*` dedup | Full test suites + `TopologyBoundaryGate` + `MedallionBoundaryGate` |
| **W2** | Phase 2 | **A:** `Runtime` (`SourcePipelineFactory`, `EnrichmentWorker`, `WorkerPool`, `PollService`, `SourceFeedStore`, `SourceTransportPipeline`, `ProjectRepository`) · **B:** `Admin/Ingestion` + `Admin/Services` (`AdminIngestionStore`, `IngestionProcessor`, `PipelineCoordinator`, `SavedQueryPoller`) · **C:** `Admin/Analytics` (`DuckDbAnalyticsProjection`, `DashboardPageReader`, `ProjectionFactMapper`) · **D:** `Admin/Api` + `Admin/Persistence` + `Telegram/Persistence` | Full test suites + zero warnings increase |
| **W3** | Phase 3 | **A:** `Maui.Shared` ViewModels (`Settings`, `ProjectFeed`, `ProjectDetails`, `ProfileEntry`, `DesignDataSeeder`) · **B:** `apps/mobile` pages (`Home`, `More`, `Search`, `Saved`, `Info`, `Onboarding`, `Profile*`, `Projects*`, Sheets) · **C:** `Admin/Components/AdminChartPanel.razor` | `ParserTests` + `Engine.Tests` + `FacadeBoundaryGate` (0 allowlist entries!) |
| **W4** | Phase 4 | **A:** `Runtime` `MlIntelligenceSchemaModule` + `Ml*` & `UserBidRepository` · **B:** `Desktop` bookmark parity + organic feedback capture + `DeviceHealthProbe.iOS.cs` `NWPathMonitor` · **C:** `AdminTrainingDatasetExporter` + `tools/ml_train_baseline.py` | `SchemaParityGate` + `RepositoryOwnershipGate` + `MlPersistenceTests` + `ml_train_baseline.py` exit `0` |
| **W5** | Phase 5 | **A:** `Types` (`MlBrands`, `MlShapes`) + `Foundation` ports/signals + `docs/TYPES_CATALOG.md` + `PublicAPI.Unshipped.txt` *(runs first briefly or locked contract)* → then **B:** `Capabilities/Core/Ml/*` + flags/facade · **C:** `Runtime/Services/Ml/*` · **D:** `Admin` scorer/abuse/API wiring | `TypingTiersGate` + `FeatureFlagGate` + `MlRoutingLadderTests` + `ManagedScorerParityTests` |
| **W6** | Phase 6 | **A:** `Runtime` `EnrichmentWorker` + `NotificationGrouper` + `NotificationEnvelope` · **B:** `Maui.Shared` + `Desktop` + `Mobile` (senders, pills, Recommended tab, PushWake, BG tasks) · **C:** `Admin` CloudPush orchestrator · **D:** `Telegram` match evaluator + feedback callbacks | `SmartTriagePipelineTests` + `TelegramMatchEvaluatorTests` + `MobileContractsGate` |
| **W7** | Phase 7 | **A:** `ParserTests/MaintainabilityBudgetGate.cs` + `MlVendorImportWallGate.cs` + `.globalconfig` · **B:** Extended gates + fault-injection E2E suite + doc sync sweep | All commands in §6 green |

---

## 6. End-to-End Verification & Acceptance Criteria Matrix

```powershell
# 1. Static architecture, typing, topology, ML vendor wall & maintainability ratchet gates
dotnet run --project apps/admin/tools/ParserTests

# 2. Repo-wide error-handling discipline audit
dotnet run --project apps/desktop/tools/ErrorHandlingAudit --no-build -- .

# 3. Core, Runtime, ML routing, DST & retention tests
dotnet test apps/admin/tests/MostaqlK.Engine.Tests --no-restore

# 4. Admin ingestion, DuckDB, API, CloudPush & scoring parity tests
dotnet test apps/admin/tests/MostaqlK.Admin.Tests --no-restore

# 5. Telegram match evaluator, priority delivery & callback tests
dotnet test apps/telegram/tests/MostaqlK.Telegram.Tests --no-restore

# 6. Offline baseline ML training pipeline & artifact SHA-256 verification
python tools/ml_train_baseline.py --dry-run
```

*(Full Windows/Android/iOS MAUI native app compilation stays user-run per repository preference unless explicitly requested.)*

### Hard Acceptance Criteria
- [ ] Every existing test suite passes with **0 failures** (`ParserTests`, `ErrorHandlingAudit`, `Engine.Tests`, `Admin.Tests`, `Telegram.Tests`).
- [ ] **`MaintainabilityBudgetGate` green:** peak ctor params `≤ 7`, peak method params `≤ 6`, zero new methods `> 80`L, zero new non-partial classes `> 600`L, `0` Service Locator calls in `apps/mobile/Features/`, `0` allowlist entries in `FacadeBoundaryGate`.
- [ ] **True 1-line source OCP:** adding a 5th source touches only `sources/MostaqlK.Sources.<New>/` + 1 DI line (zero edits to `Program.cs`/`MauiProgram.cs`/`MedallionReprojectCli` persistence lists).
- [ ] **ML Vendor Isolation:** `MlVendorImportWallGate` passes with fired-fixture self-tests; `Capabilities` maintains **`0` `<PackageReference>`**; `Runtime` maintains **`0` native RID binaries**.
- [ ] **Deterministic Fallback Proof:** Under simulated `Hard` RAM pressure, thermal throttling, metered network, offline/HTTP 500 cloud, corrupt artifact SHA-256, disabled `ops.ml.scoring.enabled`, and missing bidder data, every host completes scoring and triage cleanly on `DeterministicHeuristicFallback` with an explicit `ScoringAuditTrail` reason and **0 crashes / 0 hangs**.
- [ ] **Feedback & Privacy Integrity:** `MarkAllAsReadAsync` emits `origin='bulk_action'` (never polluting organic read labels); unbookmark/mark-unread preserve event history; `ml_predictions_cache` never adds columns to `projects`; Cloud ML sends **0 cookies/tokens/PII** and remains completely inactive when consent or `rel.ml.cloud_inference.enabled` is OFF.
- [ ] **Smart Notification Proof:** High-winnability projects route through `CriticalSniper` (Android `projects_critical` / iOS `TimeSensitive`, bypassing `NotificationGrouper`); low-score/failed/closed projects suppress silently without inflating unread badges; Telegram inline feedback persists into the feedback loop.
