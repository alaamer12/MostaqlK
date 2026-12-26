# Telegram Product

Product scope for `apps/telegram` — the headless bot that is **Consumer #1** of
Platform API v1.
Binding detail:
[`../../../features/telegram-bot.md`](../../../features/telegram-bot.md).

## What it is

A minimal, notification-only Telegram surface. A subscriber opens the bot once,
picks the
freelance platforms (discovered dynamically via `GET /api/v1/sources`, never
hardcoded) and the
categories they care about, and thereafter receives **one message per newly
enriched project**:
title + short description excerpt + link. `chat_id` + preferences are the
entire identity —
no accounts, no feed browsing, no bidding.

## Lifecycle

- **Onboarding:** `/start` → sources picker → categories picker → confirm →
  `active`.
  The wizard is a single evolving message — every inline-keyboard step edits it
  in
  place rather than sending a new bubble. The bot publishes its command menu
  via
  `setMyCommands` at startup (localized `ar`/`en` descriptions), so `/` shows
  the
  full command list in every client.
  `/prefs` re-enters with selections pre-checked; `/lang` switches `ar`/`en`
  (BCP-47 fallback);
  `/pause`/`/resume` suppress/drain delivery; `/stop` resets to onboarding with
  prefs cleared.
- **Delivery:** feed cursor pages `GET /api/v1/projects` → per-subscriber match
  →
  3NF cache + delivery ledger → paced send (30 msg/s global, 1 msg/s per chat,
  `Retry-After` honored). Telegram `403` (blocked) marks the ledger row
  permanent.
- **Graceful degradation:** `/fc` per-field capability verdicts omit
  unsupported fields;
  `/ff` kill switches pause signups (`telegram.new_signups`) and all sends
  (`telegram.bot_delivery`) without losing state.

## Non-goals (v1)

Webhook mode (long polling only), user-account linking, payments, digest
batching
(`telegram.digest_batching` declared, consumer deferred), group chats,
`LexiconResolver`
terminology adaptation (copy packs own all strings for now).
