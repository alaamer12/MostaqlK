---
key: ops.telegram.delivery.enabled
title: Telegram outbound delivery kill switch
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
parent: ops.telegram.module.enabled
flag_source: TelegramFlags.OpsTelegramDelivery (apps/telegram/FeatureFlags/TelegramFlags.cs)
safe_default: on
---

# Telegram outbound delivery kill switch

> **Quick card.** State: `on` · Mode: `soft-gate` · Owner: telegram · Review by: 2027-06-01
> **Close:** flag OFF — outbound sends (alerts, digests, command replies that
> push) are suppressed while inbound commands still answer.
> **Reopen:** flag ON — queued/scheduled delivery resumes.

## What it is

Ops kill switch scoped to *outbound* Telegram delivery only. It sits under
`ops.telegram.module.enabled` (the module ceiling): delivery can be silenced
while the bot stays reachable for interactive commands — the right lever for
a notification storm or a Telegram API rate-limit incident.

## Why it is flagged

Outbound volume is the expensive, externally-visible half of the bot;
decoupling it from the module switch allows surgical suppression.

## Close / reopen

- **Close:** flag `off` via admin authority or host env override.
- **Reopen:** flag `on`; the delivery worker drains its backlog per its own
  batching rules.
