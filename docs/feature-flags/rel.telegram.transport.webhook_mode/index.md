---
key: rel.telegram.transport.webhook_mode
title: Telegram webhook transport rollout
status: rolling-out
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
cleanup_ticket: TG-202
parent: ops.telegram.module.enabled
flag_source: TelegramFlags.RelTelegramWebhookMode (apps/telegram/FeatureFlags/TelegramFlags.cs)
safe_default: off
---

# Telegram webhook transport rollout

> **Quick card.** State: `rolling-out` · Mode: `soft-gate` · Owner: telegram · Review by: 2027-06-01
> **Close:** flag OFF (default) — the bot long-polls `getUpdates`.
> **Reopen:** enable per environment to move selected deployments to webhook
> transport; requires the webhook endpoint + secret to be configured first.

## What it is

Release flag selecting webhook transport over long-polling for the Telegram
bot. It is environment-scoped in practice (a deployment either webhooks or
polls) and inherits the `ops.telegram.module.enabled` ceiling.

## Why it is flagged

Webhook mode changes the ingress topology (inbound endpoint, TLS, secret
validation); it rolls out per deployment behind targeting so polling remains
the proven default until webhook soak completes.

## Close / reopen

- **Close:** default `off` — long-poll continues.
- **Reopen:** enable for a canary deployment with `TELEGRAM_WEBHOOK_*`
  configuration present; verify update delivery before widening. Retire via
  TG-202 once webhook is the only supported transport.

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `apps/telegram/FeatureFlags/TelegramFlags.cs` | `RelTelegramWebhookMode` | gated | catalog definition (done) | n/a |
| 2 | api | `apps/telegram/FeatureFlags/TelegramFlags.cs` | `IsWebhookModeEnabled` | gated | facade read (done) | n/a |
| 3 | ui | `apps/telegram/Infrastructure/Telegram/TelegramBotAdapter.cs` | `webhook` | gated | n/a until consumer lands (long-polling only today) | n/a |
| 4 | config | `apps/telegram/Program.cs` | `TelegramPollingService` | gated | long-poll loop is the only transport | n/a |

## How to close

Ships `off` (safe default). OFF = long-polling `getUpdates`, the only
transport implemented today. Webhook mode is explicitly deferred
(`TelegramBotAdapter` docstring); the flag exists so the transport decision
has a rollout gate before the consumer lands.

## How to reopen

1. Land the webhook transport consumer (TG-202): signed webhook endpoint,
   secret-token validation, and a polling-service standby path.
2. Enable a `ff_targeting_rules` row for the target environment/channel.
3. Verify webhook delivery and `telegram_update_ledger` dedup under
   standby polling.
4. Roll back by disabling the rule — the bot resumes long-polling.

## Data and migrations

None. Transport choice carries no schema impact; `telegram_update_ledger`
dedup keys are transport-agnostic.

## Verification

- **Prove OFF:** flag off → `IsWebhookModeEnabled` false → adapter stays on
  long-polling (only implemented path).
- **Prove ON (future):** webhook-enabled environment receives updates via
  the webhook endpoint; polling standby does not double-process
  (`telegram_update_ledger` dedup).
- **Invariant tests:** `TelegramEnvironmentTests` env loading;
  `FeatureFlagsTests` targeting suites.

## Drift log

- 2026-12-26 — Dossier created during `/ff` lite→scale migration; records
  the deferred webhook decision so the flag is not mistaken for shipped
  functionality.
