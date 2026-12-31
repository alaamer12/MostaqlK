# Unified Staged Flow Control Architecture (`ADR-0024`)

> Binding technical specification for cross-tier throughput, concurrency,
> fairness, backpressure, adaptive rate-regulation, SQLite write-serialization,
> Mobile Dual-Mode (`LocalStandalone` vs. `CloudPush`), and sealed HTTP library
> trio isolation across all `.NET 11` tiers (`apps/web` remains isolated with
> zero `.NET` dependencies).
> Related pillars: [`error-architecture.md`](error-architecture.md) ·
> [`display-architecture.md`](display-architecture.md) ·
> [`seams-architecture.md`](seams-architecture.md) ·
> [`plugin-architecture.md`](plugin-architecture.md) ·
> [`settings-architecture.md`](settings-architecture.md) ·
> [`cross-platform-architecture.md`](cross-platform-architecture.md) ·
> [`db-architecture.md`](db-architecture.md) ·
> [`testing/testing-architecture.md`](testing/testing-architecture.md) ·
> [`gates-architecture.md`](gates-architecture.md) ·
> [`access-and-configuration-bounds.md`](access-and-configuration-bounds.md) ·
[`flow-algorithm-spec.md`](flow-algorithm-spec.md) ([`tools/flow_algorithm_sim.py`](../../tools/flow_algorithm_sim.py)).

---

## 1. Locked Decisions (`Q1`–`Q4`) & Placement Within the 5-Tier DAG

Per [`../decisions/repository-topology.md`](../decisions/repository-topology.md),
Flow Control introduces **zero** new root tiers (Minimum-Viable-Tiers proof):

- **Pure brands & shapes** → `packages/MostaqlK.Types/{Brands,Shapes}/FlowControl*.cs` (`0` ProjectRefs, `0` NuGets).
- **Pure math, valves, credit pools, frontier scheduler, errors & plugin ports** → `packages/MostaqlK.Foundation/Core/FlowControl/` (`Types` + `Dunet` only; zero I/O, zero product literals, zero ambient clocks).
- **Marketplace profiles, surface envelopes, policy resolvers & `/ff` facades** → `capabilities/MostaqlK.Capabilities/Core/{FlowControl,FeatureFlags}/` (`0` NuGets, zero I/O) and `sources/MostaqlK.Sources.*` (`ISourceDescriptor.TrafficProfile`).
- **Stateful 4-stage SEDA kernel, `SqliteWriteBarrier`, `DelayWheel`, `FlowCoordinator`, `FlowRequestGate` & sealed HTTP seams** → `runtime/MostaqlK.Runtime/`.
- **Thin host adapters, OS probes & UI telemetry** → `apps/{admin,desktop,mobile,telegram}/`.

| ID | Decision | Binding Contract |
| --- | --- | --- |
| **Q1** | **Mobile Dual-Mode (`MobileSyncMode`) + Native OS TLS Handlers** | Mobile supports two orthogonal modes: **`LocalStandalone`** (direct on-device scraping within `SideloadPersistent` vs. `StoreCompliant` OS caps; `AllowedTransportTiers = Requests + Auto` backed solely by native OS handlers `AndroidMessageHandler` / `NSUrlSessionHandler`, zero `Loxifi`) and **`CloudPush`** (24/7 WhatsApp-style alerts via FCM HTTP v1 / APNs HTTP/2 + Platform API v1 keyset delta sync with **`0 RPM` local scraping** and local SQLite frame-0 read cache + `mobile_offline_outbox`). |
| **Q2** | **Admin Concurrency Decoupling (512 MB Swapless Container)** | `HangfireWorkerCount` remains strictly `1..4` (default `2`) for recurring jobs, DuckDB rollups, and maintenance. `AdminIngestionIoConcurrency` is decoupled at `1..16` (default `8`), bounded by `HtbCreditPool` and Loop B `MemoryGovernor` (`75%/88%` RAM hysteresis). |
| **Q3** | **Admin Live Flow Telemetry UI** | Admin exposes authorized `GET /api/v1/flow/telemetry` (`ETag`, `Cache-Control: no-store`, RFC 9457 errors) and renders a compact, accessible tabular-nums Blazor `FlowTelemetryStrip`. |
| **Q4** | **Sealed HTTP Library Trio + Scraping Isolation** | Three production libraries are pinned centrally in `Directory.Packages.props` and referenced **exclusively** by `runtime/MostaqlK.Runtime/MostaqlK.Runtime.csproj`: (1) `Microsoft.IO.RecyclableMemoryStream` (`4.0.1`) sealed in `PooledStreamFactory.cs` (`FLW-W07`); (2) `Microsoft.Extensions.Http.Resilience` (`11.1.0`, Polly v8) sealed in `InternalApiHttpClientBuilder.cs` (`FLW-W08`, strictly for internal Platform API + outbound Push dispatch, banned in scraping, Hedging banned globally); (3) `Meziantou.Framework.Http.Caching` (`2.0.16`) + `.InMemory` (`2.0.17`) sealed in `InternalApiHttpClientBuilder.cs` (`FLW-W09`, banned in scraping, replaces manual `_etagCache`). External scraping uses tuned pooled `HttpMessageInvoker` + `SocketsHttpHandler` (`FLW-W10`) + `ICffiHttpEngine` (`Loxifi.CurlImpersonate 2.0.3` / native OS handlers). `Refit` is rejected for now. |

---

## 2. Unified 4-Stage SEDA `FlowExecutionKernel`

Instead of duplicating worker loops across Admin, Desktop, Mobile, and Telegram,
`runtime/MostaqlK.Runtime/Services/FlowControl/FlowExecutionKernel.cs` defines
one host-agnostic generic kernel:

```csharp
public sealed class FlowExecutionKernel<TKey, TWork, TFetchResult, TCommitResult>
    where TKey : notnull
```

Every host plugs in exactly three narrow adapters:
1. **`IWorkFrontierSource<TKey, TWork>`** — peeks ready tributaries, claims a DB lease **only after** Stage 1 grants both permit and Flink credit (**Lease-or-Yield**), reports `GetNextDueWorkAtUtcAsync` for deterministic timed wakeups (zero indefinite semaphore sleep), and releases/defers work.
2. **`IWorkStageExecutor<TWork, TFetchResult>`** — executes bounded I/O (`ExecuteAsync`) and returns `(latencyMs, TransportSignalKind, retryAfterUntilUtc, payload)`.
3. **`IWorkCommitSink<TWork, TFetchResult, TCommitResult>`** — enqueues durable writes into `SqliteWriteBarrier` and releases the Flink `CreditToken` strictly **after** commit completes.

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
        T1["Sources (Mostaql / Nafezly / Upwork / Elharefa) or Telegram Chats"]
    end

    subgraph S3["Stage 3: Parse & Pure Projection (PARALLEL, CPU-only, Zero DB Locks)"]
        direction TB
        P1["HTML/JSON Parse + Medallion Bronze Snapshot + Pure Silver Projector"]
    end

    subgraph S4["Stage 4: Durable Commit Sink (STRICTLY SEQUENTIAL per DB file)"]
        direction TB
        W1["Bounded Coalescing Channel (Flink Credits Released After Commit)"]
        W2["SqliteWriteBarrier: Single-Writer Semaphore + BEGIN IMMEDIATE Micro-Batch"]
        W1 --> W2
    end

    subgraph SB["Isolated Side Bulkheads (Never Block Fetch or Sink)"]
        direction TB
        B1["Per-Source Single-Flight ITokenMint"]
        B2["Admin DuckDB Gate (SemaphoreSlim 1,1; skips under Soft/Hard)"]
        B3["DelayWheel Min-Heap (Non-blocking NextRetryAtUtc, cap 4096)"]
    end

    S1 -->|"Lease-or-Yield"| S2
    S2 -->|"Telemetry: (latencyMs, TransportSignalKind, RetryAfter)"| F3
    S2 -->|"Transient fail / 429 / 5xx"| B3
    B3 -->|"Timed wake at min(NextReadyAtUtc)"| S1
    S2 -.->|"WafTokenRequired"| B1
    B1 -.->|"Merged Cookie"| S2
    S2 --> S3 --> S4
    S4 -.->|"Release Flink credit + Signal"| S1
```

### Iron Laws of Parallel vs. Sequential Execution
- **MUST run in parallel:** Cross-source discovery, cross-source enrichment HTTP I/O, multi-source saved-query polling, CPU HTML/JSON parsing, pure Bronze→Silver projection, Telegram multi-chat dispatch (distinct chats), SQLite WAL reads.
- **MUST run sequentially:** Stage-1 in-memory frontier arbitration (`<50µs`, zero I/O, zero `await`), Stage-4 `SqliteWriteBarrier` commits per DB file (`BEGIN IMMEDIATE`), per-source `ITokenMint` single-flight coalescing, Admin DuckDB writes/rebuilds, and `ICffiHttpEngine` browser-profile initialization.
- **MUST NEVER happen:** Holding a worker slot, DB lease, or request gate across rate-pacing or retry sleeps; holding `SqliteWriteBarrier` across any network call; sharing one `DwrrScheduler` instance across two pipeline stages; writing SQLite while holding an open `SqliteDataReader`.

### Host Composition Matrix

| Host & Mode | `TKey` | `IWorkFrontierSource` | `IWorkStageExecutor` | `IWorkCommitSink` | `IHostResourceProbePlugin` |
| --- | --- | --- | --- | --- | --- |
| **`apps/admin`** (24/7 Server) | `SourceId` | `AdminFrontierSourceAdapter` | `AdminScrapingStageExecutor` | `AdminCommitSinkAdapter` | `CgroupMemoryResourceProbe` |
| **`apps/desktop`** (MAUI Desktop) | `SourceId` | `ClientDiscoveryFrontierAdapter` | `ClientEnrichmentStageExecutor` | `ClientCommitSinkAdapter` | `DesktopGcResourceProbe` |
| **`apps/mobile`** (`LocalStandalone`) | `SourceId` | `ClientDiscoveryFrontierAdapter` | `ClientEnrichmentStageExecutor` (OS native TLS) | `ClientCommitSinkAdapter` | `MobileDeviceHealthProbe` |
| **`apps/mobile`** (`CloudPush`, 24/7) | `SourceId` | `CloudDeltaFrontierAdapter` | `CloudDeltaFetchExecutor` (`0 RPM` scraping) | `MobileCacheCommitSinkAdapter` | `MobileDeviceHealthProbe` |
| **`apps/telegram`** (Headless Bot) | `TelegramChatId` | `TelegramDeliveryFrontierAdapter` | `TelegramSendStageExecutor` | `TelegramLedgerCommitSinkAdapter` | `GcResourceProbe` |

---

## 3. Dual-Loop Stability, GCRA Isolation & HTB Credit Math

- **GCRA Valve Isolation (`GcraValve`):** Each scraping source maintains **two independent virtual-time GCRA valves** (`DiscoveryValve` and `WorkValve`) sharing **only** a short `MinWireSpacing` clock (`500–3000 ms`). Discovery's cadence floor (`10–60 s`) never blocks Work, and neither valve ever calls `Task.Delay` inside a lock (`O(1)` `RetryAt` computation using injected `TimeProvider`).
- **Loop A — Target Site Health (`IFlowGovernorPlugin`, default `DualLoopGradient2AimdGovernor`):**
  - Tracks `shortRttEwma` ($\alpha = 0.25$) and `longRttEwma` ($\alpha = 0.05$) on `Clean` fetches; evaluates at most once per window $W = \max(5\text{s}, 2 \cdot \text{emissionInterval})$.
  - $\text{gradient} = \text{longRttEwma} / \max(\text{shortRttEwma}, 1\text{ms})$.
  - **Deadband `[0.85, 1.15]`:** hold concurrency and RPM steady (zero micro-flapping).
  - **Delay buildup (`gradient < 0.85` for 2 consecutive windows — hysteresis):** `effectiveConcurrency = max(1, floor(current * 0.8))`, `effectiveWorkRpm = max(minWorkRpmFloor, current * 0.9)`.
  - **Healthy headroom (`gradient >= 0.85` and `cleanWindowElapsed >= 5m`):** additive increase `effectiveConcurrency = min(maxConcurrency, current + 1)`, `effectiveWorkRpm = min(maxWorkRpm, current + max(0.5, current * 0.10))`.
  - **Loss AIMD (`RateLimited429`, `TlsOrWafBlocked`, `403`):** immediate multiplicative decrease `effectiveConcurrency = 1`, `effectiveWorkRpm = max(minWorkRpmFloor, current * 0.5)`. Hard `Retry-After` overrides local GCRA math (`clamp(retryAfter, 1s, 3600s)`). `FreezeColdLane(duration, nowUtc)` honors explicit `duration` + `TimeProvider`. Non-zero floor invariant: when `baseRpm >= 2`, `minWorkRpmFloor >= 0.5` RPM so a single 429 never zeroes `Mostaql` work.
- **Loop B — Local Host & Device Health (`IHostResourceProbePlugin`):**
  - `Normal` (`RAM < 75%`, `DiskFree > 10%`, mobile thermal `< Moderate`, non-saver): `FloatingCredits = 100%`.
  - `Soft` (`75% <= RAM < 88%` recovering `< 70%`, or mobile `PowerSaveMode`/`LowPowerMode`, thermal `Moderate`, or `IsActiveNetworkMetered` with data-saver): `FloatingCredits = 50%` (concurrency `1` on mobile), freeze `Cold` lane & DuckDB rollups, preserve `ExclusiveCredits >= 1` (`minShare`).
  - `Hard` (`RAM >= 88%` recovering `< 80%`, `DiskFree <= 10%` recovering `> 12%`, mobile `ThermalStatus >= Severe/Critical`, or `onTrimMemory(RunningCritical)`/`didReceiveMemoryWarning`): `0` new dispatches, drain in-flight tasks, flush `SqliteWriteBarrier`, schedule deterministic **5 s** recovery wake timer.
- **HTB + Flink Credits (`HtbCreditPool<TKey>`) & CoDel (`CoDelQueueGuard`):**
  - Every active tributary reserves `ExclusiveCredits` (`minShare = 1`+) and borrows from `FloatingCredits` up to its `ADR-0021` intersected ceiling. Producers cannot dispatch without holding a commit credit; credits release strictly after Stage-4 commit.
  - `CoDelQueueGuard` sheds excess `Cold` lane items only when sojourn exceeds `2 s` continuously for `10 s` (`Discovery` and `Expedited` never shed).
- **15-Second Graceful Shutdown (`ADR-0014`):** `t = 0s` stop Stage-1 admission (`503` readiness) → `t = 0..10s` cancel Stage-2 fetches (fenced leases recover cleanly) → `t = 10..15s` drain `SqliteWriteBarrier` final micro-batch.

---

## 4. Source & Surface Matrices

### 4.1 Per-Source `SourceTrafficProfile` (`ISourceDescriptor.TrafficProfile`)

| Source | `DefaultRpm` / `MaxRpm` | `DefaultConcurrency` | `MaxConcurrency` | `MinWireSpacingMs` (Admin / Client) | `BurstAllowance` | `DiscoveryReserveRpm` | `MinWorkRpmFloor` | `InitialWeight` | `RetryBudgetPercent` | `Transport` |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **Mostaql** | `2` / `60` | `2` | `4` | `1500` / `1000` | `2` | `1` | `0.5` | `3` | `10` | `Requests` |
| **Nafezly** | `6` / `6` | `1` | `2` | `2500` / `2500` | `1` | `1` | `1.0` | `2` | `10` | `Auto` (`ChromeLatest`) |
| **Upwork** | `6` / `6` | `1` | `2` | `3000` / `3000` | `1` | `1` | `1.0` | `2` | `10` | `Auto` (`ChromeLatest`, cost=3) |
| **Elharefa** | `20` / `30` | `3` | `6` | `500` / `500` | `4` | `1` | `2.0` | `5` | `15` | `Requests` (+ Admin `Custom` fallback) |
| **Default (Nth Source)** | descriptor | `1` | `2` | `2000` / `2000` | `1` | `1` | `0.5` | `1` | `10` | descriptor |

### 4.2 Per-Surface `SurfaceFlowEnvelope` (Extends `SurfaceConfigEnvelopes`, `ADR-0021`)

| Surface / Mode | `MaxGlobalInFlightIo` (Default / Range) | `ExclusiveCreditsPerSource` | `FloatingCredits` | `MaxSinkBatchSize` | `SinkFlushWindowMs` | `HangfireWorkerCount` | `AllowedTransportTiers` | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **Admin** (`AdminWeb`, 512 MB swapless) | `8` / `1..16` | `2` | `16` | `64` | `35` | `1..4` (default `2`, **decoupled** per Q2) | `All` | Recurring jobs & DuckDB on Hangfire; ingestion on `FlowExecutionKernel`. |
| **Desktop** (`MauiDesktop`) | `4` / `1..8` | `2` | `8` | `32` | `25` | N/A | `All` | Interactive UI responsive; single `FlowRequestGate`. |
| **Mobile — `LocalStandalone`** (`MauiAndroid` / `MauiIos`) | `2` / `1..4` | `1` | `4` | `16` | `25` | N/A | `Requests + Auto` (native OS handlers, zero `Loxifi`) | Direct on-device scraping within Sideload/Store OS caps; thermal/battery/metered aware. |
| **Mobile — `CloudPush`** (`MauiAndroid` / `MauiIos`) | Scraping `0..0`; Delta Sync `2` / `1..2` | `1` | `2` | `32` | `25` | N/A | `None` (Platform API HTTPS only) | 24/7 WhatsApp-style push from Admin + keyset delta sync + `mobile_offline_outbox`. |
| **Telegram** (`TelegramBot`) | Scraping `0..0`; `MaxQuerySyncConcurrency = 4` | `1` | `8` | `50` | `25` | N/A | `None` | 30 msg/s global `GcraValve` (burst `3`) + 1 msg/s/chat Min-Heap (LRU `10_000`). |

---

## 5. `SqliteWriteBarrier` & Stage-4 Commit Discipline

- `SqliteConnectionFactory` executes `PRAGMA busy_timeout = 5000;` **before** `PRAGMA journal_mode = WAL;` and runs persistent DB-level PRAGMAs (`WAL`, `synchronous = NORMAL`, `wal_autocheckpoint = 4000`) **once per canonical full DB path**.
- `SqliteWriteBarrier` enforces one `SemaphoreSlim(1,1)` + explicit `BEGIN IMMEDIATE;` per canonical DB path with an optional coalescing `Channel<WriteEnvelope>` flushing at `MaxSinkBatchSize` or `SinkFlushWindowMs` (via injected `TimeProvider`).
- **Single-Row Fault Isolation:** If a constraint violation occurs inside a coalesced micro-batch, the batch rolls back and replays each item individually in `BEGIN IMMEDIATE` so only the offending row returns `Result.Err` while valid siblings commit.
- **Kill-Switch Safety:** Disabling `ops.flow.write_coalescing.enabled` bypasses micro-batch delay while keeping `_writerGate` + `BEGIN IMMEDIATE` unconditionally active.
- **Constitutional Invariant:** Never `await` HTTP, DNS, `Task.Delay`, `ITokenMint`, or DuckDB inside `SqliteWriteBarrier`.

---

## 6. `Q4` Sealed HTTP Library Trio & Scraping Isolation

| Library & Version (`Directory.Packages.props`) | Sole `<PackageReference>` Owner | Seam File | Wall Code | Permitted Consumers | Strictly Banned From |
| --- | --- | --- | --- | --- | --- |
| `Microsoft.IO.RecyclableMemoryStream` (`4.0.1`) | `MostaqlK.Runtime.csproj` | `runtime/MostaqlK.Runtime/Infrastructure/Buffers/PooledStreamFactory.cs` | `FLW-W07` | All 8 audited HTTP/CFFI/Platform-API stream hot paths | Direct `using Microsoft.IO` outside `PooledStreamFactory.cs`; `Foundation`/`Capabilities`/`Types` |
| `Microsoft.Extensions.Http.Resilience` (`11.1.0`, Polly v8) | `MostaqlK.Runtime.csproj` | `runtime/MostaqlK.Runtime/Infrastructure/Http/InternalApiHttpClientBuilder.cs` | `FLW-W08` | Internal Platform API clients (`Telegram`, `Mobile CloudPush`) & Admin outbound Push dispatch (FCM/APNs) via `AddMostaqlKInternalApiPipeline` / `AddMostaqlKPushDispatchPipeline` | `SourceTransportPipeline`, `sources/*`, `FlowExecutionKernel`, `Foundation`, `Capabilities`; **Hedging banned globally** |
| `Meziantou.Framework.Http.Caching` (`2.0.13`) + `.InMemory` (`2.0.17`) | `MostaqlK.Runtime.csproj` | `runtime/MostaqlK.Runtime/Infrastructure/Http/InternalApiHttpClientBuilder.cs` | `FLW-W09` | Internal Platform API clients (`Telegram`, `Mobile CloudPush`) for bounded RFC 9111 `ETag`/`304 Not Modified` caching with DI `TimeProvider` | External scraping; replaces manual `_etagCache` in `PlatformApiHttpClient.cs` |

External scraping (`SourceTransportPipeline`) runs exclusively on tuned pooled
`HttpMessageInvoker` + `SocketsHttpHandler` (`EnableMultipleHttp2Connections = true`,
`PooledConnectionLifetime = 5m`, `PooledConnectionIdleTimeout = 2m`,
`MaxConnectionsPerServer = 16`, socket-level SSRF `ConnectCallback`) + pooled
`HandlerBackedCffiHttpEngine` on Mobile (`FLW-W10`) + `Loxifi.CurlImpersonate 2.0.3`
behind `ICffiHttpEngine`.

---

## 7. Operational Kill Switches & Authority Wiring

- Three `scale`-tier flags govern Flow Control and Mobile Dual-Mode (mirrored in [`../feature-flags/index.md`](../feature-flags/index.md)):
  - `ops.flow.adaptive_governor.enabled` (default `true`) — freezes Loop A to static `ADR-0021` clamped bounds when off while keeping `Retry-After`, separate Discovery/Work GCRA valves, and Lease-or-Yield active.
  - `ops.flow.write_coalescing.enabled` (default `true`) — disables micro-batch delay while keeping `SemaphoreSlim(1,1)` + `BEGIN IMMEDIATE` active.
  - `rel.mobile.cloud_push_mode.enabled` (default `false`) — gates `CloudPush` visibility/activation on Mobile; turning off degrades cleanly to `LocalStandalone` without deleting cached projects or `mobile_offline_outbox` rows.
- Live runtime mutations propagate exclusively via `IAuthorityBus` signals (`FlowPolicyChanged`, `MobileSyncModeChanged`, `SourceEnablementChanged`, `FeatureFlagOverridden`) so ViewModels never hold concrete pipeline/rate-limiter references (`FLW-W06`).
