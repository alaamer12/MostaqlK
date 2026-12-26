# ADR: Platform API v1 in `apps/admin` + `apps/telegram` Consumer #1

- **Date:** 2026-12-23
- **Branch:** `feat/telegram` (base: `canary-all-mobile-impl` @ `5516957`)
- **Status:** Accepted
- **Supersedes:** ad-hoc per-surface notification plumbing as the only
  bot-facing path
- **Companion:** `telegram-bot-plan.md` (execution spec),
  `core-3nf-migration-plan.md` (Agent A, `feat/core-3nf-v14`)

## Context

MostaqlK needs a Telegram surface: subscribers pick sources + categories once,
then receive one
message per newly enriched project (title, N-sentence excerpt, link). The bot
must not scrape the
freelance sites itself — that would double request volume against
Mostaql/Nafezly and duplicate
the diff/enrichment pipeline. The admin host already owns ingestion
(`admin_live.db`, Hangfire,
`AdminIngestionStore`) and is the only always-on collector.

## Decisions

### D1 — Platform API v1 lives in `apps/admin`, consumer-agnostic

The admin exposes `/api/v1/*` read endpoints over its own ingestion store.
Consumers authenticate
with scoped API keys (`api_consumers`), never the admin cookie. Rationale:
admin is the system of
record; the API is a thin, OCP-extensible read seam (`IPlatformApiModule`) that
future consumers
(Discord, webhooks, mobile, AI agents) reuse without rewrites. Contract:
`docs/api/API-CONTRACT.md`

- OpenAPI 3.1 SSOT at
  `apps/admin/src/MostaqlK.Admin/Api/Contracts/platform-api-v1.openapi.yaml`.

### D2 — Immutable `api_enriched_feed` instead of keyset on `projects.enriched_at`

`projects.enriched_at` is **mutable** — `ProjectRepository.UpsertDetailsAsync`
overwrites it via
`COALESCE(excluded.enriched_at, projects.enriched_at)` on every re-enrichment,
and `projects` has
no index on it. A new append-only table
`api_enriched_feed(seq INTEGER PRIMARY KEY AUTOINCREMENT,
project_id, first_enriched_at_utc)` is populated by `INSERT OR
IGNORE` inside the **same SQLite
transaction** as enrichment commit in `AdminIngestionStore.CommitAsync`, plus a
one-time ordered
backfill. `projects` itself is never touched — `SchemaParityGate`,
`RepositoryOwnershipGate`, and
Agent A's `0014_core_3nf_normalization.sql` stay green. New tables live in
`AdminPlatformApiSchemaModule` (`admin.platform_api`,
`DependsOn = ["core", "admin.ingestion"]`),
keeping 3NF (`api_consumers` → `api_consumer_scopes`; opaque HTTP replay
snapshots in
`api_idempotency_keys` are wire artifacts, not relational attributes).

### D3 — Autonomous per-host stores; bot never touches admin's DB file

`apps/telegram` owns `telegram.sv{N}.db` (`TelegramBotSchemaModule`,
`telegram.bot`) with
subscribers, preferences, cached project facts (3NF: `telegram_cached_projects`

-

`telegram_cached_project_skills`), a strictly relational
`telegram_delivery_ledger` (no payload
snapshots — retries join the cache tables), and `telegram_feed_cursors`. Zero
cross-app SQLite
sharing per `db-architecture.md` §2. Crash-safe idempotent delivery: feed sync
upserts the
project cache and enqueues ledger rows per page (`INSERT OR IGNORE` on the
`(chat_id, source_id, site_project_id)` PK), then saves the page token as the
cursor — a crash
between enqueue and cursor save replays the page and dedups on the ledger PK,
so restarts are
replay-safe without a cross-page transaction.

### D4 — `apps/telegram` topology placement

New runnable host under `apps/` (same tier as `admin`): `net10.0` exe,
references
`MostaqlK.Types`, `MostaqlK.Foundation`, `MostaqlK.Capabilities`,
`MostaqlK.Runtime` (DB-write
infrastructure only) **plus `sources/MostaqlK.Sources.{Mostaql,Nafezly}`** —
required so
`/fc` field degradation evaluates the real per-source `CapabilityManifest`s via
`CapabilityEvaluator` instead of duplicating capability declarations
(single-origin rule;
admin already consumes the same descriptor assemblies). `sources/` registration
is DI-only
in `Program.cs`. Prohibited: references to `apps/admin`, `apps/desktop`,
`apps/mobile`,
`packages/MostaqlK.Maui.Shared`. Registered in `MostaqlK.slnx`,
`apps/admin/MostaqlK.Web.slnx`, and `TopologyBoundaryGate` expectations.

### D5 — `Telegram.Bot` behind a hard import wall

Official `Telegram.Bot` package (version pinned in `Directory.Packages.props`),
"date don't marry":
all `Telegram.Bot.*` usage confined to
`apps/telegram/Infrastructure/Telegram/TelegramBotAdapter.cs`, enforced by
`TelegramSdkImportWallGate` in `ParserTests`. Long polling for v1; webhook mode
is a Phase-6 flag
(`telegram.webhook_mode`).

### D6 — Do NOT reuse desktop/mobile notification primitives

`INotificationSender`/`INotificationDispatcher`/`NotificationGrouper` are
single-user,
`SourceId`-bucketed Windows-toast primitives with no `TelegramChatId`, delivery
ledger, or Telegram
rate limits (30 msg/s global, 1 msg/s per chat). The bot implements its own
`DeliverySchedulerPolicy` + ledger instead of contorting the desktop contract.

### D7 — Auth tiers & upgrade seam

Consumer #1 (the bot) uses scoped API keys with dual-key rotation and
`CryptographicOperations.FixedTimeEquals` verification.
`IRequestSignatureVerifier` is the seam
for `RFC 9421` + `RFC 9530 Content-Digest` asymmetric signatures (Ed25519/ECDSA
P-256) when
regulated/public B2B consumers arrive — `NoOpInternalVerifier` ships for the
key-only tier.
Linux DataProtection key-ring hardening (X.509/KMS) is deferred to Phase 6
production readiness.

## Consequences

- `apps/admin` gains ~15 Platform API infrastructure files + 3 endpoint modules
  - 1 schema module +
  audit/rate-limit/problem-details wiring. Analytics endpoints are refactored
  onto the shared
  `PlatformApiProblemMapper` (behavior preserved).
- `packages/MostaqlK.Types` gains 6 Tier-2 brands;
  `packages/MostaqlK.Foundation` gains
  `FeatureSurface.TelegramBot`, 5 `/ff` flags, `CrockfordBase32Id`,
  `PatchValue<T>` — all frozen
  via `PublicAPI.Unshipped.txt` updates.
- `telegram-bot-plan.md` §1.1 correction honored: implementation hooks
  `CommitAsync` (the real
  method name), not the plan's `CommitEnrichmentAsync` alias.
- Merge order with Agent A: `feat/core-3nf-v14` lands first; this branch
  rebases. Expected
  conflicts are limited to additive hunks in
  `docs/architecture/db-architecture.md`,
  `AdminIngestionStore.cs`, `AGENTS.md`.

## Reversal boundary

The API surface, feed table, bot schema, and flags are all additive — the
feature can be retired
by removing `apps/telegram`, the `admin.platform_api` module, and the
`ApiConsumer` scheme without
touching core ingestion. `api_enriched_feed` is derived data: dropping it loses
nothing
(re-backfillable).
