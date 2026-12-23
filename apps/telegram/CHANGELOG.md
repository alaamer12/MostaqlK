# Changelog — MostaqlK.Telegram

All notable changes to the Telegram bot host. Format follows SemVer; history per release.

## [0.1.0] — 2026-12-23

### Added

- `apps/telegram` headless bot host (`net10.0`, `Telegram.Bot` 22.10.5.1): long-polling
  update loop, onboarding wizard (sources → categories → confirm), `/start` `/prefs`
  `/pause` `/resume` `/lang` `/stop` `/help` commands, Arabic + English copy packs.
- Ring-1 pure Core: `OnboardingStateMachine`, `ProjectMatchPolicy`,
  `DeliverySchedulerPolicy` (30 msg/s global, 1 msg/s per chat, Retry-After-aware
  backoff), `TelegramMessageFormatter` (4096 UTF-16 cap, balanced HTML, BiDi isolates,
  /fc field degradation), `SentenceExcerptExtractor`, `TelegramHtmlEscaper`,
  `TelegramErrors` (TG-001..TG-010).
- `telegram.sv1.db` store via `ISchemaModule` (`telegram.bot` v1): subscribers +
  source/category prefs, cached projects + skills, strictly-3NF delivery ledger,
  feed cursors — WAL, FK cascades, TEXT UTC ISO-8601.
- Platform API v1 consumer: typed `IPlatformApiClient` over `X-Api-Key` auth,
  RFC 9457 → TG error mapping, cursor-paged feed sync with restart-safe tokens.
- Delivery pipeline: match → cache → ledger enqueue → paced dispatch →
  sent/retryable/permanent outcomes.
- `apps/telegram/tests/MostaqlK.Telegram.Tests`: 30 tests — Ring-1 policy/formatter/
  state-machine unit tests + Ring-2 real-SQLite persistence tests.
- ParserTests: `TelegramSdkImportWallGate` (Telegram.Bot confined to
  `Infrastructure/Telegram/`) + `TopologyBoundaryGate` apps/* isolation extended to
  `apps/telegram`.
