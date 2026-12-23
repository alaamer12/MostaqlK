# Telegram Bot — Product & Domain Specification

> **Status:** `canary` (`feat/telegram`)
> **Host:** `apps/telegram` (`MostaqlK.Telegram`, `net10.0` headless exe)
> **Backend:** Platform API v1 on `apps/admin` (`docs/api/API-CONTRACT.md`) — the bot is **Consumer #1**
> **ADR:** [`../decisions/platform-api-and-telegram-bot-architecture.md`](../decisions/platform-api-and-telegram-bot-architecture.md)
> **Execution spec:** `telegram-bot-plan.md` (repo root)

## 1. Product Intent

A minimal, notification-only Telegram surface for MostaqlK. A subscriber opens the bot once, picks
the freelance platforms (Mostaql, Nafezly — discovered dynamically, never hardcoded) and the
categories they care about, and thereafter receives **one message per newly enriched project**:
title + a short excerpt of the description + a link. No feed browsing, no bidding, no account
system — chat_id + preferences are the entire identity for v1.

Non-goals for v1: webhook mode (long polling only), user-account linking, payments, digest
scheduling beyond burst batching, group chats as a first-class surface (DMs only).

## 2. Command Map

| Command | Behavior | States affected |
|---|---|---|
| `/start` | Begin or resume onboarding; unknown chat → create subscriber row (`onboarding`) unless `telegram.new_signups` is OFF (then `TG-008` notice). | `onboarding` |
| `/prefs` | Re-open the preferences editor at the `sources` step (existing selections pre-checked). | → `onboarding` steps, then `active` on confirm |
| `/lang` | Show language picker (`ar` / `en`); selection persists on `telegram_subscribers.language_tag`. | — |
| `/pause` | `active → paused`; delivery suppressed, sync continues. | `paused` |
| `/resume` | `paused → active`; pending ledger rows drain on next dispatch cycle. | `active` |
| `/stop` | `active|paused → blocked`-equivalent teardown: subscriber row deleted (cascade clears prefs + ledger). Confirmation prompt first. | deleted |
| `/help` | Localized command summary. | — |
| unknown | `TG-010` localized "unrecognized command" reply with `/help` hint. | — |

All commands work via both slash-commands and the `🎛 Preferences` / inline-keyboard callbacks
(edit-in-place: the bot edits its previous message rather than spamming new ones — Telegram-native
feel per `/native`).

## 3. Onboarding State Machine

Pure functional core: `OnboardingStateMachine` maps `(SubscriberSnapshot, BotInput) →
(SubscriberSnapshot, IReadOnlyList<BotAction>)`. No I/O, no `Telegram.Bot` types — fully unit
testable.

```mermaid
stateDiagram-v2
    [*] --> sources: /start (new chat)
    sources --> categories: ≥1 source selected + confirm
    categories --> confirm: ≥0 categories selected + confirm
    confirm --> active: confirm
    active --> sources: /prefs
    paused --> active: /resume
    active --> paused: /pause
    onboarding --> [*]: /stop
```

- **`sources` step:** multi-select inline keyboard built from `GET /api/v1/sources` (cached,
  `ETag`/`304`). Empty selection cannot advance.
- **`categories` step:** multi-select from `GET /api/v1/categories` localized by the subscriber's
  `language_tag`. **Empty selection = all categories** (documented in copy).
- **`confirm` step:** summary card (chosen sources + categories) → `active`.

Callback data budget: every `TelegramCallbackData` ≤ **64 UTF-8 bytes** (brand-enforced) —
callbacks encode step + compact token, never payloads.

## 4. Notification Pipeline

```text
FeedBroadcastHostedService (poll interval, configurable)
  └─ SyncFeedAndEnqueueUseCase
       GET /api/v1/projects?maxPageSize=100&pageToken=…  (cursor in telegram_feed_cursors)
       → match each project vs active subscribers (ProjectMatchPolicy)
       → telegram_cached_projects (+ skills) upsert ONCE per project (3NF)
       → telegram_delivery_ledger INSERT OR IGNORE per (chat, project)
       → cursor save — all in ONE SQLite transaction
  └─ DispatchDeliveriesUseCase
       claim due ledger rows → format per subscriber language/lexicon
       → pace via DeliverySchedulerPolicy (30/s global, 1/s per chat, Retry-After + Jitter)
       → TelegramBotAdapter send → ledger sent/failed_retryable/failed_permanent
```

- **Matching (`ProjectMatchPolicy`, pure):** subscriber matches when project `sourceId` ∈
  `telegram_subscriber_sources` AND (`categories` empty OR project `categorySlug` ∈
  `telegram_subscriber_categories`). Unknown/absent `categorySlug` matches only the empty-set
  ("all") preference.
- **Idempotency:** `(chat_id, source_id, site_project_id)` ledger PK + `INSERT OR IGNORE` ⇒ a
  crash between send and ledger update replays at most one duplicate, and the `sent` row blocks
  re-enqueue. `TG-E2E-03` proves zero duplicates across a mid-batch fault.
- **`/fc` degradation:** per-field `CapabilityEvaluator` verdicts — `Full` renders the value (or
  `Placeholder` `"—"` when the listing omitted it), `Partial` renders with a caveat, `Unavailable`
  **omits the line entirely** (never `"0"`, never `"—"`).
- **`/ff` chokepoints:** flags evaluated once per use case, passed down — never scattered.

## 5. Message Templates (Bugfree notation profiles)

`TelegramMessageProfile` owns the profile table; `TelegramMessageFormatter` renders HTML parse-mode
with progressive truncation guaranteeing **valid balanced HTML ≤ 4096 UTF-16 code units**.

| Profile | Used by | Shape |
|---|---|---|
| `standard_card` | `telegram.digest_batching = false` (default) | One message per project: title (bold), source+category line, budget (BiDi-isolated `⁨…⁩`, `CurrencyPlacement`-aware), proposal count, `N`-sentence description excerpt, "View project" inline button. |
| `compact_alert` | rate-pressure fallback | Title + link button only. |
| `digest_item` | `telegram.digest_batching = true` | Burst collapse: header + numbered items, one message per sync batch per chat. |

Localization: `ITelegramCopyPack` keyed by `LanguageTag` with BCP-47 fallback (`ar-EG → ar → en`);
`BuiltInTelegramCopyPacks` ships `ar` + `en`. Arabic plurals via `LexicalNumericRule`
(1 / 2 / 3–10 / 11+). `LexiconResolver` picks **native** marketplace terms on single-source cards
and **neutral** terms in multi-source onboarding/digest headers.

Wire safety: all user/source text passes `TelegramHtmlEscaper` (`& < >` + BiDi isolate
`\u2068…\u2069`); `SentenceExcerptExtractor` is total over null/empty/HTML-dirty input, preserves
decimals (`$12.50`), splits on `.`, `؟`, `!`, newlines.

## 6. Rate Limits & Retry Policy

| Limit | Value | Enforcement |
|---|---|---|
| Telegram global | 30 msg/s | `DeliverySchedulerPolicy` token pacing |
| Telegram per-chat | 1 msg/s | same |
| `Retry-After` | integer seconds honored | `TG-002` → `failed_retryable`, `next_retry_at_utc = now + seconds` |
| Platform API client retries | 10% budget of recent traffic | `PlatformApiHttpClient` halt amplification |
| API `429`/`503`/`408`/`425` | always retriable | + `Jitter` non-additive backoff |
| API `400`/`401`/`403`/`404`/`405`/`412` | never auto-retry | surfaced as `TG-005`/`TG-006` |

## 7. Feature Flags (`/ff` — `lite` tier)

| Key | Constant | Type | Default | Chokepoint | OFF behavior |
|---|---|---|---|---|---|
| `platform.api_v1` | `FeatureFlags.PlatformApiV1` | ops | `true` | API group filter (admin) | `404` RFC 9457 — OFF looks nonexistent; bot logs `TG-005`, cursor intact |
| `telegram.bot_delivery` | `FeatureFlags.TelegramBotDelivery` | ops | `true` | `DispatchDeliveriesUseCase` | 0 sends; sync + ledger continue; backlog drains on re-enable |
| `telegram.new_signups` | `FeatureFlags.TelegramNewSignups` | ops | `true` | `HandleTelegramUpdateUseCase` | unknown `/start` → `TG-008` paused notice; existing subscribers unaffected |
| `telegram.digest_batching` | `FeatureFlags.TelegramDigestBatching` | release | `false` | `DispatchDeliveriesUseCase` | OFF: `standard_card` per project; ON: `digest_item` bursts |
| `telegram.webhook_mode` | `FeatureFlags.TelegramWebhookMode` | release | `false` | `Program.cs` transport select | OFF: long polling; ON: signed webhook (Phase 6) |

Env overrides follow `MOSTAQLK_FF_<KEY>` convention; settings key `ff_<key>`.

## 8. Error Codes (`TelegramErrors.cs` — `TG` domain)

| Code | Meaning | Contract |
|---|---|---|
| `TG-001` | Invalid/oversized callback data | `Result<T>` to caller |
| `TG-002` | Telegram `429` rate limit | `failed_retryable` + `Retry-After` |
| `TG-003` | Telegram `403` bot blocked | `failed_permanent`; subscriber → `blocked` |
| `TG-004` | Platform API transient/timeout/5xx | retriable per matrix |
| `TG-005` | Platform API `404` (`platform.api_v1` OFF) | logged, cursor intact |
| `TG-006` | Platform API `400` (bad token/schema drift) | never retried; operator alert |
| `TG-007` | Rendered message >4096 UTF-16 | truncation ladder engages |
| `TG-008` | Signups paused (`telegram.new_signups` OFF) | user-facing notice |
| `TG-009` | SQLite busy/write error | `DbWriteContext` retry then `Result` error |
| `TG-010` | Unrecognized command | localized reply |

Startup config/schema faults `Throw`; all expected transport/HTTP/validation/SQLite errors return
`Result<T>`; loop-level aggregate faults ride `BatchResult<T>`; telemetry-only paths are tagged
`[NeitherContract]`/`[ErrorOutcome]`. `OperationCanceledException` is never caught.

## 9. Persistence (`telegram.sv{N}.db` — `TelegramBotSchemaModule`)

`DbWriteContext` + `WritePolicies` (`WAL`, `foreign_keys=ON`, `busy_timeout=5000`,
`synchronous=NORMAL`); UTC ISO-8601 `"O"` timestamps; zero `datetime('now')`.

Tables: `telegram_subscribers` (chat_id PK, display_name, language_tag, state
`onboarding|active|paused|blocked`, onboarding_step, row_version, timestamps) ·
`telegram_subscriber_sources` · `telegram_subscriber_categories` · `telegram_cached_projects` ·
`telegram_cached_project_skills` · `telegram_delivery_ledger` (PK `(chat_id, source_id,
site_project_id)`, status `pending|sent|failed_retryable|failed_permanent`) ·
`telegram_feed_cursors`.

## 10. Configuration (`TelegramBotOptions` — fail-fast 3-bucket)

| Variable | Purpose |
|---|---|
| `MOSTAQLK_TG_BOT_TOKEN` | Bot API token (secret; `.env.example` template only) |
| `MOSTAQLK_TG_PLATFORM_API_URL` | e.g. `https://admin.example.com/api/v1` |
| `MOSTAQLK_TG_API_KEY` | Consumer key (`projects:read`, `sources:read`) |
| `MOSTAQLK_TG_DATA_ROOT` | `telegram.sv{N}.db` root |
| `MOSTAQLK_TG_POLL_INTERVAL_SECONDS` | feed/dispatch cadence |
| `MOSTAQLK_TG_CHANNEL` | `canary`/`stable` identity suffix |
| `MOSTAQLK_FF_*` | flag overrides |

## 11. Verification Surface

Ring 1 pure-core unit tests · Ring 2 real-engine SQLite tests · `H1`–`H6` hostile suites against
`WebApplicationFactory` + real temp `admin_live.db` · `TG-E2E-01`..`TG-E2E-16` headless bot suite
(contract-verified `FakeTelegramTransport`, zero live Telegram calls). See
`telegram-bot-plan.md` §7 for the full matrix.
