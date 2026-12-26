---
key: ops.mobile.background_polling.enabled
title: Mobile background polling kill switch
status: on
mode: soft-gate
type: ops
scope: full
platforms: mobile
owner: mobile
created: 2026-12-26
last_state_change: 2026-12-26
review_by: 2027-06-24
base_ref: 44d7cc4
change_ref: 06c6e4e
cleanup_ticket:
parent:
flag_source: MobileFlags.OpsMobileBackgroundPolling (apps/mobile/Features/Flags/MobileFlags.cs); target ff_definitions row via admin authority
safe_default: on
---

# Mobile background polling kill switch

> **Quick card.** State: `on` · Mode: `soft-gate` · Owner: mobile · Review by: 2027-06-24
> **Close:** set the flag OFF — every OS-scheduled headless wake (Android
> `PollJobService`/`PollForegroundService`, iOS `BGAppRefresh`) stops before
> any network I/O; the in-app poll loop is unaffected.
> **Reopen:** set the flag ON — controllers re-sync on next `EnsureSynced`,
> services re-arm on next app start. Full steps below.

## What it is

The ops kill switch for OS-level background polling on mobile: the Android
foreground service + `JobScheduler` job and the iOS `BGAppRefreshTask` that
keep the feed poll loop alive while the app is backgrounded. Boundaries: it
does not gate the foreground in-app poll loop (`IsPollingActive` user
setting), notifications themselves, or any desktop surface — desktop keeps
its process alive via the tray host and has no equivalent flag.

## Why it is flagged / closed (decision record)

- **Date and decider:** 2026-12-26, mobile architecture review
  ([`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md), ADR
  `ff-scale-and-fc-matrix-architecture.md`).
- **Reason:** background execution is the highest battery/radio-cost surface
  on mobile and the most likely source of Play Store / App Store review
  friction; ops needs a remote stop that does not require a store release.
- **Conditions to reopen:** n/a — permanent ops control.
- **Known risks or blockers:** legacy key `mobile.background_polling`
  dual-reads during the LegacyAliases window; installed builds older than the
  flag-check build cannot be killed remotely (see Platform matrix).

## Design notes

- Canonical key `ops.mobile.background_polling.enabled` lives in the
  mobile-owned catalog `MobileFlags` (merged into `MobileFlags.Catalog`
  under `FeatureSurface.MauiAndroid`/`MauiIos`); evaluation goes through
  `IMobileFeatureFacade.CanUseBackgroundPolling` — G10: no service or
  controller reads the flag key directly.
- Enforcement points (all fail-closed when the facade reports off):
  - `PollForegroundService.EnsureStarted` — refuses to start the
    `specialUse` foreground service.
  - `AndroidBackgroundPollController.EnsureSynced` / `IosBackgroundPollController.EnsureSynced`
    — cancels `PollJobService`/`BGTaskScheduler` tasks and stops services.
  - `BoundedBackgroundCycle.RunAsync` — shared headless cycle returns before
    seeding cadence or touching the orchestrator (covers cold OS wakes).
  - `BgAppRefresh.RunPollOnceAsync` — completes the task without polling.
- OFF is network silence, not deletion: persisted projects, routes, badges,
  and notification history are untouched; `IsPollingActive` and the user's
  Stop action are independent of this flag.

## Current state and scope

full on `mobile` only. OFF stops every OS-scheduled wake; foreground
polling continues normally.

## Platform matrix

| Platform | Shipped builds contain code? | Min version / channel | How it is closed | Propagation latency | Reopen needs a release? |
|----------|------------------------------|-----------------------|------------------|---------------------|-------------------------|
| mobile | yes — canary Android/iOS builds evaluate via `IMobileFeatureFacade` | canary channel, current build | `MOSTAQLK_FF_*` env / settings override / authority-bus signal | next `EnsureSynced` / app launch / OS wake attempt | no — flag flip only |
| desktop | n/a — no background-polling surface | — | — | — | — |
| admin | n/a — headless host, no OS background tasks | — | — | — | — |
| telegram | n/a — hosted worker, not a mobile background task | — | — | — | — |
| web | n/a — browser page lifecycle | — | — | — | — |

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `apps/mobile/Features/Flags/MobileFlags.cs` | `OpsMobileBackgroundPolling` | gated | catalog definition | n/a |
| 2 | other | `apps/mobile/Features/Flags/MobileFlags.cs` | `CanUseBackgroundPolling` | gated | single read point | n/a |
| 3 | job | `apps/mobile/Platforms/Android/Background/PollForegroundService.cs` | `EnsureStarted` | gated | skip `StartForegroundService` | n/a |
| 4 | job | `apps/mobile/Platforms/Android/Background/AndroidBackgroundPollController.cs` | `EnsureSynced` | gated | cancel `PollJobService`, stop FGS | n/a |
| 5 | job | `apps/mobile/Platforms/iOS/Background/IosBackgroundPollController.cs` | `EnsureSynced` | gated | cancel `BGTaskScheduler` task | n/a |
| 6 | job | `apps/mobile/Platforms/iOS/Background/BgAppRefresh.cs` | `RunPollOnceAsync` | gated | complete task, no poll | n/a |
| 7 | job | `apps/mobile/Services/Background/BoundedBackgroundCycle.cs` | `RunAsync` | gated | early return pre-I/O | n/a |
| 8 | config | `apps/mobile/Platforms/Android/AndroidManifest.xml` | `PollJobService` | unchanged | declarations stay (next-build removal only) | n/a |
| 9 | config | `apps/mobile/Platforms/iOS/Info.plist` | `BGTaskSchedulerPermittedIdentifiers` | unchanged | declaration stays | n/a |
| 10 | test | `apps/admin/tools/ParserTests/MobileContractsGate.cs` | `CanUseBackgroundPolling` | gated | asserts facade member in both controllers | n/a |

## How to close (as executed)

Not closed — flag ships `on`. Operational close: `ff_overrides` row or
`MOSTAQLK_FF_OPS_MOBILE_BACKGROUND_POLLING_ENABLED=false`; enforcers re-read
at `EnsureSynced`/wake boundaries.

## How to reopen

1. Expire/remove the override; `SafeDefault on` restores evaluation.
2. `AndroidBackgroundPollController`/`IosBackgroundPollController`
   `EnsureSynced` re-arms `PollJobService`/`BGAppRefresh` on next app
   foreground or mode change; `PollForegroundService` restarts via
   `EnsureStarted`.
3. `ff_check.py --drift` to reconcile anchors; verify ON below.

## Data and migrations

No schema or persisted-state impact. `IsPollingActive`,
`MobileBackgroundUserStopped`, and per-source poll settings are untouched.

## Verification

- **Prove OFF:** env override false → `CanUseBackgroundPolling` false;
  `BoundedBackgroundCycle.RunAsync` returns before orchestrator access;
  controllers cancel OS tasks.
- **Prove ON:** default eval true; `ff_check.py --only
  ops.mobile.background_polling.enabled`.
- **Invariant tests:** `MobileContractsGate` background-flag check,
  `BoundedBackgroundCycle` kill-switch tests (Ring coverage in Phase 7).

## Drift log

- 2026-12-26 — Dossier created during `/ff` lite→scale migration; consumers
  converted from raw `MobileFlags` key reads to `IMobileFeatureFacade`.

## References

- Base ref (state before the change): `44d7cc4`
- Change ref (commit/PR that closed or gated it): `06c6e4e`
- Tickets / PRs / dashboards: [`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md) §5;
  `docs/decisions/ff-scale-and-fc-matrix-architecture.md`
