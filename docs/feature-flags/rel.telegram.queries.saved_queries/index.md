---
key: rel.telegram.queries.saved_queries
title: Telegram saved-queries rollout
status: rolling_out
mode: soft-gate
type: release
scope: full
platforms: telegram
owner: telegram
created: 2026-12-26
last_state_change: 2026-12-26
review_by: 2027-06-01
base_ref: 06c6e4e
change_ref: b62b426
cleanup_ticket: TG-203
parent: ops.telegram.module.enabled
flag_source: TelegramFlags.RelTelegramSavedQueries (apps/telegram/FeatureFlags/TelegramFlags.cs)
safe_default: off
---

# Telegram saved-queries rollout

> **Quick card.** State: `rolling_out` · Mode: `soft-gate` · Owner: telegram · Review by: 2027-06-01
> **Close:** flag OFF (default) — saved-query commands are hidden and answer
> the not-enabled notice.
> **Reopen:** enable per cohort to expose saved-filter commands in the bot.

## What it is

Release flag for the saved-queries feature on Telegram (persisted filter
sets invocable from chat). It inherits the `ops.telegram.module.enabled`
ceiling and rolls out behind targeting rules per the /ff release-flag rules.

## Why it is flagged

Saved queries touch per-user persisted state and command surface area;
rolling out behind a flag keeps the blast radius of schema or UX defects to
the enabled cohort.

## Close / reopen

- **Close:** default `off` — commands hidden (existence-hiding: the bot never
  advertises them).
- **Reopen:** enable per cohort via targeting; promote after soak, retire via
  TG-203.
