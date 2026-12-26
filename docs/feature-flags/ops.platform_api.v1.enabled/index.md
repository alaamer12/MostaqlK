---
key: ops.platform_api.v1.enabled
title: Platform API v1 group kill switch
status: on
mode: soft-gate
type: ops
scope: full
platforms: admin,telegram,web
owner: admin
created: 2026-12-26
last_state_change: 2026-12-26
review_by: 2027-06-24
base_ref: d7753b8
change_ref: ba6f65f
cleanup_ticket:
parent:
flag_source: AdminFlags.OpsPlatformApiV1 (apps/admin/src/MostaqlK.Admin/FeatureFlags/AdminFlags.cs) + ff_definitions row served via FlagsApiModule to telegram/web
safe_default: on
---

# Platform API v1 group kill switch

> **Quick card.** State: `on` · Mode: `soft-gate` · Owner: admin · Review by: 2027-06-24
> **Close:** set the flag OFF — the entire `/v1` platform API surface returns
> its closed response for every consumer (Telegram bot, web app).
> **Reopen:** set the flag ON — endpoints resume; consumers recover on next
> poll/webhook. Full steps below.

## What it is

The ops kill switch for the Admin-hosted Platform API v1 — the authenticated
REST surface consumed by `apps/telegram` (bot polling/webhooks) and
`apps/web`-adjacent clients. Covers endpoint group mapping
(`MapPlatformApiV1`), per-consumer rate limiting, API-key auth, and the
admin-side ingestion store feeding it. Boundaries: it does not gate admin UI
pages or the internal ingestion pipeline itself.

## Why it is flagged / closed (decision record)

- **Date and decider:** 2026-12-26, platform architecture review
  ([`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md), ADR
  `ff-scale-and-fc-matrix-architecture.md`).
- **Reason:** the API is the trust boundary between admin and external
  consumers; a single kill switch must be able to close the whole `/v1`
  surface during an auth or data-leak incident, and Phase 4 fixes its
  auth-before-filter ordering and 404 info leak.
- **Conditions to reopen:** n/a — permanent ops control.
- **Known risks or blockers:** consumers must treat OFF as a typed transient
  `PlatformApiResult` error, never a crash (fuzz-hardened in the telegram
  deep-audit). Legacy key `platform.api_v1` dual-reads during migration.

## Design notes

- Legacy key `platform.api_v1` (`FeatureFlags.PlatformApiV1`) is checked at
  `PlatformApiEndpoints.cs` (~line 72) returning the group's closed response.
- `scale` migration: canonical key `ops.platform_api.v1.enabled` lives in the
  admin flag catalog (`AdminFlags`) backed by the 3NF `ff_definitions` /
  `ff_overrides` store; a `FlagsApiModule` endpoint serves evaluated snapshots
  to `apps/telegram` (`RemoteFlagSource`) and `apps/web`.
- Consumers: `apps/telegram` (`PlatformApiClient`, polling + webhook modes),
  `apps/web` (PocketBase-backed reads where applicable).
- Auth model: API-key bearer auth per consumer, per-consumer rate limits,
  audit rows in admin ingestion store.

## Current state and scope

full across admin (server), telegram, and web (consumers). OFF returns the
closed response for the whole group — not per-endpoint.

## Platform matrix

| Platform | Shipped builds contain code? | Min version / channel | How it is closed | Propagation latency | Reopen needs a release? |
|----------|------------------------------|-----------------------|------------------|---------------------|-------------------------|
| admin | yes — deployed Blazor host serves `/v1` | current deploy | `ff_overrides` row in 3NF store / `MOSTAQLK_FF_*` env on host | seconds (per-request re-eval) | no — flag flip only |
| telegram | yes — bot consumes flag snapshot via `FlagsApiModule`/local env | current bot deploy | snapshot OFF propagates; local `MOSTAQLK_FF_*` override; offline → snapshot TTL → safe default | next poll cycle (seconds–minutes) | no — flag flip only |
| web | planned — `apps/web` reads canonical key via env/flags endpoint | next web deploy | `MOSTAQLK_ENV`-scoped env / flags endpoint | next page load / poll | no — flag flip only |

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `apps/admin/src/MostaqlK.Admin/FeatureFlags/AdminFlags.cs` | `OpsPlatformApiV1` | gated | admin-owned catalog definition | n/a |
| 2 | api | `apps/admin/src/MostaqlK.Admin/Api/Platform/PlatformApiEndpoints.cs` | `MapPlatformApiV1` | gated | group chokepoint returns closed response | n/a |
| 3 | api | `apps/admin/src/MostaqlK.Admin/Program.cs` | `MapPlatformApiV1()` | gated | endpoint mapping stays; chokepoint enforces | n/a |
| 4 | api | `apps/telegram/Infrastructure/PlatformApi/PlatformApiHttpClient.cs` | `PlatformApiResult` | gated | typed transient error; retry with backoff | n/a |
| 5 | config | `apps/web/src/lib/env/mode.ts` | `MOSTAQLK_ENV` | gated | web resolves env + canonical flag key | n/a |
| 6 | test | `apps/admin/tests/MostaqlK.Admin.Tests/PlatformApiHostileTests.cs` | `PlatformApiV1` | gated | hostile tests pin OFF behavior | n/a |

## How to close (as executed)

Not closed — flag ships `on`. Operational close: admin `ff_overrides` row
(scoped to `admin`/`telegram`/`web` surfaces) or env
`MOSTAQLK_FF_OPS_PLATFORM_API_V1_ENABLED=false` on the admin host; the
`FlagsApiModule` snapshot propagates OFF to consumers.

## How to reopen

1. Expire/remove the override; admin re-evaluates `SafeDefault on`.
2. Consumers pick up the new snapshot on next poll / `304` refresh.
3. `ff_check.py --drift` to reconcile anchors; verify ON below.

## Data and migrations

No schema owned by this flag. Admin `admin_live.db` ingestion data persists;
consumers resume incrementally (telegram offsets are idempotent via
`INSERT OR IGNORE` + idempotency keys).

## Verification

- **Prove OFF:** flag false → `/v1` group returns closed response for all
  consumers; telegram treats it as transient `PlatformApiResult` (no crash,
  no update loss).
- **Prove ON:** endpoints serve; `ff_check.py --only
  ops.platform_api.v1.enabled`.
- **Invariant tests:** `PlatformApiHostileTests`, telegram
  `AdversarialFuzzTests` API-payload bounds, `FeatureFlagsTests`.

## Drift log

- 2026-12-26 — Dossier created during `/ff` lite→scale migration; records the
  Phase 4 endpoint-hardening dependency (auth ordering, 404 leak).

## References

- Base ref (state before the change): `d7753b8`
- Change ref (commit/PR that closed or gated it): TBD
- Tickets / PRs / dashboards: [`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md) §4/§5;
  `docs/decisions/ff-scale-and-fc-matrix-architecture.md`
