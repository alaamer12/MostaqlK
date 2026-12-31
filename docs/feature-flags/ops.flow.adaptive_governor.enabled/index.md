---
key: ops.flow.adaptive_governor.enabled
title: Adaptive dual-loop flow governor kill switch
status: on
mode: soft-gate
type: ops
scope: full
platforms: desktop,mobile,admin,telegram
owner: core-pipeline
created: 2026-12-30
last_state_change: 2026-12-30
review_by: 2027-06-30
base_ref: 6ee27b8
change_ref: 6ee27b8
cleanup_ticket: FLOW-101
parent: ops.sources.module.enabled
flag_source: MostaqlKFlags.OpsFlowAdaptiveGovernor (capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs); target ff_definitions row via admin authority
safe_default: on
---

# Adaptive dual-loop flow governor kill switch

> **Quick card.** State: `on` · Mode: `soft-gate` · Owner: core-pipeline · Review by: 2027-06-30
> **Close:** set the flag OFF — `FlowCoordinator` swaps
> `DualLoopGradient2AimdGovernor` to `StaticClampedGovernor` via
> `IAuthorityBus`, freezing Loop A at static `ADR-0021` clamped bounds while
> keeping separate Discovery/Work GCRA valves, `Retry-After` floors, and
> Lease-or-Yield active.
> **Reopen:** set the flag ON — `DualLoopGradient2AimdGovernor` resumes EWMA
> latency gradient and AIMD headroom recovery on the next evaluation window.
> Full steps below.

## What it is

The operational kill switch for Loop A adaptive rate/concurrency scaling
(`DualLoopGradient2AimdGovernor`) inside the unified `FlowExecutionKernel`
across Admin, Desktop, Mobile, and Telegram. Boundaries: turning it OFF does
**not** disable scraping, `Retry-After` compliance, separate Discovery/Work
`GcraValve` spacing, Loop B local resource protection, or SQLite write
serialization; it only freezes dynamic Loop A rate adjustments to static
`EffectiveConfigResolver` clamped bounds (`StaticClampedGovernor`).

## Why it is flagged / closed (decision record)

- **Date and decider:** 2026-12-30, `ADR-0024` v2.1 architectural approval
  ([`ADR-0024-unified-staged-flow-control.md`](../../decisions/adr/core/ADR-0024-unified-staged-flow-control.md),
  [`flow-control-architecture-plan.md`](../../../flow-control-architecture-plan.md) §3.8).
- **Reason:** Adaptive EWMA/AIMD feedback loops can exhibit unexpected
  interaction with unusual upstream CDN/WAF latency patterns in production;
  operators need an instant, zero-deploy switch to fall back to static clamped
  pacing without restarting hosts or losing leases.
- **Conditions to reopen:** n/a — permanent operational safety control (reviewed
  under `FLOW-101`).
- **Known risks or blockers:** none — `StaticClampedGovernor` preserves all
  safety ceilings (`ADR-0021`) and `Retry-After` floors.

## Design notes

- Canonical key `ops.flow.adaptive_governor.enabled` lives in `MostaqlKFlags`
  with parent `ops.sources.module.enabled` and compiled `SafeDefault = true`
  (`on`).
- All runtime consumers read `IFlowControlFeatureFacade.IsAdaptiveGovernorEnabled`
  — G10: neither `FlowCoordinator` nor `FlowExecutionKernel` reads raw flag
  keys directly.
- When `ops.sources.module.enabled` is OFF, the ancestor ceiling forces this
  flag OFF automatically.
- Live overrides propagate via `IAuthorityBus` (`FeatureFlagOverridden` /
  `FeatureFlagOverrideCleared`), triggering `FlowCoordinator` to switch the
  active `IFlowGovernorPlugin` atomically without dropping in-flight permits.

## Current state and scope

`on` (`safe_default: on` / `true`) across `desktop,mobile,admin,telegram`. OFF
selects `StaticClampedGovernor` while preserving all safety bounds.

## Platform matrix

| Platform | Shipped builds contain code? | Min version / channel | How it is closed | Propagation latency | Reopen needs a release? |
|----------|------------------------------|-----------------------|------------------|---------------------|-------------------------|
| desktop | yes — evaluates via `IFlowControlFeatureFacade` | canary channel, Phase 2+ build | `MOSTAQLK_FF_*` env / settings override / `IAuthorityBus` | next governor evaluation tick | no — flag flip only |
| mobile | yes — evaluates via `IFlowControlFeatureFacade` | canary channel, Phase 2+ build | same override chain | next governor evaluation tick | no — flag flip only |
| admin | yes — authority store owns overrides | canary deploy, Phase 2+ build | admin `ff_overrides` row → `IAuthorityBus` | seconds | no — flag flip only |
| telegram | yes — evaluates via `IFlowControlFeatureFacade` | canary deploy, Phase 2+ build | `MOSTAQLK_FF_*` env / `.env` bridge | next evaluation tick | no — flag flip only |
| web | n/a — no `.NET` flow-control runtime | — | — | — | — |

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs` | `OpsFlowAdaptiveGovernor` | gated | catalog definition (Phase 2) | n/a |
| 2 | other | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/FlowControlFeatureFacade.cs` | `IsAdaptiveGovernorEnabled` | gated | single facade read point (Phase 2) | n/a |
| 3 | other | `packages/MostaqlK.Foundation/Core/FlowControl/IFlowGovernorPlugin.cs` | `StaticClampedGovernor` | fallback | static fallback governor (Phase 1) | n/a |
| 4 | job | `runtime/MostaqlK.Runtime/Services/FlowControl/FlowCoordinator.cs` | `IFlowControlFeatureFacade` | gated | selects `StaticClampedGovernor` (Phase 3) | n/a |
| 5 | test | `apps/admin/tools/ParserTests/FeatureFlagGate.cs` | `VerifyDossierParity` | gated | enforces dossier/registry parity | n/a |

## How to close (as executed)

Not closed — flag ships `on`. Operational close: set an `ff_overrides` row to
false or set `MOSTAQLK_FF_OPS_FLOW_ADAPTIVE_GOVERNOR_ENABLED=false`;
`FlowCoordinator` switches to `StaticClampedGovernor` on the next bus signal or
evaluation window.

## How to reopen

1. Expire or clear the override; compiled `SafeDefault = true` (`on`) restores
   evaluation.
2. `FlowCoordinator` reactivates `DualLoopGradient2AimdGovernor` with clean
   EWMA state on the next window.
3. Run `ff_check.py --drift` and verify telemetry shows adaptive Loop A active.

## Data and migrations

No schema or persisted-state impact. Turning the flag OFF drops zero rows,
leases, or settings; the data-safety rule applies unconditionally.

## Verification

- **Prove OFF:** override false → `IsAdaptiveGovernorEnabled` false →
  `FlowCoordinator` uses `StaticClampedGovernor`, RTT changes do not alter RPM
  or concurrency, `Retry-After` and `ADR-0021` ceilings still hold.
- **Prove ON:** default eval true → `DualLoopGradient2AimdGovernor` adjusts
  within `[0.85, 1.15]` deadband and AIMD rules (`DST-2`).
- **Invariant tests:** `FeatureFlagGate` (G7), `FacadeBoundaryGate` (G10),
  `DST-2` dual-loop anti-oscillation suite (Phase 7).

## Drift log

- 2026-12-30 — Dossier created in Phase 0 of `ADR-0024` v2.1; code anchors
  land in Phases 1–3 (`FLOW-101`).

## References

- Base ref (state before the change): `6ee27b8`
- Change ref (commit/PR that closed or gated it): `6ee27b8`
- Tickets / PRs / dashboards: `FLOW-101`;
  [`ADR-0024-unified-staged-flow-control.md`](../../decisions/adr/core/ADR-0024-unified-staged-flow-control.md);
  [`flow-control-architecture-plan.md`](../../../flow-control-architecture-plan.md) §3.8, §6
