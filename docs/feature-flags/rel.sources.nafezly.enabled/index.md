---
key: rel.sources.nafezly.enabled
title: Nafezly source rollout (fully shipped)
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
cleanup_ticket: SRC-103
parent: ops.sources.module.enabled
flag_source: MostaqlKFlags.RelSourcesNafezly (capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs)
safe_default: on
---

# Nafezly source rollout (fully shipped)

> **Quick card.** State: `on` · Mode: `soft-gate` · Owner: platform · Review by: 2027-02-24
> **Close:** flag OFF — the Nafezly source is invisible: no pipeline, no feed
> rows, no API listing, `/fc` surfaces report it gated.
> **Reopen:** set an override or targeting rule enabling the flag; the source
> reappears on next evaluation. No code change needed.

## What it is

The release/rollout flag for the second monitored source, Nafezly
(`SourceId` `nafezly`). Same seam as `rel.sources.mostaql.enabled`: the
per-source rollout decision ANDs into `PlatformEnablement.IsEnabled` under
the `ops.sources.module.enabled` ceiling. Boundaries: not the module kill
switch — that is the parent's job.

## Why it is flagged / closed (decision record)

- **Date and decider:** 2026-12-26, platform architecture review
  ([`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md), ADR
  `ff-scale-and-fc-matrix-architecture.md`).
- **Reason:** scale-tier `/ff` requires owner + review date + kill path on
  every shipped capability; Nafezly is live on desktop/mobile/admin, so the
  flag records that rollout permanently rather than implicitly.
- **Conditions to reopen:** n/a — shipped `on` with `safe_default: on`.
- **Known risks or blockers:** none; OFF remains reachable via override.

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
| 1 | config | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs` | `RelSourcesNafezly` | gated | catalog definition (done) | n/a |
| 2 | config | `capabilities/MostaqlK.Capabilities/Core/Sources/PlatformEnablement.cs` | `IsRolloutEnabled` | gated | rollout AND (done, generic) | n/a |
| 3 | api | `apps/admin/src/MostaqlK.Admin/Api/Platform/SourcesApiModule.cs` | `enablement.IsEnabled(descriptor.Id)` | gated | generic | flag override on |
| 4 | ui | `capabilities/MostaqlK.Capabilities/Core/Capabilities/CapabilityEvaluator.cs` | `BuildParityReport` | gated | generic | flag override on |
| 5 | test | `docs/feature-flags/README.md` | `rel.sources.nafezly.enabled` | gated | Phase 7 matrix | n/a |

## How to close (as executed)

Ships `on` — live on every host that mounts `AddNafezlySource()`
(desktop, mobile). Operational close: `ff_overrides` row false or
`PATCH /api/v1/admin/flags/rel.sources.nafezly.enabled` disable.

## How to reopen (rollout sequence)

1. n/a — already `on` on mounted hosts.
2. If closed during an incident: clear the override; the source reappears
   without a release.
3. Retirement path (SRC-103): drop the flag and the rollout AND for
   `nafezly` when the row is retired.

## Data and migrations

Nafezly projects share the core tables keyed by `SourceId nafezly`; OFF
drops nothing, ON changes no schema.

## Verification

- **Prove OFF:** override false → `IsSourceEnabled(nafezly)` false →
  `PlatformEnablement.IsEnabled` false → silence.
- **Prove ON:** default evaluation true on desktop/mobile.
- **Invariant tests:** `PlatformEnablement` rollout-AND tests (Engine.Tests).

## Drift log

- 2026-12-26 — Dossier backfilled during `/ff` lite→scale migration; the flag
  itself landed earlier in `MostaqlKFlags` (commit `4689f86`).

## References

- Base ref: `06c6e4e` · Change ref: b62b426
- Tickets / PRs: [`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md); sibling rows
  `rel.sources.mostaql.enabled`, `rel.sources.upwork.enabled`
