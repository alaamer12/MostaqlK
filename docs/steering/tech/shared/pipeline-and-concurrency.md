# Pipeline Engine, Staged Flow Control & Concurrency

> Internal mechanics of `SourcePipelineOrchestrator`, `DiffEngine`,
> `InFlightTracker`, `DiscoveryQueue`, `WorkerPool`, the unified 4-stage SEDA
> `FlowExecutionKernel<TKey, TWork, TFetchResult, TCommitResult>`,
> `FlowRequestGate`, `DelayWheel`, `SqliteWriteBarrier`, and sealed HTTP
> library seams in `runtime/MostaqlK.Runtime/` (`ADR-0024` v2.1; bounds:
> [`ADR-0021`](../../../decisions/adr/core/ADR-0021-multi-soul-access-vessel-and-config-bounds.md);
> write arbitration:
> [`relational_write_arbitration.md`](../../../contract/relational_write_arbitration.md);
> topology:
> [`repository-topology.md`](../../../decisions/repository-topology.md)).

## 1. Per-Source Pipeline Orchestration

`SourcePipelineOrchestrator` maintains an isolated `SourcePipeline` per
registered `ISourceDescriptor` (`Queue`, `Tracker`, `Enrichment`, `Poll`,
`Pool`, `SourcePipelineStatus`), coordinated by `FlowCoordinator` and live
`IAuthorityBus` signals (`FlowPolicyChanged`, `SourceEnablementChanged`,
`MobileSyncModeChanged`). `ActivePipeline` resolves the currently projected
source dynamically for transient ViewModels and the Windows tray singleton.

UI ViewModels (`SettingsViewModel`) never inject concrete runtime pipeline
services (`IPollService`, `TokenBucketRateLimiter`, `WorkerPool`,
`IEnrichmentService`) to mutate cadence or concurrency — they publish
`IAuthorityBus` policy mutations (`FLW-W06`), which reconfigure active valves
atomically without restarting workers or dropping in-flight leases.

## 2. Three-State Diff Engine (`DiffEngine`) & Bounded `DiscoveryQueue`

Comparing scraped listing IDs solely against SQLite fails under concurrency
because items currently queued or enriching appear absent from DB.
`DiffEngine.ResolveAsync(candidates, providers)` evaluates
`IKnownStateProvider`s (`SqliteCommittedProvider` + `InFlightSetProvider`
backed by `InFlightTracker`) to yield `unseen`, `inFlight`, and `committed`.

- **`InFlightTracker`:** Lock-free `ConcurrentDictionary<long, byte>` where
  `TryMarkInFlight(id)` prevents concurrent poll cycles from double-enqueuing,
  and `finally { InFlightTracker.MarkComplete(id); }` guarantees release after
  commit or permanent failure.
- **Bounded `DiscoveryQueue` & Persistent Backlog (`discovery_backlog`):**
  `DiscoveryQueue` is a **bounded FIFO `Channel`** —
  `Channel.CreateBounded<EnrichmentWorkItem>(256)` with
  `BoundedChannelFullMode.Wait` — enforcing deterministic memory backpressure
  while preserving FIFO ordering. Overflow IDs remain durable in
  `discovery_backlog` across process exits/crashes and re-hydrate as capacity
  opens. `WorkerPool.StopAsync()` must **not** call `_discoveryQueue.Complete()`
  (completion belongs strictly to `DisposeAsync()`), preventing
  `ChannelClosedException` on warm-process mobile background restarts.
- **Typed Work Items (`EnrichmentWorkItem`):** Carries
  `(SourceProjectId, EnrichmentKind)` (`Detail` vs `BidderBatch` seam). Workers
  ignore unknown kinds via `KindUnrouted` rather than misprocessing.

## 3. Unified 4-Stage SEDA `FlowExecutionKernel` (`ADR-0024`)

Rather than duplicating scheduling, retry, and backpressure loops across hosts,
`runtime/MostaqlK.Runtime/Services/FlowControl/FlowExecutionKernel.cs` defines
**one** generic, host-agnostic 4-stage SEDA execution kernel:

`FlowExecutionKernel<TKey, TWork, TFetchResult, TCommitResult>` (`where TKey : notnull`)

Each executable host (`apps/admin`, `apps/desktop`, `apps/mobile` in both
`LocalStandalone` and `CloudPush` modes, and `apps/telegram`) plugs in **three
narrow adapters** — `IWorkFrontierSource<TKey, TWork>`,
`IWorkStageExecutor<TWork, TFetchResult>`, and
`IWorkCommitSink<TWork, TFetchResult, TCommitResult>` — plus a host
`IHostResourceProbePlugin`:

| Stage | Execution Discipline | Responsibilities |
| --- | --- | --- |
| **Stage 1 — Admission & Frontier** | Sequential, `<50us`, zero I/O, zero `await` | Per-tributary `FrontierScheduler<TKey>` (DWRR front lanes `DiscoveryReserve \| Hot \| Warm \| Cold \| Expedited` + 1 back queue per `TKey` + min-heap `PriorityQueue<TKey, UtcInstant>`), Dual-Loop `GcraValve`, `HtbCreditPool<TKey>`, and `CoDelQueueGuard` (sheds `Cold` only when sojourn > 2s for 10s). Enforces **Lease-or-Yield**: claims a DB lease only *after* permit + Flink credit are granted. |
| **Stage 2 — Fetch / Send I/O** | **Max parallel** across tributaries, bounded by HTB credits | Concurrent per-source HTTP scraping, Platform API delta fetches, or multi-chat Telegram sends (`30 msg/s` global, `1 msg/s/chat` with `10_000` LRU cap). Emits `(latencyMs, TransportSignalKind, RetryAfter)` back to Stage 1. |
| **Stage 3 — Parse & Pure Projection** | **Parallel**, CPU-only, zero DB locks | HTML/JSON parsing, Medallion Bronze snapshot creation, canonical normalization, and pure Silver projection. |
| **Stage 4 — Durable Commit Sink** | **Strictly sequential** per DB file | Enqueues into `SqliteWriteBarrier` (`BEGIN IMMEDIATE` micro-batch). Releases the Flink `CreditToken` **strictly after** durable commit completes and wakes Stage 1. |

**Isolated Side Bulkheads (never block Fetch or Commit Sink):**
- **Per-source single-flight `ITokenMint`:** Coalesces concurrent WAF JS
  challenge mints per source.
- **Admin DuckDB Gate:** `SemaphoreSlim(1, 1)` that skips optional analytics
  rollups under `Soft`/`Hard` pressure.
- **`DelayWheel` (`runtime/MostaqlK.Runtime/Services/FlowControl/DelayWheel.cs`):**
  Bounded (`4096` entries; overflow persists to DB with `FLW-008`) min-heap
  retry scheduler keyed by `NextRetryAtUtc`. Eliminates inline `Task.Delay`
  backoff sleeps inside worker slots and guarantees deterministic timed wakeups
  (`min(NextReadyAtUtc)`) instead of indefinite semaphore waits.

### Dual-Loop Rate Regulation, HTB Credits & Decoupled Concurrency

- **Separated `GcraValve` Pair per Scraping Source:** Each source runs two
  independent virtual-time GCRA valves — `DiscoveryValve` (enforcing its own
  `10s`–`60s` discovery cadence floor) and `WorkValve` — sharing **only** a
  short `LastWireSendAtUtc + MinWireSpacingMs` (`500`–`3000ms`) wire clock.
  Discovery never starves enrichment/lifecycle Work past `MinWireSpacingMs`,
  and no `Task.Delay` ever executes inside a lock.
- **Loop A (`IFlowGovernorPlugin` — Target Site Health):** Default
  `DualLoopGradient2AimdGovernor` tracks `shortRttEwma` ($\alpha = 0.25$) and
  `longRttEwma` ($\alpha = 0.05$) with a `[0.85, 1.15]` deadband + 2-window
  hysteresis, AIMD recovery after 5m clean windows, immediate `× 0.5`
  multiplicative decrease on `429`/`403`/WAF while preserving
  `MinWorkRpmFloor >= 0.5` RPM (so a single 429 on `Mostaql` never zeroes work
  budget), and hard `Retry-After` external floor override. Kill switch
  `ops.flow.adaptive_governor.enabled = false` falls back to
  `StaticClampedGovernor`.
- **Loop B (`IHostResourceProbePlugin` — Local Host & Device Health):**
  - `Normal` (`RAM < 75%`, `DiskFree > 10%`, mobile thermal `< Moderate`):
    `FloatingCredits = 100%`.
  - `Soft` (`75% <= RAM < 88%`, recovering `< 70%`, or mobile
    `BatterySaver`/`LowPowerMode`/thermal `Moderate`/metered):
    `FloatingCredits = 50%`, freeze `Cold` lane & DuckDB rollups, preserve
    `ExclusiveCredits >= 1` (`minShare`).
  - `Hard` (`RAM >= 88%`, recovering `< 80%`, `DiskFree <= 10%`, or mobile
    `ThermalStatus >= Severe`/`onTrimMemory(RunningCritical)`): `0` new
    dispatches, drain in-flight tasks, flush `SqliteWriteBarrier`, and schedule
    a deterministic `5s` recovery wake timer.
- **Unified Clamping (`ADR-0021`) & Admin Concurrency Decoupling (`Q2`):**
  Every bounded cadence resolves through `EffectiveConfigResolver` intersecting
  System → Source → Surface → Channel×Environment → Plan → User layers (always
  capped by `ISourceDescriptor.TrafficProfile`). On Admin (512 MB swapless
  container), `HangfireWorkerCount` remains strictly `1..4` (default `2`,
  `ADR-0014`) for recurring jobs, DuckDB rollups, and maintenance, while
  `AdminIngestionIoConcurrency` is decoupled at `1..16` (default `8`), bounded
  by `HtbCreditPool` and Loop B `MemoryGovernor`.
- **15s Graceful Shutdown Drain (`ADR-0014`):** `t = 0s` stops Stage-1
  admission (`503` readiness); `t = 0..10s` cancels Stage-2 fetch loops (leases
  recover via fencing tokens); `t = 10..15s` drains `SqliteWriteBarrier` and
  commits the final micro-batch.

## 4. Single `FlowRequestGate` & Transport Pacing

- **`FlowRequestGate` (`runtime/MostaqlK.Runtime/Services/FlowControl/FlowRequestGate.cs`, `FLW-W02`):**
  Replaces the retired `DescriptorRequestGate` / `SourceRequestGateBootstrap`
  across Admin, Desktop, and Mobile, eliminating MAUI double rate-limiting
  where a static descriptor gate silently defeated user settings.
  `FlowRequestGate` carries `AsyncLocal<ReservedFlowPermit?>` so requests
  already admitted by Stage 1 pass through `SourceTransportPipeline` without
  double-waiting, while direct callers pace through `FlowCoordinator`.
- **Per-Source Retry Budget & Zero Fetcher Retry Loops:**
  `SourceTransportPipeline` tracks a per-source `RetryBudgetWindow` (preventing
  a degraded platform from starving retries on healthy platforms), enforces
  `AllowedTransportTiers` (`FLW-007`), and centralizes `429` handling —
  `sources/*` fetchers never run inline `Max429Retries` sleep loops.

## 5. `SqliteWriteBarrier` (`BEGIN IMMEDIATE` Single-Writer Arbitration)

`runtime/MostaqlK.Runtime/Infrastructure/Database/SqliteWriteBarrier.cs`
(`FLW-W01`) enforces the single-writer contract declared in
[`relational_write_arbitration.md`](../../../contract/relational_write_arbitration.md)
across `Runtime`, `Admin`, `Desktop`, `Mobile`, and `Telegram`:

- **One Barrier per Canonical DB Path:** Process-wide `SemaphoreSlim(1, 1)` +
  explicit `BEGIN IMMEDIATE;` transaction (eliminating `DEFERRED` read-to-write
  upgrade `SQLITE_BUSY` deadlocks that bypass `busy_timeout`).
- **Coalescing Micro-Batcher:** Optional bounded coalescing `Channel` flushes
  at `MaxSinkBatchSize` (`16`–`64`) or `SinkFlushWindowMs` (`25`–`35ms`) via
  injected `TimeProvider`, controlled by `ops.flow.write_coalescing.enabled`.
  Disabling coalescing bypasses the batching window while keeping
  `SemaphoreSlim(1, 1)` + `BEGIN IMMEDIATE` unconditionally active.
- **Single-Row Fault Isolation:** If a constraint violation occurs inside a
  coalesced micro-batch, the barrier rolls back the batch and replays items
  individually under `BEGIN IMMEDIATE` so valid sibling rows commit cleanly and
  only the offending row returns `Result.Err`.
- **Connection PRAGMA Discipline (`SqliteConnectionFactory`):** Every opened
  connection runs `PRAGMA busy_timeout = 5000;` **before**
  `PRAGMA foreign_keys = ON;`. Persistent DB-level PRAGMAs
  (`PRAGMA journal_mode = WAL;`, `PRAGMA synchronous = NORMAL;`,
  `PRAGMA wal_autocheckpoint = 4000;`) execute **once per canonical DB path**
  under a `ConcurrentDictionary<string, Lazy<...>>` gate.
- **Constitutional Invariant:** Never `await` HTTP, DNS, `Task.Delay`,
  `ITokenMint`, or DuckDB inside `SqliteWriteBarrier`. Enrichment commits
  `projects`, `project_skills`, `assets`, and `projects_fts` inside one atomic
  `BEGIN IMMEDIATE` transaction before releasing `InFlightTracker` and
  refreshing `SourceFeedStore`.

## 6. Sealed HTTP Library Trio & Scraping Isolation (`Q4`)

All third-party HTTP/buffer packages are version-pinned in
`Directory.Packages.props` and referenced **exclusively** in
`runtime/MostaqlK.Runtime/MostaqlK.Runtime.csproj` (`MostaqlK.Types`,
`MostaqlK.Foundation`, and `MostaqlK.Capabilities` add `0` NuGet packages;
enforced by `TopologyBoundaryGate` and `FlowControlGate`). `Refit` is
explicitly rejected for now due to friction with `TypingTiersGate` brands,
`Result<T>` double-wrapping, and MAUI Native AOT `JsonSerializerContext`.

| Seam File & Rule | Sealed Library | Allowed Scope | Hard Isolation Wall |
| --- | --- | --- | --- |
| `runtime/.../Buffers/PooledStreamFactory.cs` (`FLW-W07`) | `Microsoft.IO.RecyclableMemoryStream` (`4.0.1`) | Shared across HTTP/CFFI/Platform-API body reads (replaces all 8 audited raw `new MemoryStream()` + LOH `byte[]` hot paths). | `using Microsoft.IO` allowed **only** inside `PooledStreamFactory.cs`. |
| `runtime/.../Http/InternalApiHttpClientBuilder.cs` (`FLW-W08`) | `Microsoft.Extensions.Http.Resilience` (`11.1.0`, Polly v8) | Internal Platform API clients (`apps/telegram`, `apps/mobile` `CloudPush` via `AddMostaqlKInternalApiPipeline`) and Admin outbound Push dispatch (`FCM`/`APNs` via `AddMostaqlKPushDispatchPipeline`), wired with DI `TimeProvider`. | **Strictly banned** from external scraping (`SourceTransportPipeline`, `sources/*`, `FlowExecutionKernel`, `Capabilities`, `Foundation`). **Hedging is banned globally.** |
| `runtime/.../Http/InternalApiHttpClientBuilder.cs` (`FLW-W09`) | `Meziantou.Framework.Http.Caching` (`2.0.13`) + `.InMemory` (`2.0.17`) | Bounded RFC 9111 `ETag`/`304 Not Modified` caching for internal Platform API delta sync (`Telegram` & `Mobile CloudPush`, replacing the unbounded manual `_etagCache` in `PlatformApiHttpClient.cs`). | **Strictly banned** from external scraping; manual `_etagCache` dictionaries banned. |
| `RequestsTransportPlugin.cs`, `HandlerBackedCffiHttpEngine.cs`, `HttpClientPolicyFactory.cs` (`FLW-W10`) | Tuned `System.Net.Http` (`HttpMessageInvoker` + `SocketsHttpHandler`) + `ICffiHttpEngine` (`Loxifi` on Desktop/Admin) | Core external scraping transport (`EnableMultipleHttp2Connections = true`, `PooledConnectionLifetime = 5m`, `PooledConnectionIdleTimeout = 2m`, `MaxConnectionsPerServer = 16`, socket-level SSRF `ConnectCallback`). | Zero per-request `new HttpClient(` allocations inside transport `SendAsync` (pooled long-lived `HttpMessageInvoker` in `HandlerBackedCffiHttpEngine` on Mobile). |

