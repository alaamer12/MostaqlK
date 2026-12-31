# ADR-0024 — Unified Staged Flow Control, Execution Kernel & Mobile Dual-Mode

| Field          | Value                                                                                                                                      |
| -------------- | ------------------------------------------------------------------------------------------------------------------------------------------ |
| Status         | Accepted                                                                                                                                   |
| Date           | 2026-12-30                                                                                                                                 |
| Deciders       | Owner (locked decisions Q1–Q4)                                                                                                             |
| Technical area | Cross-tier concurrency, rate-regulation, SQLite write serialization, HTTP transport/buffering/caching seams, Mobile Dual-Mode              |
| Supersedes     | Partially supersedes [`ADR-0005`](ADR-0005-safe-scheduler-and-rate-policy.md) (shared single-gate Admin spacing and coupled worker counts) |
| Superseded by  | —                                                                                                                                          |
| Plan           | [`flow-control-architecture-plan.md`](../../../../flow-control-architecture-plan.md) (v2.1)                                                |
| Extends        | [`ADR-0021`](ADR-0021-multi-soul-access-vessel-and-config-bounds.md), [`ADR-0023`](ADR-0023-medallion-bronze-silver-source-schemas.md), [`repository-topology.md`](../../repository-topology.md), [`desktop-mobile-host-split.md`](../../desktop-mobile-host-split.md) |

## Question the work asked

How do we eliminate cross-host concurrency drift, Admin discovery-vs-work
starvation, SQLite `DEFERRED` transaction upgrade deadlocks (`SQLITE_BUSY`),
MAUI double rate-limiting, Telegram chat head-of-line blocking, unpooled HTTP
memory fragmentation, and Mobile background-scraping limits — without inventing
a sixth root tier or duplicating scheduling engines across Admin, Desktop,
Mobile, and Telegram?

## Context

Forensic inspection of the live codebase (commit `6ee27b8`) identified twelve
systemic defects across all four `.NET 11` executable hosts:

1. **Discovery starves Work in Admin (`SourceRuntime.cs`):** A single
   `_requestGate` and `_nextRequestAtUtc` clock shared between `Discovery` (60s
   cadence floor) and `Work` freezes enrichment/lifecycle work for 60+ seconds
   after every discovery request.
2. **Worker starvation, hidden clamp & signal sleep (`AdminOptions.cs`,
   `IngestionProcessor.cs`, `SourceAccessPolicy.cs`):** `HangfireWorkerCount`
   was reused for HTTP ingestion and silently re-clamped to `1..4` in
   `AddAdminIngestion`; workers claimed SQLite leases *before* waiting on rate
   permits; and `IngestionWorkSignal.WaitAsync` slept indefinitely with no timed
   wakeup.
3. **Sequential loops, shared DWRR corruption & redundant auth writes
   (`PipelineCoordinator.cs`, `SavedQueryPoller.cs`, `DwrrScheduler.cs`):**
   Multi-source discovery and saved-query polls ran sequentially; lifecycle
   mutated the ingestion `DwrrScheduler`; `FreezeColdLane` ignored its
   `duration` parameter; `SourceAccessPolicy.PrepareAsync` wrote SQLite twice
   per work item.
4. **Repo-wide SQLite `DEFERRED` upgrade deadlocks (`SqliteConnectionFactory.cs`,
   `AdminIngestionStore.cs`, `BronzeSilverCoordinator.cs`):** Zero call sites
   used `BEGIN IMMEDIATE`; no process-wide write barrier existed; `WAL` ran
   before `busy_timeout`; and `PollService` executed two commits per discovered
   project.
5. **MAUI double rate-limiting (`SourceRequestGateBootstrap.cs`):**
   `DescriptorRequestGate` pinned Desktop and Mobile to static descriptor
   defaults, silently defeating `SettingsViewModel` and `ADR-0021` bounds.
6. **MAUI worker starvation & warm-process channel poisoning
   (`EnrichmentWorker.cs`, `WorkerPool.cs`, `BoundedBackgroundCycle.cs`):**
   Inline `Task.Delay` backoff (up to 15 min) froze worker slots; `StopAsync()`
   permanently closed `_discoveryQueue` via `.Complete()`, breaking subsequent
   warm-process Mobile background wakes.
7. **Global retry budget & multi-layer retry amplification
   (`SourceTransportPipeline.cs`, `sources/*Fetcher.cs`):** One global
   `_recentOutcomes` window let one degraded source starve healthy sources;
   fetchers ran inline `Max429Retries` loops (up to 20× amplification); and
   `RequestsTransportPlugin` omitted socket-level SSRF `ConnectCallback`.
8. **Single 429 zeroes Mostaql work budget (`SourceRuntime.cs`):** At default
   `baseRpm = 2`, one HTTP 429 computed `_currentWorkRpm = 0` for 5+ minutes.
9. **Telegram HoL chat starvation & N+1 reader-locking
   (`DeliveryWorkerService.cs`, `SqliteBotStores.cs`):** Sequential per-chat
   sleeps starved ready chats under the 30 msg/s global budget; `ClaimDueAsync`
   ran sub-queries and `UPDATE`s while holding an open `SqliteDataReader`.
10. **Envelope, memory-probe, doc & gate drift:** Mobile envelopes declared
    `RequestsOnly` while wiring `HandlerBackedCffiHttpEngine`;
    `AnalyticsResourceProbe` diverged from `GC.GetGCMemoryInfo()`;
    `DiscoveryQueue` docs claimed unbounded when code is bounded (`256`).
11. **Mobile Dual-Mode, Play `G2` manifest trap & notification defects:**
    `AndroidManifest.xml` unconditionally declared `FOREGROUND_SERVICE_SPECIAL_USE`
    and `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`; Android/iOS notification classes
    carried inline Arabic literals, volatile `_nextId = 1000`, missing group
    summaries, missing `TaskStackBuilder` back-stacks, and missing APNs
    `remote-notification` / `BGProcessingTask` declarations.
12. **Per-request Mobile `HttpClient` churn, 8 unpooled LOH `MemoryStream` hot
    paths & unbounded `_etagCache`:** `HandlerBackedCffiHttpEngine` created a
    fresh `HttpClient` per request; eight HTTP/CFFI/API hot paths allocated raw
    `MemoryStream` + large `byte[]` buffers; and Telegram's
    `PlatformApiHttpClient` held an unbounded `_etagCache` `ConcurrentDictionary`.

## Locked Owner Decisions (Q1–Q4)

| ID     | Decision                                                   | Locked Choice                                                                                     | Binding Consequence                                                                                                                                                                       |
| ------ | ---------------------------------------------------------- | ------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Q1** | Mobile Data-Delivery & Transport Architecture              | **Dual-Mode (`MobileSyncMode`) + Native OS TLS Handlers**                                         | Mobile supports two orthogonal modes: **`LocalStandalone`** (on-device scraping within `Sideload` vs. `Store` OS caps, `AllowedTransportTiers = Requests + Auto` via native OS handlers, zero `Loxifi` binary) and **`CloudPush` (24/7 WhatsApp-style)** (Admin scrapes and pushes via FCM HTTP v1 / APNs HTTP/2 + Platform API v1 keyset delta sync, **`0 RPM` local scraping**, local SQLite frame-0 read cache + `mobile_offline_outbox`). |
| **Q2** | Admin Concurrency Decoupling (512 MB Swapless Container)   | **Decoupled**                                                                                     | `HangfireWorkerCount` stays `1..4` (default `2`, `ADR-0014`) for recurring jobs/DuckDB/maintenance; `AdminIngestionIoConcurrency` is decoupled at `1..16` (default `8`), bounded by `HtbCreditPool` + Loop B `MemoryGovernor` (`75%/88%` RAM hysteresis). |
| **Q3** | Admin Live Flow Telemetry UI                               | **Ship in Phase 4**                                                                               | Admin exposes `GET /api/v1/flow/telemetry` (`ETag`, `Cache-Control: no-store`, RFC 9457 errors) and a compact tabular-nums accessible Blazor Flow Telemetry Strip.                         |
| **Q4** | Production-Ready HTTP Library Trio & Scraping Isolation    | **Adopt 3 Sealed Libraries + Tuned `HttpMessageInvoker`/`SocketsHttpHandler`; Reject `Refit`**    | Seal `Microsoft.IO.RecyclableMemoryStream` (`4.0.1`), `Microsoft.Extensions.Http.Resilience` (`11.1.0`, Polly v8), and `Meziantou.Framework.Http.Caching` (`2.0.13` + `.InMemory` `2.0.17`) exclusively inside `runtime/MostaqlK.Runtime`. Strictly ban Resilience/Caching from external scraping and ban Hedging globally. |

## Decision

### 1. Single Host-Agnostic 4-Stage SEDA Kernel (`FlowExecutionKernel`)

Eliminate cross-host scheduling duplication by introducing **one** generic,
4-stage SEDA kernel in
`runtime/MostaqlK.Runtime/Services/FlowControl/FlowExecutionKernel.cs`:

- **Stage 1 — Admission & Frontier (Sequential, `< 50µs`, zero I/O):**
  `FrontierScheduler<TKey>` (per-tributary DWRR front queues + 1 back queue per
  key + min-heap `NextReadyAtUtc`), separate `DiscoveryValve` and `WorkValve`
  `GcraValve` instances sharing only a short `MinWireSpacingMs` (`500–3000ms`),
  `HtbCreditPool<TKey>` (guaranteed `minShare` exclusive credits + shared
  floating credits), `CoDelQueueGuard` (sheds `Cold` lane only on sustained
  sojourn > 2s for 10s), and Dual-Loop stability (Loop A Gradient2/AIMD with
  `[0.85, 1.15]` deadband, 2-window hysteresis, non-zero `MinWorkRpmFloor >= 0.5`,
  hard `Retry-After` override; Loop B host/device RAM/disk/thermal/battery/metered
  probe). Enforces **Lease-or-Yield**: DB leases are claimed *only after* permit
  and Flink credit are granted.
- **Stage 2 — Fetch / Send I/O (Parallel across tributaries):** Bounded by HTB
  credits and `SurfaceFlowEnvelope`. Transient failures route to bounded
  `DelayWheel` (cap `4096`), never sleeping inside worker slots.
- **Stage 3 — Parse & Pure Projection (Parallel, CPU-only, zero DB locks):**
  HTML/JSON parse and Medallion Bronze → Silver projection.
- **Stage 4 — Durable Commit Sink (Strictly Sequential per DB file):**
  `SqliteWriteBarrier` (`SemaphoreSlim(1,1)` + `BEGIN IMMEDIATE` + optional
  coalescing channel flushing at `MaxSinkBatchSize` or `SinkFlushWindowMs`).
  `PRAGMA busy_timeout = 5000` executes *before* one-time per-path `WAL` setup.
  Single bad row triggers batch rollback + isolated single-row replay so valid
  siblings never poison. Flink credits release *strictly after* durable commit.

Admin, Desktop, Mobile (`LocalStandalone` and `CloudPush`), and Telegram plug
in **only** three thin adapters (`IWorkFrontierSource`, `IWorkStageExecutor`,
`IWorkCommitSink`) plus `IHostResourceProbePlugin`.

### 2. Five-Tier Placement Proof (Zero 6th Root Tier)

Per [`repository-topology.md`](../../repository-topology.md) and `/topology`
Minimum-Viable-Tiers (Test 10), no sixth root folder (`flow/`) is created:

- **`packages/MostaqlK.Types` (`0` ProjectRefs, `0` NuGets):** Tier-2 brands
  (`ConcurrencyPermitCount`, `FlowCreditCount`, `SpacingMilliseconds`,
  `FlowReasonCode`, `FlowStageId`, `TributaryWeight`, `PushEventId`, redacted
  `DevicePushToken`) and Tier-3 shapes (`FlowPermitLeaseId`, `PushWakeEnvelope`,
  `MobileSyncMode`, `DistributionTrack`).
- **`packages/MostaqlK.Foundation` (`Types` + `Dunet` only, zero I/O or product
  literals):** Pure generic math & ports (`GcraValve`, `DualLoopAdaptiveController`,
  `IFlowGovernorPlugin`, `HtbCreditPool<TKey>`, `FrontierScheduler<TKey>`,
  `CoDelQueueGuard`, `FlowControlErrors` `FLW-001..010`, `IHostResourceProbePlugin`,
  `IAuthorityBus` signals `FlowPolicyChanged` & `MobileSyncModeChanged`).
- **`capabilities/MostaqlK.Capabilities` (`0` NuGets, zero I/O):**
  `SourceTrafficProfile`, `SurfaceFlowEnvelope`, `FlowControlPolicyResolver`,
  `MostaqlKFlags` additions, and `IFlowControlFeatureFacade`.
- **`sources/MostaqlK.Sources.*`:** Explicit `TrafficProfile` overrides on each
  `ISourceDescriptor`; removal of inline `Max429Retries` loops and unused eager
  `_httpClient` instances.
- **`runtime/MostaqlK.Runtime`:** `FlowExecutionKernel`, `FlowCoordinator`,
  `FlowRequestGate` (replacing `DescriptorRequestGate`), `DelayWheel`,
  `SqliteWriteBarrier`, and the sealed **Q4** HTTP seams (`PooledStreamFactory`,
  `InternalApiHttpClientBuilder`).
- **`apps/{admin,desktop,mobile,telegram}`:** Thin kernel adapters, OS probes,
  push adapters, and host composition roots.

### 3. Q4 Library Trio Isolation & Why `Refit` Was Rejected

- **Adopted & Sealed in `MostaqlK.Runtime.csproj` only:**
  1. `Microsoft.IO.RecyclableMemoryStream` (`4.0.1`) behind
     `PooledStreamFactory.cs` (`FLW-W07`) replaces all 8 audited raw
     `new MemoryStream()` hot paths to stop LOH fragmentation.
  2. `Microsoft.Extensions.Http.Resilience` (`11.1.0`, Polly v8) behind
     `InternalApiHttpClientBuilder.cs` (`FLW-W08`) serves **only** internal
     Platform API (`Telegram`, `Mobile CloudPush`) and outbound Push dispatch
     (`Admin` FCM/APNs) with DI `TimeProvider`; **strictly banned** from
     external scraping and **Hedging banned globally**.
  3. `Meziantou.Framework.Http.Caching` (`2.0.13` + `.InMemory` `2.0.17`) behind
     `InternalApiHttpClientBuilder.cs` (`FLW-W09`) replaces Telegram's unbounded
     `_etagCache` and powers `Mobile CloudPush` delta sync with bounded RFC 9111
     `ETag`/`304 Not Modified`; **strictly banned** from external scraping.
  4. Core scraping stays on tuned pooled `HttpMessageInvoker` +
     `SocketsHttpHandler` (`EnableMultipleHttp2Connections = true`,
     `PooledConnectionLifetime = 5m`, `PooledConnectionIdleTimeout = 2m`,
     `MaxConnectionsPerServer = 16`, socket-level SSRF `ConnectCallback`) plus
     pooled `HandlerBackedCffiHttpEngine` on Mobile (`FLW-W10`) and existing
     `Loxifi.CurlImpersonate` behind `ICffiHttpEngine`.
- **Why `Refit` was rejected:** MostaqlK's internal Platform API has ~6
  endpoints using strict `TypingTiersGate` Tier-2/3 brands, `Result<T>` error
  mapping, and MAUI Native AOT `JsonSerializerContext`. Introducing `Refit`
  adds source-generator friction with branded types, double-wraps `Result<T>`,
  and yields no meaningful maintenance gain over typed `HttpClient` wrappers.

### 4. Graceful Shutdown Budget (15s Hard Cap, `ADR-0014`)

- `t = 0s`: Stage-1 admission closes (`IsAcceptingWork = false`); readiness
  probes return `503`.
- `t = 0..10s`: Stage-2 fetch loops cancel cleanly; unfinished leases recover
  on next boot via fencing tokens.
- `t = 10..15s`: Stage-4 `SqliteWriteBarrier` drains its bounded channel and
  commits the final `BEGIN IMMEDIATE` micro-batch before process exit.

### 5. Operational Rollback Safety (`/ff`)

Three `scale`-tier flags under [`docs/feature-flags/`](../../../feature-flags/index.md)
guarantee zero-data-loss instant rollback:

- [`ops.flow.adaptive_governor.enabled`](../../../feature-flags/ops.flow.adaptive_governor.enabled/index.md)
  (`safe_default: on`, `FLOW-101`): OFF freezes Loop A to static `ADR-0021`
  clamped bounds via `IAuthorityBus` while keeping separate Discovery/Work GCRA
  valves, `Retry-After`, and Lease-or-Yield active.
- [`ops.flow.write_coalescing.enabled`](../../../feature-flags/ops.flow.write_coalescing.enabled/index.md)
  (`safe_default: on`, `FLOW-102`): OFF bypasses the coalescing flush window
  while keeping `SemaphoreSlim(1,1)` + `BEGIN IMMEDIATE` unconditionally active.
- [`rel.mobile.cloud_push_mode.enabled`](../../../feature-flags/rel.mobile.cloud_push_mode.enabled/index.md)
  (`safe_default: off`, `FLOW-103`): OFF hides/disables `CloudPush` and degrades
  cleanly to `LocalStandalone` without dropping cached projects or
  `mobile_offline_outbox` rows.

## Consequences

- **Positive:** Eliminates all 12 verified concurrency, SQLite lock, memory
  fragmentation, and Mobile background-delivery root causes behind one reusable
  kernel; preserves 5-tier DAG purity; enables Play/App Store–compliant 24/7
  Mobile alerts (`CloudPush`) alongside zero-cloud `LocalStandalone`.
- **Costs / Trade-offs:** Adds 4 centrally pinned NuGet packages exclusively to
  `MostaqlK.Runtime.csproj`; introduces `FlowControlGate` and
  `MobileStoreComplianceGate` in `ParserTests`; requires `SettingsViewModel`
  ratchet onto `IAuthorityBus` and `-p:DistributionTrack=store` Android manifest
  transform.
- **Documentation & Enforcement:** Binding specs live in
  `docs/architecture/flow-control-architecture.md`,
  [`docs/contract/staged_flow_control.md`](../../../contract/staged_flow_control.md),
  [`docs/contract/relational_write_arbitration.md`](../../../contract/relational_write_arbitration.md),
  and the three dossiers under [`docs/feature-flags/`](../../../feature-flags/index.md).
