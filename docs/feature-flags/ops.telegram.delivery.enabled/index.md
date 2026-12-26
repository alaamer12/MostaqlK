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

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `apps/telegram/FeatureFlags/TelegramFlags.cs` | `OpsTelegramDelivery` | gated | catalog definition (done) | n/a |
| 2 | api | `apps/telegram/FeatureFlags/TelegramFlags.cs` | `IsDeliveryEnabled` | gated | facade read (done) | n/a |
| 3 | ui | `apps/telegram/Application/DeliveryWorkerService.cs` | `IsDeliveryEnabled` | gated | worker idles; ledger keeps rows | n/a |
| 4 | test | `apps/telegram/tests/MostaqlK.Telegram.Tests/ApplicationFlowTests.cs` | `DeliveryWorkerService` | gated | flag-off cases (done) | n/a |

## How to close

Flag `off` via admin authority or env override
(`MOSTAQLK_FF_OPS_TELEGRAM_DELIVERY_ENABLED=false`). `DeliveryWorkerService`
returns early each cycle; inbound commands and reads keep working — only
outbound pushes stop. Queued `telegram_delivery_ledger` rows are retained,
not dropped.

## How to reopen

1. Set the flag back `on` via admin authority or env override.
2. The worker resumes on its next cycle and drains the backlog per its
   batching rules.
3. Verify `IsDeliveryEnabled` is true and parent
   `ops.telegram.module.enabled` is also on — the ancestor ceiling wins
   otherwise.

## Data and migrations

None. The delivery ledger is durable state; OFF pauses writes/reads of the
send path only.

## Verification

- **Prove OFF:** `IsDeliveryEnabled` false → worker cycle no-ops; ledger
  row count unchanged.
- **Prove ON:** flag on → sends resume; digest-batching child flag still
  applies its own targeting.
- **Invariant tests:** `ApplicationFlowTests`/`FaultInjectionTests` worker
  flag-off cases; `FeatureFlagsTests` cascade.

## Drift log

- 2026-12-26 — Dossier created during `/ff` lite→scale migration; decouples
  outbound delivery from the module switch for surgical incident response.
