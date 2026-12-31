---
key: rel.mobile.cloud_push_mode.enabled
title: Mobile CloudPush 24/7 delivery mode rollout
status: draft
mode: soft-gate
type: release
scope: full
platforms: mobile
owner: mobile-platform
created: 2026-12-30
last_state_change: 2026-12-30
review_by: 2027-09-30
base_ref: 6ee27b8
change_ref: 6ee27b8
cleanup_ticket: FLOW-103
parent: ops.sources.module.enabled
flag_source: MostaqlKFlags.RelMobileCloudPushMode (capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs); rollout targeting via ff_targeting_rules
safe_default: off
---

# Mobile CloudPush 24/7 delivery mode rollout

> **Quick card.** State: `draft` · Mode: `soft-gate` · Owner: mobile-platform · Review by: 2027-09-30
> **Close:** flag OFF (default) — `CloudPush` mode is hidden and disabled on
> Mobile; `IMobileSyncModeCoordinator` stays in `LocalStandalone` mode without
> deleting local cached projects or `mobile_offline_outbox` rows.
> **Reopen:** enable targeting rules once Admin push endpoints (`POST/DELETE
> /api/v1/devices/push-token`) and FCM HTTP v1 / APNs HTTP/2 credentials are
> provisioned. Full steps below.

## What it is

The release rollout flag for Mobile's second data-delivery mode, **`CloudPush`
(24/7 WhatsApp-style delivery)**, introduced by `ADR-0024` (Decision **Q1**).
When enabled and selected via `SettingsKeys.MobileSyncMode`, `apps/mobile`
delegates scraping to `apps/admin` (`0 RPM` local scraping under
`SurfaceFlowEnvelope.MobileCloudPush`), receives FCM HTTP v1 / APNs HTTP/2
wakes, pulls exact deltas from Platform API v1 (`ETag`/`304`), and persists
offline mutations in `mobile_offline_outbox`. Boundaries: it does not affect
`LocalStandalone` scraping, Desktop, Admin ingestion, or Telegram.

## Why it is flagged / closed (decision record)

- **Date and decider:** 2026-12-30, Owner Decision **Q1**
  ([`ADR-0024-unified-staged-flow-control.md`](../../decisions/adr/core/ADR-0024-unified-staged-flow-control.md),
  [`desktop-mobile-host-split.md`](../../decisions/desktop-mobile-host-split.md),
  [`flow-control-architecture-plan.md`](../../../flow-control-architecture-plan.md) §4.3).
- **Reason:** `CloudPush` requires live Admin Platform API v1 reachability and
  provisioned FCM HTTP v1 Service Account + APNs `.p8` credentials; shipping
  dark (`safe_default: off` / `false`) prevents unconfigured builds from
  exposing a broken mode while allowing progressive canary rollout.
- **Conditions to reopen:** Admin `DevicePushTokensApiModule`, FCM/APNs
  credentials, and `DST-7` hostile mobile push/lifecycle tests pass on
  Mobile-Canary; retire flag under `FLOW-103` once generally available.
- **Known risks or blockers:** requires explicit Android `DistributionTrack=store`
  validation (`G2`), APNs `remote-notification` background mode, and atomic
  logout push-token revocation (`G4`).

## Design notes

- Canonical key `rel.mobile.cloud_push_mode.enabled` lives in `MostaqlKFlags`
  with parent `ops.sources.module.enabled` and compiled
  `SafeDefault = false` (`off`).
- Mobile consumers read `IMobileFeatureFacade.CanUseCloudPushMode` — G10: no
  ViewModel, sync plugin, or platform adapter reads raw flag keys directly.
- When `ops.sources.module.enabled` is OFF, the ancestor ceiling
  forces this flag OFF as well (keeping `CloudPush` independent of local
  `ops.mobile.background_polling.enabled` so server push works even when local
  scraping is killed).
- Mode switching runs through `IMobileSyncModeCoordinator` publishing
  `MobileSyncModeChanged` on `IAuthorityBus`. If the cloud server is
  unreachable while in `CloudPush`, Mobile displays a calm status banner with
  an explicit opt-in temporary local scan button — never silently draining
  battery.

## Current state and scope

`draft` (`safe_default: off` / `false`) on `mobile` only. OFF hides the
`CloudPush` picker option and degrades cleanly to `LocalStandalone`.

## Platform matrix

| Platform | Shipped builds contain code? | Min version / channel | How it is closed | Propagation latency | Reopen needs a release? |
|----------|------------------------------|-----------------------|------------------|---------------------|-------------------------|
| mobile | yes — canary Android/iOS builds gate via `IMobileFeatureFacade` | canary channel, Phase 5+ build | targeting rule removal / `ff_overrides` false / `MOSTAQLK_FF_*` | next `IMobileSyncModeCoordinator` sync / app launch | no — flag/rule flip only |
| desktop | n/a — desktop uses local scraping only | — | — | — | — |
| admin | n/a — server push endpoints gated separately by `ops.platform_api.v1.enabled` | — | — | — | — |
| telegram | n/a — separate headless host | — | — | — | — |
| web | n/a — no mobile sync surface | — | — | — | — |

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs` | `RelMobileCloudPushMode` | gated | catalog definition (Phase 2) | n/a |
| 2 | other | `apps/mobile/Features/Flags/MobileFlags.cs` | `CanUseCloudPushMode` | gated | single facade read point (Phase 2/5) | n/a |
| 3 | config | `runtime/MostaqlK.Runtime/Features/Settings/SettingsCatalog.Builtin.cs` | `MobileSyncMode` | hidden | `CloudPush` option hidden when OFF (Phase 2) | n/a |
| 4 | job | `apps/mobile/Services/Sync/IMobileSyncModeCoordinator.cs` | `MobileSyncModeChanged` | fallback | stays in `LocalStandalone` (Phase 5) | n/a |
| 5 | job | `apps/mobile/Services/Sync/CloudPushSyncPlugin.cs` | `CloudPushSyncPlugin` | gated | never started when OFF (Phase 5) | n/a |
| 6 | test | `apps/admin/tools/ParserTests/FeatureFlagGate.cs` | `VerifyDossierParity` | gated | enforces dossier/registry parity | n/a |

## How to close (as executed)

Ships `draft`/`off` — closed by default. Operational close at any time: remove
the targeting rule or set an `ff_overrides` row to false; Mobile transitions
back to `LocalStandalone` cleanly on next coordinator check without deleting
cached projects or outbox entries.

## How to reopen

1. Provision FCM HTTP v1 Service Account and APNs `.p8` credentials in Admin
   and verify `POST/DELETE /api/v1/devices/push-token`.
2. Add a canary targeting rule (`surface=maui_android|maui_ios`,
   `channel=canary`) via `PATCH /api/v1/admin/flags/rel.mobile.cloud_push_mode.enabled`.
3. Verify `0 RPM` local scraping, FCM/APNs wake delivery, 500-ID `PushEventId`
   deduplication, and logout token revocation (`DST-7`).
4. Run `ff_check.py --drift` after widening rollout.

## Data and migrations

Additive tables `mobile_offline_outbox` and `mobile_seen_push_events` persist
untouched when the flag is OFF — per the data-safety rule, toggling the flag
never drops tables, cached projects, or pending outbox rows.

## Verification

- **Prove OFF:** default eval false → `CanUseCloudPushMode` false →
  `CloudPush` option hidden in Settings, `CloudPushSyncPlugin` never starts,
  `LocalStandalone` operates normally.
- **Prove ON:** canary targeting rule active → `LocalStandalone ↔ CloudPush`
  switches cleanly via `IAuthorityBus`, `LocalScrapingRpm = 0` in `CloudPush`,
  offline outbox replays idempotently on reconnect (`DST-7`).
- **Invariant tests:** `FeatureFlagGate` (G7), `MobileStoreComplianceGate`
  (`G2`/push wall), `DST-7` hostile mobile suite (Phase 7).

## Drift log

- 2026-12-30 — Dossier created in Phase 0 of `ADR-0024` v2.1; code anchors
  land in Phases 2 and 5 (`FLOW-103`).

## References

- Base ref (state before the change): `6ee27b8`
- Change ref (commit/PR that closed or gated it): `6ee27b8`
- Tickets / PRs / dashboards: `FLOW-103`;
  [`ADR-0024-unified-staged-flow-control.md`](../../decisions/adr/core/ADR-0024-unified-staged-flow-control.md);
  [`desktop-mobile-host-split.md`](../../decisions/desktop-mobile-host-split.md);
  [`flow-control-architecture-plan.md`](../../../flow-control-architecture-plan.md) §4.3
