---
key: ops.sources.elharefa_fallback.enabled
title: Elharefa Playwright browser fallback
status: off
mode: soft-gate
type: ops
scope: full
platforms: admin
owner: admin
created: 2026-12-27
last_state_change: 2026-12-27
review_by: 2027-06-01
base_ref: pending
change_ref: pending
cleanup_ticket:
parent: rel.sources.elharefa.enabled
flag_source: AdminFlags.OpsSourcesElharefaBrowserFallback (apps/admin/src/MostaqlK.Admin/FeatureFlags/AdminFlags.cs)
safe_default: off
---

# Elharefa Playwright browser fallback

> **Quick card.** State: `off` · Mode: `soft-gate` · Owner: admin · Review by: 2027-06-01
> **Close:** flag OFF (default) — the Elharefa module uses only its primary
> `HttpClient` path against `api.elharefa.com`; no browser is ever launched.
> **Reopen:** set the flag ON — after a primary-path failure the admin host
> retries the same JSON API URL once through headless Chromium
> (`PlaywrightElharefaBrowserFallback`).

## What it is

Last-resort transport for the Elharefa source on the admin host. The primary
path is plain managed HTTP (`ElharefaFetcher` → `SourceTransportPipeline` at
`TransportTier.Requests`) against the public JSON API — live-verified to need
no cookies, auth, or browser. The fallback exists for the day the API starts
fingerprinting TLS/UA or rate-limiting datacenter IPs: `IElharefaBrowserFallback`
is a module seam (`sources/MostaqlK.Sources.Elharefa`) whose default
registration is a no-op; the admin host overrides it with
`PlaywrightElharefaBrowserFallback`, the repo's single declared
`Microsoft.Playwright` production seam (vendor wall entry in
`TransportVendorImportWallGate`).

## Why it is flagged / closed (decision record)

- **Date and decider:** 2026-12-27, platform architecture review
  (sources-upwork-elharefa follow-up: HttpClient primary + Playwright fallback).
- **Reason:** a browser runtime is heavy and must never run on the happy path;
  it activates only after a primary failure AND only when this flag resolves ON.
- **Conditions to reopen:** observed primary-path blocks (HTTP-003/403/TLS
  resets) on the admin ingestion lane; enable per the flip steps, verify one
  fallback fetch in logs, then decide whether to keep or retire.

## How to flip it

1. Verify parent `rel.sources.elharefa.enabled` resolves ON for admin.
2. Set `ops.sources.elharefa_fallback.enabled` ON via `ff_targeting_rules` or
   the admin flag override surface.
3. Trigger an Elharefa enrichment while the primary path is failing; confirm
   the row still enriches (browser fetch logged) instead of marking Failed.
4. Rollback = set the flag OFF; the seam degrades to the no-op and the
   primary error surfaces unchanged.

## Boundaries

- The fallback fetches the **same JSON API URL** through the browser — it does
  not parse `www.elharefa.com` HTML and does not intercept SPA network calls.
- Hosts without a browser runtime (desktop, mobile, telegram) keep the no-op
  registration; the flag has no effect there.
- API base URL overrides go through `MOSTAQLK_ELHAREFA_API_BASE_URL`
  (Environment SSOT), independent of this flag.
