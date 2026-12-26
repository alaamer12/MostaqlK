---
key: ops.personalization.module.enabled
title: Profile & personalization module kill switch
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
flag_source: MostaqlKFlags.OpsPersonalizationModule (capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs) + admin ff_definitions row
safe_default: on
---

# Profile & personalization module kill switch

> **Quick card.** State: `on` · Mode: `soft-gate` · Owner: platform · Review by: 2027-06-24
> **Close:** set the flag OFF — profile crawl, completeness scoring, and
> personalization-driven ranking/UX degrade to `DisabledByFlag`.
> **Reopen:** set the flag ON — persisted profile data is retained; workers
> resume on next cycle. Full steps below.

## What it is

The ops kill switch for the user-profile / personalization module: profile
crawling (`ProfileCrawlRunner`), profile completeness tracking
(`user_profile`, `user_profile_missing_fields`), and any ranking or UX
personalization derived from profile state across Desktop, Mobile, and Admin.
Boundaries: it does not gate the sources feed (`ops.sources.module.enabled`)
or bid-history analytics (`ops.analytics.bid_history.enabled`).

## Why it is flagged / closed (decision record)

- **Date and decider:** 2026-12-26, platform architecture review
  ([`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md), ADR
  `ff-scale-and-fc-matrix-architecture.md`).
- **Reason:** profile scraping touches per-user marketplace state; the kill
  switch lets ops halt crawl/enrichment during source-side incidents without
  a deploy, and demonstrates `/fc` partial degradation for profile-derived
  capabilities.
- **Conditions to reopen:** n/a — permanent ops control.
- **Known risks or blockers:** legacy key `core.personalization` dual-reads
  during the LegacyAliases window.

## Design notes

- Canonical key `ops.personalization.module.enabled` lives in `MostaqlKFlags`;
  the legacy `core.personalization` alias dual-reads via `LegacyAliases`
  during the migration window, then is removed one release later.
- Consumers today: `FeatureGates.CanUsePersonalization`,
  `runtime/.../Pipeline/ProfileCrawlRunner.cs`,
  `packages/MostaqlK.Maui.Shared/.../SettingsViewModel.cs` (settings rows for
  profile features).
- Profile state persists in `user_profile` + `user_profile_missing_fields`
  (core v14 3NF); OFF never deletes rows.

## Current state and scope

full. OFF disables profile crawl scheduling, hides personalization settings
rows, and marks profile-derived `/fc` capabilities `DisabledByFlag` or
`Partial` per `CapabilityDegradationProfile`.

## Platform matrix

| Platform | Shipped builds contain code? | Min version / channel | How it is closed | Propagation latency | Reopen needs a release? |
|----------|------------------------------|-----------------------|------------------|---------------------|-------------------------|
| desktop | yes — canary MAUI builds evaluate `core.personalization` | canary channel, current build | `MOSTAQLK_FF_*` env / `ff_*` settings override / authority-bus signal | next evaluation tick | no — flag flip only |
| mobile | yes — canary MAUI builds; profile UI in shared MAUI | canary channel, current build | same override chain | next evaluation tick / poll cycle | no — flag flip only |
| admin | yes — deployed Blazor host | current deploy | admin `ff_overrides` row → flags snapshot / env on host | seconds | no — flag flip only |

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs` | `OpsPersonalizationModule` | gated | catalog definition | n/a |
| 2 | config | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/FeatureGates.cs` | `CanUsePersonalization` | gated | facade reads `OpsPersonalizationModule` | n/a |
| 3 | job | `runtime/MostaqlK.Runtime/Services/Pipeline/ProfileCrawlRunner.cs` | `OpsPersonalizationModule` | gated | skip profile crawl pass | n/a |
| 4 | ui | `packages/MostaqlK.Maui.Shared/Features/Settings/ViewModels/SettingsViewModel.cs` | `SniperScoringCapability` | gated | `/fc` gate via `CapabilityFlagBindings` | n/a |
| 5 | db | `runtime/MostaqlK.Runtime/Infrastructure/Database/Migrations/` | `user_profile` | unchanged | data retained | n/a |
| 6 | test | `apps/admin/tests/MostaqlK.Engine.Tests/FeatureFlagsTests.cs` | `CorePersonalization` | gated | tests pin OFF/ON | n/a |

## How to close (as executed)

Not closed — flag ships `on`. Operational close: `ff_overrides` row or
`MOSTAQLK_FF_OPS_PERSONALIZATION_MODULE_ENABLED=false`; enforcers re-read at
cycle boundaries.

## How to reopen

1. Expire/remove the override; `SafeDefault on` restores evaluation.
2. `ProfileCrawlRunner` resumes on next scheduled cycle; settings rows return.
3. `ff_check.py --drift` to reconcile anchors; verify ON below.

## Data and migrations

`user_profile` and `user_profile_missing_fields` persist regardless of flag
state. Completeness fields may go stale while OFF — acceptable; next crawl
refreshes them.

## Verification

- **Prove OFF:** env override false → `CanUsePersonalization` false;
  `ProfileCrawlRunner` no-ops; personalization settings hidden.
- **Prove ON:** default eval true; `ff_check.py --only
  ops.personalization.module.enabled`.
- **Invariant tests:** `FeatureFlagsTests`,
  `FeatureAndCapabilityShorthandsTests` (Ring coverage in Phase 7).

## Drift log

- 2026-12-26 — Dossier created during `/ff` lite→scale migration.

## References

- Base ref (state before the change): `d7753b8`
- Change ref (commit/PR that closed or gated it): TBD
- Tickets / PRs / dashboards: [`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md) §5;
  `docs/decisions/ff-scale-and-fc-matrix-architecture.md`
