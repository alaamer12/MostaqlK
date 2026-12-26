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
