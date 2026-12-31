---
key: ops.flow.write_coalescing.enabled
title: SQLite write-barrier micro-batch coalescing kill switch
status: on
mode: soft-gate
type: ops
scope: full
platforms: desktop,mobile,admin,telegram
owner: core-storage
created: 2026-12-30
last_state_change: 2026-12-30
review_by: 2027-06-30
base_ref: 6ee27b8
change_ref: 6ee27b8
cleanup_ticket: FLOW-102
parent: ops.sources.module.enabled
flag_source: MostaqlKFlags.OpsFlowWriteCoalescing (capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs); target ff_definitions row via admin authority
safe_default: on
---

# SQLite write-barrier micro-batch coalescing kill switch

> **Quick card.** State: `on` · Mode: `soft-gate` · Owner: core-storage · Review by: 2027-06-30
> **Close:** set the flag OFF — `SqliteWriteBarrier` bypasses the coalescing
> flush window (`25–35ms` micro-batching) and executes each write immediately
> while keeping `SemaphoreSlim(1,1)` serialization and `BEGIN IMMEDIATE`
> unconditionally active.
> **Reopen:** set the flag ON — `SqliteWriteBarrier` resumes coalescing writes
> up to `MaxSinkBatchSize` or `SinkFlushWindowMs` to amortize `fsync` cycles.
> Full steps below.

## What it is

The operational kill switch for the Stage-4 micro-batch coalescing channel
inside `SqliteWriteBarrier` across Admin, Desktop, Mobile, and Telegram.
Boundaries: turning it OFF never disables single-writer serialization
(`SemaphoreSlim(1,1)`), `BEGIN IMMEDIATE` transactions, `PRAGMA busy_timeout`
ordering, or single-row fault isolation; it only bypasses the coalescing batch
window so each write commits in its own serialized `BEGIN IMMEDIATE`
transaction.

## Why it is flagged / closed (decision record)

- **Date and decider:** 2026-12-30, `ADR-0024` v2.1 architectural approval
  ([`ADR-0024-unified-staged-flow-control.md`](../../decisions/adr/core/ADR-0024-unified-staged-flow-control.md),
  [`flow-control-architecture-plan.md`](../../../flow-control-architecture-plan.md) §3.6, §3.8).
- **Reason:** Micro-batch coalescing introduces a bounded `25–35ms` flush
  window and batch-replay rollback semantics; operators need an instant switch
  to isolate latency or constraint-replay regressions to direct single-item
  commits without re-introducing `SQLITE_BUSY` deadlocks.
- **Conditions to reopen:** n/a — permanent operational storage control
  (reviewed under `FLOW-102`).
- **Known risks or blockers:** turning OFF increases `fsync` count under heavy
  discovery bursts; safe for low-to-moderate throughput diagnostics.

## Design notes

- Canonical key `ops.flow.write_coalescing.enabled` lives in `MostaqlKFlags`
  with parent `ops.sources.module.enabled` and compiled `SafeDefault = true`
  (`on`).
- `SqliteWriteBarrier` reads `IFlowControlFeatureFacade.IsWriteCoalescingEnabled`
  — G10: no storage class reads raw flag keys directly.
- OFF path still holds the per-DB-path `SemaphoreSlim(1,1)` and opens
  `BEGIN IMMEDIATE`, preserving the `Relational Write Arbitration` contract
  unconditionally.
- Single-row fault isolation: when coalescing is ON and a constraint error
  occurs inside a batch, the barrier rolls back the batch and replays each
  operation in its own `BEGIN IMMEDIATE` transaction so valid sibling rows
  commit cleanly.

## Current state and scope

`on` (`safe_default: on` / `true`) across `desktop,mobile,admin,telegram`. OFF
commits each write directly through the serialized `BEGIN IMMEDIATE` gate.

## Platform matrix

| Platform | Shipped builds contain code? | Min version / channel | How it is closed | Propagation latency | Reopen needs a release? |
|----------|------------------------------|-----------------------|------------------|---------------------|-------------------------|
| desktop | yes — evaluates via `IFlowControlFeatureFacade` | canary channel, Phase 2+ build | `MOSTAQLK_FF_*` env / settings override / `IAuthorityBus` | next write dispatch | no — flag flip only |
| mobile | yes — evaluates via `IFlowControlFeatureFacade` | canary channel, Phase 2+ build | same override chain | next write dispatch | no — flag flip only |
| admin | yes — authority store owns overrides | canary deploy, Phase 2+ build | admin `ff_overrides` row → `IAuthorityBus` | seconds | no — flag flip only |
| telegram | yes — evaluates via `IFlowControlFeatureFacade` | canary deploy, Phase 2+ build | `MOSTAQLK_FF_*` env / `.env` bridge | next write dispatch | no — flag flip only |
| web | n/a — no SQLite write barrier | — | — | — | — |

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs` | `OpsFlowWriteCoalescing` | gated | catalog definition (Phase 2) | n/a |
| 2 | other | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/FlowControlFeatureFacade.cs` | `IsWriteCoalescingEnabled` | gated | single facade read point (Phase 2) | n/a |
| 3 | other | `runtime/MostaqlK.Runtime/Infrastructure/Database/SqliteWriteBarrier.cs` | `IsWriteCoalescingEnabled` | bypass | bypasses coalescing window, keeps `BEGIN IMMEDIATE` (Phase 3) | n/a |
| 4 | test | `apps/admin/tools/ParserTests/FeatureFlagGate.cs` | `VerifyDossierParity` | gated | enforces dossier/registry parity | n/a |

## How to close (as executed)

Not closed — flag ships `on`. Operational close: set an `ff_overrides` row to
false or set `MOSTAQLK_FF_OPS_FLOW_WRITE_COALESCING_ENABLED=false`;
`SqliteWriteBarrier` drains pending buffered items and executes subsequent
writes directly inside `SemaphoreSlim(1,1)` + `BEGIN IMMEDIATE`.

## How to reopen

1. Expire or clear the override; compiled `SafeDefault = true` (`on`) restores
   evaluation.
2. `SqliteWriteBarrier` resumes coalescing within `MaxSinkBatchSize` /
   `SinkFlushWindowMs`.
3. Run `ff_check.py --drift` and verify `DST-4` WAL torture passes.

## Data and migrations

No schema or persisted-state impact. Turning OFF never drops tables, rows, or
WAL integrity; both ON and OFF enforce `PRAGMA foreign_keys = ON` and
`BEGIN IMMEDIATE`.

## Verification

- **Prove OFF:** override false → `IsWriteCoalescingEnabled` false → writes
  commit immediately with `0` `SQLITE_BUSY` under 16 concurrent writers.
- **Prove ON:** default eval true → concurrent writes coalesce into single
  `BEGIN IMMEDIATE` micro-batches; injected constraint violation isolates the
  bad row without losing sibling rows (`DST-4`).
- **Invariant tests:** `FeatureFlagGate` (G7), `FlowControlGate` (`FLW-W01`),
  `DST-4` WAL single-writer torture suite (Phase 7).

## Drift log

- 2026-12-30 — Dossier created in Phase 0 of `ADR-0024` v2.1; code anchors
  land in Phases 2–3 (`FLOW-102`).

## References

- Base ref (state before the change): `6ee27b8`
- Change ref (commit/PR that closed or gated it): `6ee27b8`
- Tickets / PRs / dashboards: `FLOW-102`;
  [`ADR-0024-unified-staged-flow-control.md`](../../decisions/adr/core/ADR-0024-unified-staged-flow-control.md);
  [`relational_write_arbitration.md`](../../contract/relational_write_arbitration.md)
