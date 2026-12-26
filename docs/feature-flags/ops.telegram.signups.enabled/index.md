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

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `apps/telegram/FeatureFlags/TelegramFlags.cs` | `OpsTelegramSignups` | gated | catalog definition (done) | n/a |
| 2 | api | `apps/telegram/FeatureFlags/TelegramFlags.cs` | `AreSignupsEnabled` | gated | facade read (done) | n/a |
| 3 | ui | `apps/telegram/Application/BotCommandService.cs` | `AreSignupsEnabled` | gated | unknown chats get the disabled notice | n/a |
| 4 | test | `apps/telegram/tests/MostaqlK.Telegram.Tests/ApplicationFlowTests.cs` | `BotCommandService` | gated | flag-off cases (done) | n/a |

## How to close

Flag `off` via admin authority or env override. `/start` from an unlinked
chat answers the not-enabled notice instead of starting onboarding;
already-linked subscribers keep full functionality.

## How to reopen

1. Set the flag back `on` via admin authority or env override.
2. Onboarding resumes for new chats on the next `/start`.
3. Verify `AreSignupsEnabled` is true and parent
   `ops.telegram.module.enabled` is on.

## Data and migrations

None. Subscriber/link rows persist regardless; the flag only gates the
*creation* flow.

## Verification

- **Prove OFF:** `AreSignupsEnabled` false → `BotCommandService` rejects
  unknown-chat `/start` before any subscriber row is written.
- **Prove ON:** flag on → onboarding flow runs end to end.
- **Invariant tests:** `ApplicationFlowTests` command-path coverage.

## Drift log

- 2026-12-26 — Dossier created during `/ff` lite→scale migration.
