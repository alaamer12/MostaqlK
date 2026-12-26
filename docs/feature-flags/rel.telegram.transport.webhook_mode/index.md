---
key: rel.telegram.transport.webhook_mode
title: Telegram webhook transport rollout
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
cleanup_ticket: TG-202
parent: ops.telegram.module.enabled
flag_source: TelegramFlags.RelTelegramWebhookMode (apps/telegram/FeatureFlags/TelegramFlags.cs)
safe_default: off
---

# Telegram webhook transport rollout

> **Quick card.** State: `rolling_out` · Mode: `soft-gate` · Owner: telegram · Review by: 2027-06-01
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
