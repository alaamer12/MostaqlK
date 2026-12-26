---
key: ops.telegram.signups.enabled
title: Telegram signup/onboarding flow kill switch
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
flag_source: TelegramFlags.OpsTelegramSignups (apps/telegram/FeatureFlags/TelegramFlags.cs)
safe_default: on
---

# Telegram signup/onboarding kill switch

> **Quick card.** State: `on` · Mode: `soft-gate` · Owner: telegram · Review by: 2027-06-01
> **Close:** flag OFF — new-account onboarding flows are disabled; existing
> linked accounts keep working.
> **Reopen:** flag ON — signup prompts and onboarding steps resume.

## What it is

Ops kill switch for the Telegram signup/onboarding path (account linking,
first-run guidance). It inherits the `ops.telegram.module.enabled` ceiling:
with the module off this flag cannot resurrect signups.

## Why it is flagged

Onboarding writes account-linking state; during a security or abuse incident
(signup spam, token leakage) the flow must be closable independently of the
rest of the bot.

## Close / reopen

- **Close:** flag `off` via admin authority or host env override.
- **Reopen:** flag `on`; pending onboarding resumes from persisted state.
