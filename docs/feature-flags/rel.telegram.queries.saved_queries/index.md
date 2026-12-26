---
key: rel.telegram.queries.saved_queries
title: Telegram saved-queries rollout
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
cleanup_ticket: TG-203
parent: ops.telegram.module.enabled
flag_source: TelegramFlags.RelTelegramSavedQueries (apps/telegram/FeatureFlags/TelegramFlags.cs)
safe_default: off
---

# Telegram saved-queries rollout

> **Quick card.** State: `rolling-out` · Mode: `soft-gate` · Owner: telegram · Review by: 2027-06-01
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

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `apps/telegram/FeatureFlags/TelegramFlags.cs` | `RelTelegramSavedQueries` | gated | catalog definition (done) | n/a |
| 2 | api | `apps/telegram/FeatureFlags/TelegramFlags.cs` | `AreSavedQueriesEnabled` | gated | facade read (done) | n/a |
| 3 | ui | `apps/telegram/Application/BotCommandService.cs` | `AreSavedQueriesEnabled` | gated | commands answer not-enabled; pending input rejected | n/a |
| 4 | ui | `apps/telegram/Application/CommandMenuRegistrar.cs` | `AreSavedQueriesEnabled` | gated | menu omits the command | n/a |
| 5 | ui | `apps/telegram/Application/FeedSyncService.cs` | `AreSavedQueriesEnabled` | gated | subscriber queries skip the bot feed | n/a |
| 6 | test | `apps/telegram/tests/MostaqlK.Telegram.Tests/ApplicationFlowTests.cs` | `TelegramFeatureFacade` | gated | flag-off cases (done) | n/a |

## How to close

Ships `off` (safe default). OFF hides `/filter` from the command menu,
rejects saved-query input flows in `BotCommandService`, and excludes the
bot from `FeedSyncService` saved-query participation — the feature is
invisible, not broken.

## How to reopen

1. Enable a `ff_targeting_rules` row for the target surface/channel with
   an initial `rolloutPermille` (TG-203).
2. Verify `/filter` appears in the command menu and query alerts deliver
   on the enabled channel only.
3. Widen `rolloutPermille` to 10000; retire the flag via TG-203.

## Data and migrations

None. Saved-query subscription rows (Platform API side) persist regardless;
the flag gates bot-side consumption only.

## Verification

- **Prove OFF:** `AreSavedQueriesEnabled` false → `/filter` absent from the
  registered menu; `BotCommandService` refuses `PendingInputKind.Query`.
- **Prove ON (canary):** rule enabled → menu shows `/filter`, query alerts
  deliver on the enabled channel only.
- **Invariant tests:** `ApplicationFlowTests` menu/command cases;
  `FeatureFlagsTests` targeting suites.

## Drift log

- 2026-12-26 — Dossier created during `/ff` lite→scale migration.
