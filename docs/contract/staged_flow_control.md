# Staged Flow Control

- **Description:** Governs cross-tributary request admission, dual-loop
  adaptive rate/concurrency regulation, credit-based backpressure, non-blocking
  retry deferral, and the 4-stage SEDA execution kernel (`Admission → Fetch I/O
  → Parse/Transform → Commit Sink`) across Admin, Desktop, Mobile, and
  Telegram. Excludes SQLite transaction serialization mechanics (owned by
  Relational Write Arbitration), raw HTTP error classification (owned by HTTP
  Failure Classification), and static six-layer bound intersection (owned by
  Scoped Configuration Bounds).
- **Ownership:** AoU — Layer 1 (Pure Domain & Capabilities) owns pure
  flow-control brands/shapes (`MostaqlK.Types`), generic pacing/fairness/credit/
  governor algorithms and `FLW-001..010` error definitions (`MostaqlK.Foundation`),
  plus per-source `SourceTrafficProfile` and per-surface `SurfaceFlowEnvelope`
  policies (`MostaqlK.Capabilities`); Layer 2 (Runtime & Site Sources) owns the
  single stateful `FlowExecutionKernel<TKey, TWork, TFetchResult, TCommitResult>`,
  `FlowCoordinator`, `FlowRequestGate`, `DelayWheel`, sealed HTTP buffer/resilience/
  caching seams, and per-source profile declarations; Layer 3 (App Hosts) owns
  only thin frontier/executor/commit adapters, OS resource probes, `IAuthorityBus`
  mutation publishing, and telemetry/status presentation over Layer 0 storage.
- **Reason:** Separate ad-hoc worker loops and rate limiters across Admin,
  MAUI, and Telegram caused Discovery-vs-Work starvation, double rate-limiting,
  inline backoff slot freezes, and chat head-of-line blocking. Concentrating
  scheduling math in Layer 1 and execution orchestration in one Layer 2 kernel
  eliminates cross-host duplication and enforces Lease-or-Yield and credit
  backpressure everywhere. Price paid: every host must express its workload
  through the three narrow kernel ports (`IWorkFrontierSource`,
  `IWorkStageExecutor`, `IWorkCommitSink`) and mutate policy exclusively via
  `IAuthorityBus`, enforced by `FlowControlGate`.

## References

- [Relational Write Arbitration](relational_write_arbitration.md) — owns the
  Stage-4 `SqliteWriteBarrier` (`BEGIN IMMEDIATE` single-writer serialization)
  that releases Flink credits only after durable commit.
- [Scoped Configuration Bounds](scoped_configuration_bounds.md) — supplies the
  clamped `ADR-0021` ceilings that Dual-Loop governors and `HtbCreditPool`
  never exceed.
- [HTTP Failure Classification](http_failure_classification.md) — classifies
  transport outcomes (`RateLimited429`, `TlsOrWafBlocked`, `Retry-After`) fed
  back into Loop A rate regulation.
- [Authority Bus Mutations](authority_bus_mutations.md) — carries live
  `FlowPolicyChanged` and `MobileSyncModeChanged` signals without coupling UI
  ViewModels to runtime pipelines.
- [Feature Flag Gating](feature_flag_gating.md) — governs runtime rollback via
  `ops.flow.adaptive_governor.enabled`, `ops.flow.write_coalescing.enabled`,
  and `rel.mobile.cloud_push_mode.enabled`.
- [`ADR-0024-unified-staged-flow-control.md`](../decisions/adr/core/ADR-0024-unified-staged-flow-control.md)
  — full architectural decision record locking Q1–Q4 and the 4-stage SEDA
  kernel.
