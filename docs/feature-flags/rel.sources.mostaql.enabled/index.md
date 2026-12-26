---
key: rel.sources.mostaql.enabled
title: Mostaql source rollout (fully shipped)
status: on
mode: soft-gate
scope: full
platforms: desktop,mobile,admin
type: release
owner: platform
created: 2026-12-26
last_state_change: 2026-12-26
review_by: 2027-02-24
base_ref: 06c6e4e
change_ref: b62b426
cleanup_ticket: SRC-102
parent: ops.sources.module.enabled
flag_source: MostaqlKFlags.RelSourcesMostaql (capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs)
safe_default: on
---

# Mostaql source rollout (fully shipped)

> **Quick card.** State: `on` · Mode: `soft-gate` · Owner: platform · Review by: 2027-02-24
> **Close:** flag OFF — the Mostaql source is invisible: no pipeline, no feed
> rows, no API listing, `/fc` surfaces report it gated.
> **Reopen:** set an override or targeting rule enabling the flag; the source
> reappears on next evaluation. No code change needed.

## What it is

The release/rollout flag for the original monitored source, Mostaql
(`SourceId` `mostaql`). It exists so `PlatformEnablement.IsEnabled` can AND
the per-source user switch with a rollout decision — the same seam the
Upwork canary proves — rather than treating "shipped" as an untracked
implicit. Boundaries: it does not gate the sources module itself
(`ops.sources.module.enabled` is its parent ceiling).

## Why it is flagged / closed (decision record)

- **Date and decider:** 2026-12-26, platform architecture review
  ([`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md), ADR
  `ff-scale-and-fc-matrix-architecture.md`).
- **Reason:** the `/ff` scale tier requires every shipped capability to have
  an owner, a review date, and a kill path; a permanently-on flag with a
  cleanup ticket is the honest record for a source that is live everywhere.
- **Conditions to reopen:** n/a — shipped `on` with `safe_default: on`.
- **Known risks or blockers:** none; OFF is still reachable via override for
  incident response.

## Platform matrix

| Platform | Shipped builds contain code? | Min version / channel | How it is closed | Propagation latency | Reopen needs a release? |
|----------|------------------------------|-----------------------|------------------|---------------------|-------------------------|
| desktop | yes — module mounted | all channels | flag override / targeting rule | next evaluation tick | no |
| mobile | yes — module mounted | all channels | flag override / targeting rule | next evaluation tick | no |
| admin | n/a — derives descriptors from mounted hosts | — | n/a | — | — |
| telegram | n/a — module not mounted | — | — | — | — |
| web | n/a — no source runtime | — | — | — | — |

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs` | `RelSourcesMostaql` | gated | catalog definition (done) | n/a |
| 2 | config | `capabilities/MostaqlK.Capabilities/Core/Sources/PlatformEnablement.cs` | `IsRolloutEnabled` | gated | rollout AND (done, generic) | n/a |
| 3 | api | `apps/admin/src/MostaqlK.Admin/Api/Platform/SourcesApiModule.cs` | `enablement.IsEnabled(descriptor.Id)` | gated | generic | flag override on |
| 4 | ui | `capabilities/MostaqlK.Capabilities/Core/Capabilities/CapabilityEvaluator.cs` | `BuildParityReport` | gated | generic | flag override on |
| 5 | test | `docs/feature-flags/README.md` | `rel.sources.mostaql.enabled` | gated | Phase 7 matrix | n/a |

## How to close (as executed)

Ships `on` — the source is live on every host that mounts it
(desktop, mobile, admin). Operational close at any time: set an
`ff_overrides` row false or disable via `PATCH /api/v1/admin/flags/…`;
`PlatformEnablement` re-reads on next evaluation.

## How to reopen (rollout sequence)

1. n/a — already `on` everywhere the module is mounted.
2. If closed during an incident: clear the override / re-enable the flag;
   the source reappears without a release.
3. Retirement path (SRC-102): when the flag is removed, `PlatformEnablement`
   drops the rollout AND for `mostaql` and the catalog row is retired.

## Data and migrations

Mostaql projects live in the shared core tables keyed by `SourceId mostaql`;
OFF drops nothing and ON changes no schema.

## Verification

- **Prove OFF:** override false → `IsSourceEnabled(mostaql)` false →
  `PlatformEnablement.IsEnabled` false → no pipeline/API rows.
- **Prove ON:** default evaluation true on desktop/mobile/admin.
- **Invariant tests:** `PlatformEnablement` rollout-AND tests (Engine.Tests).

## Drift log

- 2026-12-26 — Dossier backfilled during `/ff` lite→scale migration; the flag
  itself landed earlier in `MostaqlKFlags` (commit `4689f86`).

## References

- Base ref: `06c6e4e` · Change ref: b62b426
- Tickets / PRs: [`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md); sibling rows
  `rel.sources.nafezly.enabled`, `rel.sources.upwork.enabled`
