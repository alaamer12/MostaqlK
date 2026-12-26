# Telegram Stack

Engineering detail for `apps/telegram` (`MostaqlK.Telegram`, `net11.0` headless
exe).
Product scope lives in
[`../../perception/telegram/telegram-product.md`](../../perception/telegram/telegram-product.md);
the binding spec is
[`../../../features/telegram-bot.md`](../../../features/telegram-bot.md).

## Layers (4-circle Clean Architecture)

| Layer                     | Contents                                                                                                                                                                                                                                                                                                                                                                                                                                                                 | Rules                                                                                                                                                                                                                                                                                                    |
| ------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Core/`                   | `OnboardingStateMachine`, `ProjectMatchPolicy`, `DeliverySchedulerPolicy`, `TelegramMessageFormatter` + `TelegramMessageProfile`, `SentenceExcerptExtractor`, `TelegramHtmlEscaper`, `TelegramErrors` (TG-001..011), `SubscriberStateCodec`, `TelegramLanguages`, `TelegramBotCommands` + `Catalog`, `TelegramCallbackCodec` + `BotCallback`, `SubscriberModels` (`BotInput`/`BotAction`/`BotCallback` typed boundary), `ITelegramCopyPack` + `BuiltInTelegramCopyPacks` | Ring 1: zero I/O, zero NuGet beyond `MostaqlK.Types`/`Foundation`; no `Telegram.Bot` types; all user-visible strings via copy packs; switches on closed enums only — `tg:*` literals confined to `TelegramCallbackCodec`, `"/cmd"` literals confined to `TelegramBotCommands` (`TelegramWireFormatGate`) |
| `Ports/`                  | `ITelegramTransport` (send/edit/answer-callback/`SetMyCommandsAsync`/long-poll), `IPlatformApiClient`, `ISubscriberRepository`, `ICachedProjectRepository`, `IDeliveryLedgerRepository`, `IFeedCursorRepository`, `IFieldSupportResolver`                                                                                                                                                                                                                                | Contracts only; branded ids (`TelegramChatId`, `SourceId`, `LanguageTag`, `CanonicalProjectUrl`)                                                                                                                                                                                                         |
| `Application/`            | `BotCommandService` (parse-once → typed `BotInput`, lazy catalog fetch, edit-in-place execution), `FeedSyncService`, `DeliveryWorkerService`, `CapabilityFieldSupportResolver`, `CommandMenuRegistrar` (`setMyCommands` per language scope)                                                                                                                                                                                                                              | Orchestrates ports; `/ff` chokepoints (`telegram.new_signups`, `telegram.bot_delivery`)                                                                                                                                                                                                                  |
| `Configuration/`          | `TelegramEnvironment` (single env seam: `MOSTAQLK_ENV` + `MOSTAQLK_TG_*`, `.env` via DotNetEnv, boot validation), `TelegramOptions`                                                                                                                                                                                                                                                                                                                                      | Env access confined here (`TelegramEnvSeamGate`)                                                                                                                                                                                                                                                         |
| `Infrastructure/`         | `TelegramBotAdapter`, `PlatformApiHttpClient`, `SqliteSubscriberRepository`, `SqliteBotStores`, `TelegramBotSchemaModule`                                                                                                                                                                                                                                                                                                                                                | `Telegram.Bot` confined to `Infrastructure/Telegram/` (`TelegramSdkImportWallGate`)                                                                                                                                                                                                                      |
| `Hosting/` + `Program.cs` | `TelegramPollingService`, `FeedSyncBackgroundService`, `DeliveryBackgroundService`, `CommandMenuRegistrationService` (one-shot), DI composition                                                                                                                                                                                                                                                                                                                          | Env: `MOSTAQLK_TG_*` + `MOSTAQLK_FF_*`                                                                                                                                                                                                                                                                   |

## Dependencies

- `Telegram.Bot` 22.10.5.1 — sole importer `TelegramBotAdapter` (long polling;
  webhook deferred behind `telegram.webhook_mode`).
- `sources/MostaqlK.Sources.{Mostaql,Nafezly}` — referenced **only** for
  `CapabilityManifest` declarations consumed by
  `CapabilityFieldSupportResolver` (`/fc`), same pattern as admin (ADR D4
  amended).
- `packages/MostaqlK.Foundation` — `FeatureFlagEvaluator`,
  `Result`/`DomainError` contracts, `CapabilityEvaluator`.
- `runtime/` — `ISchemaModule`/`SchemaMigrationRunner`,
  `SqliteConnectionFactory`.

## Persistence

`telegram.sv{N}.db` via `TelegramBotSchemaModule` (`telegram.bot` v1):
subscribers + prefs,
cached projects + skills (3NF), delivery ledger
`(chat_id, source_id, site_project_id)` PK,
feed cursors. UTC ISO-8601 `"O"`; enum↔TEXT single-origin in
`SubscriberStateCodec`.

## Failure model

Expected failures return `TelegramTransportResult<T>` / `PlatformApiResult<T>`
records wrapping
`DomainError` (`TelegramErrors` factories, `TG-001..011` codes as `Code*`
constants) — bespoke
records because `Result<T>` cannot carry `RetryAfterSeconds`. Startup
config/schema faults throw.
