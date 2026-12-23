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
| `OnboardingStateMachine` | pure core (`Core/`) | `(SubscriberSnapshot, BotInput) → (SubscriberSnapshot, BotAction[])` — sources → categories → confirm → active; zero I/O; `/prefs` preserves selections | Implemented |
| `SubscriberStateCodec` + `TelegramLanguages` | pure core helpers (`Core/`) | Single-origin enum↔TEXT codec for `state`/`onboarding_step`; language defaults, supported-set, wire values, endonyms | Implemented |
| `ProjectMatchPolicy` | pure core (`Core/`) | Subscriber↔project matching over `SourceId` + category slugs/skills (empty sets = all) | Implemented |
| `TelegramMessageFormatter` + `TelegramMessageProfile` | pure core (`Core/`) | Bugfree profiles (`StandardCard`, `CompactAlert`, `DigestItem`), `/fc` degradation, ≤4096 UTF-16 balanced HTML | Implemented |
| `TelegramHtmlEscaper` / `SentenceExcerptExtractor` | pure core helpers (`Core/`) | Single-origin HTML escape + BiDi isolate; total N-sentence excerpt extractor | Implemented |
| `DeliverySchedulerPolicy` | pure core (`Core/`) | 30/s global, 1/s per-chat pacing, `Retry-After` seconds + `Jitter`, retry budget | Implemented |
| `TelegramErrors` | pure core (`Core/`) | `TG-001..010` single-origin `DomainError` factories + `Code*` constants + `IsBlocked` | Implemented |
| `ITelegramCopyPack` + `BuiltInTelegramCopyPacks` | pure core (`Core/`) | OCP copy contract; `ar`/`en` packs, `LanguageTag.Parent` fallback resolution, per-subscriber resolution | Implemented |
| `ITelegramTransport` | port (`Ports/`) | Bot-API seam: send/edit/answer-callback; only `TelegramBotAdapter` imports `Telegram.Bot` | Implemented |
| `IPlatformApiClient` | port (`Ports/`) | Typed Platform API v1 client (projects paging, sources, categories) → `PlatformApiResult<T>` | Implemented |
| `ISubscriberRepository` / `IDeliveryLedgerRepository` / `IFeedCursorRepository` / `ICachedProjectRepository` | ports (`Ports/`) | `telegram.sv{N}.db` persistence contracts (branded ids throughout) | Implemented |
| `IFieldSupportResolver` | port (`Ports/`) | `/fc` seam: per-source `TelegramProjectField → FieldSupport` map | Implemented |
| `BotCommandService` | application (`Application/`) | `/start`, `/prefs`, `/lang`, `/pause`, `/resume`, `/stop`, `/help` + inline callbacks; `telegram.new_signups` gate; per-subscriber copy pack | Implemented |
| `FeedSyncService` | application (`Application/`) | Platform API paging → match → cache+ledger upsert → cursor save (crash-safe replay) | Implemented |
| `DeliveryWorkerService` | application (`Application/`) | `telegram.bot_delivery` gate → claim due rows → `/fc` support → format → pace → send → ledger transitions | Implemented |
| `CapabilityFieldSupportResolver` (`TelegramFieldSupport.cs`) | application (`Application/`) | Maps card fields → `CapabilityCatalog` ids (`TelegramFieldCapabilities` table) → `CapabilityEvaluator` verdicts per source manifest | Implemented |
| `TelegramBotAdapter` | infrastructure (`Infrastructure/Telegram/`) | **Sole** `Telegram.Bot` importer (import wall); long-polling only — webhook deferred | Implemented |
| `PlatformApiHttpClient` | infrastructure (`Infrastructure/PlatformApi/`) | `X-Api-Key` consumer client → `PlatformApiResult<T>`; retry matrix + `Retry-After` + named contract defaults (`"USD"`, `"suffix"`) | Implemented |
| `TelegramBotSchemaModule` + SQLite repos | infrastructure (`Infrastructure/Persistence/`) | `telegram.bot` schema module + `Microsoft.Data.Sqlite` repositories over shared `SqliteConnectionFactory` | Implemented |
| `TelegramPollingService` / `FeedSyncBackgroundService` / `DeliveryBackgroundService` | hosting (`Hosting/`) | Update pump + feed sync + delivery drain loops | Implemented |
