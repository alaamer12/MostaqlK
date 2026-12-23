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
| `OnboardingStateMachine` | pure core (`Core/`) | `(SubscriberSnapshot, BotInput) → (SubscriberSnapshot, BotAction[])` — sources → categories → confirm → active; zero I/O | Scaffold |
| `ProjectMatchPolicy` | pure core (`Core/`) | Subscriber↔project matching over `SourceId` + category slugs (empty categories = all) | Scaffold |
| `TelegramMessageFormatter` + `TelegramMessageProfile` | pure core (`Core/`) | Bugfree notation profiles (`standard_card`, `compact_alert`, `digest_item`), `/fc` degradation, `LexiconResolver`, ≤4096 UTF-16 balanced HTML | Scaffold |
| `TelegramHtmlEscaper` / `SentenceExcerptExtractor` | pure core helpers (`Core/`) | Single-origin HTML escape + BiDi isolate; total N-sentence excerpt extractor | Scaffold |
| `DeliverySchedulerPolicy` | pure core (`Core/`) | 30/s global, 1/s per-chat pacing, `Retry-After` seconds + `Jitter`, retry budget | Scaffold |
| `ITelegramTransport` | port (`Ports/`) | Bot-API seam: send/edit/answer-callback; only `TelegramBotAdapter` imports `Telegram.Bot` | Scaffold |
| `IPlatformApiClient` | port (`Ports/`) | Typed Platform API v1 client (projects paging, sources, categories) | Scaffold |
| `ISubscriberRepository` / `IDeliveryLedgerRepository` / `IFeedCursorRepository` | ports (`Ports/`) | `telegram.sv{N}.db` persistence contracts | Scaffold |
| `HandleTelegramUpdateUseCase` | application (`Application/`) | `/start`, `/prefs`, `/lang`, `/pause`, `/resume`, `/stop`, `/help` + inline callbacks | Scaffold |
| `SyncFeedAndEnqueueUseCase` | application (`Application/`) | Platform API paging → match → atomic cache+ledger+cursor transaction | Scaffold |
| `DispatchDeliveriesUseCase` | application (`Application/`) | Claim due rows → format → pace → send → ledger transitions; `/ff` chokepoint | Scaffold |
| `TelegramBotAdapter` | infrastructure (`Infrastructure/Telegram/`) | **Sole** `Telegram.Bot` importer (import wall); long-polling now, webhook Phase 6 | Scaffold |
| `PlatformApiHttpClient` | infrastructure (`Infrastructure/PlatformApi/`) | OWASP-hardened HTTP client: timeouts, `Retry-After`, 3-tier retry matrix, 10% budget | Scaffold |
| `TelegramBotSchemaModule` + SQLite repos | infrastructure (`Infrastructure/Persistence/`) | `telegram.bot` schema module + Dapper-free `Microsoft.Data.Sqlite` repositories | Scaffold |
| `BotPollingHostedService` / `FeedBroadcastHostedService` | hosting (`Hosting/`) | Update pump + feed/dispatch loops | Scaffold |
