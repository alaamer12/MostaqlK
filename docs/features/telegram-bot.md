# Telegram Bot — Product & Domain Specification

> **Status:** `canary` (`feat/telegram`)
> **Host:** `apps/telegram` (`MostaqlK.Telegram`, `net11.0` headless exe)
> **Backend:** Platform API v1 on `apps/admin` (`docs/api/API-CONTRACT.md`) —
> the bot is **Consumer #1**
> **ADR:**
> [`../decisions/platform-api-and-telegram-bot-architecture.md`](../decisions/platform-api-and-telegram-bot-architecture.md)
> **Execution spec:** `telegram-bot-plan.md` (repo root)

## 1. Product Intent

A minimal, notification-only Telegram surface for MostaqlK. A subscriber opens
the bot once, picks
the freelance platforms (Mostaql, Nafezly — discovered dynamically, never
hardcoded) and the
categories they care about, and thereafter receives **one message per newly
enriched project**:
title + a short excerpt of the description + a link. No feed browsing, no
bidding, no account
system — chat_id + preferences are the entire identity for v1.

Non-goals for v1: webhook mode (long polling only), user-account linking,
payments, digest
scheduling beyond burst batching, group chats as a first-class surface (DMs
only).

## 2. Command Map

| Command   | Behavior                                                                                                                                                                                                                                                                                                                                                                                                              | States affected                                |
| --------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------- |
| `/start`  | Begin or resume onboarding; unknown chat → create subscriber row (`onboarding`) unless `telegram.new_signups` is OFF (then `TG-008` notice).                                                                                                                                                                                                                                                                          | `onboarding`                                   |
| `/prefs`  | Re-open the preferences editor at the `sources` step (existing selections pre-checked).                                                                                                                                                                                                                                                                                                                               | → `onboarding` steps, then `active` on confirm |
| `/lang`   | Show language picker (`ar` / `en`); selection persists on `telegram_subscribers.language_tag`.                                                                                                                                                                                                                                                                                                                        | —                                              |
| `/pause`  | `active → paused`; delivery suppressed, sync continues.                                                                                                                                                                                                                                                                                                                                                               | `paused`                                       |
| `/resume` | `paused → active`; pending ledger rows drain on next dispatch cycle.                                                                                                                                                                                                                                                                                                                                                  | `active`                                       |
| `/stop`   | Reset to `onboarding`/`sources` with prefs cleared + localized notice. The subscriber row is kept (reused on next `/start`); delivery stops because state ≠ `active`.                                                                                                                                                                                                                                                 | `onboarding`                                   |
| `/filter` | `telegram.saved_queries` ON only: sets `pending_input='query'` and prompts for a pasted projects URL or bare query. The next plain-text message is forwarded verbatim to `POST /api/v1/queries` (admin canonicalizes + live-validates); success links `telegram_subscriber_queries` and bumps the admin-side subscriber count. `tg:cancelq` cancels; any other command/callback consumes pending without registering. | —                                              |
| `/help`   | Localized command summary.                                                                                                                                                                                                                                                                                                                                                                                            | —                                              |
| unknown   | `TG-010` localized "unrecognized command" reply with `/help` hint.                                                                                                                                                                                                                                                                                                                                                    | —                                              |

All commands work via slash-commands; onboarding steps additionally work via
inline-keyboard
callbacks (`tg:src:*`, `tg:cat:*`, `tg:next`, `tg:ok`, `tg:restart`,
`tg:lang:*` — every payload
≤ 64 UTF-8 bytes, brand-enforced). `BotActionKind.EditMessage` exists on the
transport seam for
future edit-in-place UX; the current state machine emits `SendMessage` actions
only.

## 3. Onboarding State Machine

Pure functional core: `OnboardingStateMachine` maps
`(SubscriberSnapshot, BotInput) →
(SubscriberSnapshot,
IReadOnlyList<BotAction>)`. No I/O, no `Telegram.Bot` types — fully unit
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

- **`sources` step:** multi-select inline keyboard built from
  `GET /api/v1/sources` (cached,
  `ETag`/`304`). Selection may be empty — `ProjectMatchPolicy` treats an empty
  source set as
  "all sources" (same wildcard semantics as categories).
- **`categories` step:** multi-select from `GET /api/v1/skills` — the feed's
  actual skill-name
  vocabulary, so every pickable value can match a project (`/categories` facet
  slugs never
  appear in project skills). Callbacks carry the vocabulary **ordinal**
  (`tg:cat:{i}`), not the
  name — skill names are unbounded UTF-8 and would exceed the 64-byte callback
  cap. **Empty
  selection = all categories** (documented in copy).
- **`confirm` step:** summary card (chosen sources + categories) → `active`.

Callback data budget: every `TelegramCallbackData` ≤ **64 UTF-8 bytes**
(brand-enforced) —
callbacks encode step + compact token, never payloads (`cat:` carries a
vocabulary ordinal,
resolved against the freshly fetched `/skills` list; `tg:cancelq` cancels a
pending query
input). Query text never travels on the callback channel — it arrives as a
plain message and
is persisted on `telegram_subscribers.pending_input` until consumed.

## 4. Notification Pipeline

```text
TelegramPollingService (long-poll loop, MOSTAQLK_TG_POLL_INTERVAL_SECONDS)
  └─ BotCommandService.HandleUpdateAsync
       load subscriber snapshot → OnboardingStateMachine.Reduce (pure)
       → persist snapshot → execute BotActions over ITelegramTransport
FeedSyncBackgroundService (MOSTAQLK_TG feed cadence)
  └─ FeedSyncService
       GET /api/v1/projects?maxPageSize=100&pageToken=…  (cursor in telegram_feed_cursors)
       → match each project vs subscribers (ProjectMatchPolicy)
       → telegram_cached_projects (+ skills) upsert per project (3NF)
       → telegram_delivery_ledger INSERT OR IGNORE per (chat, project)
       → cursor saved per page — crash-safe: replays re-enqueue nothing (ledger PK)
DeliveryBackgroundService (MOSTAQLK_TG delivery cadence)
  └─ DeliveryWorkerService.DispatchDueAsync
       telegram.bot_delivery flag gate → claim due ledger rows (claim lease:
       next_retry_at_utc = now + ClaimLease hides in-flight rows from the next cycle)
       → /fc field support per source (CapabilityFieldSupportResolver)
       → format per subscriber language (TelegramMessageFormatter)
       → pace via DeliverySchedulerPolicy (30/s global, 1/s per chat)
       → TelegramBotAdapter send → ledger sent/failed_retryable/failed_permanent
```

- **Matching (`ProjectMatchPolicy`, pure):** subscriber must be `active`; empty
  `Sources` =
  all sources, otherwise project `sourceId` ∈ `telegram_subscriber_sources`;
  empty `Categories`
  = all categories, otherwise project `categorySlug` OR any project skill
  equals a wanted
  category — wanted values are `/skills` vocabulary names, i.e. the same
  namespace project
  skills live in (ordinal-ignore-case).
- **Idempotency:** `(chat_id, source_id, site_project_id)` ledger PK +
  `INSERT OR IGNORE` ⇒ a
  crash between send and ledger update replays at most one duplicate, and the
  `sent` row blocks
  re-enqueue. Claims additionally stamp a lease
  (`DeliverySchedulerPolicy.ClaimLease`) into
  `next_retry_at_utc`, so an in-flight row cannot be re-claimed by the next
  dispatch cycle —
  a mid-batch crash self-heals when the lease expires. `TG-E2E-03` proves zero
  duplicates
  across a mid-batch fault.
- **Saved searches (`/filter`, `telegram.saved_queries`):** the bot forwards
  the pasted
  URL/query verbatim to `POST /api/v1/queries` — the admin owns all query
  grammar
  (canonicalization, dedup hash, SSRF host guard). Validation is async
  admin-side: a new
  query answers `202 { status: "validating" }` while the live ping runs
  off-request (it can
  queue minutes behind the source's rate gate), so the bot sends a "verifying"
  notice and
  re-POSTs every ~4 s with a **fresh `Idempotency-Key` per attempt** (a reused
  key replays
  the cached 202 forever) for up to 5 min. On `200` the bot links
  `(chat_id, query_id)` in
  `telegram_subscriber_queries` and calls
  `POST /api/v1/queries/{id}/subscribers` `+1`
  **only when the link is new** (re-saves never double-count); a failed adjust
  rolls the
  local link back. Caps: 10 queries/subscriber.
- **Query-attributed alerts (P2):** `FeedSyncService` runs a second lane beside
  the global
  feed — for every distinct `query_id` in `telegram_subscriber_queries` (active
  subscribers only) it pages `GET /api/v1/queries/{id}/projects` under its own
  cursor
  (`feed_name = "query:{id}"`, so query and global cursors never interfere) and
  enqueues
  via `IDeliveryLedgerRepository.EnqueueQueryMatchesAsync`, which resolves
  recipients by
  query membership rather than source/skill prefs — the saved query IS the
  filter.
  Dedup is unchanged: the same `(chat_id, source_id, site_project_id)` ledger
  PK means a
  project alerting through both lanes sends once. Flag-off skips the query lane
  entirely.
- **`/fc` degradation:** `CapabilityFieldSupportResolver` maps each
  `TelegramProjectField` to a
  `CapabilityCatalog` id (`TelegramFieldCapabilities` — single-origin
  field→capability map in
  the Application layer) and evaluates the
  source's `CapabilityManifest` via `CapabilityEvaluator`: `Full` renders the
  value (or `"—"`
  when the listing omitted it), `Partial` renders with a caveat, `Unavailable`
  **omits the line
  entirely** (never `"0"`, never `"—"`).
- **`/ff` chokepoints:** `IFeatureFlagEvaluator(FeatureSurface.TelegramBot)` is
  injected once;
  `telegram.new_signups` gates first contact in `BotCommandService`,
  `telegram.bot_delivery`
  gates `DispatchDueAsync` — evaluated once per use case, never scattered.

## 5. Message Templates (Bugfree notation profiles)

`TelegramMessageProfile` owns the profile table; `TelegramMessageFormatter`
renders HTML parse-mode
with progressive truncation guaranteeing **valid balanced HTML ≤ 4096 UTF-16
code units**.

| Profile        | Used by                                 | Shape                                                                                                                                                                |
| -------------- | --------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `StandardCard` | every dispatch today                    | One message per project: title (bold), source+category line, budget (BiDi-isolated), proposal count, `N`-sentence description excerpt, "Open project" inline button. |
| `CompactAlert` | reserved fallback                       | Title + link button only (rendered when the standard card cannot fit even after truncation).                                                                         |
| `DigestItem`   | reserved for `telegram.digest_batching` | Burst-collapse item; digest assembly is deferred — the flag is declared but has no consumer yet.                                                                     |

Localization: `ITelegramCopyPack` keyed by `LanguageTag` with BCP-47 fallback
(`ar-EG → ar → en`);
`BuiltInTelegramCopyPacks` ships `ar` + `en` and resolves the pack **per
subscriber** inside
`BotCommandService`/`DeliveryWorkerService`.
`LexiconResolver`/`LanguageDictionaryService`
integration and `LexicalNumericRule` plurals are **deferred** — copy packs
currently own all
user-visible strings.

Wire safety: all user/source text passes `TelegramHtmlEscaper` (`& < >` + BiDi
isolate
`\u2068…\u2069`); `SentenceExcerptExtractor` is total over
null/empty/HTML-dirty input, preserves
decimals (`$12.50`), splits on `.`, `؟`, `!`, newlines.

## 6. Rate Limits & Retry Policy

| Limit                       | Value                                                    | Enforcement                                                                    |
| --------------------------- | -------------------------------------------------------- | ------------------------------------------------------------------------------ |
| Telegram global             | 30 msg/s                                                 | `DeliverySchedulerPolicy` token pacing                                         |
| Telegram per-chat           | 1 msg/s                                                  | same                                                                           |
| `Retry-After`               | integer seconds honored                                  | `TG-002` → `failed_retryable`, `next_retry_at_utc = now + seconds`             |
| Platform API client retries | 429/503/408/425 retriable, 400/401/403/404/405/412 never | `PlatformApiHttpClient` + `Jitter` non-additive backoff; `Retry-After` honored |

## 7. Feature Flags (`/ff` — `lite` tier)

| Key                        | Constant                              | Type    | Default | Chokepoint                                                                                            | OFF behavior                                                                                                   |
| -------------------------- | ------------------------------------- | ------- | ------- | ----------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------- |
| `platform.api_v1`          | `FeatureFlags.PlatformApiV1`          | ops     | `true`  | API group filter (admin)                                                                              | `404` RFC 9457 — OFF looks nonexistent; bot logs `TG-005`, cursor intact                                       |
| `telegram.bot_delivery`    | `FeatureFlags.TelegramBotDelivery`    | ops     | `true`  | `DeliveryWorkerService.DispatchDueAsync`                                                              | 0 sends; sync + ledger continue; backlog drains on re-enable                                                   |
| `telegram.new_signups`     | `FeatureFlags.TelegramNewSignups`     | ops     | `true`  | `BotCommandService.HandleUpdateAsync`                                                                 | first contact → `SignupsPaused` notice, no row created; existing subscribers unaffected                        |
| `telegram.digest_batching` | `FeatureFlags.TelegramDigestBatching` | release | `false` | **declared — consumer deferred**                                                                      | digest burst assembly not yet implemented                                                                      |
| `telegram.webhook_mode`    | `FeatureFlags.TelegramWebhookMode`    | release | `false` | **declared — consumer deferred**                                                                      | long polling only until webhook phase                                                                          |
| `telegram.saved_queries`   | `FeatureFlags.TelegramSavedQueries`   | release | `false` | `BotCommandService.HandleUpdateAsync` (`/filter` → `Unknown` when OFF) + `FeedSyncService` query lane | registration, `pending_input` capture, AND per-query feed sync/alerts all disabled; menu still lists `/filter` |

Env overrides follow `MOSTAQLK_FF_<KEY>` convention; settings key `ff_<key>`.

## 8. Error Codes (`TelegramErrors.cs` — `TG` domain)

| Code     | Meaning                                                                             | Contract                                                                     |
| -------- | ----------------------------------------------------------------------------------- | ---------------------------------------------------------------------------- |
| `TG-001` | Invalid/oversized callback data                                                     | `Result<T>` to caller                                                        |
| `TG-002` | Telegram `429` rate limit                                                           | `failed_retryable` + `Retry-After`                                           |
| `TG-003` | Telegram `403` bot blocked                                                          | `failed_permanent`; subscriber → `blocked`                                   |
| `TG-004` | Platform API transient/timeout/5xx                                                  | retriable per matrix                                                         |
| `TG-005` | Platform API `404` (`platform.api_v1` OFF)                                          | logged, cursor intact                                                        |
| `TG-006` | Platform API `400` (bad token/schema drift)                                         | never retried; operator alert                                                |
| `TG-007` | Rendered message >4096 UTF-16                                                       | truncation ladder engages                                                    |
| `TG-008` | Signups paused (`telegram.new_signups` OFF)                                         | user-facing notice                                                           |
| `TG-009` | SQLite busy/write error                                                             | `DbWriteContext` retry then `Result` error                                   |
| `TG-010` | Unrecognized command                                                                | localized reply                                                              |
| `TG-011` | Telegram Bot API transport transient (timeout/network/non-API exception)            | retriable per matrix                                                         |
| `TG-012` | Platform API `422` — the source's live listing rejected the saved query (`API-016`) | user-facing "fix the URL/params" copy; pending consumed, retry via `/filter` |

Transport seams return bespoke records — `TelegramTransportResult<T>`
(send/edit) and
`PlatformApiResult<T>` (feed/sources/categories) — because `Result<T>` cannot
carry
`RetryAfterSeconds`; both wrap a `DomainError` built by `TelegramErrors`
factories (never a
thrown exception, never a stringly code). Loop-level faults ride
`[ErrorOutcome]`/
`[NeitherContract]` tags per the error-handling contract;
`OperationCanceledException` is never
caught.

## 9. Persistence (`telegram.sv{N}.db` — `TelegramBotSchemaModule`)

`telegram.sv{N}.db` is opened through the shared `SqliteConnectionFactory` +
`TelegramBotSchemaModule` (`telegram.bot` schema module, `ISchemaModule` runner
— same mechanism
as admin). UTC ISO-8601 `"O"` timestamps; zero `datetime('now')`.

Tables: `telegram_subscribers` (chat_id PK, display_name, language_tag, state
`onboarding|active|paused|blocked`, onboarding_step, pending_input `NULL|query`,
row_version, timestamps) · `telegram_subscriber_sources` ·
`telegram_subscriber_categories` ·
`telegram_subscriber_queries` (PK `(chat_id, query_id)`, FK→subscribers CASCADE;
`query_id`/`source_id`/`query_text` link a chat to admin-side saved searches —
query alerts
bypass source/category prefs since the query IS the filter) ·
`telegram_cached_projects` · `telegram_cached_project_skills` ·
`telegram_delivery_ledger`
(PK `(chat_id, source_id, site_project_id)`, status
`pending|sent|failed_retryable|failed_permanent`) ·
`telegram_feed_cursors`. Enum↔TEXT mapping lives once in `SubscriberStateCodec`.
Schema: `telegram.sv2` adds `pending_input` + `telegram_subscriber_queries`.

## 10. Configuration (`TelegramEnvironment` seam — boot-validated)

All `MOSTAQLK_TG_*` reads live in
`apps/telegram/Configuration/TelegramEnvironment.cs` —
the single seam (enforced by the `TelegramEnvSeamGate` ParserTests rule).
Precedence:
**process environment > `apps/telegram/.env` > defaults**. `.env` is
auto-loaded at boot
(copy `.env.example` → `.env`); `MOSTAQLK_FF_*` overrides are owned by
`FeatureFlagEvaluator`, not this seam.

| Variable                            | Bound to                              | Purpose                                                                                                           |
| ----------------------------------- | ------------------------------------- | ----------------------------------------------------------------------------------------------------------------- |
| `MOSTAQLK_TG_BOT_TOKEN`             | `TelegramOptions.BotToken`            | Bot API token (secret; **required**, boot fails without it)                                                       |
| `MOSTAQLK_TG_PLATFORM_API_URL`      | `TelegramOptions.PlatformApiUrl`      | Platform API v1 base (absolute http(s); default `http://localhost:5000`)                                          |
| `MOSTAQLK_TG_API_KEY`               | `TelegramOptions.ApiKey`              | Consumer key (`projects:read`, `sources:read`, `queries:write` when `telegram.saved_queries` is on; **required**) |
| `MOSTAQLK_TG_DATA_ROOT`             | `TelegramOptions.DataRoot`            | `telegram.sv1.db` root (default `<contentRoot>/data`)                                                             |
| `MOSTAQLK_TG_POLL_INTERVAL_SECONDS` | `TelegramOptions.PollIntervalSeconds` | GetUpdates long-poll timeout (default 30)                                                                         |
| `MOSTAQLK_TG_FEED_FILTER`           | `TelegramOptions.FeedFilter`          | Optional hermetic feed filter forwarded to `GET /api/v1/projects`                                                 |
| `MOSTAQLK_FF_*`                     | `FeatureFlagEvaluator` env layer      | flag overrides (`MOSTAQLK_FF_TELEGRAM_*`, `MOSTAQLK_FF_PLATFORM_API_V1`)                                          |

Boot validation is eager and fail-fast: missing `BOT_TOKEN`/`API_KEY` or a
non-absolute
`PLATFORM_API_URL` throws at startup naming the missing variables (never their
values).

Fixed cadence/bounds (code constants, not env): feed sync 60 s, delivery drain
1 s,
`MaxFeedPagesPerCycle=10`, `DeliveryBatchSize=50`.

## 11. Verification Surface

Shipped verification: Ring 1 pure-core unit tests, Ring 2 real-engine SQLite
tests, an
application flow suite (fake transport + fake Platform API + real
`telegram.sv1.db`),
and `FaultInjectionTests` (hostile Platform API statuses/network faults,
kill-switch
drains, transport failures, crafted-callback rejection) — **all green** (see
`apps/telegram/tests/` for the live count).

Live E2E lane (shipped): `tools/e2e-telegram.ps1` orchestrates three processes
— the
admin host ingesting mostaql/nafezly for real,
`apps/telegram/tools/TelegramBotApiEmulator`
(a zero-auth local Bot API with `/__control/*` inspection endpoints), and the
real
`MostaqlK.Telegram` host pointed at it via `MOSTAQLK_TG_BOT_API_URL`. The
`TelegramBotLiveTests` live-lane test waits for the Platform API feed to carry
BOTH
sites (`/api/v1/sources` only advertises sources with enriched rows, and
enrichment is
backlog-paced), drives `/start` → all-sources → all-skills → confirm against the
emulator, and asserts a `sent` row per subscribed source in
`telegram_delivery_ledger`.
Requires `MOSTAQLK_LIVE_INGESTION=1`; expect ~10–20 min end to end.
