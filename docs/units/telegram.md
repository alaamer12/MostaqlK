# Units — Telegram (`apps/telegram`)

Catalog of the reusable units that make up the Telegram Bot surface — pure `Core/` policies,
`Ports/` contracts, `Application/` use cases, and `Infrastructure/` adapters. The MAUI client,
shared libraries, Admin, and Web catalogs are [`maui.md`](maui.md), [`shared.md`](shared.md),
[`admin.md`](admin.md), and [`web.md`](web.md); the router is [`../UNITS.md`](../UNITS.md).

Status legend: `Scaffold` = stub only, no real logic yet. `Implemented` = real logic in place.

## Telegram Bot units

Location: `apps/telegram/` (4-circle Clean Architecture: `Core/` → `Ports/` → `Application/` → `Infrastructure/` + `Hosting/`).

| Unit | Type | Purpose | Status |
| --- | --- | --- | --- |
| `OnboardingStateMachine` | pure core (`Core/`) | `(SubscriberSnapshot, BotInput) → (SubscriberSnapshot, BotAction[])` — sources → categories → confirm → active; zero I/O; typed `TelegramBotCommand?`/`BotCallback?` input only; callback steps emit `EditMessage` (wizard evolves one message), commands emit `SendMessage`; `/prefs` preserves selections; `pending_input` is single-shot — any command/callback consumes it, plain text is intercepted upstream as the `/filter` query payload | Implemented |
| `TelegramBotCommands` + `TelegramBotCommandInfo` | pure core (`Core/`) | Closed command enum + `Catalog` table — single origin for wire names used by both `Parse` (`/cmd`, `/cmd@bot`, case-insensitive) and the `setMyCommands` menu | Implemented |
| `TelegramCallbackCodec` + `BotCallback`/`BotCallbackKind` | pure core (`Core/`) | Single origin for the 64-byte-capped `tg:*` callback wire format — encode helpers for keyboards, `Parse` → typed intent (`lang:`/`src:`/`cat:`/`next`/`ok`/`restart`), unknown → `Unknown`; `cat:` carries the `/skills` vocabulary ordinal (skill names exceed the byte cap); `tg:cancelq` cancels a pending `/filter` input | Implemented |
| `SubscriberStateCodec` + `TelegramLanguages` | pure core helpers (`Core/`) | Single-origin enum↔TEXT codec for `state`/`onboarding_step`; language defaults, supported-set, wire values, endonyms | Implemented |
| `ProjectMatchPolicy` | pure core (`Core/`) | Subscriber↔project matching over `SourceId` + category slugs/skills (empty sets = all) | Implemented |
| `TelegramMessageFormatter` + `TelegramMessageProfile` | pure core (`Core/`) | Bugfree profiles (`StandardCard`, `CompactAlert`, `DigestItem`), `/fc` degradation, ≤4096 UTF-16 balanced HTML | Implemented |
| `TelegramHtmlEscaper` / `SentenceExcerptExtractor` / `Utf16Text` | pure core helpers (`Core/`) | Single-origin HTML escape + BiDi isolate; total N-sentence excerpt extractor (surrogate-safe hard-cap fallback); `Utf16Text.Sanitize` — the one UTF-16 well-formedness rule (unpaired surrogates → U+FFFD) shared by escaper, formatter floor, and storage | Implemented |
| `DeliverySchedulerPolicy` | pure core (`Core/`) | 30/s global, 1/s per-chat pacing, `Retry-After` seconds + `Jitter`, retry budget | Implemented |
| `TelegramErrors` | pure core (`Core/`) | `TG-001..012` single-origin `DomainError` factories + `Code*` constants + `IsBlocked` | Implemented |
| `ITelegramCopyPack` + `BuiltInTelegramCopyPacks` | pure core (`Core/`) | OCP copy contract; `ar`/`en` packs, `LanguageTag.Parent` fallback resolution, per-subscriber resolution, `CommandDescription` for the `/` menu | Implemented |
| `ITelegramTransport` | port (`Ports/`) | Bot-API seam: send/edit/answer-callback/`SetMyCommandsAsync`/long-poll `GetUpdatesAsync`; only `TelegramBotAdapter` imports `Telegram.Bot` | Implemented |
| `IPlatformApiClient` | port (`Ports/`) | Typed Platform API v1 client (projects paging with `fieldMask=*`, sources, `/skills` subscription vocabulary, `POST /api/v1/queries` registration + subscriber deltas) → `PlatformApiResult<T>` | Implemented |
| `ISubscriberRepository` / `ISubscriberQueryRepository` / `IDeliveryLedgerRepository` / `IFeedCursorRepository` / `ICachedProjectRepository` | ports (`Ports/`) | `telegram.sv{N}.db` persistence contracts (branded ids throughout); subscriber-queries links chats to admin saved searches — the P2 per-query feed iterates `ListDistinctQueryIdsAsync` | Implemented |
| `IFieldSupportResolver` | port (`Ports/`) | `/fc` seam: per-source `TelegramProjectField → FieldSupport` map | Implemented |
| `BotCommandService` | application (`Application/`) | Parses command+callback once at the boundary → typed `BotInput`; lazy Platform-API catalog fetch (only inputs that can reach a picker); `telegram.new_signups` gate; `/filter` pending-input interception → verbatim `RegisterQueryAsync` → `202 validating` hands off to a deduped background re-poll tracker (fresh Idempotency-Key per attempt, ~4 s cadence, 5 min cap — never blocks the update loop) → local link + conditional `+1` subscriber delta (rollback on failure); per-subscriber copy pack; edit-in-place action execution | Implemented |
| `CommandMenuRegistrar` | application (`Application/`) | Publishes `TelegramBotCommands.Catalog` via `SetMyCommandsAsync` per language scope (default/en/ar) with copy-pack descriptions; per-scope failure logged, never fatal | Implemented |
| `TelegramEnvironment` + `TelegramOptions` | configuration (`Configuration/`) | Single env seam: `MOSTAQLK_ENV` mode + `MOSTAQLK_TG_*` vars, `.env` fallback via DotNetEnv, boot validation; `TelegramOptions` runtime settings | Implemented |
| `FeedSyncService` | application (`Application/`) | Platform API paging → match → cache+ledger upsert → cursor save (crash-safe replay; repeated/empty page tokens terminate the loop); second lane pages `GET /queries/{id}/projects` per distinct saved query (`telegram.saved_queries`) → `EnqueueQueryMatchesAsync` by query membership — bounded to `MaxQueryFeedsPerCycle` per cycle via round-robin offset; a 404 feed expires all local links and mirrors a clamped negative subscriber delta admin-side | Implemented |
| `DeliveryWorkerService` | application (`Application/`) | `telegram.bot_delivery` gate → claim due rows → `/fc` support → format → pace → send → ledger transitions | Implemented |
| `CapabilityFieldSupportResolver` (`TelegramFieldSupport.cs`) | application (`Application/`) | Maps card fields → `CapabilityCatalog` ids (`TelegramFieldCapabilities` table) → `CapabilityEvaluator` verdicts per source manifest | Implemented |
| `TelegramBotAdapter` | infrastructure (`Infrastructure/Telegram/`) | **Sole** `Telegram.Bot` importer (import wall); long-polling only — webhook deferred | Implemented |
| `PlatformApiHttpClient` | infrastructure (`Infrastructure/PlatformApi/`) | `X-Api-Key` consumer client → `PlatformApiResult<T>`; `maxPageSize`/`fieldMask=*` contract params, `/api/v1/skills` vocabulary + nested `labels.{ar,en}` parsing, retry matrix + clamped `Retry-After` + named contract defaults (`"USD"`, `"suffix"`); malformed JSON and oversized payloads degrade to typed transient errors with UTF-16 sanitization at ingress — never throw into callers | Implemented |
| `TelegramBotSchemaModule` + SQLite repos + `StorageText` | infrastructure (`Infrastructure/Persistence/`) | `telegram.bot` schema module (sv2: `pending_input` column + `telegram_subscriber_queries`) + `Microsoft.Data.Sqlite` repositories over shared `SqliteConnectionFactory`; `StorageText.Sanitize` delegates to `Utf16Text` so every TEXT binding is UTF-16 well-formed at the storage boundary | Implemented |
| `TelegramPollingService` / `FeedSyncBackgroundService` / `DeliveryBackgroundService` / `CommandMenuRegistrationService` | hosting (`Hosting/`) | Update pump + feed sync + delivery drain loops + one-shot command-menu registration | Implemented |
