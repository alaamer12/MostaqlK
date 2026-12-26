# Pipeline Engine, Diffing & Concurrency

> Internal mechanics of `SourcePipelineOrchestrator`, `DiffEngine`,
> `InFlightTracker`, `DiscoveryQueue`, `WorkerPool`, and
> `TokenBucketRateLimiter` in `runtime/MostaqlK.Runtime/Services/Pipeline/`.

## 1. Per-Source Pipeline Orchestration

`SourcePipelineOrchestrator` maintains an isolated `SourcePipeline` per
registered `ISourceDescriptor` (`Queue`, `Tracker`, `Limiter`, `Enrichment`,
`Poll`, `Pool`, `SourcePipelineStatus`). `ActivePipeline` resolves the
currently projected source dynamically for transient ViewModels and the Windows
tray singleton.

## 2. Three-State Diff Engine (`DiffEngine`)

Comparing scraped listing IDs solely against SQLite fails under concurrency
because items currently queued or enriching appear absent from DB.
`DiffEngine.ResolveAsync(candidates, providers)` evaluates
`IKnownStateProvider`s (`SqliteCommittedProvider` + `InFlightSetProvider`
backed by `InFlightTracker`) to yield `unseen`, `inFlight`, and `committed`.

- **`InFlightTracker`:** Lock-free `ConcurrentDictionary<long, byte>` where
  `TryMarkInFlight(id)` prevents concurrent poll cycles from double-enqueuing,
  and `finally { InFlightTracker.MarkComplete(id); }` guarantees release after
  commit or permanent failure.
- **Persistent Backlog (`discovery_backlog`):** Survives process exit/crash;
  startup re-hydrates uncommitted IDs back into `DiscoveryQueue`
  (`Channel.CreateUnbounded<EnrichmentWorkItem>`).
- **Typed Work Items (`EnrichmentWorkItem`):** Carries
  `(SourceProjectId, EnrichmentKind)` (`Detail` vs `BidderBatch` seam). Workers
  ignore unknown kinds via `KindUnrouted` rather than misprocessing.

## 3. Worker Pool & Shared Rate Budget

- **`TokenBucketRateLimiter`:** Single per-source bucket shared across **both**
  the listing poll loop and all `WorkerPool` tasks (`max_requests_per_minute`,
  refilling continuously at `rpm / 60` per second, capped at capacity). When
  `safe_requests = true` (default), enforces >= 1s inter-request spacing; when
  `false`, refills 10× faster without spacing.
- **Unified clamping (ADR-0021):** every bounded cadence — `MaxRequestsPerMinute`,
  `PollIntervalSeconds`, `MaxConcurrentDetailFetches`, and Admin `WorkerCount` —
  is resolved through `EffectiveConfigResolver` intersecting System → Source →
  Surface → Channel×Environment → Plan → User layers, on **Desktop, Mobile, and
  Admin alike** (Desktop `1..24` RPM / `1..4` fetches, Mobile `1..10` / `1..2`,
  Admin `1..120` RPM / `1..8` workers — always still capped by each
  `ISourceDescriptor` ceiling, so Nafezly/Upwork never exceed `6`). The retired
  discrepancy (Admin hardcoded `28`/`4`, Desktop/Mobile unclamped) is gone:
  `SourcePipelineFactory` resolves through the engine at startup and on live
  settings apply, and clamping provenance (`ClampedBySafety`/`ClampedBySurface`/
  `ClampedByPlan`) is surfaced to settings UI.
- **FIFO Backlog Fairness:** `DiscoveryQueue` is unbounded and FIFO; new poll
  cycles append behind older backlog items without stalling the poll timer.
- **Transaction Boundary:** Enrichment inserts `projects` (`INSERT OR IGNORE`),
  `project_skills`, `assets`, and `projects_fts` inside one atomic
  `DbWriteContext` transaction **before** releasing `InFlightTracker` and
  calling `SourceFeedStore.RefreshAsync`.
