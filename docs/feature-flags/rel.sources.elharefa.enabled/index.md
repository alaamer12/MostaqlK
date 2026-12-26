---
key: rel.sources.elharefa.enabled
title: Elharefa source rollout
status: draft
mode: soft-gate
type: release
scope: full
platforms: desktop,mobile,admin
owner: platform
created: 2026-12-26
last_state_change: 2026-12-26
review_by: 2027-02-24
base_ref: 236e495
change_ref: pending
cleanup_ticket: SRC-102
parent: ops.sources.module.enabled
flag_source: MostaqlKFlags.RelSourcesElharefa (capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs); rollout targeting via ff_targeting_rules
safe_default: off
---

# Elharefa source rollout

> **Quick card.** State: `draft` · Mode: `soft-gate` · Owner: platform · Review by: 2027-02-24
> **Close:** flag OFF (default) — the Elharefa source is invisible: no pipeline,
> no feed rows, no API listing, `/fc` surfaces report it unsupported-by-rollout.
> **Reopen:** add/enable a targeting rule for the desired surface+channel,
> then widen per the rollout plan. No code change is ever needed to promote.

## What it is

The release/rollout flag for the fourth monitored source, Elharefa
(`SourceId` `elharefa`), onboarded under
[`ADR-0022`](../../decisions/adr/core/ADR-0022-lossless-full-parse-3nf-and-live-probes.md)
and `sources-upwork-elharefa-plan.md`. Unlike the HTML sources, Elharefa is an
Angular SPA whose data lives behind a **public JSON API**
(`api.elharefa.com`): discovery pages `GET /jobs?Index={i}&Size={n}` (each item
carries the full job payload — no per-job listing calls) and enrichment reads
`GET /jobs/find-by-permalink/{slug}` with URI-escaped Arabic permalinks. The
production module is a JSON-API fetcher inside
`sources/MostaqlK.Sources.Elharefa/`, riding `SourceTransportPipeline` at
`TransportTier.Requests`; on the admin host a Playwright browser fallback
(`ops.sources.elharefa_fallback.enabled`, default off) retries the same API
once after a primary failure. Boundaries: it does not gate the sources module
itself (`ops.sources.module.enabled` is its parent ceiling) and it is not an
ops kill switch — once rolled out it stays on until retired via SRC-102.

## Why it is flagged / closed (decision record)

- **Date and decider:** 2026-12-26, platform architecture review
  (`sources-upwork-elharefa-plan.md` Phase 0, ADR-0022).
- **Reason:** Elharefa's JSON-API transport and divergent schema (Arabic
  market, different client/proposal model) ship dark until the
  Desktop-Canary soak proves the OCP mount.
- **Conditions to reopen:** Desktop-Canary soak completes; then widen
  targeting per surface (mobile, admin) and retire the flag via SRC-102.

## How to flip it

1. Verify parent `ops.sources.module.enabled` resolves ON for the target
   surface.
2. Add an `ff_targeting_rules` row (or admin flag override) for
   `rel.sources.elharefa.enabled` scoped to the desired surface+channel.
3. Confirm `/fc` reports the source enabled and the feed shows Elharefa rows.
4. Rollback = remove/disable the targeting rule; the module unregisters
   cleanly with zero data migration (v15 attribute tables are additive).
