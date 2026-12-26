---
key: ops.analytics.bid_history.enabled
title: Bid history & competitor analysis kill switch
status: on
mode: soft-gate
type: ops
scope: full
platforms: desktop,mobile,admin
owner: platform
created: 2026-12-26
last_state_change: 2026-12-26
review_by: 2027-06-24
base_ref: d7753b8
change_ref: ba6f65f
cleanup_ticket:
parent:
flag_source: MostaqlKFlags.OpsAnalyticsBidHistory (capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs) + admin ff_definitions row
safe_default: on
---

# Bid history & competitor analysis kill switch

> **Quick card.** State: `on` · Mode: `soft-gate` · Owner: platform · Review by: 2027-06-24
> **Close:** set the flag OFF — bid-history surfaces, enrichment of bidder
> rows, and competitor-analysis capabilities degrade to `DisabledByFlag`.
> **Reopen:** set the flag ON — no data was dropped; surfaces re-evaluate on
> next tick/request. Full steps below.

## What it is

The ops kill switch for the v4 bid-history / competitor-analysis surface:
`user_bids`, `project_bidders`, `performers`, bid-related project fields, and
the competitor/winnability analytics shown on Desktop, Mobile, and Admin.
It does NOT own the monitored-projects feed itself — that is
`ops.sources.module.enabled`. Boundaries: profile scraping
(`ops.personalization.module.enabled`) and parity metrics
(`ops.diagnostics.parity_metrics.enabled`) are separate flags.

## Why it is flagged / closed (decision record)

- **Date and decider:** 2026-12-26, platform architecture review
  ([`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md), ADR
  `ff-scale-and-fc-matrix-architecture.md`).
- **Reason:** v4 feature behind an ops kill switch so a bad enrichment wave or
  a competitor-data incident can be stopped without a deploy; also the
  `/fc × /ff` reference composition (`CapabilityEvaluator.EvaluateEffective`).
- **Conditions to reopen:** none — this flag is a permanent ops control, not a
  rollout gate. Retire only if the feature is removed entirely.
- **Known risks or blockers:** legacy key `core.bid_history` must keep
  dual-reading until all hosts ship canonical-key builds (LegacyAliases
  window, one release cycle).

## Design notes

- Legacy key `core.bid_history` (`FeatureFlags.CoreBidHistory`) is a flat
  `lite` constant defaulting `true`; the `scale` migration renames it to
  `ops.analytics.bid_history.enabled` and moves evaluation into
  `CapabilityEvaluator.EvaluateEffective` so `/fc` capabilities
  (`analytics.bid_history`, competitor baselines) collapse to
  `DisabledByFlag` uniformly.
- Consumers today: `FeatureGates.CanUseBidHistory`,
  `runtime/.../Pipeline/ProfileCrawlRunner.cs`,
  `runtime/.../WorkerPool/EnrichmentWorker.cs`,
  `apps/admin/.../Ingestion/AdminIngestionStore.cs`,
  `packages/MostaqlK.Maui.Shared/.../SettingsViewModel.cs`.
- Data safety: `user_bids` / `project_bidders` / `performers` rows persist
  when OFF — the flag removes behavior, never schema (expand/contract only).

## Current state and scope

full. All three client/admin surfaces evaluate the flag; OFF hides bid-history
UI, skips bidder enrichment, and marks dependent `/fc` capabilities
`DisabledByFlag`.

## Platform matrix

| Platform | Shipped builds contain code? | Min version / channel | How it is closed | Propagation latency | Reopen needs a release? |
|----------|------------------------------|-----------------------|------------------|---------------------|-------------------------|
| desktop | yes — canary MAUI builds evaluate `core.bid_history` | canary channel, current build | `MOSTAQLK_FF_*` env / `ff_*` settings override / authority-bus signal | next evaluation tick (seconds) | no — flag flip only |
| mobile | yes — canary MAUI builds; Android `PollJobService` path | canary channel, current build | same override chain; background poll re-reads per cycle | next poll cycle | no — flag flip only |
| admin | yes — deployed Blazor host | current deploy | admin `ff_overrides` row → `FlagsApiModule` snapshot / env on host | seconds (per request/tick re-eval) | no — flag flip only |

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs` | `OpsAnalyticsBidHistory` | gated | catalog definition | n/a |
| 2 | config | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/FeatureGates.cs` | `CanUseBidHistory` | gated | facade reads `OpsAnalyticsBidHistory` | n/a |
| 3 | job | `runtime/MostaqlK.Runtime/Services/Pipeline/WorkerPool/EnrichmentWorker.cs` | `OpsAnalyticsBidHistory` | gated | worker skips bidder enrichment | n/a |
| 4 | api | `apps/admin/src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs` | `CanUseBidHistory` | gated | admin ingestion skips bid payloads (`recordBidHistory`) | n/a |
| 5 | ui | `packages/MostaqlK.Maui.Shared/Features/Settings/ViewModels/SettingsViewModel.cs` | `BidderProfilesCapability` | gated | `/fc` gate via `CapabilityFlagBindings` | n/a |
| 6 | db | `runtime/MostaqlK.Runtime/Infrastructure/Database/Migrations/` | `user_bids` | unchanged | data retained | n/a |
| 7 | test | `apps/admin/tests/MostaqlK.Engine.Tests/FeatureFlagsTests.cs` | `CoreBidHistory` | gated | tests pin OFF/ON behavior | n/a |

## How to close (as executed)

Not closed — flag ships `on`. To close operationally: publish an
`ff_overrides` row (or `MOSTAQLK_FF_OPS_ANALYTICS_BID_HISTORY_ENABLED=false`)
per surface; enforcers re-read at cycle boundaries.

## How to reopen

Preconditions: flag source reachable (local snapshot fallback for `ops`).

1. Remove/expire the override; `FlagRuleEngine` re-evaluates to `SafeDefault on`.
2. Enrichment workers resume bidder passes on next cycle; UI re-renders on
   next authority-bus signal.
3. Run `ff_check.py --drift`; reconcile moved anchors.
4. Verify ON (below); no ramp needed for an ops kill switch.

## Data and migrations

`user_bids`, `project_bidders`, `performers` (core v14 3NF) are untouched by
the flag. No migration is reversible-dependent on this flag.

## Verification

- **Prove OFF:** `MOSTAQLK_FF_OPS_ANALYTICS_BID_HISTORY_ENABLED=false` →
  `FeatureGates.CanUseBidHistory` false; enrichment workers skip bidder pass;
  `/fc` capabilities report `DisabledByFlag`.
- **Prove ON:** default eval true; bid surfaces render; `ff_check.py --only
  ops.analytics.bid_history.enabled`.
- **Invariant tests:** `FeatureFlagsTests`, `FeatureAndCapabilityShorthandsTests`,
  `CapabilityOrchestratorTests` (Ring coverage added in Phase 7).

## Drift log

- 2026-12-26 — Dossier created during `/ff` lite→scale migration
  (`feat/ff-scale-fc-matrix`).

## References

- Base ref (state before the change): `d7753b8`
- Change ref (commit/PR that closed or gated it): TBD
- Tickets / PRs / dashboards: [`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md) §5;
  `docs/decisions/ff-scale-and-fc-matrix-architecture.md`
