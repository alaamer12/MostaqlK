# Unified Staged Flow Control, Topology & Mobile Dual-Mode Architecture Plan (`ADR-0024` — v2.1)

> **Status:** v2.1 Architectural Blueprint — Decisions **Q1–Q4** Locked; Full Library Trio Impact Audit Complete; Ready for Final Approval Before Wave 0 Execution  
> **Date:** 2026-12-30  
> **Scope:** Cross-tier first-class throughput, concurrency, fairness, backpressure, adaptive rate-regulation, SQLite write-serialization, unified execution topology, native Mobile Dual-Mode (`LocalStandalone` vs. `CloudPush`), and sealed production-ready HTTP library trio (`RecyclableMemoryStream`, `Microsoft.Extensions.Http.Resilience`, `Meziantou.Framework.Http.Caching`) across `MostaqlK.Types`, `MostaqlK.Foundation`, `MostaqlK.Capabilities`, `MostaqlK.Sources.*`, `MostaqlK.Runtime`, `MostaqlK.Maui.Shared`, `apps/admin`, `apps/desktop`, `apps/mobile`, and `apps/telegram` (`apps/web` remains isolated with zero `.NET` dependencies).  
> **Governing Skills & ADRs:** `/topology` (7 Discovery Gates + Minimum-Viable-Tiers + Adversarial Stress-Test Bank) · `/architecture` (all 12 pillars: `language`, `error`, `ui`, `accessibility`, `display`, `db`, `plugin`, `cross-platform`, `seams`, `media`, `testing`, `gates`) · `/native` (iOS/Android lifecycle, thermal/battery, offline outbox, Binder restoration, frame-0 launch) · `/notifications` (4 OS layers, `G1`–`G4` gates, FCM HTTP v1 / APNs HTTP/2, 12 red-line rules) · `/thebest` · `/clean-architecture` · `/typing` (3-tier) · `/bugfree` (`TimeProvider` SSOT, zero drift) · `/ff` × `/fc` · `/api-design-patterns` · `/de-pipeline` · [`docs/decisions/repository-topology.md`](docs/decisions/repository-topology.md) · [`docs/decisions/desktop-mobile-host-split.md`](docs/decisions/desktop-mobile-host-split.md) · `ADR-0005` (superseded in part by `ADR-0021` & `ADR-0024`) · `ADR-0011` (512 MB swapless container) · `ADR-0014` (Hangfire `1..4` workers & 15s shutdown) · `ADR-0021` (`EffectiveConfigResolver` 6-layer bounds) · `ADR-0022/0023` (Medallion Bronze/Silver atomic commits).

### Locked Owner Decisions (Q1–Q4)

| ID | Decision | Locked Choice | Binding Architectural Consequence |
| --- | --- | --- | --- |
| **Q1** | **Mobile Data-Delivery & Transport Architecture** | **Dual-Mode (`MobileSyncMode`) + Native OS TLS Handlers** | Mobile officially supports **two orthogonal modes** (docs updated in Phase 0): **(1) `LocalStandalone`** (no cloud server) scrapes directly on-device within OS background caps (`SideloadPersistent` `specialUse` FGS on sideload APK vs. `StoreCompliant` `JobScheduler` 15m + `dataSync` 6h awareness on Android Store; `BGAppRefreshTask`/`BGProcessingTask` on iOS), widening `AllowedTransportTiers` to `Requests + Auto` backed solely by native OS handlers (`AndroidMessageHandler`/`NSUrlSessionHandler`, zero `Loxifi` binary). **(2) `CloudPush` (24/7 WhatsApp-style)** delegates scraping to `apps/admin` and delivers alerts via FCM HTTP v1 / APNs HTTP/2 + Platform API v1 keyset delta sync with **`0 RPM` local scraping** (`SurfaceFlowEnvelope.MobileCloudPush`) and local SQLite acting as a frame-0 read cache + durable Offline Outbox. |
| **Q2** | **Admin Concurrency Decoupling (512 MB Swapless Container)** | **Option (A) — Decoupled** | `HangfireWorkerCount` stays strictly `1..4` (default `2`, `ADR-0014`) for recurring jobs, DuckDB rollups, and maintenance. `AdminIngestionIoConcurrency` is decoupled at `1..16` (default `8`), bounded by `HtbCreditPool` + Loop B `MemoryGovernor` (`75%/88%` RAM hysteresis). |
| **Q3** | **Admin Live Flow Telemetry UI** | **Option (A) — Ship in Phase 4** | Ship Admin-authorized `GET /api/v1/flow/telemetry` (`ETag` + `Cache-Control: no-store` + RFC 9457 error mapping) and a compact, accessible tabular-nums Blazor Flow Control tributary status strip in Phase 4. |
| **Q4** | **Production-Ready HTTP Library Trio & Scraping Isolation** | **Adopt 3 Sealed Libraries + Tuned `HttpMessageInvoker`/`SocketsHttpHandler` (Reject `Refit` for now)** | **(1) `Microsoft.IO.RecyclableMemoryStream` (`4.0.1`)** sealed in `runtime/MostaqlK.Runtime/Infrastructure/Buffers/PooledStreamFactory.cs` (`FLW-W07`) replaces all 8 audited raw `new MemoryStream()` + `new byte[]` HTTP/CFFI/Platform-API hot paths to eliminate LOH fragmentation in 512 MB Admin & Mobile. **(2) `Microsoft.Extensions.Http.Resilience` (`11.1.0`, Polly v8)** sealed in `runtime/MostaqlK.Runtime/Infrastructure/Http/InternalApiHttpClientBuilder.cs` (`FLW-W08`) wired strictly to internal Platform API (`Telegram`, `Mobile CloudPush`) and outbound Push dispatch (`Admin` FCM/APNs) with DI `TimeProvider`; **strictly banned** from external scraping (`SourceTransportPipeline`, `sources/*`, `FlowExecutionKernel`) and **Hedging banned globally**. **(3) `Meziantou.Framework.Http.Caching` (`2.0.13`) + `Meziantou.Framework.Http.Caching.InMemory` (`2.0.17`)** sealed in `InternalApiHttpClientBuilder.cs` (`FLW-W09`) replaces the unbounded manual `_etagCache` `ConcurrentDictionary` in `apps/telegram/Infrastructure/PlatformApi/PlatformApiHttpClient.cs:41` and powers `Mobile CloudPush` delta sync with bounded RFC 9111 `ETag`/`304 Not Modified` + DI `TimeProvider`; **strictly banned** from external scraping. **(4) Rejected now:** `Refit` (friction with `TypingTiersGate` Brands, `Result<T>` double-wrapping, and MAUI Native AOT `JsonSerializerContext` for ~6 endpoints); `HybridCache` remains optional future Admin optimization. **(5) Core Scraping Transport:** Tuned pooled `HttpMessageInvoker` + `SocketsHttpHandler` (`EnableMultipleHttp2Connections = true`, `PooledConnectionLifetime = 5m`, `PooledConnectionIdleTimeout = 2m`, `MaxConnectionsPerServer = 16`, socket-level SSRF `ConnectCallback`) + pooled `HandlerBackedCffiHttpEngine` on Mobile + existing `Loxifi.CurlImpersonate 2.0.3` behind `ICffiHttpEngine`. |

---

## 0. v1 → v2.1 Post-Mortem Changelog & Forensic Codebase Diagnosis (12 Verified Root Causes)

### 0.1 Explicit v1 Architectural Defects Corrected in v2 & v2.1

| # | Defect Caught in v1 | Why It Violated MostaqlK Standards | How v2 / v2.1 Fixes It |
| --- | --- | --- | --- |
| **1** | **Cross-host engine duplication (missing `/topology`)** | v1 designed **three separate execution loops** (`Admin/FlowIngestionEngine`, `Runtime/PollService+WorkerPool+EnrichmentWorker`, `Telegram/DeliveryWorkerService`) without running `/topology` Discovery Gates, Minimum-Viable-Tiers justification, or the Adversarial Stress-Test Bank. | **§1** introduces ONE generic, host-agnostic 4-Stage SEDA **`FlowExecutionKernel<TKey, TWork, TFetchResult, TCommitResult>`** in `runtime/MostaqlK.Runtime/Services/FlowControl/`. Admin, Desktop, Mobile (`LocalStandalone` & `CloudPush`), and Telegram plug in ONLY thin `IWorkFrontierSource`, `IWorkStageExecutor`, and `IWorkCommitSink` adapters. Proves zero unearned 6th root tier (Test 10). |
| **2** | **Shallow `/architecture` pillar coverage** | v1 named pillars without binding concrete specs for: `plugin/` (OCP 4-Extension Gate + `SettingsCatalog.Builtin` rows + Build-time vs. Runtime axes), `error/` (consumer-specific payloads, boundary mapping, redaction, `BatchResult<T>`), `display/` (surface-class notation, `tnum`, BiDi, zero-inline-Arabic), `seams/` (One-File Swap Test inventory, Import/Markup walls, `SettingsViewModel` ratchet), `cross-platform/` (orthogonal axes & Single-Axis Filename Law), `testing/` (No-String Rule generators), or `gates/` (14-field Gate Register). | **§3** authors binding specifications across all 12 `/architecture` pillars with concrete types, descriptor rows, payload tables, swap tests, ratchet batches, test generators, and 14-field Gate Register cards. |
| **3** | **Missing `/native` & `/notifications` engineering for Mobile Dual-Mode** | v1 ignored Mobile's 4 OS layers, `G1`–`G4` gates, Play Store `G2` manifest rejection traps, notification sender collisions/missing group summary/missing `TaskStackBuilder`/inline Arabic strings, missing APNs `remote-notification` & `BGProcessingTask` entries, FCM `data`-only vs. `notification` payload trap, push-token rotation/logout revocation, Offline Outbox, frame-0 `<400ms` cache, `<1 MB` Binder restoration, and battery/thermal/metered Loop B probing. | **§4** specifies the full native Android 10–16 & iOS 14–26 Dual-Mode architecture covering `LocalStandalone` and `CloudPush` (24/7 WhatsApp-style), all 12 `/notifications` red-line rules, and complete `/native` resilience contracts. |
| **4** | **Stale file path in v1** | v1 cited `apps/mobile/Background/BoundedBackgroundCycle.cs`, which does not exist. | Verified real path is `apps/mobile/Services/Background/BoundedBackgroundCycle.cs` — corrected everywhere in v2. |
| **5** | **Unsealed manual HTTP buffering, unbounded `_etagCache` & per-request Mobile handler churn (added in v2.1)** | v2 did not evaluate production-ready .NET HTTP libraries (`RecyclableMemoryStream`, `Microsoft.Extensions.Http.Resilience`, `Meziantou.Framework.Http.Caching`) or catch `HandlerBackedCffiHttpEngine` creating a fresh `HttpClient` per request and 8 unpooled `MemoryStream` hot paths. | **Q4**, **Root Cause 12**, **§3.3 (`FLW-W07`..`FLW-W10`)**, **§3.9**, and **§5 (`DST-9`)** lock the 3 sealed libraries exclusively in `MostaqlK.Runtime.csproj` with full import/isolation walls and exact file-by-file migration. |

### 0.2 Twelve Verified Forensic Root Causes

Every defect below was verified directly against the live filesystem on `2026-12-30`:

#### Root Cause 1 — Admin Discovery Starves All Work for 60+ Seconds Every 60 Seconds
- **Files:** `apps/admin/src/MostaqlK.Admin/Ingestion/SourceRuntime.cs:29, 43, 297-352`, `apps/admin/src/MostaqlK.Admin/Hangfire/JobRegistry.cs:57-68, 105-122`
- **Mechanism:** `SourceRateController` uses **one** `_requestGate = new SemaphoreSlim(1, 1)` (`:29`) AND **one** `_nextRequestAtUtc` clock (`:43`) shared by both `SourceRequestKind.Discovery` and `SourceRequestKind.Work`.
  - When `Discovery` acquires a permit (`:309-313`), it computes `floor = max(_discoveryFloor [60s], _minimumSpacing [1.5s]) = 60s`, applies ±10% jitter (`~60–66s`), and writes `_nextRequestAtUtc = DateTimeOffset.UtcNow + spacing` (`:346`).
  - Every `Work` request then enters `WaitForSpacingAsync` (`:342, :365-383`) and sleeps until `UtcNow >= _nextRequestAtUtc` — **freezing ALL enrichment and lifecycle work on that source for 60+ seconds after every single Discovery request**.
  - Because `RecurringCronFor(descriptor)` (`JobRegistry.cs:105-122`) evaluates to `* * * * *` (every 60s) for all 4 current sources (`Mostaql` 10s, `Nafezly` 60s, `Upwork` 60s, `Elharefa` 30s), Discovery repeatedly resets the shared 60s wall and permanently starves Work.
  - Holding `_requestGate(1, 1)` across both `WaitForSpacingAsync` and `_work.WaitForTokenAsync` (`:299-351`) also causes reverse head-of-line blocking: a `Work` waiter blocks `Discovery` from spending its reserved P1 bucket.

#### Root Cause 2 — Admin Head-of-Line Starvation, Hidden `1..4` Clamp, Backoff Churn Storm & Indefinite Signal Starvation
- **Files:** `apps/admin/src/MostaqlK.Admin/Configuration/AdminOptions.cs:13, 64`, `apps/admin/src/MostaqlK.Admin/Program.cs:106, 202-205, 460, 470`, `apps/admin/src/MostaqlK.Admin/Ingestion/IngestionBackgroundService.cs:41-47`, `apps/admin/src/MostaqlK.Admin/Ingestion/IngestionProcessor.cs:73-149`, `apps/admin/src/MostaqlK.Admin/Ingestion/SourceAccessPolicy.cs:56-92`
- **Mechanism:**
  - **Silent `1..4` clamp override:** `Program.cs:106` validates `AdminOptions` (clamping `HangfireWorkerCount` to `1..4`); `Program.cs:202-205` loads saved `AdminRuntimeSettings.WorkerCount` (UI permits `1..8`, default `4`) into `options.HangfireWorkerCount` and passes it to Hangfire (`:460`); finally `Program.cs:470` calls `AddAdminIngestion(options)` which invokes `options.Validate()` a **second time**, silently re-clamping `options.HangfireWorkerCount` back down to `1..4` (default `2`) before `IngestionBackgroundService` reads it.
  - **Worker-slot starvation:** `IngestionBackgroundService` reuses `HangfireWorkerCount` as its HTTP ingestion worker count. Inside `IngestionProcessor.ProcessOneAsync:149`, a worker claims a SQLite lease **first** (`:88`) and then **blocks holding the worker slot + active SQLite lease + `_requestGate`** inside `await runtime.Rate.WaitForWorkAsync(cancellationToken)`. With 2 workers, two slow `Mostaql` waits freeze `Nafezly`, `Upwork`, and `Elharefa` even when their budgets are idle and due work exists.
  - **Backoff/budget churn storm:** `IsBackingOff` (`:113-119`) and `HasWorkBudget` (`:141-147`) are checked **after** `ClaimNextAsync`. On failure, `ProcessOneAsync` updates SQLite (`TryReleaseAsync`, pushing `due_at_utc` +10m or +1m) and returns `1`, causing `ProcessBatchAsync(32)` to churn up to 32 queued items per worker rewriting SQLite rows unnecessarily.
  - **Indefinite signal starvation:** `IngestionWorkSignal.WaitAsync` (`SourceAccessPolicy.cs:56-92`) awaits `_signal.WaitAsync(ct)` with **no timeout or timer wakeup**. When `HardPressure == true` (`:73`), when retryable items sit with future `due_at_utc`, or when a rate-limit backoff expires, `ProcessOneAsync` returns `0` and all workers sleep forever until an unrelated Discovery finds `New > 0 || Reopened > 0` or Lifecycle enqueues `> 0`.

#### Root Cause 3 — Sequential Multi-Source Loops, Shared DWRR Corruption & Redundant Auth DB Writes
- **Files:** `apps/admin/src/MostaqlK.Admin/Services/PipelineCoordinator.cs:534-555, 616-650`, `apps/admin/src/MostaqlK.Admin/Services/SavedQueryPoller.cs:76-86, 124`, `apps/admin/src/MostaqlK.Admin/Ingestion/DwrrScheduler.cs:123-138`, `apps/admin/src/MostaqlK.Admin/Ingestion/SourceAccessPolicy.cs:47-51`
- **Mechanism:**
  - `ExecutePipelineAsync`, `ExecuteLifecycleAsync`, and `SavedQueryPoller.PollDueAsync` loop sequentially with `foreach` across sources/queries — each source waits in line for the preceding source's rate-limit delay and network round-trip.
  - `ExecuteLifecycleAsync` (`:630`) mutates the **exact same `DwrrScheduler` instance** as `IngestionProcessor` (`:82`), corrupting deficit counters and round-robin cursors across two distinct pipeline stages.
  - `DwrrScheduler.FreezeColdLane(TimeSpan duration)` (`:123-138`) checks `if (duration <= TimeSpan.Zero) return;` and then **ignores the `duration` parameter**, computing `DateTimeOffset.UtcNow.Add(_rateLimitFreezeDuration)` instead (and bypassing `TimeProvider`).
  - `SourceAccessPolicy.PrepareAsync` (`:47-51`) executes a SQLite `UPDATE admin_source_state SET auth_mode = @mode` **and** emits `LogInformation` on **every single call** — invoked **twice per work item** (`IngestionProcessor.cs:129, :163`) and **twice per discovery** (`PipelineCoordinator.cs:703, :729`).

#### Root Cause 4 — Repo-Wide SQLite `DEFERRED` Upgrade Deadlocks & Missing Single-Writer Barrier
- **Files:** `runtime/MostaqlK.Runtime/Infrastructure/Database/SqliteConnectionFactory.cs:83-101`, `DbWriteContext.cs:10`, `apps/admin/src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:86, 229, 563, 647, 786, 938, 1070, 1123, 1345, 1434, 1296-1308`, `runtime/MostaqlK.Runtime/Infrastructure/Database/Medallion/BronzeSilverCoordinator.cs:79, 130, 228, 275`, `runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/SqliteTransportLadderStateStore.cs:37, 99`, `runtime/MostaqlK.Runtime/Services/Pipeline/PollService.cs:269-291`
- **Mechanism:**
  - **Zero** occurrences of `BEGIN IMMEDIATE` or `deferred: false` exist across all ~30 SQLite `BeginTransaction*` call sites in `Admin`, `Runtime`, and `Telegram`.
  - **Zero** process-wide write serialization lock exists in `SqliteConnectionFactory` or `DbWriteContext` — directly contradicting [`docs/contract/relational_write_arbitration.md`](docs/contract/relational_write_arbitration.md) ("Layer 2 owns … serialized write queuing"). `SqliteTransportLadderStateStore` keeps a private `_writeGate` (`:37`) uncoordinated with `AdminIngestionStore`, `BronzeSilverCoordinator`, or repositories.
  - Read-then-write `DEFERRED` transactions acquire a `SHARED` lock first and upgrade to `RESERVED` mid-transaction; under concurrent writers SQLite fails immediately with `SQLITE_BUSY`, **bypassing `busy_timeout = 5000`**.
  - `SqliteConnectionFactory.CreateConnection()` runs `PRAGMA journal_mode = WAL;` (`:95`) **before** `PRAGMA busy_timeout = 5000;` (`:96`), executing 4 PRAGMAs on every connection open. `AdminIngestionStore.OpenConnection()` (`:1296-1308`) redundantly re-executes 4 PRAGMAs on every single DB call.
  - `PollService.PollOnceAsync` (`:269-291`) performs 2 separate SQLite commits per discovered project (100 `fsync` cycles for a 50-job Upwork page).

#### Root Cause 5 — MAUI Double Rate-Limiting & Silently Defeated User Settings
- **Files:** `runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/SourceRequestGateBootstrap.cs:14-49`, `runtime/MostaqlK.Runtime/Services/Pipeline/SourcePipelineFactory.cs:107-109`, `apps/desktop/MauiProgram.cs:651`, `apps/mobile/MauiProgram.cs:615`, `packages/MostaqlK.Maui.Shared/Features/Settings/ViewModels/SettingsViewModel.cs:1402-1513`
- **Mechanism:** Both Desktop and Mobile register a `DescriptorRequestGate` permanently pinned to `descriptor.DefaultRequestsPerMinute` with `safeRequests: true`. Every MAUI poll/enrichment request waits **first** on `SourcePipeline.Limiter` (user settings + ADR-0021 `EffectiveConfigResolver` + `SafeRequests`), and **then waits again** inside `SourceTransportPipeline.SendWithRedirectsAsync:425` on `DescriptorRequestGate` — which `SettingsViewModel` never updates. Raising Mostaql above 2 RPM or disabling `SafeRequests` is silently defeated.

#### Root Cause 6 — MAUI `EnrichmentWorker` Slot Starvation & Mobile Warm-Process Channel Poisoning
- **Files:** `runtime/MostaqlK.Runtime/Services/Pipeline/WorkerPool/EnrichmentWorker.cs:23-30, 84-90, 270-299`, `runtime/MostaqlK.Runtime/Services/Pipeline/WorkerPool/WorkerPool.cs:315`, `apps/mobile/Services/Background/BoundedBackgroundCycle.cs:88-92, 99-135`
- **Mechanism:**
  - On transient failure, `EnrichmentWorker.ProcessAsync` sleeps `1m -> 2m -> 4m -> 8m` (up to 15 min) inline inside `Task.Delay` while holding an active worker slot (leaving Mobile with `1–2` slots frozen on a single flaky project).
  - `WaitForPlatformEnabledAsync` (`:84-90`) busy-polls `Task.Delay(250)` indefinitely while disabled instead of awaiting an `IAuthorityBus` signal.
  - `WorkerPool.StopAsync()` (`:315`) calls `_discoveryQueue.Complete()`, permanently closing the singleton `Channel<EnrichmentWorkItem>`. When Android `PollJobService` or iOS `BgAppRefresh` runs `BoundedBackgroundCycle.RunAsync` and stops a pool it started inside a warm process, every subsequent `StartAsync` or `PollOnceAsync` permanently fails with `ChannelClosedException`.
  - `BoundedBackgroundCycle.RunAsync:88-92` polls enabled sources sequentially inside the time-boxed OS wake budget instead of fanning out in parallel.

#### Root Cause 7 — Global Cross-Source Retry Budget & Multi-Layer Retry Amplification
- **Files:** `runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/SourceTransportPipeline.cs:90-92, 717-743`, `sources/MostaqlK.Sources.{Nafezly,Upwork,Elharefa}/*Fetcher.cs`, `runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/RequestsTransportPlugin.cs:168-173`, `apps/admin/src/MostaqlK.Admin/Services/PlaywrightElharefaBrowserFallback.cs:75-78`
- **Mechanism:**
  - `SourceTransportPipeline._recentOutcomes` (`Queue<bool>`, window `100`, max retries `10`) is **global across all sources**; 10 retries on one degraded platform starve retries for every healthy platform.
  - `NafezlyFetcher`, `UpworkFetcher`, and `ElharefaFetcher` execute inline 429 retry loops (`Max429Retries = 3`, backoff cap `45s`) around `_pipeline.SendAsync(...)`, multiplying retry storms (`4 × 5 = 20` attempts per project) and hiding 429s from Admin's rate controller until all 4 attempts fail.
  - All 4 fetchers eagerly construct an unused `_httpClient` even when `_pipeline` is injected.
  - `RequestsTransportPlugin.CreateClient` (`:168-173`) omits the socket-level `ConnectCallback` SSRF guard present in `HttpClientPolicyFactory.Create`, leaving a DNS-rebinding gap between pre-send DNS check and TCP connect.
  - `PlaywrightElharefaBrowserFallback.GetStringAsync` (`:75-78`) allocates a fresh `TransportPluginRegistry` + `SourceTransportPipeline` on every call.

#### Root Cause 8 — Single 429 Zeroes Mostaql Work Budget
- **Files:** `apps/admin/src/MostaqlK.Admin/Ingestion/SourceRuntime.cs:396-413`
- **Mechanism:** At Mostaql's default `baseRpm = 2` (`_discoveryRpm = 1`, `_currentWorkRpm = 1`), `OnRateLimited()` computes `ceiling = 1`, `floor = ceiling >= 6 ? 6 : 0` (`0`), `halvedTotal = max(1, 2 / 2.0) = 1`, `_currentWorkRpm = max(0, 1 - 1) = 0`. A single HTTP 429 sets `HasWorkBudget = false` for at least 5 clean minutes.

#### Root Cause 9 — Telegram Head-of-Line Chat Starvation & SQLite N+1 Reader-Locking
- **Files:** `apps/telegram/Application/DeliveryWorkerService.cs:29-95`, `apps/telegram/Application/FeedSyncService.cs:55-148`, `apps/telegram/Infrastructure/Persistence/SqliteBotStores.cs:187-269`
- **Mechanism:**
  - `DeliveryWorkerService` loops sequentially with `foreach` and sleeps inline for a chat's 1 msg/s courtesy floor (`Task.Delay`), starving ready chats under the 30 msg/s global budget.
  - `lastSend` (`:43`) resets to `DateTimeOffset.MinValue` every batch (allowing bursts across batch boundaries).
  - `_lastPerChatSend` (`:29`) grows unboundedly without LRU eviction.
  - `SqliteBotStores.ClaimDueAsync` (`:187-269`) runs without a transaction and executes 4 extra queries + 1 `UPDATE` per row **while holding an open `SqliteDataReader` on the same connection**.
  - `FeedSyncService` polls saved queries sequentially and enqueues subscriber matches N+1.

#### Root Cause 10 — Envelope, Memory Probe, Docs & Gate Drift
- `SurfaceConfigEnvelopes.MobileAndroid` / `MobileIos` declare `TransportTierNames.RequestsOnly` (`SurfaceConfigEnvelopes.cs:56, 63`), yet `apps/mobile/MauiProgram.cs:209-225` wires `HandlerBackedCffiHttpEngine` and `SourceTransportPipeline` never checks `AllowedTransportTiers`.
- `AnalyticsResourceProbe` calls `CgroupMemoryReader` (using `Environment.WorkingSet` outside containers), contradicting `AnalyticsResourceSnapshot.Unknown()` (`GC.GetTotalMemory(false)`).
- `docs/steering/tech/shared/pipeline-and-concurrency.md:29, 52` claims `DiscoveryQueue` is unbounded; `DiscoveryQueue.cs:22, 29` is `Channel.CreateBounded(256)` with `FullMode.Wait`.
- `apps/admin/tools/ParserTests/AccessVesselGate.cs:246` references stale path `packages/MostaqlK.Maui.Shared/Services/SourceRequestGateBootstrap.cs` and omits `AdminOptions.cs`.

#### Root Cause 11 — Mobile Dual-Mode, Manifest `G2` Policy, Notification Channel/Grouping & Localization Defects *(Newly Verified in v2)*
- **Google Play `G2` manifest rejection trap (`apps/mobile/Platforms/Android/AndroidManifest.xml:10-29`):** Unconditionally declares `FOREGROUND_SERVICE_SPECIAL_USE`, `specialUse` service `PollForegroundService`, AND `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS` inside the single shared manifest. Publishing this artifact to Google Play triggers automatic `G2` rejection unless `-p:DistributionTrack=store` strips sideload-only declarations.
- **Hardcoded inline Arabic strings & missing critical channel (`apps/mobile/Platforms/Android/AndroidNotificationChannels.cs:16, 22`, `apps/mobile/Platforms/Android/Background/PollForegroundService.cs:335, 341`):** Inline Arabic literals (`"مراقبة المشاريع"`, `"مشاريع جديدة"`, `"الفحص الدوري يعمل في الخلفية"`, `"إيقاف"`) violate [`docs/architecture/display-architecture.md`](docs/architecture/display-architecture.md) zero-inline-Arabic rules. Only 2 channels exist (`poll`, `projects`), omitting `projects_critical` for high-priority saved-query matches and `NotificationChannelGroup` partitioning between `Stable`/`Canary`.
- **Notification collisions, missing group summary, missing back-stack & incomplete permission preflight (`apps/mobile/Platforms/Android/AndroidNotificationSender.cs:32, 64-69, 149-180, 185-195`):**
  - `_nextId` starts at `1000` in volatile memory — collides and overwrites live tray notifications after process restart.
  - `HasNotificationPermission` checks `POST_NOTIFICATIONS` only, skipping `manager.AreNotificationsEnabled()`, `channel.Importance == NotificationImportance.None`, and `group.IsBlocked`.
  - Calls `builder.SetGroup(sourceGroupKey)` (`:179`) without posting a companion `SetGroupSummary(true)` notification.
  - Builds `PendingIntent.GetActivity(..., MainActivity, ...)` directly (`:149-159`) without `TaskStackBuilder` synthetic parent back-stack (Cold-Launch taps exit straight to launcher on Back).
  - Zero idempotent `event_id` deduplication cache for at-least-once Cloud Push deliveries.
- **Missing iOS push/processing declarations & volatile IDs (`apps/mobile/Platforms/iOS/Info.plist:32-40`, `apps/mobile/Platforms/iOS/IosNotificationSender.cs:18, 39, 176-208`):** `UIBackgroundModes` declares only `fetch` (missing `remote-notification` required for APNs Cloud Push); `BGTaskSchedulerPermittedIdentifiers` omits `BGProcessingTask` identifiers; `_nextId = 1000` resets on restart; zero APNs token registration/rotation/logout-revocation pipeline.
- **Conflated sync mode vs. distribution track (`apps/mobile/Services/Background/MobileBackgroundContracts.cs:11-26`):** `MobileBackgroundMode` (`SideloadPersistent` vs. `StoreCompliant`) conflates OS distribution track with data-delivery mode (no orthogonal `MobileSyncMode`: `LocalStandalone` vs. `CloudPush`).
- **Direct pipeline injection in shared ViewModel (`packages/MostaqlK.Maui.Shared/Features/Settings/ViewModels/SettingsViewModel.cs:63-67`):** Directly injects concrete runtime services (`IPollService`, `TokenBucketRateLimiter`, `WorkerPool`, `NotificationGrouper`, `IEnrichmentService`), coupling UI ViewModels directly to runtime concurrency internals instead of publishing `IAuthorityBus` signals.

#### Root Cause 12 — Per-Request Mobile `HttpClient` Socket/TLS Churn, 8 Unpooled LOH `MemoryStream` Hot Paths & Unbounded Manual `_etagCache` *(Newly Verified in v2.1)*
- **Per-request `HttpClient` & handler churn (`runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/HandlerBackedCffiHttpEngine.cs:66-82`):** Allocates a brand-new `HttpMessageHandler` and `using var client = new HttpClient(handler, disposeHandler: true)` on **every single Mobile request** — destroying TCP/TLS session reuse, HTTP/2 multiplexing, and connection pooling.
- **Suboptimal managed HTTP configuration (`runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/RequestsTransportPlugin.cs:137-174`, `HttpClientPolicyFactory.cs:42, 65-91`):** `RequestsTransportPlugin` omits `EnableMultipleHttp2Connections = true`, `PooledConnectionIdleTimeout`, `MaxConnectionsPerServer`, and socket-level SSRF `ConnectCallback`, while `HttpClientPolicyFactory.CreateNeutral()` allocates raw `new HttpClient()` with zero lifetime management.
- **Eight audited unpooled `new MemoryStream()` + `new byte[64KB/80KB]` + `.ToArray()` hot paths** causing Large Object Heap (LOH) fragmentation in Admin's 512 MB swapless container and Mobile:
  1. `runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/RequestsTransportPlugin.cs:137`
  2. `runtime/MostaqlK.Runtime/Infrastructure/Http/HttpContentReader.cs:27`
  3. `runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/HandlerBackedCffiHttpEngine.cs:153`
  4. `apps/admin/src/MostaqlK.Admin/Infrastructure/LoxifiCffiHttpEngine.cs:233`
  5. `apps/desktop/Platforms/Windows/LoxifiCffiHttpEngine.cs:235`
  6. `apps/admin/src/MostaqlK.Admin/Api/Platform/BoundedBodyReader.cs:48`
  7. `apps/admin/src/MostaqlK.Admin/Api/Platform/IdempotencyMiddleware.cs:116`
  8. `apps/admin/src/MostaqlK.Admin/Api/Platform/TransportsApiModule.cs:168`
- **Unbounded manual `_etagCache` & missing internal API resilience (`apps/telegram/Infrastructure/PlatformApi/PlatformApiHttpClient.cs:41, 137-194, 342-357`, `apps/telegram/Program.cs:72-77`):** Holds an unbounded `ConcurrentDictionary<string, (string ETag, object Value)> _etagCache` with zero eviction/size cap, zero RFC 9111 `Cache-Control`/`Vary`/stampede handling, and zero resilience pipeline attached to `AddHttpClient<IPlatformApiClient, PlatformApiHttpClient>`.

---

## 1. `/topology` Discovery, Unified Reusable Execution Kernel & Stress-Test Report

### 1.1 Evidence Ledger (Zero-Assumption Protocol)

| Claim | Status | Grounding Evidence |
| --- | --- | --- |
| Root follows a 5-tier `.NET 11` DAG (`apps/`, `capabilities/`, `sources/`, `runtime/`, `packages/`) anchored by `MostaqlK.slnx` and enforced by `TopologyBoundaryGate` | `[OBSERVED]` | `AGENTS.md`, `docs/decisions/repository-topology.md`, `apps/admin/tools/ParserTests/TopologyBoundaryGate.cs` |
| `MostaqlK.Types` (`0` ProjectRefs, `0` NuGets), `MostaqlK.Foundation` (`Types` + `Dunet` only, zero product literals/I/O), `MostaqlK.Capabilities` (`0` NuGets, zero I/O) | `[OBSERVED]` | `docs/architecture/seams-architecture.md:35-41`, `FoundationPurityGate.cs`, `TypingTiersGate.cs` |
| `IAuthorityBus` already exists in `packages/MostaqlK.Foundation/Authority/` for cross-layer reactive authority mutations | `[OBSERVED]` | `packages/MostaqlK.Foundation/Authority/AuthoritySignals.cs`, `docs/decisions/repository-topology.md` |
| `apps/desktop` and `apps/mobile` are two separate `.NET 11 MAUI` composition heads sharing `packages/MostaqlK.Maui.Shared` with independent local SQLite DBs | `[OBSERVED]` | `docs/decisions/desktop-mobile-host-split.md`, `docs/architecture/cross-platform-architecture.md:35-66` |
| `apps/telegram` is a separate headless host referencing `capabilities/`, `runtime/`, `packages/`, communicating with `apps/admin` over Platform API v1 | `[OBSERVED]` | `apps/telegram/`, `docs/decisions/repository-topology.md` |
| Mobile supports BOTH `LocalStandalone` (direct on-device scraping, native OS handlers) and `CloudPush` (24/7 WhatsApp-style push + Platform API delta sync, `0 RPM` local scraping) | `[USER-CONFIRMED]` | Decision **Q1** |
| Admin decouples `HangfireWorkerCount` (`1..4`, default `2`) from `AdminIngestionIoConcurrency` (`1..16`, default `8`) | `[USER-CONFIRMED]` | Decision **Q2** |
| Admin exposes `GET /api/v1/flow/telemetry` + compact Blazor Flow Control tributary status strip in Phase 4 | `[USER-CONFIRMED]` | Decision **Q3** |
| No 6th root tier (`flow/`) is introduced; FlowControl fits cleanly inside existing 5 tiers | `[OBSERVED]` + `[USER-CONFIRMED]` | `/topology` Test 10 Minimum-Viable-Tiers proof (§1.2) |

### 1.2 Product Ontology, Minimum-Viable-Tiers Proof & The Single Unified Execution Kernel

**Why NOT add a 6th root tier (`flow/`)?**  
Per `/topology` **Anti-Anchoring & Minimum-Viable-Tiers (Test 10)**, a new root folder is earned *only* by an independent deployment boundary, runtime dependency rule, or authority owner that cannot fit cleanly inside existing tiers. Flow Control has **zero** new deployment boundaries:
- Its **pure math & generic data structures** (`GcraValve`, `DualLoopAdaptiveController`, `HtbCreditPool`, `FrontierScheduler<TKey>`, `CoDelQueueGuard`, `IFlowGovernorPlugin`) carry zero I/O, zero product names, and zero third-party SDKs → they belong inside `packages/MostaqlK.Foundation/Core/FlowControl/` (backed by Tier-2/3 brands & shapes in `packages/MostaqlK.Types/`).
- Its **marketplace/domain profiles, surface envelopes, settings descriptors & `/ff`×`/fc` policies** carry zero I/O → they belong inside `capabilities/MostaqlK.Capabilities/Core/FlowControl/` (and `sources/MostaqlK.Sources.*` for per-site `TrafficProfile` overrides).
- Its **stateful SEDA execution engine, `SqliteWriteBarrier`, `DelayWheel`, `FlowCoordinator`, `FlowRequestGate` & transport hooks** perform I/O → they belong inside `runtime/MostaqlK.Runtime/Services/FlowControl/` and `runtime/MostaqlK.Runtime/Infrastructure/Database/`.

**Eliminating Cross-Host Duplication — One Generic `FlowExecutionKernel`:**  
Instead of maintaining three parallel scheduling/retry/backpressure loops across Admin, MAUI, and Telegram, `runtime/MostaqlK.Runtime/Services/FlowControl/FlowExecutionKernel.cs` defines **exactly one** host-agnostic, generic 4-Stage SEDA execution kernel:

```csharp
public sealed class FlowExecutionKernel<TKey, TWork, TFetchResult, TCommitResult>
    where TKey : notnull
{
    // Stage 1: Admission & Frontier (sequential, <50us, zero I/O)
    //          FrontierScheduler<TKey> + Dual-Loop GcraValve + HtbCreditPool + CoDelQueueGuard
    // Stage 2: Fetch / Send I/O (MAX PARALLEL across tributaries, bounded by HTB credits)
    // Stage 3: Parse / Transform (PARALLEL CPU-only, zero DB locks)
    // Stage 4: Durable Commit Sink (STRICTLY SEQUENTIAL per DB file via SqliteWriteBarrier)
}
```

Hosts NEVER re-implement worker loops, backoff sleeps, jittered GCRA spacing, credit reservation, timed wakeup signals, or shutdown drains. Every host plugs in **exactly three narrow domain/storage port adapters**:

1. **`IWorkFrontierSource<TKey, TWork>`**
   - `ValueTask<IReadOnlyList<TributaryReadiness<TKey>>> PeekReadyTributariesAsync(UtcInstant nowUtc, CancellationToken ct)`
   - `ValueTask<TWork?> TryClaimNextAsync(TKey key, WorkLane lane, UtcInstant nowUtc, CancellationToken ct)` *(called ONLY after Stage-1 grants permit + Flink credit — enforces Lease-or-Yield!)*
   - `ValueTask<UtcInstant?> GetNextDueWorkAtUtcAsync(CancellationToken ct)` *(guarantees timed wakeup — eliminates indefinite semaphore sleep!)*
   - `ValueTask ReleaseOrDeferAsync(TWork work, UtcInstant retryAtUtc, FlowReasonCode reason, CancellationToken ct)`
2. **`IWorkStageExecutor<TWork, TFetchResult>`**
   - `ValueTask<Result<StageExecutionOutcome<TFetchResult>>> ExecuteAsync(TWork work, FlowPermitLease permit, CancellationToken ct)` returning `(latencyMs, TransportSignalKind, retryAfterUntilUtc, payload)`.
3. **`IWorkCommitSink<TWork, TFetchResult, TCommitResult>`**
   - `ValueTask<Result<TCommitResult>> EnqueueCommitAsync(TWork work, TFetchResult result, CreditToken credit, CancellationToken ct)` — enqueues into `SqliteWriteBarrier` and releases the Flink `CreditToken` **strictly after** durable commit finishes.

#### Host Composition Matrix (Zero Duplicated Loops Across All 4 Executable Apps)

| Host & Mode | `TKey` | `IWorkFrontierSource` Adapter | `IWorkStageExecutor` Adapter | `IWorkCommitSink` Adapter | `IHostResourceProbePlugin` |
| --- | --- | --- | --- | --- | --- |
| **`apps/admin`** (24/7 Server) | `SourceId` | `AdminFrontierSourceAdapter` (`AdminIngestionStore` fenced leases, `PeekDueSourcesByLaneAsync`) | `AdminScrapingStageExecutor` (`ISourceModule` + `SourceTransportPipeline` via `FlowRequestGate`) | `AdminCommitSinkAdapter` (`SqliteWriteBarrier` + `BronzeSilverCoordinator` + `AdminIngestionStore`) | `CgroupMemoryResourceProbe` (cgroup + `GC.GetGCMemoryInfo()`) |
| **`apps/desktop`** (MAUI Desktop) | `SourceId` | `ClientDiscoveryFrontierAdapter` (`DiscoveryQueue` bounded 256 + `discovery_backlog`) | `ClientEnrichmentStageExecutor` (`IEnrichmentService` via `FlowRequestGate`) | `ClientCommitSinkAdapter` (`SqliteWriteBarrier` + `BronzeSilverCoordinator`) | `DesktopGcResourceProbe` (`GC.GetGCMemoryInfo()`) |
| **`apps/mobile`** (`LocalStandalone`) | `SourceId` | `ClientDiscoveryFrontierAdapter` (reused verbatim from `Runtime`!) | `ClientEnrichmentStageExecutor` (reused verbatim; OS native TLS handlers!) | `ClientCommitSinkAdapter` (reused verbatim) | `MobileDeviceHealthProbe` (RAM + battery + thermal + LowPowerMode + metered + `onTrimMemory`) |
| **`apps/mobile`** (`CloudPush`, 24/7) | `SourceId` | `CloudDeltaFrontierAdapter` (Platform API v1 keyset cursor `GET /api/v1/projects?after=...`) | `CloudDeltaFetchExecutor` (Platform API HTTPS client; `LocalScrapingRpm = 0`) | `MobileCacheCommitSinkAdapter` (`SqliteWriteBarrier` cache + `mobile_offline_outbox` drain) | `MobileDeviceHealthProbe` |
| **`apps/telegram`** (Headless Bot) | `TelegramChatId` | `TelegramDeliveryFrontierAdapter` (`IDeliveryLedgerRepository` batched `ClaimDueAsync`) | `TelegramSendStageExecutor` (`ITelegramTransport`, 30 msg/s global + 1 msg/s/chat LRU `10_000`) | `TelegramLedgerCommitSinkAdapter` (`SqliteWriteBarrier` mark-sent / retry schedule) | `GcResourceProbe` |

### 1.3 Inter-Tier Seams & Live `IAuthorityBus` Mutation Flow

```mermaid
flowchart TB
    UI["Admin Settings / Desktop & Mobile SettingsViewModel / Notification Stop Action"]
    BUS["IAuthorityBus (Foundation)\nFlowPolicyChanged | SourceEnablementChanged | FeatureFlagOverridden | MobileSyncModeChanged"]
    COORD["IMobileSyncModeCoordinator (Mobile) / FlowCoordinator (Runtime)"]
    KERN["FlowExecutionKernel<TKey, TWork, TFetchResult, TCommitResult>"]
    BARRIER["SqliteWriteBarrier (BEGIN IMMEDIATE Single-Writer)"]

    UI -->|"Publish event (zero concrete pipeline refs!)"| BUS
    BUS --> COORD
    COORD -->|"Live Reconfigure (zero restart, zero dropped leases)"| KERN
    KERN --> BARRIER
```

### 1.4 `/topology` Adversarial Stress-Test Bank Report

| Test | Adversarial Scenario | Architectural Result | Proof |
| --- | --- | --- | --- |
| **Test 1 — Second Consumer** | Add a 5th consumer (e.g., future WhatsApp bot, CLI live probe, or Mobile `CloudPush` sync). | **PASS** | Plug 3 thin adapters + 1 `SurfaceFlowEnvelope` row into `FlowExecutionKernel<TKey, ...>`. **Zero** edits to `Foundation` or kernel scheduling math. |
| **Test 2 — Mid-Flight Authority Mutation** | Operator flips `ops.flow.adaptive_governor.enabled = false`, lowers Mostaql RPM, disables a source, or switches Mobile `LocalStandalone → CloudPush` while fetches are in flight. | **PASS** | `IAuthorityBus` delivers `FlowPolicyChanged` / `FeatureFlagOverridden` / `MobileSyncModeChanged` atomically; `GcraValve.Reconfigure` preserves elapsed credit debt without spikes, in-flight leases drain cleanly, and new admissions halt immediately. |
| **Test 4 — Background Navigation & State Preservation** | Android `PollJobService` or iOS `BgAppRefresh` wakes warm process, runs `BoundedBackgroundCycle`, and finishes while user switches tabs. | **PASS** | `WorkerPool.StopAsync()` no longer calls `_discoveryQueue.Complete()` (moved to `DisposeAsync()`); active kernel & reactive stores remain intact across navigation and warm wakes. |
| **Test 5 — Hidden First-Class Citizen Audit** | Are `SqliteWriteBarrier`, `DelayWheel`, single-flight `ITokenMint`, and `mobile_offline_outbox` orphaned helpers? | **PASS** | Each has one explicit tier-owned home: `SqliteWriteBarrier` (`Runtime/Infrastructure/Database/`), `DelayWheel` (`Runtime/Services/FlowControl/`), `ITokenMint` single-flight bulkhead (`Runtime/Infrastructure/Http/Transport/`), `mobile_offline_outbox` (`apps/mobile` + `Runtime` schema module). |
| **Test 6 — Zero-Domain Purity** | Does `Foundation/Core/FlowControl/` know any marketplace name, plan tier, flag key, or platform SDK? | **PASS** | `FrontierScheduler<TKey>` and `HtbCreditPool<TKey>` are generic over `TKey : notnull`; zero marketplace/plan/flag literals; enforced by `FoundationPurityGate` + `FlowControlGate`. |
| **Test 8 — Third-Party Vendor Swap** | Swap SQLite → PostgreSQL, `Loxifi` → another CFFI crate, FCM → OneSignal, `Playwright` → CDP, or `Telegram.Bot` → raw HTTP. | **PASS** | Every vendor is sealed behind exactly one seam file (§3.3) + DI composition root. |
| **Test 9 — 5-Second Placement Test** | Where does a new flow file go? | **PASS** | Pure brand/shape → `Types`. Pure math/algorithm/error/port → `Foundation/Core/FlowControl/`. Product profile/envelope/flag/setting descriptor → `Capabilities/`. Stateful loop/SQLite/HTTP → `Runtime/`. OS API / host adapter → `apps/<host>/`. |
| **Test 10 — Anti-Anchoring & Minimum-Viable-Tiers** | Did we invent any speculative folder (`flow/`, `engines/`, `core/`)? | **PASS** | Zero new root tiers. Existing 5-tier DAG (`packages/`, `capabilities/`, `sources/`, `runtime/`, `apps/`) accommodates 100% of Flow Control cleanly. |

---

## 2. First-Principles Distributed & Data Engineering Engine Design

Rather than applying piecemeal `Task.WhenAll` patches or bolting on an external proxy (like Traefik), MostaqlK models its unified `FlowExecutionKernel` as a **multi-tributary regulated river**: each external source (or Telegram chat) is an independent tributary with its own tolerance, valves, and reservoir, converging through bounded parallel stages into one strictly-serialized SQLite commit barrier.

### 2.1 Production Systems Mapping Matrix

| Production System | Proven Mechanism | Mathematical / Structural Rule | Exact MostaqlK Binding |
| --- | --- | --- | --- |
| **Apache Spark / PySpark** | `DAGScheduler` narrow vs. wide stage boundaries; Fair Scheduler pools (`minShare`, `weight`); `PIDRateEstimator` backpressure | 1:1 lineage stages run in parallel (**narrow**); shared-state barriers split execution (**wide**). Guarantee `minShare` floor to every active pool before dividing excess capacity by `weight`. | **Narrow-parallel:** per-source HTTP fetch & HTML/JSON parse/Bronze-projection. **Wide-sequential:** Stage-1 Frontier arbitration, `ITokenMint` single-flight, `SqliteWriteBarrier` (`BEGIN IMMEDIATE`), DuckDB gate. `minShare = 1` per enabled source; floating credits split by `TributaryWeight`. |
| **Apache Flink** | Credit-based flow control (exclusive + floating buffers) | 1 credit = 1 pre-allocated downstream buffer slot. Producer may **never** dispatch without holding a credit. Backpressure propagates upstream strictly with bounded heap growth. | `HtbCreditPool<TKey>`: `ExclusiveCredits` reserved per active tributary (starvation-proof) + `FloatingCredits` shared host pool. A stage cannot start a fetch unless a commit credit is reserved — bounding peak in-flight HTML/DTO bytes inside Admin's 512 MB swapless container. |
| **Apache Cassandra** | SEDA decoupled stage pools; Dynamic Snitch (latency EWMA); Admission Control | Isolate workloads into explicit stages with bounded queues and dedicated concurrency caps so slow disk/compaction never starves sibling stages. | 4 decoupled SEDA stages (`Admission`, `FetchIO`, `ParseTransform`, `CommitSink`) plus isolated side-bulkheads (`WafMint`, `AnalyticsDuckDb`, `DelayWheel`). `DualLoopAdaptiveController` tracks short/long RTT EWMA per tributary. |
| **PostgreSQL** | `postgres_fdw` `async_capable` `Append` + Parallel Workers vs. Serialized WAL Commit Barrier | Issue non-blocking concurrent scans across heterogeneous remote servers instead of waiting sequentially; serialize durability commits through one ordered WAL writer while readers stay lock-free. | Multi-source Discovery, Saved-Query polling, and Telegram query sync fan out concurrently; SQLite commits serialize through `SqliteWriteBarrier` (`BEGIN IMMEDIATE`) while WAL readers run concurrently. |
| **Linux TC (HTB + FQ-CoDel)** | Hierarchical Token Bucket (`rate`, `ceil`, `borrowing`, `prio`) + FQ-CoDel sojourn control | Every class guarantees `rate`, never exceeds `ceil`, and borrows idle sibling capacity only up to its own `ceil`. Leaf FQ-CoDel sheds low-priority items whose sojourn exceeds target. | `HtbCreditPool` enforces `rate` ≤ active permits ≤ `ceil` (`ADR-0021` intersected cap), borrowing idle floating slots without breaching the borrower's `ISourceDescriptor` safety ceiling. `CoDelQueueGuard` sheds excess `Cold` lifecycle refreshes when sojourn > 2s for 10s (`Discovery` & `Expedited` never shed). |
| **Mercator / Heritrix & Oban Pro** | Two-tier Crawl Frontier (Front Queues + per-host Back Queues) + Min-Heap `next_available_at` + **Lease-or-Yield** | Front queues govern *priority* (DWRR); one Back Queue per host governs *politeness*; min-heap orders hosts by `NextReadyAtUtc`. Peek readiness **before** claiming a DB lease. | `FrontierScheduler<TKey>`: Front DWRR lanes (`DiscoveryReserve`, `Hot`, `Warm`, `Cold`, `Expedited` intra-lane) → 1 Back Queue per `TKey` → `PriorityQueue<TKey, UtcInstant>`. Checks `SelectNextReady(now)` **before** `IWorkFrontierSource.TryClaimNextAsync`. |
| **Netflix `concurrency-limits` & Scrapy AutoThrottle** | Little's Law ($L = \lambda \times W$), Gradient2, Loss-based AIMD | Target optimal in-flight window dynamically. Delay gradient detects queueing before 429s hit; loss AIMD halves on 429/403/5xx; `Retry-After` is a hard external floor. | `DualLoopGradient2AimdGovernor` **Loop A**: $\text{gradient} = \text{clamp}(\text{longRttEwma} / \text{shortRttEwma}, 0.5, 1.0)$ with **15% deadband `[0.85, 1.15]`** + 2-window hysteresis. AIMD `+1`/`+10%` on 5m clean windows; `× 0.5` on 429/403/WAF respecting `MinWorkRpmFloor`. |
| **Crawlee (`AutoscaledPool` / `SystemStatus`)** | Hardware-aware adaptive scaling & backpressure | Scale desired concurrency strictly from local OS/device resource snapshots with hysteresis bands so containers and phones never OOM or overheat. | **Loop B** via `IHostResourceProbePlugin`: Server (`RAM 75%/88%`, `DiskFree 10%`) + Mobile (`RAM` + `onTrimMemory`/`didReceiveMemoryWarning` + `BatterySaver`/`LowPowerMode` + `ThermalStatus` + `IsActiveNetworkMetered`). |
| **GCRA (Virtual-Time Pacing)** | Generic Cell Rate Algorithm (`TAT`) | $T = 1/\text{rate}$, $\tau = \text{burstTolerance}$. $\text{baseline} = \max(\text{TAT}, \text{now})$. Admit iff $\text{baseline} + \text{cost} \cdot T \le \text{now} + \tau$; else return exact `RetryAt` in O(1) without sleeping inside any lock. | `GcraValve`: zero `Task.Delay` inside locks. Each scraping source has **two independent GCRA valves** (`DiscoveryValve` + `WorkValve`) sharing **only** a short `MinWireSpacing` clock (`500–3000ms`), isolating Discovery's 60s floor from Work forever. |
| **SQLite WAL Single-Writer Micro-Batcher** | Dedicated writer gate + bounded `Channel` + `BEGIN IMMEDIATE` | WAL allows concurrent readers and **one** writer. Grouping writes in one `BEGIN IMMEDIATE` transaction amortizes `fsync` and eliminates `DEFERRED` upgrade `SQLITE_BUSY` deadlocks. | `SqliteWriteBarrier`: per-canonical-DB-path `SemaphoreSlim(1,1)` + bounded coalescing `Channel` (`MaxSinkBatchSize` OR `SinkFlushWindowMs`) + `BEGIN IMMEDIATE` (`PRAGMA busy_timeout = 5000` set **before** `WAL` once per DB path). |

### 2.2 Four-Stage SEDA Pipeline — Parallel vs. Sequential Execution Map

```mermaid
flowchart LR
    subgraph S1["Stage 1: Admission & Frontier (Sequential, <50us, Zero I/O)"]
        direction TB
        F1["Front Queues (Per-Tributary DWRR: Discovery Reserve | Hot 6 | Warm 3 | Cold 2)"]
        F2["Back Queues (1/Source or 1/Chat) + Min-Heap PriorityQueue(NextReadyAtUtc)"]
        F3["Dual-Loop Valves: GCRA (Discovery / Work / MinWireSpacing) + HTB Credits + Loop B Probe"]
        F4["CoDel Sojourn Guard (Sheds Cold only when lag > 2s for 10s)"]
        F1 --> F2 --> F3 --> F4
    end

    subgraph S2["Stage 2: Fetch / Send I/O (MAX PARALLEL across tributaries)"]
        direction TB
        T1["Mostaql (Requests, 2..4 in-flight)"]
        T2["Nafezly (Auto Requests->Cffi, 1..2 in-flight)"]
        T3["Upwork (Auto/Cffi cost=3, 1..2 in-flight)"]
        T4["Elharefa (JSON API, 3..6 in-flight)"]
        T5["Or Telegram Chats (1 msg/s/chat, 30 msg/s global)"]
    end

    subgraph S3["Stage 3: Parse & Pure Projection (PARALLEL, CPU-only, Zero DB Locks)"]
        direction TB
        P1["HTML/JSON Parse + Medallion Bronze Snapshot + Pure Silver Projector"]
        P2["FieldDrift / Canonical Normalization (Zero I/O)"]
    end

    subgraph S4["Stage 4: Durable Commit Sink (STRICTLY SEQUENTIAL per DB file)"]
        direction TB
        W1["Bounded Coalescing Channel (Flink Credits Released After Commit)"]
        W2["SqliteWriteBarrier: Single-Writer Semaphore + BEGIN IMMEDIATE Micro-Batch (25-35ms / 16-64 items)"]
        W1 --> W2
    end

    subgraph SB["Isolated Side Bulkheads (Never Block Fetch or Sink)"]
        direction TB
        B1["Per-Source Single-Flight ITokenMint (WAF JS challenge)"]
        B2["Admin DuckDB Gate (SemaphoreSlim 1,1; skips under Soft/Hard)"]
        B3["DelayWheel Min-Heap (Non-blocking NextRetryAtUtc, cap 4096)"]
    end

    S1 -->|"Lease-or-Yield: claim DB lease ONLY after permit + credit granted"| S2
    S2 -->|"Telemetry: (latencyMs, TransportSignalKind, RetryAfter)"| F3
    S2 -->|"Transient fail / 429 / 5xx"| B3
    B3 -->|"Timed wake at min(NextReadyAtUtc)"| S1
    S2 -.->|"WafTokenRequired"| B1
    B1 -.->|"Merged Cookie"| S2
    S2 --> S3 --> S4
    S4 -.->|"Release Flink credit + Update Ready Signal"| S1
    S4 -.->|"Outbox watermarks"| B2
```

**Iron Laws of Parallel vs. Sequential Execution:**
1. **MUST run in parallel:** Cross-source discovery, cross-source enrichment HTTP I/O, multi-source saved-query polling, CPU HTML/JSON parsing, pure Bronze→Silver projection, Telegram multi-chat dispatch (across distinct chats), SQLite WAL reads.
2. **MUST run sequentially:** Stage-1 in-memory frontier arbitration (microseconds, zero I/O, zero `await`), Stage-4 `SqliteWriteBarrier` commits per DB file (`BEGIN IMMEDIATE`), per-source `ITokenMint` WAF challenge minting (single-flight coalesced), Admin DuckDB writes/rebuilds, and `ICffiHttpEngine` browser-profile initialization.
3. **MUST NEVER happen:** Holding a worker slot, DB lease, or `_requestGate` while sleeping for rate pacing or retry backoff; holding `SqliteWriteBarrier` across any network call; mutating one `DwrrScheduler` from two stages; writing SQLite inside an open `SqliteDataReader`.

### 2.3 Dual-Loop Stability & Anti-Oscillation Math

- **Loop A (Target Site Health — per `SourceId`, executed by `IFlowGovernorPlugin`):**
  - Maintain `shortRttEwma` ($\alpha = 0.25$) and `longRttEwma` ($\alpha = 0.05$) on successful `Clean` HTTP fetches.
  - Evaluate at most once per window $W = \max(5s, 2 \cdot \text{emissionInterval})$:
    - $\text{gradient} = \text{longRttEwma} / \max(\text{shortRttEwma}, 1\text{ms})$.
    - **Deadband `[0.85, 1.15]`:** hold current concurrency and RPM steady (zero micro-flapping).
    - **Delay buildup (`gradient < 0.85` for 2 consecutive windows — hysteresis):** `effectiveConcurrency = max(1, floor(current * 0.8))`, `effectiveWorkRpm = max(minWorkRpmFloor, current * 0.9)`.
    - **Healthy headroom (`gradient >= 0.85` AND `cleanWindowElapsed >= 5m`):** additive increase `effectiveConcurrency = min(maxConcurrency, current + 1)`, `effectiveWorkRpm = min(maxWorkRpm, current + max(0.5, current * 0.10))`.
  - On `RateLimited429` (or `TlsOrWafBlocked` / `Is403Block`):
    - **Immediate Multiplicative Decrease:** `effectiveConcurrency = 1`, `effectiveWorkRpm = max(minWorkRpmFloor, current * 0.5)`.
    - **Hard `Retry-After` Override:** parsed via existing `RetryAfterParser`; `nextAllowedAtUtc = max(nextAllowedAtUtc, now + clamp(retryAfter, 1s, 3600s))` overrides local GCRA math.
    - **Cold-lane freeze:** `scheduler.FreezeColdLane(backoffDuration, nowUtc)` honoring the explicit `duration` argument and injected `TimeProvider`.
    - **Non-zero work floor invariant:** when `baseRpm >= 2`, `minWorkRpmFloor >= 0.5` RPM (1 work request per 2 minutes) so a single 429 on `Mostaql` slows down gracefully instead of setting `HasWorkBudget = false`.
- **Loop B (Local Host & Device Health — process-wide via `IHostResourceProbePlugin`):**
  - `Normal` (`RAM < 75%`, `DiskFree > 10%`, mobile thermal `< Moderate`, non-saver): `FloatingCredits = 100%`, all lanes eligible.
  - `Soft` (`75% <= RAM < 88%` recovering `< 70%`, OR mobile `BatterySaver`/`LowPowerMode`, OR thermal `Moderate`, OR `IsActiveNetworkMetered` with user data-saver): `FloatingCredits = 50%` (concurrency clamped to `1` on mobile), freeze `Cold` lane & optional DuckDB rollups, preserve `ExclusiveCredits >= 1` (`minShare`).
  - `Hard` (`RAM >= 88%` recovering `< 80%`, OR `DiskFree <= 10%` recovering `> 12%`, OR mobile `ThermalStatus >= Severe/Critical`, OR `OnTrimMemory(RunningCritical)`/`didReceiveMemoryWarning`): `0` new dispatches, drain in-flight tasks, flush `SqliteWriteBarrier`, schedule deterministic **5s recovery wake timer** (never sleep indefinitely!).

### 2.4 Per-Source `SourceTrafficProfile` Matrix (`ISourceDescriptor.TrafficProfile`)

| Source | `DefaultRpm` / `MaxRpm` | `DefaultConcurrency` | `MaxConcurrency` | `MinWireSpacingMs` (Admin / Client) | `BurstAllowance` | `DiscoveryReserveRpm` | `MinWorkRpmFloor` | `InitialWeight` | `RetryBudgetPercent` | `Transport` |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **Mostaql** | `2` / `60` | `2` | `4` | `1500` / `1000` | `2` | `1` | `0.5` | `3` | `10` | `Requests` |
| **Nafezly** | `6` / `6` | `1` | `2` | `2500` / `2500` | `1` | `1` | `1.0` | `2` | `10` | `Auto` (`ChromeLatest`) |
| **Upwork** | `6` / `6` | `1` | `2` | `3000` / `3000` | `1` | `1` | `1.0` | `2` | `10` | `Auto` (`ChromeLatest`, cost=3) |
| **Elharefa** | `20` / `30` | `3` | `6` | `500` / `500` | `4` | `1` | `2.0` | `5` | `15` | `Requests` (+ Admin `Custom` fallback) |
| **Default (Nth Source)** | descriptor | `1` | `2` | `2000` / `2000` | `1` | `1` | `0.5` | `1` | `10` | descriptor |

> **Isolation rule:** `DiscoveryValve` enforces its own cadence floor (`60s` for `Nafezly`/`Upwork`, `30s` for `Elharefa`, `10s–60s` for `Mostaql`). `WorkValve` enforces `max(MinWireSpacingMs, 60_000 / effectiveWorkRpm)`. The two valves share **only** `LastWireSendAtUtc + MinWireSpacingMs` (`500–3000ms`), guaranteeing polite TCP spacing without imposing Discovery's 60s cadence floor on Work.

### 2.5 Per-Surface `SurfaceFlowEnvelope` Matrix (Extends `SurfaceConfigEnvelopes`, `ADR-0021` — Q1–Q3 Locked)

| Surface / Mode | `MaxGlobalInFlightIo` (Default / Range) | `ExclusiveCreditsPerSource` | `FloatingCredits` | `MaxSinkBatchSize` | `SinkFlushWindowMs` | `HangfireWorkerCount` | `AllowedTransportTiers` | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **Admin** (`AdminWeb`, 512 MB swapless) | `8` / `1..16` | `2` | `16` | `64` | `35` | `1..4` (default `2`, **decoupled** per Q2) | `All` | Recurring jobs & DuckDB on Hangfire; ingestion on `FlowExecutionKernel`. |
| **Desktop** (`MauiDesktop`) | `4` / `1..8` | `2` | `8` | `32` | `25` | N/A | `All` | Interactive UI responsive; single `FlowRequestGate`. |
| **Mobile — `LocalStandalone`** (`MauiAndroid` / `MauiIos`) | `2` / `1..4` | `1` | `4` | `16` | `25` | N/A | `Requests + Auto` *(native OS handlers, zero `Loxifi`)* | Direct on-device scraping within Sideload/Store OS caps; thermal/battery/metered aware. |
| **Mobile — `CloudPush`** (`MauiAndroid` / `MauiIos`) | Scraping `0..0`; Delta Sync `2` / `1..2` | `1` | `2` | `32` | `25` | N/A | `None` *(Platform API HTTPS only)* | 24/7 WhatsApp-style push from Admin + keyset delta sync + Offline Outbox. |
| **Telegram** (`TelegramBot`) | Scraping `0..0`; `MaxQuerySyncConcurrency = 4` | `1` | `8` | `50` | `25` | N/A | `None` | 30 msg/s global `GcraValve` (burst `3`) + 1 msg/s/chat Min-Heap (LRU `10_000`). |

---
## 3. Full `/architecture` 12-Pillar Binding Specification

Every pillar in [`docs/architecture/index.md`](docs/architecture/index.md) binds Flow Control and Mobile Dual-Mode with concrete contracts, types, gates, and proofs — zero prose-only aspirations.

### 3.1 Language, `/typing` 3-Tier Discipline & `/bugfree` (`packages/MostaqlK.Types` & `Foundation`)

- **Reused existing types:** `SourceId`, `RateLimitRpm`, `PositiveInt`, `NonNegativeInt`, `NonNegativeLong`, `UnitIntervalDouble`, `PlainBool`, `PlainInt`, `PlainDouble`, `PlainString`, `NonEmptyString`, `UtcInstant`, `UtcTimestamp`, `WorkLane`, `DeadlineBudgetMs`, `HttpUrl`, `FailureCode`.
- **New Tier-2 Brands (`packages/MostaqlK.Types/Brands/FlowControlBrands.cs`, `0` ProjectRefs, `0` NuGets):** hidden constructors, `From`/`TryFrom`, zero implicit conversion back to raw CLR:
  - `ConcurrencyPermitCount` (`int >= 1 && <= 64`)
  - `FlowCreditCount` (`int >= 0 && <= 4096`)
  - `SpacingMilliseconds` (`int >= 0 && <= 3_600_000`)
  - `FlowReasonCode` (non-empty ASCII snake_case: `granted`, `gcra_deferred`, `retry_after`, `soft_pressure`, `hard_pressure`, `codel_shed`, `quota_exhausted`, `cloud_unreachable`)
  - `FlowStageId` (non-empty ASCII identifier: `admission`, `fetch_io`, `parse_transform`, `commit_sink`, `waf_mint`, `analytics_duckdb`, `push_dispatch`)
  - `TributaryWeight` (`int >= 1 && <= 100`)
  - `PushEventId` (non-empty ASCII dedup identifier, length `1..128`)
  - `DevicePushToken` (opaque redacted credential brand, length `16..4096`; **`ToString()` unconditionally returns `"[REDACTED]"`** so push tokens can never leak into logs, exceptions, or telemetry!)
- **New Tier-3 Shapes (`packages/MostaqlK.Types/Shapes/FlowControlShapes.cs` — composed strictly of Brands/Shapes, zero `Primitives/` imports):**
  - `FlowPermitLeaseId` (`NonEmptyString` wrapper for correlation/audit)
  - `PushWakeEnvelope` (`PushEventId EventId`, `SourceId Source`, `UtcInstant SentAtUtc`, `FlowReasonCode Reason`, `PlainBool IsCritical`)
  - `MobileSyncMode` (`LocalStandalone = 0`, `CloudPush = 1`)
  - `DistributionTrack` (`Sideload = 0`, `Store = 1`)
- **`/bugfree` Single-Origin Helpers & Zero Ambient State (`packages/MostaqlK.Foundation/Core/FlowControl/`):**
  - Every timestamp originates from injected `TimeProvider` (caller passes `UtcInstant nowUtc` into pure methods); zero `DateTime.Now`, `DateTime.UtcNow`, or `DateTimeOffset.UtcNow`.
  - Jitter originates from an injected deterministic delegate `Func<double, double>?` (never `Random.Shared`).
  - `PublicAPI.Unshipped.txt` in `Types` and `Foundation` + `docs/TYPES_CATALOG.md` updated in the same wave; zero `RS0016`/`RS0017`/`RS0025` warnings.
- **Media Pillar Note (`media/`):** Flow Control & Telemetry Strip ship zero raster images, zero remote fonts, and vector-only icons via existing `AdminIcon.razor` / MAUI bundled icons (`< 4 KB` impact; zero image decoding added to list cells).

### 3.2 `plugin/` Pillar — OCP 4-Extension Gate & Settings-as-Plugins

#### Declarative Plugin Contracts (Build-Time Registered, Data-Selected at Runtime)

| Plugin Contract | Tier | Built-In Implementations | Runtime Selection Datum |
| --- | --- | --- | --- |
| **`IFlowGovernorPlugin`** (`PluginId`, `Evaluate(GovernorInput) -> AdaptiveDecisionSnapshot`) | `Foundation` (pure) | `DualLoopGradient2AimdGovernor` (default), `StaticClampedGovernor` (active when `ops.flow.adaptive_governor.enabled = false`); extensible to `PidRateGovernor`, `VegasGovernor` | Feature flag `ops.flow.adaptive_governor.enabled` + validated `EffectiveConfigResolver` bounds |
| **`IHostResourceProbePlugin`** (`ReadSnapshot(UtcInstant) -> HostResourcePressureSnapshot`) | `Foundation` (port) / Hosts (impl) | `CgroupMemoryResourceProbe` (Admin Linux cgroup + unified `GC.GetGCMemoryInfo()` non-cgroup fallback), `DesktopGcResourceProbe` (Desktop), `MobileDeviceHealthProbe` (Android/iOS RAM + battery + LowPowerMode + thermal + metered + `onTrimMemory`), `GcResourceProbe` (Telegram) | Host DI composition root (`AppPlatform`) |
| **`IMobileSyncTransportPlugin`** (`Mode`, `StartAsync`, `StopAsync`, `TriggerSyncAsync`) | `apps/mobile` | `LocalScrapingSyncPlugin` (`MobileSyncMode.LocalStandalone`), `CloudPushSyncPlugin` (`MobileSyncMode.CloudPush`) | `SettingsKeys.MobileSyncMode` gated by `rel.mobile.cloud_push_mode.enabled` |

#### Build-Time vs. Runtime Axis Table

| Axis | Allowed Mechanism | Why |
| --- | --- | --- |
| **Executable Code Plugins** (`IFlowGovernorPlugin`, `ISourceModule`, `IHostResourceProbePlugin`, `IMobileSyncTransportPlugin`, `IPushChannelAdapter`) | **Build-time DI registration only** | Mandatory for iOS App Store Guideline 2.5.2 and Google Play policy prohibiting runtime-downloaded executable code; deterministic AOT/trimming safety. |
| **Policy / Activation Selection** (RPM, concurrency, governor selection, `MobileSyncMode`, `ops.flow.*` kill switches) | **Runtime validated data** via `EffectiveConfigResolver` + `/ff` + `IAuthorityBus` | Live operator tuning and instant kill-switch rollback without redeploying binaries. |

#### Settings-as-Plugins (`SettingsCatalog.Builtin.cs` + `docs/reference/configuration-reference.md` 1:1 Mirror)

| `SettingsKeys` Member | Shape / Scope / Surface Axis | Bounds & Default | Storage Scope Seam |
| --- | --- | --- | --- |
| `SettingsKeys.MobileSyncMode` (`settings_mobile_sync_mode`) | `EnumPicker` / `Global` / `OnlyForSurface = Mobile` (`LocalStandalone`, `CloudPush`) | Default: `LocalStandalone`; `CloudPush` visible/enabled only when `rel.mobile.cloud_push_mode.enabled = true` | Non-secret preference via `ISettingsRepository` / `DeferredPreferences` |
| `SettingsKeys.AdminIngestionIoConcurrency` (`settings_admin_ingestion_concurrency`) | `NumericBounded` / `Global` / `OnlyForSurface = AdminWeb` | `Min = 1`, `Max = 16`, Default: `8` (decoupled from `HangfireWorkerCount` `1..4` per **Q2**) | Admin runtime settings store, validated through `EffectiveConfigResolver` |
| *(Non-catalog secrets)* Cloud Push Tokens & Platform API Keys | **Excluded from `SettingsCatalog`!** | Opaque `DevicePushToken` / client secret | Strictly `ISecretProtector` (Android Keystore / iOS Keychain / Windows DPAPI) — NEVER `preferences.dat`! |

#### OCP 4-Extension Gate Proof Table

| Extension Scenario | Files Edited / Added | Existing Files Touched | Zero-Name & Deletion Test |
| --- | --- | --- | --- |
| **1. Add Nth Marketplace Source** | New `sources/MostaqlK.Sources.<Nth>/` declaring `TrafficProfile` | `0` edits to `FlowCoordinator`, `FlowExecutionKernel`, `HtbCreditPool`, `SettingsCatalog` | **PASS** — zero source names inside `Foundation` / `Runtime/FlowControl` |
| **2. Add Nth `IFlowGovernorPlugin`** | `1` plugin class + `1` DI registration line | `0` edits to `FlowCoordinator` / `FlowExecutionKernel` | **PASS** — deleting optional governor leaves default `DualLoopGradient2AimdGovernor` compiling cleanly |
| **3. Add Nth `SettingsDescriptor` Row** | `1` row in `SettingsCatalog.Builtin.cs` + `1` mirror row in `docs/reference/configuration-reference.md` | `0` edits to settings UI rendering | **PASS** — verified by `ParserTests` catalog-mirror check |
| **4. Add Nth Surface / Host** | `3` thin kernel adapters + `1` `SurfaceFlowEnvelope` row | `0` edits to `FlowExecutionKernel` | **PASS** — deleting `CloudPushSyncPlugin` leaves `LocalStandalone` untouched |

### 3.3 `seams/` Pillar — Date-Don't-Marry, Seam Inventory, Composition Ladders & Ratchet

#### Complete Flow & Mobile Seam Inventory

| Capability | Vendor / SDK | Kind | Seam File & Public Name | Wall(s) | Rule Code | One-File Swap Test Proof |
| --- | --- | --- | --- | --- | --- | --- |
| **SQLite Write Serialization** | `Microsoft.Data.Sqlite` | Vendor | `runtime/.../Database/SqliteWriteBarrier.cs` (`SqliteWriteBarrier`) | Import wall (`runtime/` + `Admin` + `Telegram` write paths) | `FLW-W01` | Swapping SQLite → PostgreSQL/Npgsql touches `SqliteConnectionFactory` + `SqliteWriteBarrier` + DI root only. |
| **HTTP Request Pacing Gate** | Internal / Replaced `DescriptorRequestGate` | Contract | `runtime/.../FlowControl/FlowRequestGate.cs` (`ISourceRequestGate`) | Ban wall (`DescriptorRequestGate` / `SourceRequestGateBootstrap` banned) | `FLW-W02` | Single implementation registered onto `IHttpClientPolicyFactory` across Admin, Desktop, Mobile. |
| **Adaptive Rate Governor** | Internal Strategy | Plugin | `packages/MostaqlK.Foundation/Core/FlowControl/IFlowGovernorPlugin.cs` | Import wall (no concrete governor `new` in `FlowCoordinator`) | `FLW-W03` | Replacing Gradient2/AIMD with PID/Vegas edits 1 plugin file + DI registration. |
| **Host/Device Resource Probe** | OS Battery/Thermal/Network / Linux `/sys/fs/cgroup` | Platform | `IHostResourceProbePlugin` (`AnalyticsResourceProbe`, `MobileDeviceHealthProbe.{Android,iOS}.cs`) | Import wall (OS SDKs only in `Platforms/<OS>/` & `Admin/Analytics/`) | `FLW-W04` | Replacing cgroup v1/v2 or Android Thermal API touches 1 probe file. |
| **Cloud Push Transport** | FCM HTTP v1 / APNs HTTP/2 SDKs | Vendor / Platform | `IPushChannelAdapter` (Admin server) & `IPushRegistrationService` (`PushAdapter.{Android,iOS}.cs`) | Import wall (zero `Firebase*` / `APNs*` outside designated seam files) | `FLW-W05` | Swapping FCM → OneSignal/UnifiedPush hits 1 Admin sender + 1 Android adapter file. |
| **Mobile Sync Mode & UI Authority** | Internal Runtime Pipeline | Internal Boundary | `IMobileSyncModeCoordinator` + `IAuthorityBus` (`FlowPolicyChanged`, `MobileSyncModeChanged`) | Import wall (zero `IPollService`/`TokenBucketRateLimiter`/`WorkerPool` fields in ViewModels) | `FLW-W06` | ViewModels never know which sync mode, worker pool, or limiter runs underneath. |
| **Pooled Stream / Buffer Management** | `Microsoft.IO.RecyclableMemoryStream` (`4.0.1`) | Utility | `runtime/MostaqlK.Runtime/Infrastructure/Buffers/PooledStreamFactory.cs` (`PooledStreamFactory`) | Import wall (`using Microsoft.IO` ONLY here; zero raw `new MemoryStream()` in 8 hot paths) | `FLW-W07` | One-file swap back to `ArrayPool<byte>` or an alternate buffer manager. |
| **Internal API & Push HTTP Resilience** | `Microsoft.Extensions.Http.Resilience` (`11.1.0`, Polly v8) | Vendor | `runtime/MostaqlK.Runtime/Infrastructure/Http/InternalApiHttpClientBuilder.cs` | Import + Isolation wall (banned in `SourceTransportPipeline`, `sources/*`, `FlowExecutionKernel`, `Capabilities`, `Foundation`; Hedging banned) | `FLW-W08` | One-file swap inside `InternalApiHttpClientBuilder.cs`. |
| **RFC 9111 Internal API HTTP Caching** | `Meziantou.Framework.Http.Caching` (`2.0.13`) + `.InMemory` (`2.0.17`) | Utility | `runtime/MostaqlK.Runtime/Infrastructure/Http/InternalApiHttpClientBuilder.cs` | Import + Isolation wall (banned in scraping; bans manual `_etagCache` in `PlatformApiHttpClient.cs`) | `FLW-W09` | One-file swap to Redis/SQLite cache store or alternate RFC 9111 handler. |
| **Pooled Managed & Native HTTP Transport** | `System.Net.Http` (`HttpMessageInvoker` + `SocketsHttpHandler`) | Framework | `RequestsTransportPlugin.cs`, `HandlerBackedCffiHttpEngine.cs`, `HttpClientPolicyFactory.cs` | Ban wall (zero per-request `new HttpClient(` inside transport `SendAsync`) | `FLW-W10` | Pooled invoker with `EnableMultipleHttp2Connections`, `PooledConnectionIdleTimeout`, `MaxConnectionsPerServer`, and SSRF `ConnectCallback`. |
| **Reinforced Existing Seams** | `Loxifi`, `Playwright`, `Telegram.Bot` | Vendor | `ICffiHttpEngine`, `ISourceTransportContribution`, `ITelegramTransport` | Existing `TransportVendorImportWallGate` / `TelegramSdkImportWallGate` | Existing | Unchanged single-file swap contracts reinforced by `FlowRequestGate`. |

#### Central Package Placement & Zero-NuGet Proof (`Q4` Library Trio)

| Project / File | Role for `Q4` Trio | Packages Referenced | Boundary / Gate Note |
| --- | --- | --- | --- |
| `Directory.Packages.props` | Central version pins | `Microsoft.IO.RecyclableMemoryStream` `4.0.1`, `Microsoft.Extensions.Http.Resilience` `11.1.0`, `Meziantou.Framework.Http.Caching` `2.0.13`, `Meziantou.Framework.Http.Caching.InMemory` `2.0.17` | Single source of truth for versions. |
| `runtime/MostaqlK.Runtime/MostaqlK.Runtime.csproj` | **Sole `<PackageReference>` home** | All 4 packages above | Sealed behind `PooledStreamFactory.cs` and `InternalApiHttpClientBuilder.cs` so `Admin`, `Desktop`, `Mobile`, and `Telegram` consume clean project APIs with zero duplicated DI wiring and zero direct vendor imports. |
| `MostaqlK.Types.csproj` / `MostaqlK.Foundation.csproj` / `MostaqlK.Capabilities.csproj` | Pure inner tiers | **`0` new NuGets** (`Types` = 0, `Capabilities` = 0, `Foundation` = `Dunet` only) | All 4 packages added to `TopologyBoundaryGate.FoundationForbiddenPackages`. |
| `TransportPluginGate` compatibility | Site-neutral transport core | N/A | `InternalApiHttpClientBuilder.cs` lives under `runtime/MostaqlK.Runtime/Infrastructure/Http/` and contains **zero** marketplace/site tokens so `VerifyTransportCoreIsSiteNeutral` stays green. |

#### Upward-Blindness Composition Ladders

1. **Flow Execution Ladder:** `Types` brands → `Foundation` (`GcraValve` / `HtbCreditPool` / `FrontierScheduler<TKey>` / `IFlowGovernorPlugin`) → `Capabilities` (`SourceTrafficProfile` / `SurfaceFlowEnvelope` / `FlowControlPolicyResolver`) → `Runtime` (`FlowCoordinator` / `FlowExecutionKernel<TKey, ...>` / `FlowRequestGate`) → Host Thin Adapters.
2. **Storage Durability Ladder:** `SqliteConnectionFactory` (PRAGMAs once per path, `busy_timeout` before `WAL`) → `SqliteWriteBarrier` (`SemaphoreSlim(1,1)` + `BEGIN IMMEDIATE` + optional coalescing `Channel`) → `DbWriteContext` → Repositories / `BronzeSilverCoordinator` / `AdminIngestionStore` / `SqliteBotStores`.
3. **Mobile Delivery Ladder:** OS Background & Push APIs → `Platforms/{Android,iOS}/` (`PollForegroundService`, `PollJobService`, `BgAppRefresh`, `PushAdapter.*`, `DeviceHealthProbe.*`) → `IMobileSyncModeCoordinator` (`LocalScrapingSyncPlugin` / `CloudPushSyncPlugin`) → `IAuthorityBus` → Shared `Maui.Shared` ViewModels.
4. **Internal API vs. Scraping Isolation Ladder:** Scraping (`SourceTransportPipeline` → `RequestsTransportPlugin` / `ICffiHttpEngine` → `PooledStreamFactory`) stays strictly isolated from Internal API / Push (`InternalApiHttpClientBuilder` → `Meziantou` RFC 9111 Cache → `Polly v8` Retry/CircuitBreaker/Timeout → DI `TimeProvider`).

#### Baseline + Ratchet Migration Batches
- **Batch 1 (Phase 4):** Burn down all **9** `DEFERRED` transactions in `AdminIngestionStore.cs` and all `runtime/`/`telegram/` write transactions onto `SqliteWriteBarrier` (`FLW-W01` target = `0` violations).
- **Batch 2 (Phase 5):** Burn down `SettingsViewModel.cs:63-67` direct injections (`_pollService`, `_rateLimiter`, `_workerPool`, `_enrichmentService`, `_grouper` policy writes) onto `IAuthorityBus.Publish(new FlowPolicyChanged(...))` (`FLW-W06` target = `0` violations in `SettingsViewModel`).
- **Batch 3 (Phases 3–6):** Burn down all **8** audited raw `new MemoryStream()` hot paths onto `PooledStreamFactory` (`FLW-W07` target = `0` violations), remove unbounded manual `_etagCache` from `PlatformApiHttpClient.cs` (`FLW-W09` target = `0`), and eliminate per-request `new HttpClient(` in `HandlerBackedCffiHttpEngine.cs` (`FLW-W10` target = `0`).

### 3.4 `error/` Pillar — Error Registry `FLW-001..010`, Consumer Payloads & Boundary Mapping

All codes register in `packages/MostaqlK.Foundation/Core/FlowControl/FlowControlErrors.cs` and [`docs/architecture/error-architecture.md`](docs/architecture/error-architecture.md). **Zero inline Arabic strings exist inside `FlowControlErrors.cs`** — `ExternalMessageKey` and `FixMessageKey` resolve through `Core/Languages/LanguageDictionaryService`.

| Code | Contract | `[ErrorOutcome]` | `InternalMessage` (Redacted Safe Diagnostic) | `ExternalMessageKey` (`Core/Languages/`) | `FixMessageKey` (`Core/Languages/`) | RFC 9457 HTTP Status | Structured Log / Metric Fields |
| --- | --- | --- | --- | --- | --- | --- | --- |
| **`FLW-001`** | `Throw` | `Propagate` | `Invalid flow bound: {field} min={min} max={max}` | `flow.err.invalid_bound` | `flow.fix.check_config_range` | `400 Bad Request` | `StageId`, `Field`, `Min`, `Max` |
| **`FLW-002`** | `Throw` | `Propagate` | `Duplicate tributary key registered` | `flow.err.duplicate_tributary` | `flow.fix.verify_di_registration` | `500 Internal` | `SourceId` / `TributaryHash` |
| **`FLW-003`** | `Result.Err` | `Handled` | `Credit pool exhausted; yield until {wakeAtUtc}` | `flow.err.credits_exhausted` | `flow.fix.auto_retry` | `503 Service Unavailable` | `SourceId`, `StageId`, `PressureLevel`, `RetryAfterMs` |
| **`FLW-004`** | `Result.Err` | `Handled` | `Cold lane item shed by CoDel; sojournMs={sojourn}` | `flow.err.codel_shed` | `flow.fix.defer_cold_work` | `202` / suppressed | `SourceId`, `Lane=Cold`, `SojournMs` |
| **`FLW-005`** | `Result.Err` | `Handled` | `Write barrier queue full or flush timeout` | `flow.err.write_barrier_timeout` | `flow.fix.retry_commit` | `503 Service Unavailable` | `DbRole`, `QueueDepth`, `BatchSize`, `ElapsedMs` |
| **`FLW-006`** | `Result.Err` | `Handled` | `Tributary backing off until {retryAtUtc}` | `flow.err.rate_limited_backoff` | `flow.fix.wait_retry_after` | `429 Too Many Requests` | `SourceId`, `ReasonCode`, `RetryAfterMs` |
| **`FLW-007`** | `Result.Err` | `Handled` | `TransportTier={tier} disallowed by surface envelope` | `flow.err.transport_disallowed` | `flow.fix.switch_surface_or_mode` | `403` / `422` | `Surface`, `RequestedTier`, `AllowedTiers` |
| **`FLW-008`** | `Result.Err` | `Handled` | `DelayWheel capacity={cap} reached; persisted to DB` | `flow.err.delay_wheel_full` | `flow.fix.db_fallback_active` | N/A (internal) | `WheelCount`, `WheelCap`, `SourceId` |
| **`FLW-009`** | `Result.Err` | `Handled` | `OS background quota reached; checkpointed ({reason})` | `flow.err.mobile_quota_exhausted` | `flow.fix.enable_cloud_push_or_wait` | N/A (device) | `Platform`, `Track`, `QuotaUsedSec`, `RemainingSec` |
| **`FLW-010`** | `Result.Err` | `Handled` | `Cloud push channel unreachable or token revoked` | `flow.err.cloud_push_unavailable` | `flow.fix.retry_or_temp_local_scan` | `502` / `503` | `Platform`, `PushOutcome`, `TokenState` |

#### Boundary-Crossing Mapping Table

| Raw External Fault | Mapped `FLW-*` Code | Action & UI Surface Representation |
| --- | --- | --- |
| HTTP `429` (+ `Retry-After` delta/date) | `FLW-006` | Updates `GcraValve.EnforceExternalFloor`; Admin `AdminStatePanel` / Telemetry Strip badge `Backoff` + countdown; MAUI calm inline chip. |
| HTTP `403` / WAF JS challenge / `503` | `FLW-006` | Multiplicative decrease (`× 0.5`); single-flight `ITokenMint` if `WafTokenRequired`; never exposes response body/cookies. |
| `SqliteException` (`SQLITE_BUSY` / `LOCKED`) | `FLW-005` | Retry with bounded jitter inside `SqliteWriteBarrier` (expected `0` intra-process); surfaces `FLW-005` only after `busy_timeout` + retry cap exhausted. |
| `SqliteException` (`CONSTRAINT` inside coalesced batch) | Per-row `Result.Err` (`BatchResult<T>`) | **Batch rollback + single-row replay:** offending row fails isolated without rolling back valid sibling rows (`/de-pipeline` single-row fault isolation). |
| Android `Service.OnTimeout(startId, fgsType)` / `ForegroundServiceStartNotAllowedException` | `FLW-009` | Checkpoint state via `SqliteWriteBarrier`, call `StopSelf()` within seconds, record quota alert on More/Status screen offering `CloudPush` (if flag enabled). |
| FCM `UNREGISTERED` / APNs `410 Gone` | `FLW-010` | Server transitions token → `PRUNED_STALE` & deletes immediately; mobile re-registers next foreground launch. |
| Platform API unreachable / `HttpRequestException` in `CloudPush` | `FLW-010` | Keep cached SQLite rows visible; calm banner `"غير متصل بالسحابة — عرض أحدث المشاريع المحفوظة"` + optional explicit `"تشغيل فحص محلي مؤقت"` button. |

- **Redaction Proof:** `DevicePushToken.ToString()` returns `"[REDACTED]"`; `Cookie`, `Authorization`, and query tokens are stripped before populating `InternalMessage`, `ProblemDetails`, or `InteractionLogger`.

### 3.5 `display/`, `ui/` & `accessibility/` Pillars

#### Surface-Class Display Spec Table

| Surface Class | Voice & Direction | Typeface / Figures | Notation & Precision | Width Budget & Fallback Ladder | Accessibility & Motion (`ui/` + `accessibility/`) |
| --- | --- | --- | --- | --- | --- |
| **Admin Blazor Flow Telemetry Strip** (`GET /api/v1/flow/telemetry`) | Operational English LTR (aligned with Decision D4 until dedicated i18n wave) | `font-variant-numeric: tabular-nums` (`tnum`) lining figures | `active/ceil` (`3/4`), 1-decimal RPM (`18.5 RPM`), integer ms (`142 ms`), RAM `%` (`64%`), `Backoff 42s` | Responsive grid → single-column card stack `< 768px`; never clip RPM or state label | Fixed-height skeleton (zero CLS); WCAG AA ≥ 4.5:1 contrast; state conveyed by icon + text label (never color alone: `Normal`, `Soft`, `Hard`, `Backoff`); respects `prefers-reduced-motion`. |
| **Desktop & Mobile Settings Clamping Badges + Radar** | Arabic RTL (`Core/Languages/` + `LexiconResolver`) | `tnum` lining figures for live countdowns & RPM | `\u2068...\u2069` / `FlowDirection="LeftToRight"` isolation around `RPM`, `ms`, `%`, `429`, `Retry-After` | Two-line wrap on narrow screens (`WordWrap`); never clip numeric bounds | `MotionPreferences` gates shimmer/pulse; logical `Start`/`End` padding; 200% OS font-scale reflow verified. |
| **Mobile Sync-Mode Pill & OS Notifications** | Arabic RTL (`Core/Languages/` + `NotificationCopy.cs`) | System Arabic face + isolated LTR numerals | `"فحص محلي"` / `"متصل بالسحابة \u206824/7\u2069"` / `"غير متصل بالسحابة — عرض المحفوظ"` | Single-line pill truncates secondary subtitle only; notification uses `BigTextStyle` | **Migrates ALL inline Arabic strings out of `AndroidNotificationChannels.cs:16, 22` and `PollForegroundService.cs:335, 341` into `Core/Languages/`!** |

- **Worst-Case Magnitude × Worst-Case Locale Acceptance Test Strings (DST-8):**
  1. `"أقصى معدل متاح: \u2068999.9 RPM\u2069 — إعادة المحاولة بعد \u20683,600\u2069 ثانية (\u2068429 Too Many Requests\u2069)"` at `320dp` width & `200%` font scale.
  2. `"ذاكرة الخادم: \u206899.9% RAM\u2069 · قرص: \u20680.4%\u2069 · معلق: \u20681,248\u2069"` — zero BiDi inversion, zero horizontal clipping, zero NaN/negative values.
  3. Longest native source display label + `ClampedByPlan` badge + `16/16` concurrency counter — tabular width invariant (zero jitter ticking `9` → `10`).

### 3.6 `db/` Pillar — `SqliteWriteBarrier` & `mobile_offline_outbox`

- **Connection PRAGMA discipline (`SqliteConnectionFactory.cs`):**
  1. Run `PRAGMA busy_timeout = 5000;` **FIRST** on every opened connection, then `PRAGMA foreign_keys = ON;`.
  2. Apply persistent DB-level PRAGMAs (`PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL; PRAGMA wal_autocheckpoint = 4000;`) **once per canonical full DB path** inside a `ConcurrentDictionary<string, Lazy<...>>` initialization gate.
- **`SqliteWriteBarrier`:** One barrier per canonical DB file path (`SemaphoreSlim(1,1)` + explicit `BEGIN IMMEDIATE;` + optional coalescing `Channel<WriteEnvelope>` flushing at `MaxSinkBatchSize` OR `SinkFlushWindowMs` via `TimeProvider`). Bypass mode (`ops.flow.write_coalescing.enabled = false`) still serializes through `_writerGate` + `BEGIN IMMEDIATE` unconditionally.
- **Additive Mobile Schema — `mobile_offline_outbox` (3NF, `CloudPush` mode mutations):**
  ```sql
  CREATE TABLE IF NOT EXISTS mobile_offline_outbox (
      id                INTEGER PRIMARY KEY AUTOINCREMENT,
      idempotency_key   TEXT    NOT NULL UNIQUE,       -- UUIDv7
      operation_kind    TEXT    NOT NULL,              -- 'bookmark' | 'mark_read' | 'prefs_sync' | 'revoke_push_token'
      payload_json      TEXT    NOT NULL,              -- zero raw secrets; opaque references only
      status            TEXT    NOT NULL DEFAULT 'pending' CHECK (status IN ('pending', 'in_flight', 'dead_letter')),
      attempt_count     INTEGER NOT NULL DEFAULT 0 CHECK (attempt_count >= 0),
      next_retry_at_utc TEXT    NOT NULL,
      created_at_utc    TEXT    NOT NULL
  );
  CREATE INDEX IF NOT EXISTS ix_mobile_offline_outbox_due
      ON mobile_offline_outbox (status, next_retry_at_utc);
  ```
- **Push Deduplication Table (`mobile_seen_push_events`, bounded rolling 500 rows):**
  ```sql
  CREATE TABLE IF NOT EXISTS mobile_seen_push_events (
      event_id        TEXT PRIMARY KEY,
      received_at_utc TEXT NOT NULL
  );
  ```
- All migrations are additive, idempotent, verified with `PRAGMA foreign_key_check`, and never wipe user data on flag toggle.

### 3.7 `cross-platform/` Pillar — Orthogonal Axes & `PlatformCapability<T>`

- **Five Orthogonal Axes (Escalation Level 2 — Single-Axis Filename Law strictly enforced):**

| Axis | Values | Resolution Mechanism |
| --- | --- | --- |
| **1. Host / Form-Factor** | `Admin`, `Desktop`, `Mobile`, `Telegram` | Separate executables / hosts under `apps/` |
| **2. OS / Runtime TFM** | `Windows`, `MacCatalyst`, `Android`, `iOS`, `Headless` | `Platforms/<OS>/` + `<Name>.<Platform>.cs` (`PushAdapter.Android.cs`, `PushAdapter.iOS.cs`, `DeviceHealthProbe.Android.cs`, `DeviceHealthProbe.iOS.cs`) |
| **3. Distribution Channel** | `stable`, `canary` | `-p:Channel=canary\|stable` + `ChannelIdentity.{Stable,Canary}.cs` |
| **4. Distribution Track** *(New)* | `Sideload`, `Store` | `-p:DistributionTrack=sideload\|store` MSBuild manifest transform (strips Play-prohibited `specialUse` / `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS` on Android `store` builds!) |
| **5. Mobile Sync Mode** *(New)* | `LocalStandalone`, `CloudPush` | Runtime `IMobileSyncModeCoordinator` + `IMobileSyncTransportPlugin` |

- **Single-Axis Filename Law:** Never compound two axes in one filename (no `Push.Android.Canary.cs` or `Poll.Android.Store.cs`).
- **`PlatformConcept` vs. `PlatformComponent`:** `IMobileSyncModeCoordinator`, `IMobileBackgroundPollController`, `IMobileDeviceHealthProbe`, `IPushRegistrationService`, and `IPushWakeHandler` are `PlatformConcept` contracts; zero `#if` branches and zero `DeviceInfo` switches inside shared ViewModels. `MobileBackgroundCapabilities` reports honest OS truth (iOS: `SupportsPersistentService = false`, `SupportsBatteryExemption = false`, `SupportsModeSwitching = false` — zero fake controls).

### 3.8 `/ff` × `/fc` Feature Flags & Capabilities

| Flag Key | Parent | Safe Default | Owner | `review_by` | Cleanup Ticket | Facade Gate |
| --- | --- | --- | --- | --- | --- | --- |
| **`ops.flow.adaptive_governor.enabled`** | `ops.sources.module.enabled` | `true` | `core-pipeline` | `2027-06-30` | `FLOW-101` | `IFlowControlFeatureFacade` |
| **`ops.flow.write_coalescing.enabled`** | `ops.sources.module.enabled` | `true` | `core-storage` | `2027-06-30` | `FLOW-102` | `IFlowControlFeatureFacade` |
| **`rel.mobile.cloud_push_mode.enabled`** | `ops.mobile.background_polling.enabled` | `false` *(until cloud API + FCM/APNs credentials provisioned)* | `mobile-platform` | `2027-09-30` | `FLOW-103` | `IMobileFeatureFacade` |

- Each flag gets a full 17-field dossier under `docs/feature-flags/<flag>/index.md` matching `FeatureFlagGate` G7.
- **Data Safety Rule:** Flipping `rel.mobile.cloud_push_mode.enabled` off degrades cleanly to `LocalStandalone` without deleting saved local projects or `mobile_offline_outbox` rows. Flipping `ops.flow.write_coalescing.enabled` off bypasses the micro-batch delay while keeping `SemaphoreSlim(1,1)` + `BEGIN IMMEDIATE` unconditionally active.

### 3.9 `testing/` Pillar (No-String Rule & 4-Layer Architecture) & `gates/` Pillar (14-Field Gate Register)

#### Test Data Vocabulary (No-String Rule — Zero Invented Domain Literals in Test Bodies)
- **Harnesses:** `TempSqliteWalHarness`, `DeterministicFlowKernelHarness` (`FakeTimeProvider` + seeded PRNG).
- **Fixtures:** `MigratedWalDbFixture`, `FixedUtcClockFixture`.
- **Generators (SSOT):** `FlowProfileGenerator` (`mostaqlLike()`, `nafezlyLike()`, `upworkLike()`, `elharefaLike()`), `WorkItemGenerator`, `PushWakeGenerator` (generates deterministic `PushEventId` + redacted `DevicePushToken`), `PressureSnapshotGenerator` (`normal()`, `softRam()`, `hardRam()`, `mobileLowPowerThermal()`, `mobileMetered()`).
- **Scenarios:** `StarvationAttemptScenario`, `Single429MostaqlScenario`, `ConcurrentWalTortureScenario`, `MobileDualModeSwitchScenario`.

#### 14-Field Gate Register (New & Updated Enforcement Gates)

| `id` | `rule` | `source` | `rung` | `tier` | `command` | `scope` | `budget` | `failure` | `exception` | `owner` | `evidence` (Fired-Fixture Proof) | `reviewed` | `status` |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `flow/foundation-purity` | Zero product literals, I/O, `DateTime.UtcNow`, or `Random.Shared` in `Foundation/Core/FlowControl/` | §3.1, `ADR-0024` | 2 | T1/T2 | `ParserTests` (`FlowControlGate`) | `packages/MostaqlK.Foundation/Core/FlowControl/**/*.cs` | `< 1s` | Block | None | `core-pipeline` | Canary injects `DateTimeOffset.UtcNow` → RED (Phase 7) | `2026-12-30` | Active |
| `flow/no-deferred-writes` | Zero `DEFERRED` `BeginTransaction*` write paths outside `SqliteWriteBarrier` | §3.3 `FLW-W01` | 2 | T2 | `ParserTests` (`FlowControlGate`) | `Runtime/Database/`, `Admin/Ingestion/`, `Telegram/Persistence/` | `< 1s` | Block | None | `core-storage` | Canary adds `BeginTransaction()` → RED | `2026-12-30` | Active |
| `flow/single-request-gate` | Zero references to `DescriptorRequestGate` / `SourceRequestGateBootstrap` | §3.3 `FLW-W02` | 2 | T2 | `ParserTests` (`FlowControlGate`) | Entire repo except `docs/` | `< 1s` | Block | None | `core-pipeline` | Canary references `DescriptorRequestGate` → RED | `2026-12-30` | Active |
| `flow/explicit-traffic-profile` | Every `ISourceDescriptor` overrides `TrafficProfile` with valid bounds | §2.1 | 3 | T2 | `ParserTests` (`FlowControlGate`) | `sources/MostaqlK.Sources.*/*.cs` | `< 1s` | Block | None | `core-pipeline` | Canary omits override → RED | `2026-12-30` | Active |
| `flow/no-fetcher-retry-loops` | Zero inline `Max429Retries` sleep loops inside `sources/*` fetchers | RC-7 | 2 | T2 | `ParserTests` (`FlowControlGate`) | `sources/MostaqlK.Sources.*/*Fetcher.cs` | `< 1s` | Block | None | `core-pipeline` | Canary adds `Max429Retries` → RED | `2026-12-30` | Active |
| `flow/no-direct-pipeline-in-vm` | `SettingsViewModel` mutates flow policy strictly via `IAuthorityBus` | §3.3 `FLW-W06` | 2 | T2 | `ParserTests` (`FlowControlGate`) | `Maui.Shared/Features/Settings/ViewModels/` | `< 1s` | Block | None | `maui-shared` | Canary injects `TokenBucketRateLimiter` → RED | `2026-12-30` | Active |
| `mobile/store-manifest-compliance` | Store-track Android build strips `FOREGROUND_SERVICE_SPECIAL_USE`, `specialUse` service, and `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS` | §4.2, `G2` | 3 | T2/T3 | `ParserTests` (`MobileStoreComplianceGate`) | `apps/mobile/Platforms/Android/AndroidManifest*.xml` | `< 1s` | Block | None | `mobile-platform` | Canary leaves `specialUse` in store manifest → RED | `2026-12-30` | Active |
| `mobile/no-inline-notification-arabic` | Zero hardcoded Arabic literals in Android/iOS notification & channel classes | §3.5, `display/` | 2 | T2 | `ParserTests` (`MobileStoreComplianceGate`) | `apps/mobile/Platforms/{Android,iOS}/*Notification*.cs`, `PollForegroundService.cs` | `< 1s` | Block | None | `mobile-platform` | Canary adds Arabic literal → RED | `2026-12-30` | Active |
| `mobile/push-sdk-import-wall` | Zero `Firebase*` / `APNs` SDK imports outside designated push adapter files | §3.3 `FLW-W05` | 2 | T2 | `ParserTests` (`MobileStoreComplianceGate`) | `packages/`, `capabilities/`, `runtime/`, `apps/mobile/` | `< 1s` | Block | None | `mobile-platform` | Canary imports vendor namespace in VM → RED | `2026-12-30` | Active |
| `access/vessel-bounds` | Updated `AccessVesselGate` fixes stale `:246` path + inspects `AdminOptions.cs` | RC-2, RC-10 | 2 | T2 | `ParserTests` (`AccessVesselGate`) | `apps/admin/Configuration/AdminOptions.cs` + `Maui.Shared` | `< 1s` | Block | None | `core-pipeline` | Canary re-clamps `IngestionIoConcurrency` to `1..4` → RED | `2026-12-30` | Active |
| `flow/recyclable-stream-seam` | `Microsoft.IO` imported only in `PooledStreamFactory.cs`; zero raw `new MemoryStream()` in 8 audited HTTP/CFFI/API hot paths | §3.3 `FLW-W07`, RC-12 | 2 | T2 | `ParserTests` (`FlowControlGate`) | `runtime/`, `apps/{admin,desktop,mobile,telegram}/` | `< 1s` | Block | None | `core-storage` | Canary adds `new MemoryStream()` in `RequestsTransportPlugin.cs` → RED | `2026-12-30` | Active |
| `flow/resilience-scraping-wall` | `Microsoft.Extensions.Http.Resilience` / `Polly` confined to `InternalApiHttpClientBuilder.cs`; strictly banned in scraping & Hedging banned globally | §3.3 `FLW-W08`, Q4 | 2 | T2 | `ParserTests` (`FlowControlGate`) | Entire repo except `docs/` | `< 1s` | Block | None | `core-pipeline` | Canary imports `Polly` in `SourceTransportPipeline.cs` or calls `AddStandardHedgingHandler` → RED | `2026-12-30` | Active |
| `flow/http-caching-wall` | `Meziantou.Framework.Http.Caching` confined to `InternalApiHttpClientBuilder.cs`; banned in scraping; zero manual `_etagCache` in `PlatformApiHttpClient.cs` | §3.3 `FLW-W09`, RC-12 | 2 | T2 | `ParserTests` (`FlowControlGate`) | `runtime/`, `sources/`, `apps/{admin,desktop,mobile,telegram}/` | `< 1s` | Block | None | `core-pipeline` | Canary restores `_etagCache` in `PlatformApiHttpClient.cs` → RED | `2026-12-30` | Active |
| `flow/no-per-request-httpclient` | Zero per-request `new HttpClient(` allocations inside transport `SendAsync` implementations | §3.3 `FLW-W10`, RC-12 | 2 | T2 | `ParserTests` (`FlowControlGate`) | `runtime/.../Http/Transport/*.cs`, `apps/*/Infrastructure/*Engine*.cs` | `< 1s` | Block | None | `core-pipeline` | Canary plants `new HttpClient(` in `HandlerBackedCffiHttpEngine.SendAsync` → RED | `2026-12-30` | Active |
| `topology/foundation-no-http-trio` | `MostaqlK.Foundation` cannot reference `RecyclableMemoryStream`, `Http.Resilience`, `Polly`, or `Meziantou.Framework.Http.Caching` | §3.3, Q4 | 2 | T2 | `ParserTests` (`TopologyBoundaryGate`) | `packages/MostaqlK.Foundation/MostaqlK.Foundation.csproj` | `< 1s` | Block | None | `core-architecture` | Canary adds `Polly` package ref to `Foundation.csproj` → RED | `2026-12-30` | Active |

---

## 4. `/native` & `/notifications` Mobile Dual-Mode Architecture (`LocalStandalone` vs. `CloudPush 24/7`)

### 4.1 4-OS-Layer × 4-Enforcement-Gate (`G1`–`G4`) Classification Matrix

| Mobile Feature / Surface | OS Layer | `G1` OS Runtime Hard Limit | `G2` Play / App Store Policy | `G3` OEM Battery Killers | `G4` Privacy / Redaction |
| --- | --- | --- | --- | --- | --- |
| **Ongoing Silent Monitoring Bar** (`LocalStandalone` Sideload) | `L3` FGS + `L1` `monitoring_status` (`IMPORTANCE_LOW`) | Android 12+ background FGS start restriction; Android 15 `dataSync` 6h/24h cap (avoided on sideload `specialUse`) | **Rejected on Play Store** — strictly `-p:DistributionTrack=sideload`! | Xiaomi/Samsung/Huawei/Oppo aggressively kill FGS → contextual exemption guide | Zero sensitive project body on ongoing notification |
| **Periodic Local Poll** (`LocalStandalone` Store) | `L3` `JobScheduler` / `WorkManager` (Android), `BGAppRefreshTask` + `BGProcessingTask` (iOS) | Android 15m hard minimum + Doze; iOS `~30s` `BGAppRefreshTask` (`20s` sub-budget) via `dasd` | **Compliant** on Play & App Store | Standby Buckets defer infrequent apps → honest UI notice | TLS only; OS native handlers |
| **New Project Alerts & Critical Matches** (Both Modes) | `L1` `NotificationManager` / `UNUserNotificationCenter` | `POST_NOTIFICATIONS` (API 33+ two-denial trap); `FLAG_IMMUTABLE`; zero Trampolines (API 31+); immutable channels (API 26+) | Compliant | High-priority FCM wake delivers reliably through Doze | Lock-screen safe; zero cookies/tokens |
| **24/7 Push Wake + Delta Sync** (`CloudPush`) | `L3` FCM HTTP v1 / APNs HTTP/2 + `L4` SQLite cache/outbox | FCM 4 KB max, `data`-only trap; APNs `apns-push-type` (`alert` prio `10`, `background` prio `5`), `UNNotificationServiceExtension` 30s / 24 MB | Compliant on both Play & App Store! | Bypassed via FCM/APNs OS push channels | Redacted `DevicePushToken`; unique server owner rebind; atomic logout purge |
| **Feed, Status Pill & Settings** | `L4` In-App MAUI UI | `< 1 MB` Android Binder `Bundle` cap; frame-0 `< 400ms` cache | Compliant | Respects `PowerSaveMode` / `LowPowerMode` / thermal | Redacted telemetry only |

### 4.2 Mode A — `LocalStandalone` (Direct On-Device Scraping, Zero Cloud Dependency)

- **Android Sideload Track (`-p:DistributionTrack=sideload`, `MobileBackgroundMode.SideloadPersistent`):**
  - Uses `PollForegroundService` (`specialUse`) with silent ongoing notification on `monitoring_status` (`IMPORTANCE_LOW`), localized via `Core/Languages/`, explicit Stop action (`ActionStopPoll`), and contextual battery-optimization exemption guidance (never requested on cold launch!) plus OEM guidance for Xiaomi/Samsung/Huawei/Oppo (`G3`).
- **Android Store Track (`-p:DistributionTrack=store`, `MobileBackgroundMode.StoreCompliant`):**
  - MSBuild manifest transform excludes `FOREGROUND_SERVICE_SPECIAL_USE`, `specialUse` service, and `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS` (`G2` Play compliance, enforced by `mobile/store-manifest-compliance`).
  - Runs `PollJobService` (`JobScheduler`, 15-min minimum floor, `NetworkType.Any`). If any short foreground `dataSync` transfer is ever invoked, tracks cumulative **Android 15 6-hour/24h quota** and implements **`OnTimeout(int startId, int fgsType)`** to checkpoint progress via `SqliteWriteBarrier`, emit `FLW-009`, and call `StopSelf()` within seconds (preventing `RemoteServiceException` crashes).
- **iOS (`StoreCompliant` only — Honest Parity):**
  - `BGAppRefreshTask` (20s inner budget inside ~30s `dasd` wall) + `BGProcessingTask` (charging + idle catch-up registered in `Info.plist`) + `didReceiveMemoryWarning` cache trim. Reports `SupportsPersistentService = false` honestly — zero fake persistent-service toggles.
- **Shared `LocalStandalone` Flow & Hardware Adaptation:**
  - `AllowedTransportTiers = Requests + Auto` backed strictly by native OS TLS handlers (`AndroidMessageHandler` / `NSUrlSessionHandler`, zero `Loxifi` native binary).
  - `apps/mobile/Services/Background/BoundedBackgroundCycle.cs` fans out enabled source discovery concurrently via `Task.WhenAll` bounded by `FlowCoordinator` inside the 45s Android / 20s iOS budget; warm-process safe (`WorkerPool.StopAsync` no longer closes `_discoveryQueue`).
  - **`MobileDeviceHealthProbe` (Loop B):** reads RAM (`onTrimMemory` / `didReceiveMemoryWarning`), `PowerManager.IsPowerSaveMode` / `ProcessInfo.IsLowPowerModeEnabled`, `PowerManager.CurrentThermalStatus` / `ProcessInfo.ThermalState`, and `ConnectivityManager.IsActiveNetworkMetered`, throttling `FloatingCredits` at `Soft` (`50%`, concurrency `1`) and pausing dispatches at `Hard` (`Severe`/`Critical` thermal or `RunningCritical` RAM) with timed 5s recovery probe.

### 4.3 Mode B — `CloudPush` (24/7 WhatsApp-Style Cloud Delivery, `0 RPM` Local Scraping)

- **End-to-End Architecture:** `apps/admin` runs 24/7 ingestion via `FlowExecutionKernel` → matches device subscriptions/saved queries → dispatches compact push wakes through `IPushChannelAdapter` (**FCM HTTP v1** + **APNs HTTP/2**) → Mobile wakes → pulls exact delta from Platform API v1 (`GET /api/v1/projects?after=<cursor>`, `ETag`/conditional GET) → commits to local SQLite via `SqliteWriteBarrier` → posts native local notification (when backgrounded or not viewing target screen).
- **Local Scraping = `0 RPM`** (`SurfaceFlowEnvelope.MobileCloudPush`) — saves battery and completely bypasses Android 6h FGS limits, Doze throttling, and iOS 30s background caps.

#### Wire Push Transport Contracts
- **FCM HTTP v1 (Android):**
  - OAuth 2.0 short-lived Service Account token (legacy server keys are dead).
  - **Max 4 KB payload**; set `android.collapse_key = sourceId` and finite `ttl` (e.g. `1800s` so stale airplane-mode alerts never flood hours later).
  - **Avoid the `notification` payload trap:** send **`data`-only payloads** whenever client decryption, Arabic localization, `BigTextStyle`, group-summary stacking, or `PushEventId` deduplication must run in the background (`onMessageReceived`). Use `priority: "high"` **strictly** for pushes that display a visible user alert (otherwise FCM automatically deprioritizes future high-priority pushes!).
- **APNs HTTP/2 (iOS):**
  - Token-based `.p8` JWT authentication; add `<string>remote-notification</string>` to `apps/mobile/Platforms/iOS/Info.plist`.
  - Mandatory `apns-push-type` header (`G1`): `alert` (`apns-priority: 10`) for visible matches; `background` (`content-available: 1`, **mandatory `apns-priority: 5`**) strictly for silent delta wakes.
  - Set `apns-collapse-id = sourceId` and `apns-expiration` epoch. `UNNotificationServiceExtension` strictly obeys **30s / 24 MB RAM** ceiling.

#### Formal Push Token & Multi-Account State Machine
`UNREGISTERED` → OS grants token → `REGISTERED_LOCAL` → authenticated `POST /api/v1/devices/push-token` (server enforces **unique `device_token -> current_user_id`** ownership rebind on login!) → `ACTIVE_BOUND` → silent OS token rotation upserts new & retires old atomically → server receives FCM `UNREGISTERED` / APNs `410 Gone` → `PRUNED_STALE` (immediate delete) → user logs out or switches `CloudPush → LocalStandalone` → `REVOKING` (`DELETE /api/v1/devices/push-token` with `mobile_offline_outbox` fallback + `CancelAll`/`RemoveAllDeliveredNotifications` + badge reset `0` + stop ongoing FGS) → `UNREGISTERED`.

#### All 12 `/notifications` Red-Line Rules Applied to MostaqlK Mobile
1. **Partitioned Immutable Android Channels (Day-1):** Three narrow channels grouped under `NotificationChannelGroup` (`ChannelIdentity.AppName` separating `Stable`/`Canary`), all names localized via `Core/Languages/`:
   - `projects_critical` (`IMPORTANCE_HIGH` — instant saved-query high-priority matches)
   - `projects_updates` (`IMPORTANCE_DEFAULT` — general new projects)
   - `monitoring_status` (`IMPORTANCE_LOW` — silent `LocalStandalone` ongoing monitoring)
2. **3-Layer Diagnostic Preflight (Fixes `AndroidNotificationSender.HasNotificationPermission`):** Check `POST_NOTIFICATIONS` (API 33+) **AND** `manager.AreNotificationsEnabled()` **AND** `channel.Importance != NotificationImportance.None` **AND** `!group.IsBlocked` before assuming delivery succeeds.
3. **Zero Notification Trampolines (`G1`):** Wire `PendingIntent.GetActivity(..., typeof(MainActivity), ...)` **directly** (never via `BroadcastReceiver`/`Service`) wrapped in `TaskStackBuilder.Create(context).AddNextIntentWithParentStack(launch)` so Cold/Warm/Foreground taps synthesize `Home -> Projects -> Detail` cleanly.
4. **`FLAG_IMMUTABLE` + Deterministic Persistent `notificationId` / `requestCode`:** Replace volatile `_nextId = 1000` (both Android and iOS!) with stable deterministic IDs derived from `(sourceId, projectExternalId)` hash so restarts never overwrite unrelated tray items.
5. **Android Group Summary:** Post a companion `SetGroupSummary(true)` notification per `sourceGroupKey` alongside grouped project cards so Android bundles cleanly.
6. **Idempotent Client Deduplication:** Check and insert `PushEventId` into `mobile_seen_push_events` (rolling 500-row cap) before alerting so at-least-once FCM/APNs redeliveries never double-ring.
7. **Contextual Permission Priming & Two-Denial Trap:** Never ambush on cold launch. Prime post-onboarding or when enabling alerts/`CloudPush`; after 2 Android 13+ denials (`!ShouldShowRequestPermissionRationale`), render a calm `"فتح إعدادات الإشعارات"` button opening `ACTION_APP_NOTIFICATION_SETTINGS` and re-check on `OnResume`. Support iOS `.provisional` trial delivery where appropriate.
8. **Foreground Active-Context Suppression:** Implement `UNUserNotificationCenterDelegate.WillPresentNotification` + `AppLifecycleService` check — suppress redundant OS banner when the user is actively viewing that matching project/feed, updating the live reactive feed smoothly with scroll anchoring (`isNearBottom` / floating `"مشاريع جديدة ↑"` pill — never yank a scrolled-up reader!).
9. **Authoritative Badge Reconciliation:** In `CloudPush` mode, sync unread count via backend `"badge": N` / App Group shared counter and reset to `0` on read or logout (`UNUserNotificationCenter.SetBadgeCount(0)` on iOS 16+).
10. **Channel Security & Redaction (`G4`):** Zero secrets, cookies, or full private message bodies in push payloads or lock-screen previews.
11. **Zero Duplicate Notification Channels:** Never mutate importance by churning deleted channel IDs.
12. **Verified Deep-Link Integrity:** Route taps through Cold/Warm/Foreground state machine with Auth-gate `PendingDeepLink` preservation (zero secrets).

### 4.4 `/native` Offline Resilience, Launch Speed & Lifecycle Discipline

- **Frame-0 Cached Reads (`< 400ms` TTI):** Both modes hydrate visible tab from local SQLite before dismissing splash (`Tier 0` init); push-token registration, remote feature flags, and delta sync defer strictly post-first-paint (`Tier 1`).
- **Never Wipe Populated Feed on Offline Refresh:** Failed pull-to-refresh retains existing rows on screen and displays a calm inline error banner.
- **Connectivity + Captive Portal Detection:** Observe `ConnectivityManager.NetworkCallback` (`NET_CAPABILITY_VALIDATED`) on Android & `NWPathMonitor` on iOS + lightweight probe so hotel/cafe captive portals transition cleanly to `Offline/CaptivePortal` instead of burning retry budgets.
- **Durable Offline Outbox (`mobile_offline_outbox`):** Bookmark, mark-read, preference sync, and push-token revocation enqueue atomically via `SqliteWriteBarrier` and replay idempotently on reconnect with `Idempotency-Key`.
- **Android `< 1 MB` Binder State Restoration:** Save only compact route IDs, active `SourceId`, and scroll index (`< 4 KB`) in `Bundle` — NEVER serialize project lists or HTML payloads (eliminates `TransactionTooLargeException`).

### 4.5 Seamless Mode Switching (`IMobileSyncModeCoordinator`) & Non-Silent Fallback

- Publishes `MobileSyncModeChanged(MobileSyncMode Previous, MobileSyncMode Next, UtcInstant ChangedAtUtc)` on `IAuthorityBus`:
  - **`LocalStandalone → CloudPush`:** Stops `PollForegroundService`/`PollJobService`/`BGAppRefreshTask` local polling, switches envelope to `MobileCloudPush` (`LocalScrapingRpm = 0`), registers device push token, runs initial Platform API v1 keyset delta sync.
  - **`CloudPush → LocalStandalone`:** Enqueues `revoke_push_token` (`DELETE /api/v1/devices/push-token`) into `mobile_offline_outbox` (executing immediately if online), cancels delivered notifications if switching accounts, restores `MobileLocalStandalone` envelope (`Requests + Auto`), calls `IMobileBackgroundPollController.EnsureSynced()`.
- **Cloud Unreachable Rule:** If `CloudPush` cannot reach `apps/admin`, display the calm inline Arabic status banner (`"غير متصل بالسحابة — يتم عرض أحدث المشاريع المحفوظة"`) with an explicit user-tapped action (`"تشغيل فحص محلي مؤقت"`). **Never silently fall back to local scraping or drain battery without explicit user consent.**

---

## 5. Complete Phased Implementation Plan (Waves 0–7, Disjoint Parallel-Safe Ownership)

> **Execution rule:** Each wave splits cleanly into disjoint parallel slices (no two subagents write the same file). Build/compilation checks remain concise; every wave verifies its governing gates and tests.

### Phase 0 — Documentation-First & Architecture Governance Gate
- **Create:**
  - `docs/decisions/adr/core/ADR-0024-unified-staged-flow-control.md`
  - `docs/architecture/flow-control-architecture.md`
  - `docs/contract/staged_flow_control.md`
  - `docs/feature-flags/ops.flow.adaptive_governor.enabled/index.md` (17-field dossier)
  - `docs/feature-flags/ops.flow.write_coalescing.enabled/index.md` (17-field dossier)
  - `docs/feature-flags/rel.mobile.cloud_push_mode.enabled/index.md` (17-field dossier)
- **Update:**
  - `docs/decisions/adr/core/index.md`, `docs/decisions/index.md` (register `ADR-0024` incl. **Q4** library trio adopted & `Refit` rejected; mark `ADR-0005` partially superseded by `ADR-0021` & `ADR-0024`).
  - `docs/decisions/desktop-mobile-host-split.md` (officially document Mobile Dual-Mode: `LocalStandalone` vs. `CloudPush` 24/7 per **Q1**!).
  - `docs/architecture/{index,error-architecture,display-architecture,seams-architecture,plugin-architecture,settings-architecture,cross-platform-architecture,db-architecture,testing-architecture,gates-architecture}.md` (sync `FLW-001..010`, `FLW-W01..W10` incl. `RecyclableMemoryStream`, `Microsoft.Extensions.Http.Resilience`, and `Meziantou.Framework.Http.Caching` seams/walls, `IFlowGovernorPlugin`, `tnum`/BiDi telemetry, 5 axes, `mobile_offline_outbox`, No-String generators, 14-field Gate Register).
  - `docs/reference/configuration-reference.md` (mirror `MobileSyncMode`, `AdminIngestionIoConcurrency`).
  - `docs/contract/{index,relational_write_arbitration}.md` (bind `SqliteWriteBarrier` + `BEGIN IMMEDIATE`).
  - `docs/steering/tech/shared/pipeline-and-concurrency.md` (fix stale `DiscoveryQueue` unbounded claim → bounded `256`, `FullMode.Wait`; document unified `FlowExecutionKernel`, `FlowRequestGate`, `DelayWheel`, `SqliteWriteBarrier`, and `Q4` library trio isolation).
  - `docs/steering/tech/mobile/mobile-parity-playbook.md` (document `LocalStandalone` vs. `CloudPush`, `DistributionTrack=sideload|store`, 4 OS layers, `G1`–`G4`, honest iOS parity).
  - `docs/feature-flags/{README,index}.md`, `docs/TYPES_CATALOG.md`, `docs/UNITS.md`.

### Phase 1 — Tier-0 `Types` & Tier-1 `Foundation` Pure Core
*Parallelizable in 2 slices (A: `Types`, then B: `Foundation`).*
- **Create:**
  - `packages/MostaqlK.Types/Brands/FlowControlBrands.cs`
  - `packages/MostaqlK.Types/Shapes/FlowControlShapes.cs`
  - `packages/MostaqlK.Foundation/Core/FlowControl/GcraValve.cs`
  - `packages/MostaqlK.Foundation/Core/FlowControl/DualLoopAdaptiveController.cs`
  - `packages/MostaqlK.Foundation/Core/FlowControl/IFlowGovernorPlugin.cs` *(incl. `DualLoopGradient2AimdGovernor` & `StaticClampedGovernor`)*
  - `packages/MostaqlK.Foundation/Core/FlowControl/HtbCreditPool.cs`
  - `packages/MostaqlK.Foundation/Core/FlowControl/FrontierScheduler.cs`
  - `packages/MostaqlK.Foundation/Core/FlowControl/CoDelQueueGuard.cs`
  - `packages/MostaqlK.Foundation/Core/FlowControl/FlowControlErrors.cs` *(`FLW-001`..`FLW-010`, zero inline Arabic)*
  - `packages/MostaqlK.Foundation/Core/FlowControl/IHostResourceProbePlugin.cs`
  - `packages/MostaqlK.Foundation/Core/FlowControl/FlowControlSnapshots.cs`
- **Update:**
  - `packages/MostaqlK.Types/PublicAPI.Unshipped.txt`
  - `packages/MostaqlK.Foundation/Authority/AuthoritySignals.cs` *(add `FlowPolicyChanged`, `MobileSyncModeChanged`)*
  - `packages/MostaqlK.Foundation/Core/Languages/BuiltInLanguagePacks.cs` *(add all `flow.*`, `mobile.sync.*`, `notification.channel.*`, `notification.monitoring.*` Arabic & English keys)*
  - `packages/MostaqlK.Foundation/PublicAPI.Unshipped.txt`
- **Verify:** Zero `RS0016`/`RS0017`/`RS0025`; `TypingTiersGate`, `FoundationPurityGate`, and `AccessVesselGate` clean.

### Phase 2 — Tier-2 `Capabilities`, Source Traffic Profiles, Settings Descriptors & Fetcher Cleanup
*Parallelizable across 5 disjoint slices (`Capabilities` + 4 `sources/*` projects).*
- **Create:**
  - `capabilities/MostaqlK.Capabilities/Core/FlowControl/SourceTrafficProfile.cs`
  - `capabilities/MostaqlK.Capabilities/Core/FlowControl/SurfaceFlowEnvelope.cs` *(incl. `MobileLocalStandalone` & `MobileCloudPush`)*
  - `capabilities/MostaqlK.Capabilities/Core/FlowControl/FlowControlPolicyResolver.cs`
  - `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/FlowControlFeatureFacade.cs`
- **Update:**
  - `capabilities/MostaqlK.Capabilities/Core/Sources/ISourceDescriptor.cs` *(add `TrafficProfile`)*
  - `capabilities/MostaqlK.Capabilities/Core/ConfigBounds/SurfaceConfigEnvelopes.cs` *(add `AdminIngestionIoConcurrency` `1..16`, `MobileLocalStandalone` `Requests+Auto`, `MobileCloudPush` `None`)*
  - `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs` *(add 3 flags)*
  - `runtime/MostaqlK.Runtime/Features/Settings/SettingsCatalog.Builtin.cs` *(add `MobileSyncMode` & `AdminIngestionIoConcurrency` rows + `SettingsKeys`)*
  - `sources/MostaqlK.Sources.{Mostaql,Nafezly,Upwork,Elharefa}/*Source.cs` *(declare explicit `TrafficProfile`)*
  - `sources/MostaqlK.Sources.{Mostaql,Nafezly,Upwork,Elharefa}/*Fetcher.cs` *(remove inline `Max429Retries` sleep loops & unused eager `_httpClient`)*
- **Verify:** `MostaqlK.Capabilities.csproj` keeps **0 `<PackageReference>`**; `TransportPluginGate` & `ProviderLiteralGate` clean.

### Phase 3 — Tier-3 `Runtime`: `Q4` Library Trio Seams, `SqliteWriteBarrier`, Unified `FlowExecutionKernel`, `FlowCoordinator`, `FlowRequestGate` & Transport Hardening
*Parallelizable across 3 disjoint slices (A: DB barrier & repos, B: `Q4` seams/Kernel/Coordinator/Transport, C: Pipeline/PollService/WorkerPool).*
- **Create:**
  - `runtime/MostaqlK.Runtime/Infrastructure/Buffers/PooledStreamFactory.cs` *(sole `Microsoft.IO.RecyclableMemoryStream` seam, `FLW-W07`)*
  - `runtime/MostaqlK.Runtime/Infrastructure/Http/InternalApiHttpClientBuilder.cs` *(sole `Microsoft.Extensions.Http.Resilience` + `Meziantou.Framework.Http.Caching` seam exposing `AddMostaqlKInternalApiPipeline`, `AddMostaqlKPushDispatchPipeline`, and test helper `CreateCachedHandler(HttpMessageHandler, TimeProvider)` — zero site tokens, Hedging banned, `FLW-W08`/`FLW-W09`)*
  - `runtime/MostaqlK.Runtime/Infrastructure/Database/SqliteWriteBarrier.cs` *(single-writer + `BEGIN IMMEDIATE` + coalescing + single-row batch rollback replay)*
  - `runtime/MostaqlK.Runtime/Services/FlowControl/FlowExecutionKernel.cs` *(unified generic 4-Stage SEDA kernel + `IWorkFrontierSource`, `IWorkStageExecutor`, `IWorkCommitSink`)*
  - `runtime/MostaqlK.Runtime/Services/FlowControl/FlowCoordinator.cs`
  - `runtime/MostaqlK.Runtime/Services/FlowControl/FlowRequestGate.cs` *(`AsyncLocal<ReservedFlowPermit?>`)*
  - `runtime/MostaqlK.Runtime/Services/FlowControl/DelayWheel.cs` *(bounded `4096` min-heap)*
  - `runtime/MostaqlK.Runtime/Services/FlowControl/GcHostResourcePressureProvider.cs`
- **Update:**
  - `Directory.Packages.props` *(pin `Microsoft.IO.RecyclableMemoryStream` `4.0.1`, `Microsoft.Extensions.Http.Resilience` `11.1.0`, `Meziantou.Framework.Http.Caching` `2.0.13`, `Meziantou.Framework.Http.Caching.InMemory` `2.0.17`)*
  - `runtime/MostaqlK.Runtime/MostaqlK.Runtime.csproj` *(sole `<PackageReference>` home for the 4 packages above)*
  - `runtime/MostaqlK.Runtime/Infrastructure/Database/SqliteConnectionFactory.cs` *(`PRAGMA busy_timeout = 5000` before `WAL`, one-time persistent PRAGMAs per canonical path, expose `GetWriteBarrier()`)*
  - `runtime/MostaqlK.Runtime/Infrastructure/Database/Medallion/BronzeSilverCoordinator.cs` *(add `CommitSummaryBatchAsync`; route all write txns through `SqliteWriteBarrier`)*
  - `runtime/MostaqlK.Runtime/Infrastructure/Database/{ProjectRepository,OwnerRepository,ProjectBidderRepository}.cs` *(use `SqliteWriteBarrier`)*
  - `runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/SqliteTransportLadderStateStore.cs` *(replace private `_writeGate` + `DEFERRED` txn with shared `SqliteWriteBarrier`)*
  - `runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/SourceTransportPipeline.cs` *(per-source `RetryBudgetWindow`, enforce `AllowedTransportTiers` → `FLW-007`, emit RTT/signal/`Retry-After`)*
  - `runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/RequestsTransportPlugin.cs` *(migrate to pooled `HttpMessageInvoker` + `SocketsHttpHandler` with `EnableMultipleHttp2Connections = true`, `PooledConnectionLifetime = 5m`, `PooledConnectionIdleTimeout = 2m`, `MaxConnectionsPerServer = 16`, socket-level SSRF `ConnectCallback` + `PooledStreamFactory.GetStream()` replacing `:137` `new MemoryStream()`)*
  - `runtime/MostaqlK.Runtime/Infrastructure/Http/HttpContentReader.cs` *(replace `:27` `new MemoryStream()` with `PooledStreamFactory.GetStream()`)*
  - `runtime/MostaqlK.Runtime/Infrastructure/Http/HttpClientPolicyFactory.cs` *(share hardened `SocketsHttpHandler` configuration + pooled `CreateNeutral()` eliminating raw `new HttpClient()` at `:42`)*
  - `runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/HandlerBackedCffiHttpEngine.cs` *(pool long-lived `HttpMessageInvoker` disposed in `DisposeAsync()` — fixing per-request `new HttpClient` churn at `:66-82` — + replace `:153` `new MemoryStream()` with `PooledStreamFactory.GetStream()`)*
  - `runtime/MostaqlK.Runtime/Services/Pipeline/SourcePipelineFactory.cs` *(wire `FlowCoordinator` + `FlowRequestGate`)*
  - `runtime/MostaqlK.Runtime/Services/Pipeline/PollService.cs` *(commit discovery batch in 1 `BEGIN IMMEDIATE` txn; clean loser delay task cancellation)*
  - `runtime/MostaqlK.Runtime/Services/Pipeline/WorkerPool/EnrichmentWorker.cs` *(delegate to `FlowExecutionKernel` / `DelayWheel`; replace `250ms` busy-poll with `IAuthorityBus` async signal)*
  - `runtime/MostaqlK.Runtime/Services/Pipeline/WorkerPool/WorkerPool.cs` *(move `_discoveryQueue.Complete()` out of `StopAsync()` into `DisposeAsync()`)*
- **Delete (after Phase 5 migrates callers — confirm standalone deletion per repo rule):** `runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/SourceRequestGateBootstrap.cs`.
- **Verify:** Zero `DEFERRED` write transactions in `runtime/`; `RepositoryOwnershipGate` clean; `ladder_audit.py` CLEAN.

### Phase 4 — `apps/admin`: Thin Kernel Adapters, Decoupled Concurrency, Push Dispatch Seam & Live Telemetry UI
*Executes after Phases 1–3.*
- **Create:**
  - `apps/admin/src/MostaqlK.Admin/Ingestion/Adapters/{AdminFrontierSourceAdapter,AdminScrapingStageExecutor,AdminCommitSinkAdapter}.cs` *(thin adapters wired into `FlowExecutionKernel<SourceId, ...>`)*
  - `apps/admin/src/MostaqlK.Admin/Api/Platform/DevicePushTokensApiModule.cs` *(`POST /api/v1/devices/push-token`, `DELETE /api/v1/devices/push-token`, unique `device_token -> current_user_id` ownership rebind)*
  - `apps/admin/src/MostaqlK.Admin/Notifications/IPushChannelAdapter.cs` + `FcmHttpV1PushAdapter.cs` + `ApnsHttp2PushAdapter.cs` *(sealed vendor seams behind `FLW-W05`)*
  - `apps/admin/src/MostaqlK.Admin/Api/Platform/FlowTelemetryApiModule.cs` *(`GET /api/v1/flow/telemetry`, `ETag`, `Cache-Control: no-store`, RFC 9457)*
  - `apps/admin/src/MostaqlK.Admin/Components/FlowTelemetryStrip.razor` *(compact tabular-nums, AA contrast, non-color state icons, narrow-viewport card stack, zero-CLS skeleton)*
- **Update:**
  - `apps/admin/src/MostaqlK.Admin/Configuration/AdminOptions.cs` *(keep `HangfireWorkerCount` `1..4`; add `IngestionIoConcurrency` default `8`, resolved `1..16` per **Q2**)*
  - `apps/admin/src/MostaqlK.Admin/Program.cs` *(remove duplicate clamp override; register `FlowCoordinator`, `FlowRequestGate`, `IFlowControlFeatureFacade`, `AnalyticsResourceProbe`, `FlowExecutionKernel` hosted service, singleton `SourceTransportPipeline` for `PlaywrightElharefaBrowserFallback`, push adapters wired via **`.AddMostaqlKPushDispatchPipeline(...)`** ONLY, telemetry)*
  - `apps/admin/src/MostaqlK.Admin/Infrastructure/LoxifiCffiHttpEngine.cs` *(replace `:233` `new MemoryStream()` with `PooledStreamFactory.GetStream()`)*
  - `apps/admin/src/MostaqlK.Admin/Api/Platform/{BoundedBodyReader,IdempotencyMiddleware,TransportsApiModule}.cs` *(replace `new MemoryStream()` at `:48`, `:116`, `:168` with `PooledStreamFactory.GetStream()`)*
  - `apps/admin/src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs` *(remove redundant PRAGMAs; route all 9 write txns through `SqliteWriteBarrier`; add `PeekDueSourcesByLaneAsync` & `GetNextDueWorkAtUtcAsync`)*
  - `apps/admin/src/MostaqlK.Admin/Ingestion/SourceAccessPolicy.cs` *(cache last persisted `AuthMode` per `SourceId`; write/log only on change)*
  - `apps/admin/src/MostaqlK.Admin/Ingestion/SourceRuntime.cs` & `DwrrScheduler.cs` *(retire shared `_requestGate` / `_nextRequestAtUtc`; delegate to `FlowCoordinator` / `FrontierScheduler`)*
  - `apps/admin/src/MostaqlK.Admin/Services/PipelineCoordinator.cs` & `SavedQueryPoller.cs` *(parallel fan-out bounded by `FlowCoordinator`; separate DWRR instance for `ExecuteLifecycleAsync`)*
  - `apps/admin/src/MostaqlK.Admin/Services/PlaywrightElharefaBrowserFallback.cs` *(inject singleton pipeline)*
  - `apps/admin/src/MostaqlK.Admin/Analytics/AnalyticsResourceProbe.cs` & `Infrastructure/Memory/CgroupMemoryReader.cs` *(unify non-cgroup fallback on `GC.GetGCMemoryInfo()`)*
- **Verify:** `MostaqlK.Admin.Tests` green; Discovery no longer starves Work; `16` concurrent writers produce `0` `SQLITE_BUSY`.

### Phase 5 — `apps/desktop` & `apps/mobile`: Unified Kernel, `IAuthorityBus` Settings Ratchet & Mobile Dual-Mode (`/native` + `/notifications`)
*Parallelizable across Desktop and Mobile heads after Phase 3.*
- **Desktop + Shared (`apps/desktop`, `packages/MostaqlK.Maui.Shared`):**
  - `apps/desktop/MauiProgram.cs`: remove `SourceRequestGateBootstrap`; register `FlowCoordinator`, `FlowRequestGate`, `DesktopGcResourceProbe`, `IFlowControlFeatureFacade`, thin `ClientDiscovery*` kernel adapters.
  - `apps/desktop/Platforms/Windows/LoxifiCffiHttpEngine.cs`: replace `:235` `new MemoryStream()` with `PooledStreamFactory.GetStream()`.
  - `packages/MostaqlK.Maui.Shared/Services/Pipeline/SourcePipelineOrchestrator.cs`: subscribe to `FlowPolicyChanged` & `MobileSyncModeChanged` on `IAuthorityBus`.
  - `packages/MostaqlK.Maui.Shared/Features/Settings/ViewModels/SettingsViewModel.cs`: **ratchet** off direct `_pollService`, `_rateLimiter`, `_workerPool`, `_enrichmentService` mutations onto `IAuthorityBus.Publish(new FlowPolicyChanged(...))`.
- **Mobile Dual-Mode & Native Hardening (`apps/mobile`):**
  - **Create:** `IMobileSyncModeCoordinator.cs`, `LocalScrapingSyncPlugin.cs`, `CloudPushSyncPlugin.cs`, `CloudDeltaFrontierAdapter.cs`, `CloudDeltaFetchExecutor.cs`, `MobileCacheCommitSinkAdapter.cs`, `MobileOfflineOutboxStore.cs` (`mobile_offline_outbox` + `mobile_seen_push_events`), `Platforms/Android/DeviceHealthProbe.Android.cs`, `Platforms/iOS/DeviceHealthProbe.iOS.cs`, `Platforms/Android/PushAdapter.Android.cs`, `Platforms/iOS/PushAdapter.iOS.cs`, `Platforms/Android/AndroidManifest.Store.xml` (MSBuild `-p:DistributionTrack=store` transform stripping `FOREGROUND_SERVICE_SPECIAL_USE`, `specialUse`, `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`).
  - **Update:**
    - `apps/mobile/MauiProgram.cs`: retire `SourceRequestGateBootstrap`; wire `FlowCoordinator`, `FlowRequestGate`, `MobileDeviceHealthProbe`, `IMobileSyncModeCoordinator`, `AllowedTransportTiers = Requests + Auto` (native OS TLS handlers, zero `Loxifi`), `.AddMostaqlKInternalApiPipeline(...)` strictly for the `CloudPush` Platform API delta client (NEVER `LocalStandalone` scraping!), `Tier 0`/`Tier 1` launch deferral.
    - `apps/mobile/Services/Background/BoundedBackgroundCycle.cs`: parallel `Task.WhenAll` discovery inside 45s Android / 20s iOS budget; warm-process safe restart.
    - `apps/mobile/Services/Background/MobileBackgroundContracts.cs`: separate orthogonal `MobileSyncMode` (`LocalStandalone` / `CloudPush`) from `MobileBackgroundMode` (`SideloadPersistent` / `StoreCompliant`).
    - `apps/mobile/Platforms/Android/Background/PollForegroundService.cs`: add Android 15 `OnTimeout(int startId, int fgsType)` checkpointing + `StopSelf()`; replace inline Arabic (`:335, :341`) with `Core/Languages/` keys.
    - `apps/mobile/Platforms/Android/AndroidNotificationChannels.cs`: expand to 3 partitioned immutable channels (`projects_critical`, `projects_updates`, `monitoring_status`) under `NotificationChannelGroup`; zero inline Arabic (`:16, :22`).
    - `apps/mobile/Platforms/Android/AndroidNotificationSender.cs`: 3-layer diagnostic preflight (`POST_NOTIFICATIONS` + `AreNotificationsEnabled` + `channel.Importance` + `!group.IsBlocked`), deterministic persistent `notificationId`/`requestCode`, companion `SetGroupSummary(true)`, `TaskStackBuilder` synthetic parent back-stack, `mobile_seen_push_events` 500-ID dedup, foreground active-context suppression.
    - `apps/mobile/Platforms/iOS/Info.plist`: add `<string>remote-notification</string>` to `UIBackgroundModes` + `BGProcessingTask` identifiers.
    - `apps/mobile/Platforms/iOS/IosNotificationSender.cs`: deterministic persistent IDs, `mobile_seen_push_events` dedup, active-screen suppression in `WillPresentNotification`, badge reset (`SetBadgeCount(0)` on iOS 16+) + APNs token rotation/logout revoke.
    - `apps/mobile/MostaqlK.Mobile.csproj`: wire `-p:DistributionTrack=sideload|store` manifest selection.
    - Connectivity (`ConnectivityManager.NetworkCallback` `NET_CAPABILITY_VALIDATED` + `NWPathMonitor` captive-portal detection) & `< 1 MB` Binder restoration guard.
- **Verify:** Changing Mostaql RPM in Settings immediately alters real wire spacing; back-to-back `BoundedBackgroundCycle` runs succeed; Store Android manifest contains zero Play-prohibited permissions; `LocalStandalone ↔ CloudPush` switches cleanly with `0 RPM` local scraping in `CloudPush`.

### Phase 6 — `apps/telegram`: Thin Kernel Adapters onto Unified `FlowExecutionKernel` & Batched SQLite
*Independent of Phases 4 & 5 once Phases 1 & 3 land.*
- **Create:** `apps/telegram/Application/Adapters/{TelegramDeliveryFrontierAdapter,TelegramSendStageExecutor,TelegramLedgerCommitSinkAdapter}.cs` plugged into `FlowExecutionKernel<TelegramChatId, DeliveryJob, SendReceipt, LedgerReceipt>`.
- **Update:**
  - `apps/telegram/Program.cs` *(attach `.AddMostaqlKInternalApiPipeline(...)` to `AddHttpClient<IPlatformApiClient, PlatformApiHttpClient>` at `:72-77`)*.
  - `apps/telegram/Infrastructure/PlatformApi/PlatformApiHttpClient.cs` *(delete unbounded manual `_etagCache` and `ApplyIfNoneMatch` at `:41, :137-194, :342-357`; delegate RFC 9111 `ETag`/`304` caching cleanly to `Meziantou.Framework.Http.Caching`)*.
  - `apps/telegram/tests/MostaqlK.Telegram.Tests/FaultInjectionTests.cs` *(wrap stub handlers at `:126-238` with `InternalApiHttpClientBuilder.CreateCachedHandler(handler, fakeTimeProvider)` so RFC 9111 `If-None-Match` / `304 Not Modified` / TTL expiry stay deterministically verified)*.
  - `apps/telegram/Application/DeliveryWorkerService.cs`: delegate loop to `FlowExecutionKernel` (persistent 30 msg/s global `GcraValve` burst `3` + per-chat 1 msg/s `FrontierScheduler<TelegramChatId>` bounded LRU `10_000` — zero cross-chat HoL blocking!).
  - `apps/telegram/Infrastructure/Persistence/SqliteBotStores.cs`: route `ClaimDueAsync` & batch enqueue through `SqliteWriteBarrier`; load subscriber prefs + project payloads via batched `JOIN`/`IN (...)` **outside** any active `SqliteDataReader`.
  - `apps/telegram/Application/FeedSyncService.cs`: bounded parallel `SyncQueryFeedsAsync` (`MaxQuerySyncConcurrency = 4`) + single `BEGIN IMMEDIATE` txn per page.
- **Verify:** `MostaqlK.Telegram.Tests` green; 50 msgs across 10 chats interleave at full ~30 msg/s.

### Phase 7 — Static Gates, Fired-Fixture Proof, 9 DST & Hostile Mobile Suites, Ring Manifest & Changelogs
- **Create:**
  - `apps/admin/tools/ParserTests/FlowControlGate.cs` *(implements all 10 `flow/*` rules: `FLW-W01`..`FLW-W03`, `FLW-W06`, `FLW-W07`..`FLW-W10` + purity/profile/retry checks, with `scanned >= N` anti-vacuity floors and canary self-tests)*.
  - `apps/admin/tools/ParserTests/MobileStoreComplianceGate.cs` *(implements `mobile/store-manifest-compliance`, `mobile/no-inline-notification-arabic`, `mobile/push-sdk-import-wall`)*.
  - Red → Green fired-fixture canary verification for **every** new gate rule before committing!
- **Update:**
  - `apps/admin/tools/ParserTests/Program.cs` *(register `TestFlowControlGate()` and `TestMobileStoreComplianceGate()` after `:5196`)*.
  - `apps/admin/tools/ParserTests/TopologyBoundaryGate.cs` *(add `Microsoft.IO.RecyclableMemoryStream`, `Microsoft.Extensions.Http.Resilience`, `Polly`, and `Meziantou.Framework.Http.Caching` to `FoundationForbiddenPackages` at `:15-24`)*.
  - `apps/admin/tools/ParserTests/AccessVesselGate.cs` *(fix stale path at `:246`; inspect `AdminOptions.cs`)*.
  - `docs/architecture/testing/test-ring-manifest.json` *(register every new test file)*.
  - `docs/reference/sync-blocks.md` + per-app changelogs (`apps/admin/CHANGELOG.md`, `apps/desktop/CHANGELOG.md`, `apps/mobile/CHANGELOG.md`, `apps/telegram/CHANGELOG.md` — never root `CHANGELOG.md`).
- **9 Mandatory Deterministic Simulation & Hostile Mobile Test Suites (`FakeTimeProvider` + `CsCheck`, No-String Rule generators):**
  1. **`DST-1` — 4-Source 10,000-Tick Zero-Starvation & Fairness:** Simulates `Mostaql` (2 RPM, 3s RTT), `Nafezly` (6 RPM, flaky 429s), `Upwork` (6 RPM, CFFI cost=3), `Elharefa` (20 RPM, 150ms JSON) over simulated hours in `< 500ms`. Asserts zero starvation, Discovery never blocks Work past `MinWireSpacingMs`, strict `EffectiveMaxRpm`/`MaxConcurrency` compliance.
  2. **`DST-2` — Dual-Loop Anti-Oscillation & Mostaql Non-Zero Floor:** Sinusoidal RTT spikes (±10%, ±30%), burst 429s + `Retry-After` (delta & HTTP-date), 5m clean recoveries. Asserts `0` flips inside `[0.85, 1.15]` deadband, Mostaql single-429 retains `EffectiveWorkRpm >= 0.5`, `Retry-After` wins over GCRA.
  3. **`DST-3` — Flink Credit & Crawlee Loop B (Server + Mobile Battery/Thermal/Metered):** Drives `Soft` (`75%→70%`), `Hard` (`88%→80%`), `DiskFree <= 10%`, mobile `PowerSaveMode`, `ThermalStatus.Severe`, `IsActiveNetworkMetered`, and `OnTrimMemory`. Asserts `Cold` freezes at `Soft`, `minShare = 1` continues, `0` dispatches at `Hard`, automatic timed recovery within simulated `5s`.
  4. **`DST-4` — SQLite WAL Single-Writer Torture & Single-Row Fault Isolation:** `16` concurrent writers + `8` readers against real temp WAL DB including an injected constraint violation inside a coalesced micro-batch. Asserts `0` `SQLITE_BUSY`, `0` lost valid rows, offending row returns isolated `Result.Err`, `PRAGMA foreign_key_check` empty.
  5. **`DST-5` — Telegram Multi-Chat Head-of-Line Elimination:** `50` msgs (`10` chats × `5` msgs). Asserts `>= 10` chats served in first 10 sends, global spacing `>= 33.3ms` across batch boundaries, per-chat spacing `>= 1000ms`, LRU cap `<= 10_000`.
  6. **`DST-6` — Mobile Warm-Process Double `BoundedBackgroundCycle`:** Runs `BoundedBackgroundCycle.RunAsync` twice back-to-back on the same `SourcePipelineOrchestrator`. Asserts zero `ChannelClosedException`, parallel discovery, both cycles complete cleanly.
  7. **`DST-7` — Mobile Dual-Mode, Push & Lifecycle Torture:** Tests `LocalStandalone → CloudPush → LocalStandalone` transitions (`0 RPM` local scraping in `CloudPush`), `mobile_offline_outbox` idempotent replay after simulated kill, duplicate `PushEventId` dedup (500-ID rolling window), Android `OnTimeout()` graceful checkpoint + `StopSelf()`, logout atomic push-token revocation (`DELETE` queued offline if unreachable), and non-silent Cloud-unreachable degradation.
  8. **`DST-8` — Display BiDi, Worst-Case Magnitude × Arabic RTL & Zero Inline Arabic:** Verifies worst-case strings from §3.5 (`999.9 RPM`, `3,600s`, `429`, `99.9% RAM`, Arabic RTL at `320dp` / `200%` scale) have valid `\u2068...\u2069` BiDi isolation, zero clipping, `tnum` stability, and zero inline Arabic in notification/channel/core files.
  9. **`DST-9` — Library Trio Resilience, RFC 9111 Caching, Pooled Memory & Handler Reuse Proof:** Deterministic `FakeTimeProvider` tests asserting `Meziantou` `If-None-Match` / `304 Not Modified` / TTL expiry / bounded cache eviction, `Polly v8` transient `503` retry (with zero Hedging), `PooledStreamFactory` bounded 1 MB & over-limit rejection without LOH `byte[]` growth, and `HandlerBackedCffiHttpEngine` reusing a single `HttpMessageInvoker`/handler across multiple calls.
- **Required Verification Commands:**
  - `dotnet run --project apps/admin/tools/ParserTests` → `0` failures (`FlowControlGate`, `MobileStoreComplianceGate`, `AccessVesselGate`, `TopologyBoundaryGate`, `TypingTiersGate`, `FoundationPurityGate`, `FeatureFlagGate`, `FacadeBoundaryGate`, `DocsIntegrityGate`, `DatabaseIsolationGate`, `RingBudgetGate`).
  - `dotnet run --project apps/desktop/tools/ErrorHandlingAudit` → `EXIT=0`, zero regression.
  - `python tools/ladder_audit.py` → `CLEAN`.
  - `dotnet test apps/admin/tests/MostaqlK.Admin.Tests --no-restore` → green (excluding opt-in live lane).
  - `dotnet test apps/telegram/tests/MostaqlK.Telegram.Tests --no-restore` → green.
  - `dotnet test` for `MostaqlK.Engine.Tests`, `DbMigrationTests`, `CrashPathTests` → green.

---

## 6. Risks, Anti-Oscillation Proof, 15s Shutdown Drain & `/ff` Rollback Safety

1. **Dual-Loop Oscillation / Flapping:** Eliminated via `[0.85, 1.15]` deadband, 2-window hysteresis, EWMA smoothing (`alphaShort=0.25`, `alphaLong=0.05`), and minimum `5m` clean recovery window (**DST-2**).
2. **Deadlock / Starvation via `SqliteWriteBarrier`:** Constitutional invariant — **never** `await` HTTP, DNS, `Task.Delay`, `ITokenMint`, or DuckDB inside `SqliteWriteBarrier.ExecuteImmediateAsync`. Local SQLite work targets `< 10ms` per micro-batch.
3. **Batch Poisoning in Write Coalescing:** Single bad row triggers batch rollback + isolated per-row `BEGIN IMMEDIATE` replay; only the offending row returns `Result.Err` while every valid sibling commits (**DST-4**).
4. **Graceful Shutdown Budget (`ADR-0014` — 15s hard cap):**
   - `t = 0s`: Stop Stage-1 admission (`IsAcceptingWork = false`), readiness returns `503`.
   - `t = 0..10s`: Cancel Stage-2 fetch loops cleanly; unfinished DB leases recover via fencing tokens.
   - `t = 10..15s`: Drain Stage-4 `SqliteWriteBarrier` channel and commit final micro-batch before process exit.
5. **Instant Operational Rollback (`/ff`):**
   - `ops.flow.adaptive_governor.enabled = false` → freezes Loop A to static `ADR-0021` clamped bounds via `IAuthorityBus` (retains `Retry-After`, separate Discovery/Work GCRA valves, Lease-or-Yield).
   - `ops.flow.write_coalescing.enabled = false` → bypasses micro-batch delay while keeping `SemaphoreSlim(1,1)` + `BEGIN IMMEDIATE` unconditionally active.
   - `rel.mobile.cloud_push_mode.enabled = false` → hides/disables `CloudPush` and degrades cleanly to `LocalStandalone` without losing cached projects or outbox rows.
6. **Google Play Store Policy Rejection (`G2`):** Eliminated via MSBuild `-p:DistributionTrack=store` manifest transform (`AndroidManifest.Store.xml`) + `mobile/store-manifest-compliance` blocking CI gate.
7. **CloudPush Credential / Push-Token Leakage (`G4`):** `DevicePushToken.ToString()` unconditionally returns `"[REDACTED]"`; stored strictly in Android Keystore / iOS Keychain / Windows DPAPI; server enforces unique `device_token -> current_user_id` ownership rebind on login; atomic logout purge via `mobile_offline_outbox`.
8. **Silent Battery Drain on Cloud Outage:** Zero silent fallback to local scraping when `CloudPush` server is unreachable — explicit calm banner + opt-in temporary local scan button only.
