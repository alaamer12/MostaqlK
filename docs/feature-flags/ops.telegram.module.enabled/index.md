---
key: ops.telegram.module.enabled
title: Telegram bot module kill switch
status: on
mode: soft-gate
type: ops
scope: full
platforms: telegram
owner: telegram
created: 2026-12-26
last_state_change: 2026-12-26
review_by: 2027-06-01
base_ref: 06c6e4e
change_ref: b62b426
cleanup_ticket:
parent:
flag_source: TelegramFlags.OpsTelegramModule (apps/telegram/FeatureFlags/TelegramFlags.cs)
safe_default: on
---

# Telegram bot module kill switch

> **Quick card.** State: `on` · Mode: `soft-gate` · Owner: telegram · Review by: 2027-06-01
> **Close:** flag OFF — the bot stops serving updates; commands render the
> module-disabled notice instead of executing.
> **Reopen:** flag ON — normal command handling resumes on the next poll cycle.

## What it is

Top-level ops kill switch for the Telegram surface (`apps/telegram`). Every
command handler and renderer consults it (directly or via
`ITelegramFeatureFacade`) before doing work, so a Telegram-side incident —
spam wave, provider outage, bad deploy — can be stopped host-side without
touching the other surfaces.

## Why it is flagged

The bot is an always-on public surface with its own failure modes; a single
ops lever beats redeploying or scaling the poll loop to zero.

## Close / reopen

- **Close:** flag `off` via admin authority or
  `MOSTAQLK_FF_OPS_TELEGRAM_MODULE_ENABLED=false` on the telegram host.
- **Reopen:** flag `on`; long-poll resumes within one cycle.

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `apps/telegram/FeatureFlags/TelegramFlags.cs` | `OpsTelegramModule` | gated | catalog definition (done) | n/a |
| 2 | api | `apps/telegram/FeatureFlags/TelegramFlags.cs` | `IsModuleEnabled` | gated | facade read (done) | n/a |
| 3 | ui | `apps/telegram/Program.cs` | `TelegramPollingService` | gated | ancestor ceiling on child flags + facade | n/a |
| 4 | test | `apps/telegram/tests/MostaqlK.Telegram.Tests/ApplicationFlowTests.cs` | `TelegramFeatureFacade` | gated | flag-off cases (done) | n/a |

## How to close

Flag `off` via the admin flag authority (`ff_overrides` row or
`PATCH /api/v1/admin/flags/ops.telegram.module.enabled`) or the host env
override `MOSTAQLK_FF_OPS_TELEGRAM_MODULE_ENABLED=false`. The module
facade reports disabled and every descendant flag
(`ops.telegram.delivery`, `ops.telegram.signups`,
`rel.telegram.transport.webhook_mode`, `rel.telegram.queries.saved_queries`)
fails closed through the ancestor ceiling — the whole bot surface silences
in one flip.

## How to reopen

1. Set the flag back `on` — clear the `ff_overrides` row or restore status
   via `PATCH /api/v1/admin/flags/ops.telegram.module.enabled`.
2. Descendant flags resume their own evaluation on the next read; no
   restart or migration is required.
3. Confirm `IsModuleEnabled` is true and one child flag
   (e.g. `ops.telegram.delivery.enabled`) evaluates on its own merits.

## Data and migrations

None. Subscriber rows, the delivery ledger, and pending-input state are
persisted data and are never touched by the flag (data-safety rule).

## Verification

- **Prove OFF:** `TelegramFeatureFacade.IsModuleEnabled` false; a child
  flag evaluates `AncestorCeiling`; hosted workers observe the facade and
  idle.
- **Prove ON:** flag on → module true → children evaluate their own rules.
- **Invariant tests:** `FeatureFlagsTests` ancestor-ceiling + authority-bus
  cascade suites; `TelegramEnvironmentTests`/`ApplicationFlowTests` facade
  coverage.

## Drift log

- 2026-12-26 — Dossier created during `/ff` lite→scale migration; catalog
  row and `ITelegramFeatureFacade.IsModuleEnabled` landed in the same
  change.
