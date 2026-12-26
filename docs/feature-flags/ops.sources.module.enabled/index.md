---
key: ops.sources.module.enabled
title: Monitored-sources module master kill switch
status: on
mode: soft-gate
type: ops
scope: full
platforms: desktop,mobile,admin,telegram,web
owner: platform
created: 2026-12-26
last_state_change: 2026-12-26
review_by: 2027-06-24
base_ref: 44d7cc4
change_ref: 06c6e4e
cleanup_ticket:
parent:
flag_source: MostaqlKFlags.OpsSourcesModule (capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs); target ff_definitions row via admin authority
safe_default: on
---

# Monitored-sources module master kill switch

> **Quick card.** State: `on` · Mode: `soft-gate` · Owner: platform · Review by: 2027-06-24
> **Close:** set the flag OFF — every source rollout flag
> (`rel.sources.*`) hits its ancestor ceiling, pipelines go platform-disabled,
> source catalog surfaces report `DisabledByFlag`, and the sources module
> renders nothing.
> **Reopen:** set the flag ON — per-source `rel.sources.*` flags and user
> enablement decide again; no data is touched. Full steps below.

## What it is

The ops master kill switch for the entire monitored-sources surface: source
discovery, enrichment, feeds, filters, saved queries, and every
source-scoped capability across all hosts. It is the parent of every
`rel.sources.*` release flag — a disabled ancestor is a ceiling no child can
override (evaluator step 1). Boundaries: it does not gate non-source product
surfaces (settings chrome, notifications plumbing, admin dashboard pages
that are not source-scoped).

## Why it is flagged / closed (decision record)

- **Date and decider:** 2026-12-26, platform architecture review
  ([`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md), ADR
  `ff-scale-and-fc-matrix-architecture.md`).
- **Reason:** a single switch that silences all marketplace scraping is the
  first lever during a source-side incident (WAF escalation, IP block,
  legal request); per-source flags alone cannot express "stop everything".
- **Conditions to reopen:** n/a — permanent ops control.
- **Known risks or blockers:** none beyond the standard kill-switch drill;
  child cascade is enforced by `HasDisabledAncestor` in
  `RuntimeFeatureFlagEvaluator`.

## Design notes

- Canonical key `ops.sources.module.enabled` lives in `MostaqlKFlags`
  (cross-surface catalog merged into every host's `FlagCatalog`); parent of
  `rel.sources.mostaql.enabled`, `rel.sources.nafezly.enabled`, and
  `rel.sources.upwork.enabled`.
- Two enforcement layers compose:
  - `/ff`: `SourcesFeatureFacade.IsSourcesModuleEnabled` gates
    `IsSourceEnabled(source)`; `CapabilityFlagBindings` maps
    `CatalogProjects`/`CatalogServices` to this flag so `/fc` surfaces report
    `DisabledByFlag`.
  - `/fc` + enablement: `PlatformEnablement.IsEnabled` ANDs the user switch
    with `ISourcesFeatureFacade.IsSourceEnabled`, so pipelines
    (`SourcePipelineOrchestrator`, admin `PipelineCoordinator`,
    `IngestionProcessor`, `SavedQueryPoller`) and API modules
    (`SourcesApiModule`, `SavedQueriesApiModule`) all observe the same
    effective state.
- OFF is network silence: stored projects, routes, badges, and history are
  retained; re-enabling resumes polling on the next cycle.

## Current state and scope

full. OFF disables the whole sources module on every host.

## Platform matrix

| Platform | Shipped builds contain code? | Min version / channel | How it is closed | Propagation latency | Reopen needs a release? |
|----------|------------------------------|-----------------------|------------------|---------------------|-------------------------|
| desktop | yes — canary MAUI build evaluates via `RuntimeFeatureFlagEvaluator` | canary channel, current build | `MOSTAQLK_FF_*` env / settings override / authority-bus signal | next pipeline seed / evaluation tick | no — flag flip only |
| mobile | yes — canary MAUI build, same evaluator + `PlatformEnablement` | canary channel, current build | same override chain | next `StartAll` seed / poll cycle | no — flag flip only |
| admin | yes — deployed Blazor host; authority store owns overrides | current deploy | admin `ff_overrides` row → flags snapshot | seconds | no — flag flip only |
| telegram | yes — headless bot; `ISourcesFeatureFacade` not consumed, module flags govern bot surfaces | current deploy | `MOSTAQLK_FF_*` env / `.env` bridge | next bot cycle | no — flag flip only |
| web | n/a — static marketing surface consumes no source feeds | — | — | — | — |

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs` | `OpsSourcesModule` | gated | catalog definition + parent of `rel.sources.*` | n/a |
| 2 | other | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/FeatureFacades.cs` | `ISourcesFeatureFacade` | gated | module + per-source reads | n/a |
| 3 | config | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/CapabilityFlagBindings.cs` | `CatalogProjects` | gated | `/fc` reports `DisabledByFlag` | n/a |
| 4 | other | `capabilities/MostaqlK.Capabilities/Core/Sources/PlatformEnablement.cs` | `IsRolloutEnabled` | gated | effective enablement = user ∧ rollout | n/a |
| 5 | job | `packages/MostaqlK.Maui.Shared/Services/Pipeline/SourcePipelineOrchestrator.cs` | `_enablement.IsEnabled` | gated | `PlatformEnabled=false` → network silence | n/a |
| 6 | api | `apps/admin/src/MostaqlK.Admin/Api/Platform/SourcesApiModule.cs` | `enablement.IsEnabled(descriptor.Id)` | gated | sources omitted from `/api/v1/sources` | n/a |
| 7 | job | `apps/admin/src/MostaqlK.Admin/Ingestion/IngestionProcessor.cs` | `enablement.IsEnabled` | gated | ingestion skips source | n/a |
| 8 | job | `apps/admin/src/MostaqlK.Admin/Services/SavedQueryPoller.cs` | `enablement.IsEnabled` | gated | saved-query feeds pause | n/a |
| 9 | test | `apps/admin/tests/MostaqlK.Engine.Tests/PlatformEnablementConcurrencyTests.cs` | `PlatformEnablement` | gated | pins OFF/ON + ancestor ceiling | n/a |

## How to close (as executed)

Not closed — flag ships `on`. Operational close: `ff_overrides` row or
`MOSTAQLK_FF_OPS_SOURCES_MODULE_ENABLED=false`; every consumer re-reads at
its next cycle boundary.

## How to reopen

1. Expire/remove the override; `SafeDefault on` restores evaluation.
2. `PlatformEnablement.IsEnabled` returns true again per user switch;
   pipelines resume on next `StartAll`/coordinator tick; API surfaces list
   sources again.
3. `ff_check.py --drift` to reconcile anchors; verify ON below.

## Data and migrations

No schema impact. All source-scoped tables (`projects`, `owners`,
`performers`, feed caches) persist untouched; the data-safety rule applies —
OFF never drops rows.

## Verification

- **Prove OFF:** env override false → `IsSourcesModuleEnabled` false →
  `IsSourceEnabled(any)` false → `PlatformEnablement.IsEnabled` false →
  pipelines platform-disabled; `CatalogProjects` reports `DisabledByFlag`.
- **Prove ON:** default eval true; `ff_check.py --only
  ops.sources.module.enabled`.
- **Invariant tests:** ancestor-ceiling tests in Engine.Tests,
  `PlatformEnablementConcurrencyTests` (Ring coverage in Phase 7).

## Drift log

- 2026-12-26 — Dossier created during `/ff` lite→scale migration;
  `PlatformEnablement` gained the rollout-flag AND in the same change.

## References

- Base ref (state before the change): `44d7cc4`
- Change ref (commit/PR that closed or gated it): `06c6e4e`
- Tickets / PRs / dashboards: [`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md) §5–§6;
  `docs/decisions/ff-scale-and-fc-matrix-architecture.md`;
  `docs/feature-flags/rel.sources.upwork.enabled/index.md` (OCP walkthrough)
