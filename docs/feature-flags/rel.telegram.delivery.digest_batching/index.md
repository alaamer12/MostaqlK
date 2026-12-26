---
key: rel.telegram.delivery.digest_batching
title: Telegram digest batching rollout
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
cleanup_ticket: TG-201
parent: ops.telegram.delivery.enabled
flag_source: TelegramFlags.RelTelegramDigestBatching (apps/telegram/FeatureFlags/TelegramFlags.cs)
safe_default: off
---

# Telegram digest batching rollout

> **Quick card.** State: `rolling_out` · Mode: `soft-gate` · Owner: telegram · Review by: 2027-06-01
> **Close:** flag OFF (default) — alerts send individually as today.
> **Reopen:** enable per-surface/channel targeting to roll digest batching
> out progressively; widen to 100% then retire via TG-201.

## What it is

Release flag gating batched digest delivery for Telegram alerts (grouping
multiple project events into one message per window). It can never exceed
its parent `ops.telegram.delivery.enabled` — an ops close on delivery wins
over any rollout state.

## Why it is flagged

Batching changes message volume and user-visible grouping; it rolls out
behind targeting rules so a regression is containable per cohort.

## Close / reopen

- **Close:** remove/disable the targeting rule (default `off` is already
  closed).
- **Reopen:** add targeting rules per cohort; promote to default-on only
  after soak, then remove the flag under TG-201.
