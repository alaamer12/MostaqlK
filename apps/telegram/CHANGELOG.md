# Changelog — MostaqlK.Telegram

All notable changes to the Telegram bot host. Format follows SemVer; history
per release.

## [Unreleased]

### Added

- Unified flow kernel & RFC 9111 HTTP caching (ADR-0024 v2.1): migrated
  `DeliveryWorkerService` onto `FlowExecutionKernel` / persistent 30 msg/s
  `GcraValve` + per-chat 1 msg/s pacing (bounded LRU `10_000`), eliminated N+1
  open-reader writes in `SqliteBotStores` via `SqliteWriteBarrier`
  (`BEGIN IMMEDIATE`), parallelized `FeedSyncService` (`MaxQuerySyncConcurrency = 4`),
  wired `InternalApiHttpClientBuilder.AddMostaqlKInternalApiPipeline()` (Polly v8
  + `Meziantou.Framework.Http.Caching`), and removed unbounded manual
  `_etagCache` from `PlatformApiHttpClient`.

### Changed (0.1.1)

- Migrated `MostaqlK.Telegram` and the shared libraries it consumes from .NET
  10 to .NET 11 (`net11.0`, SDK `11.0.101` via `global.json`, Microsoft.*
  packages on the `11.0.x` train).

### Fixed (0.1.1)

- Master plans closure (Wave 5, D5 & W8.5): relocated `ITelegramCopyPack.cs` to
  `Localization/` and `SubscriberStateCodec.cs` to `Infrastructure/Persistence/`;
  enforced zero raw CLR primitives across `Core/`, `Access/`, `Application/`,
  and `FeatureFlags/` under `TypingTiersGate` (D5); consolidated shared helpers
  (`BudgetFormatter`, `Placeholder.Unknown`, `TextTruncator`, `Jitter`,
  `Result<T>`); wired `MarkBlockedAsync` on HTTP 403, `BotCallbackKind.Upgrade`,
  inline URL buttons, per-chat 1 msg/sec pacing, `TimeProvider` injection,
  `CanonicalTimestamp.TryParseUtc`, HTML escaping, Medallion v16 honest labels,
  `304 Not Modified` cache hits, expired-token cursor reset, and `404`
  saved-query preservation.

### Added

- Access-gate rendering (ADR-0021): `TelegramAccessRenderer` maps the typed
  `AccessVerdict` to bot messages — `Hidden`/`Allowed`/`Degraded` stay
  silent (zero-leak), `Forbidden`/`UnsupportedOnHost` render neutral notices
  with no CTA, `RequiresUpgrade`/`QuotaExceeded` carry `tg:upg:*` upgrade
  callbacks (wire format stays codec-owned) that the application layer turns
  into `POST /api/v1/access/upgrade-intents`, and `UnavailableBySource`
  offers `tg:src:*` source-suggestion buttons; bilingual copy-pack strings
  cover both verdict families.
- `/filter` saved-search command behind `telegram.saved_queries` (dark by
  default): sets `pending_input='query'`, the next plain-text message is
  forwarded verbatim to `POST /api/v1/queries` (the admin owns all query
  grammar — canonicalization, dedup, SSRF host guard; validation runs
  async admin-side). A `202 { status: "validating" }` response triggers a
  "verifying" notice plus a re-POST poll every ~4 s with a fresh
  `Idempotency-Key` per attempt (up to 5 min — the live ping can queue
  minutes behind the source's rate gate). On `200` the bot links
  `(chat_id, query_id)` in the new
  `telegram_subscriber_queries` table (schema `telegram.sv2`) and calls
  `POST /api/v1/queries/{id}/subscribers` `+1` only for genuinely new links —
  re-saves never double-count, and a failed adjust rolls the local link back.
  `tg:cancelq` cancels; any other command/callback consumes pending without
  registering. Caps: 10 queries/subscriber.
- Saved-search alert delivery (P2, behind `telegram.saved_queries`):
  `FeedSyncService` now also drains a per-query feed — for every distinct
  `query_id` held by active subscribers it pages
  `GET /api/v1/queries/{id}/projects` (cursor `feed_name = "query:{id}"`,
  independent of the global feed cursor) and enqueues matches through the new
  `IDeliveryLedgerRepository.EnqueueQueryMatchesAsync`, which resolves
  subscribers by `telegram_subscriber_queries` membership. Query-attributed
  alerts bypass source/skill prefs (the saved query IS the filter) while
  still deduping through the same `(chat_id, source_id, site_project_id)`
  ledger key; flag-off skips the whole query lane.
- `/environment` SSOT: `TelegramEnvironment` is now the single env seam —
  auto-loads
  `apps/telegram/.env` (process env wins), reads every `MOSTAQLK_TG_*` variable
  once,
  and validates eagerly at boot (missing `BOT_TOKEN`/`API_KEY` or a
  non-absolute
  `PLATFORM_API_URL` fails startup naming variables, never values).
  `MOSTAQLK_TG_FEED_FILTER`
  is now env-bound. New `TelegramEnvSeamGate` ParserTests rule confines raw env
  access
  to the seam; `TelegramEnvironmentTests` (7 tests) cover parsing, precedence,
  and
  validation.
- Canonical mode: `MOSTAQLK_ENV` resolves the deployment mode (explicit value
  wins;
  unset infers dev from a loopback `PLATFORM_API_URL`, production otherwise;
  invalid
  values fail boot with ENV-003). The mode establishes the ambient
  `EnvironmentContext`
  capability matrix and runs strict `EnvironmentValidator` checks for the
  telegram
  surface — loopback upstreams are forbidden in production. ADR:
  `docs/decisions/environment-ssot.md`.
- Localized command menu: `TelegramBotCommands.Catalog` is the single origin
  for
  command wire names — `CommandMenuRegistrar` publishes it via `setMyCommands`
  at
  startup for the default (en), `ar`, and `en` scopes, with descriptions owned
  by
  `ITelegramCopyPack.CommandDescription`. Clients now show the `/` command
  menu.
- Edit-in-place onboarding: every inline-keyboard step (source/category
  toggles,
  Next, Confirm, Restart, language switch) now emits
  `BotActionKind.EditMessage`,
  so the wizard evolves one message instead of sending a new bubble per tap.
  Edits fall back to a new message when the callback carries no message id.

### Changed

- `BotInput` is fully typed: `BotCommandService` parses the command token and
  decodes the callback payload once at the transport boundary and hands the
  state
  machine `TelegramBotCommand?`/`BotCallback?` — raw strings no longer enter
  Core,
  and the lazy-catalog decision shares the same parsed values.
- Platform API contract fixes (found by the live E2E lane): projects requests
  now
  send `maxPageSize=100&fieldMask=*` — the contract's default field mask
  silently
  stripped `skills`/`categorySlug`/`description`/`budget`, which made category
  matching impossible and degraded alert cards; the subscription vocabulary
  moved
  from `/categories` (canonical query-filter facet slugs that never appear in
  project skills) to the new `/api/v1/skills` endpoint (feed-derived skill
  names —
  matchable by construction); category wire labels now parse the nested
  `labels.{ar,en}` shape; `pageSize` renamed to the contract's `maxPageSize`.
- Category callbacks carry the `/skills` vocabulary ordinal (`tg:cat:{i}`)
  instead
  of the slug — skill names are unbounded UTF-8 and would exceed the 64-byte
  `TelegramCallbackData` cap (which throws at construction, so long names would
  have broken the picker render entirely).
- `MOSTAQLK_TG_BOT_API_URL` env seam: `TelegramBotClientOptions.BaseUrl` lets
  the
  bot poll a local Bot API emulator — the seam the E2E lane uses.
- Live E2E lane: `tools/e2e-telegram.ps1` orchestrates admin (live
  mostaql/nafezly
  ingestion) + `apps/telegram/tools/TelegramBotApiEmulator` (zero-auth Bot API
  with
  `/__control/*`) + the real bot host, then drives `TelegramBotLiveTests` in
  `MostaqlK.E2E` — waits for the feed to carry BOTH sites (sources are only
  advertised once enriched rows exist), runs /start → all-sources → all-skills
  →
  confirm, and asserts a `sent` delivery-ledger row per subscribed source.
  Verified
  live: `(mostaql, …)` and `(nafezly, …)` alerts in the same run.
- `ITelegramTransport.SetMyCommandsAsync` added (adapter maps to Bot API
  `SetMyCommands`); `CapabilityFieldSupportResolver` cache is now a
  `ConcurrentDictionary` (singleton safety).
- `.env` parsing now runs through DotNetEnv (`NoEnvVars` dictionary load — the
  process
  environment is never mutated by the file): gains `export` prefixes, escapes,
  multiline
  and `${VAR}` interpolation, and strict fail-fast parsing with the file path
  in the
  error. The hand-rolled parser is gone.
- `/typing` remediation: branded ids throughout — `TelegramChatId`,
  `TelegramMessageId`,
  `TelegramCallbackData` (64-byte cap), `SourceId`, `LanguageTag`,
  `CanonicalProjectUrl`.
- `/bugfree` remediation: `SubscriberStateCodec` single-origin enum↔TEXT
  mapping,
  `TelegramLanguages` single-origin language conventions,
  `TelegramProjectField` enum
  replaces magic field keys, `TelegramErrors.Code*` constants replace literals.
- `/fc` real wiring: `CapabilityFieldSupportResolver` maps card fields →
  `CapabilityCatalog`
  ids and evaluates per-source `CapabilityManifest` (`sources/*` project refs
  added).
- `/ff` real wiring: `IFeatureFlagEvaluator(FeatureSurface.TelegramBot)` gates
  `telegram.new_signups` (first contact → paused notice, no row) and
  `telegram.bot_delivery` (zero sends, backlog drains on re-enable).
- `/prefs` now preserves existing source/category selections (pre-checked) and
  works from
  `paused` too; `/lang` emits a real ar/en inline keyboard; copy pack resolves
  per subscriber
  language; crafted source/category callbacks are validated against the live
  catalog.
- Hardening: surrogate-pair-safe 4096 UTF-16 truncation, depth-checked
  balanced-HTML gate,
  `row_version` increments on subscriber upsert, catalog loads await properly.
- `FaultInjectionTests`: hostile Platform API statuses/network faults → typed
  TG errors,
  cursor preservation on sync failure, `/ff` kill-switch on/off drains,
  Telegram 403-blocked and
  attempt-exhaustion permanent outcomes, transport-throw propagation,
  crafted-callback rejection,
  emoji-boundary truncation safety.

### Changed (architecture pass)

- Typed dispatch end-to-end: `TelegramBotCommands` parses inbound tokens into a
  closed
  `TelegramBotCommand` enum (case-insensitive, `/cmd@BotUsername` suffix
  handled) and
  `TelegramCallbackCodec` is the single origin for the `tg:*` callback wire
  format, decoding to
  typed `BotCallback(kind, arg)`. `OnboardingStateMachine` switches on enums
  only — no stringly
  `StartsWith`/`TrimStart` parsing remains in Core.
- Platform API catalog (sources + categories) is fetched lazily — only for
  inputs that can
  actually reach a picker (`/start`, active `/prefs`, source/category/restart
  callbacks, `next`
  on the sources step). `/help`, `/lang`, plain text and confirm/lang callbacks
  cost zero API
  calls.
- Dead surface removed: `BotActionKind.AnswerCallback`,
  `BotAction.ReplyToMessageId`, duplicate
  `[ErrorOutcome]` on the polling loop.

### Fixed

- Delivery claim lease: `ClaimDueAsync` stamped claimed rows `status='pending'`
  with
  `next_retry_at_utc` untouched while the due-check ignored `next_retry` for
  pending
  rows — every 1s dispatch cycle re-claimed rows still being sent, producing
  duplicate
  alerts and inflated `attempt_count`. Claims now lease the row for
  `DeliverySchedulerPolicy.ClaimLease` (2 min); outcome writers overwrite it,
  and a
  mid-batch crash self-heals on lease expiry.
- Telegram transport failures (timeout/network/non-API exceptions) now map to
  the new
  `TG-011` code instead of `TG-004` ("Platform API unavailable" — wrong
  surface).
- `TelegramBotAdapter.GetUpdatesAsync` no longer swallows transport failures
  into an empty
  batch — errors propagate to `TelegramPollingService`, which logs and retries.
  Previously a
  revoked token or network outage polled silently forever with no diagnostics.
- `AnswerCallbackAsync` is labeled `ErrorOutcome.Ignored` (it is a deliberate
  cosmetic swallow)
  and `OperationCanceledException` is no longer converted into a TG-004 failure
  on send/edit.
- Adversarial audit hardening: malformed Platform API JSON now returns typed
  transient
  `PlatformApiResult` errors instead of throwing `JsonException` into the
  update/sync
  loops; API payloads are capped and UTF-16-sanitized at ingress; Retry-After
  hints and
  attempt counts are clamped; the message formatter truncates per-field under
  the
  4096-char budget with balanced-HTML and surrogate-safe guarantees (the
  compact floor
  can no longer slice mid-tag); `SentenceExcerptExtractor` never splits
  surrogate pairs;
  SQLite write boundaries sanitize unpaired surrogates via the single-origin
  `Utf16Text`/`StorageText` helpers; saved-query feeds are bounded per sync
  cycle and
  fair-ordered; repeated/garbage page tokens cannot loop `FeedSyncService`
  forever.
- URL brands (`CanonicalProjectUrl`, `ProjectUrl`, `HttpUrl`) now reject
  unpaired
  UTF-16 surrogates at creation — `Uri.TryCreate` accepted them, but SQLite's
  UTF-8
  binding silently rewrote them, breaking cached-project round-trips.

### Changed (analyzer burn-down)

- Repo-wide warning sweep to zero: SQLite stores use
  `BeginTransactionAsync`/`CommitAsync`/
  `IsDBNullAsync`, dynamic table/column SQL is replaced by literal statements
  at call sites,
  `DateTimeOffset.TryParse` is invariant-culture, `MapFailureAsync` is
  synchronous, and dead
  formatter parameters (`copy`/`languageTag`/`label`) are removed. No behavior
  change.

## [0.1.0] — 2026-12-23

### Added (0)

- `apps/telegram` headless bot host (`net10.0`, `Telegram.Bot` 22.10.5.1):
  long-polling
  update loop, onboarding wizard (sources → categories → confirm), `/start`
  `/prefs`
  `/pause` `/resume` `/lang` `/stop` `/help` commands, Arabic + English copy
  packs.
- Ring-1 pure Core: `OnboardingStateMachine`, `ProjectMatchPolicy`,
  `DeliverySchedulerPolicy` (30 msg/s global, 1 msg/s per chat,
  Retry-After-aware
  backoff), `TelegramMessageFormatter` (4096 UTF-16 cap, balanced HTML, BiDi
  isolates,
  /fc field degradation), `SentenceExcerptExtractor`, `TelegramHtmlEscaper`,
  `TelegramErrors` (TG-001..TG-010).
- `telegram.sv1.db` store via `ISchemaModule` (`telegram.bot` v1): subscribers,
  source/category prefs, cached projects + skills,
  strictly-3NF delivery ledger, feed cursors — WAL, FK cascades, TEXT UTC
  ISO-8601.
- Platform API v1 consumer: typed `IPlatformApiClient` over `X-Api-Key` auth,
  RFC 9457 → TG error mapping, cursor-paged feed sync with restart-safe tokens.
- Delivery pipeline: match → cache → ledger enqueue → paced dispatch →
  sent/retryable/permanent outcomes.
- `apps/telegram/tests/MostaqlK.Telegram.Tests`: 30 tests — Ring-1
  policy/formatter/
  state-machine unit tests + Ring-2 real-SQLite persistence tests.
- ParserTests: `TelegramSdkImportWallGate` (Telegram.Bot confined to
  `Infrastructure/Telegram/`) + `TopologyBoundaryGate` apps/* isolation
  extended to
  `apps/telegram`.
