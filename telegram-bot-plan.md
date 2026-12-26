# MostaqlK Platform API v1 & Telegram Bot (Consumer #1) — Comprehensive Architecture & Implementation Plan (`feat/telegram`)

> **Status:** ✅ Executed on `feat/telegram` (commits `5a0a30d`, `faf570d`,
> `1e40709`, `cff8a88`) — retained as the execution spec; where this plan and
> shipped code disagree, the code + `docs/features/telegram-bot.md` win.
> **Base Branch:** `canary` -> create feature branch `feat/telegram`
> **Target Scope:**
>
> 1. **Platform API v1 foundation inside `apps/admin`** — OCP-extensible,
> resource-oriented, consumer-agnostic Web API built to serve **Telegram
> (`apps/telegram`) as Consumer #1** and future consumers (Discord bots,
> outbound webhooks, mobile/web clients, AI agents) without rewrites.
> 2. **New autonomous host `apps/telegram`** — 4-circle Clean Architecture
> Telegram Bot consuming Platform API v1.
> 3. **Shared contracts** in `packages/MostaqlK.Types` and
> `packages/MostaqlK.Foundation`.
> **Standards Enforced:** `/api-design-patterns` (full 30-chapter canon +
> Modules 34–41 + OWASP API Security Top 10 + 12 CI Quality Gates + Hostile
> Suites `H1`–`H6`), `/clean-architecture` (all 6 domains), `/architecture`
> (all 12 pillars), `/bugfree` (4-layer single-origin helpers + notation
> profiles), `/ff` (`lite`-tier feature flags), `/fc` (declarative capability
> degradation + adaptive `LexiconResolver` terminology), `/typing` (3-tier
> Primitives/Brands/Shapes).
> **Parallel Execution & Merge Contract (with `core-3nf-migration-plan.md`):**
>
> - **Agent B (this plan — branch `feat/telegram`):** Owns `apps/telegram/**`,
> `apps/admin/src/MostaqlK.Admin/Api/**`, `AdminPlatformApiSchemaModule.cs`,
> `AdminDatabaseMigrator.cs`,
> `packages/MostaqlK.Types/Brands/{Api*,Telegram*}.cs`, `FeatureFlags.cs`,
> `docs/api/**`, `docs/features/telegram-bot.md`, and
> `MostaqlK.Telegram.Tests/**`.
> - **Forbidden Core Files (owned by Agent A on branch `feat/core-3nf-v14` —
> see `core-3nf-migration-plan.md`):** Do **NOT** edit `CoreSchemaModule.cs`,
> `CoreSchemaCatalog.cs`, `0014_*.sql`,
> `runtime/MostaqlK.Runtime/Infrastructure/Database/**`,
> `DuckDbAnalyticsProjection.cs`, `AnalyticsPersistenceSchema.cs`,
> `SchemaParityGate.cs`, or remove the stale `project_details` line in
> `docs/architecture/db-architecture.md`.
> - **Merge Order:** **`feat/core-3nf-v14` merges to `canary` FIRST**, then
> `feat/telegram` rebases/merges onto `canary`. Only 2–3 additive hunks are
> expected (`docs/architecture/db-architecture.md`, `AdminIngestionStore.cs`,
> `AGENTS.md`).

---

## 1. Grounded Codebase Audit Findings (Why This Plan Replaces Earlier Drafts)

Every finding below was verified directly against the repository filesystem
before writing this plan:

### 1.1 Critical Schema Audit Corrections

| Earlier Assumption / Flaw                                                        | Verified Filesystem Reality                                                                                                                                                                                                                                                                                                                                                                                                                              | Architectural Fix in This Plan                                                                                                                                                                                                                                                                                                                                                                                                   |
| -------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Assumed `project_details` table exists                                           | **`project_details` DOES NOT EXIST in either MAUI or Blazor.** Both MAUI (`apps/desktop`/`apps/mobile`) and Blazor (`apps/admin`) share the exact same `CoreSchemaModule` (`0000_bootstrap_v10.sql` + `0011..0013`, v13), where all 25 project columns live directly on `projects`. The only mention of `project_details` was a stale line in `docs/architecture/db-architecture.md` §1.                                                                 | Query `projects` directly (joined with `admin_project_state` / `project_skills`). Agent A owns the Core 3NF migration (`core` v13 -> v14) and removing the stale `project_details` line in `core-3nf-migration-plan.md`. Agent B enforces **strict 3NF** on all new tables in `AdminPlatformApiSchemaModule` and `TelegramBotSchemaModule` without touching `CoreSchemaModule`.                                                  |
| Proposed keyset cursor on `projects.enriched_at`                                 | **`projects.enriched_at` is MUTABLE!** `ProjectRepository.UpsertDetailsAsync` overwrites it via `COALESCE(excluded.enriched_at, projects.enriched_at)` on every re-enrichment. Keyset paging on it would duplicate/skip rows. Also, `projects` has **zero index** on `enriched_at`/`enrichment_status` and is locked by `SchemaParityGate` across `CoreSchemaCatalog`, `trg_projects_outbox_update`, `DuckDbAnalyticsProjection`, and `IngestionSchema`. | Add a dedicated **`AdminPlatformApiSchemaModule`** (`admin.platform_api`, `DependsOn = ["core", "admin.ingestion"]`) owning an **append-only, immutable `api_enriched_feed(seq INTEGER PRIMARY KEY AUTOINCREMENT, ...)`** table populated via `INSERT OR IGNORE` in `AdminIngestionStore.CommitEnrichmentAsync` + one-time backfill. Zero edits to `projects`; `SchemaParityGate` and `RepositoryOwnershipGate` stay 100% green! |
| Assumed `project_skills` & `projects(source_id, project_id)` lookups are indexed | **`project_skills` currently has NO indexes** (full-table scan per project).                                                                                                                                                                                                                                                                                                                                                                             | **Owned by Agent A (`core-3nf-migration-plan.md`):** `ix_project_skills_project_id` and `ix_projects_source_id_project_id` are created in `0014_core_3nf_normalization.sql` — do NOT duplicate them in `AdminPlatformApiSchemaModule`.                                                                                                                                                                                           |

### 1.2 Real `apps/admin` API Infrastructure Debt (Refactored Directly — Zero Band-Aids)

| Area                                    | Current State in `apps/admin/src/MostaqlK.Admin/`                                                                                                                                          | Fix in Phase 2                                                                                                                                                                                                                                                                                                             |
| --------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Auth / AuthZ**                        | Cookie-only ASP.NET Core Identity (`MostaqlK.Admin`), single policy `"Administrator"` (1 user enforced by `AdministratorBootstrap`). Zero machine-to-machine auth.                         | Add `ApiConsumerAuthenticationHandler` (`api_consumers` table, constant-time `CryptographicOperations.FixedTimeEquals`, dual-key rotation, scope-based policies: `projects:read`, `sources:read`, `consumers:manage`, `webhooks:manage`). Add `IRequestSignatureVerifier` seam for `RFC 9421` + `RFC 9530 Content-Digest`. |
| **Audit Logging**                       | `AdminAuditService.RecordAsync` **throws `InvalidOperationException`** unless an interactive human `administrator_id` exists in `HttpContext.User`.                                        | Add `RecordConsumerAsync(...)` (plus optional `consumer_id` / actor kind) writing redacted machine-caller audit rows.                                                                                                                                                                                                      |
| **Errors / RFC 9457**                   | No global `AddProblemDetails()`, `UseExceptionHandler()`, or `UseStatusCodePages()`. `DashboardEndpoints.Problem` is private, analytics-only, and omits `type`, `instance`, and `traceId`. | Wire global RFC 9457 Problem Details + 3-audience error mapping across **all** `/api/*` errors (including framework `400`/`404`/`405`/`413`/`429`/`500`).                                                                                                                                                                  |
| **Rate Limiting & Ingress**             | **No** `AddRateLimiter` / `UseRateLimiter` (only login-page in-memory `LoginThrottle`). No per-route body caps or request timeouts.                                                        | Wire ASP.NET Core `RateLimiter` partitioned by consumer key hash (`429` + integer `Retry-After` seconds + `RateLimit`/`RateLimit-Policy` headers), Kestrel timeouts, and `RequestSizeLimit` (`413`).                                                                                                                       |
| **OpenAPI / Route SSOT**                | Zero OpenAPI package or spec. Hardcoded routes in `DashboardEndpoints.cs`.                                                                                                                 | Author `platform-api-v1.openapi.yaml` (OpenAPI 3.1 SSOT) + centralized typed `V1ApiRoutes` registry + URL-encoded route builders + `MapGroup(V1ApiRoutes.Prefix)`.                                                                                                                                                         |
| **OCP Endpoint Registration**           | Single static `DashboardEndpoints.cs` class (unlike `IAdminPageModule` in Blazor which follows OCP Gate-0!).                                                                               | Introduce **`IPlatformApiModule`** mirroring `IAdminPageModule` (`ProjectsApiModule`, `SourcesApiModule`, `CategoriesApiModule`, future `WebhooksApiModule` / `OperationsApiModule`).                                                                                                                                      |
| **Caching / Concurrency / Idempotency** | No `ETag`, `If-Match`/`If-None-Match`, `Cache-Control` on JSON reads, `Vary`, `Idempotency-Key`, or `W3C traceparent`/`X-Correlation-Id`.                                                  | Wire correlation middleware, `ETag`/`If-Match` (`412`) / `If-None-Match` (`304`), `Cache-Control: private, no-store` + `Vary`, `Deprecation` (`RFC 9745`) / `Sunset` (`RFC 8594`) helpers, and ACID `api_idempotency_keys` middleware.                                                                                     |
| **Health Probes**                       | `/health/live`, `/health/ready`, `/health/enrichment` return plain text.                                                                                                                   | Add structured JSON health writer while keeping `/health/live` strictly DB-free (zero restart storms!).                                                                                                                                                                                                                    |
| **Linux Key Encryption**                | `ProtectKeysWithDpapi()` is Windows-only; `options.KeysDirectory` keys are **unencrypted at rest on Linux containers**.                                                                    | Document & enforce container key-ring protection strategy (X.509 certificate / KMS / encrypted volume) in Phase 6 production readiness.                                                                                                                                                                                    |

### 1.3 Non-Negotiable Repository Rules

1. **Documentation First:** Complete **Phase 0** in full before writing source
   code.
2. **Do Not Touch Sibling Apps / Unrelated Work:** Leave `apps/desktop`,
   `apps/mobile`, `apps/web`, and any unrelated in-progress changes untouched.
3. **Central Package Management:** All NuGet versions live in root
   `Directory.Packages.props`; `.csproj` files carry
   `<PackageReference Include="..." />` with **no `Version=`**.
4. **Zero Hardcoded Source-ID Literals** in shared or bot code
   (`TestNoSourceIdStringLiteralsInSharedCode`).
5. **Zero Hardcoded Arabic Literals** in `Core/` (`BugfreeLayerAndGuardGate`
   and `CapabilityAndLexiconGate`).
6. **Public API Freeze:** Update `PublicAPI.Unshipped.txt` in `MostaqlK.Types`
   and `MostaqlK.Foundation` (`RS0016`/`RS0017`).
7. **Secrets Safety:** Write `.env.example` templates only; never commit or log
   live tokens, API keys, cookies, or DB rows.

---

## 2. Locked Architectural Decisions

### 2.1 Storage Ownership — Autonomous Per-Host Stores + Consumer-Agnostic Platform API v1

- **`apps/admin`** owns freelance market data (`projects`,
  `admin_project_state`, `project_snapshots`, `lifecycle_events`,
  `ingestion_outbox`) PLUS Platform API operational tables in
  `AdminPlatformApiSchemaModule` (`api_enriched_feed`, `api_consumers`,
  `api_idempotency_keys`) inside `admin_live.db`.
- **`apps/telegram`** is **Consumer #1** (scoped `projects:read`,
  `sources:read`). It owns its own isolated SQLite database (`telegram.sv1.db`)
  via `TelegramBotSchemaModule : ISchemaModule`, storing
  `telegram_subscribers`, `telegram_subscriber_sources`,
  `telegram_subscriber_categories`, `telegram_delivery_ledger`, and
  `telegram_feed_cursors`.
- **Why this wins long-term:** Obeys `docs/architecture/db-architecture.md` §2
  (zero cross-app SQLite sharing), Balanced Coupling
  (`Strength × Distance × Volatility`), zero throwaway DB, crash-safe
  idempotent delivery, and clean OCP reuse for Discord bots, webhook workers,
  mobile/web companions, and AI agents.

### 2.2 5-Tier Topology Placement (`apps/telegram`)

- Project: `apps/telegram/MostaqlK.Telegram.csproj` (`net10.0` Exe), registered
  in `MostaqlK.slnx` and `apps/admin/MostaqlK.Web.slnx`.
- Allowed `<ProjectReference>`: `MostaqlK.Types`, `MostaqlK.Foundation`,
  `MostaqlK.Capabilities`, `MostaqlK.Runtime` (for `DbWriteContext`,
  `WritePolicies`, `SchemaMigrationRunner`, `SqliteConnectionFactory` only).
- **DI-only source registration:** Per `docs/decisions/repository-topology.md`
  §8.1, `apps/` -> `sources/` is allowed **solely** in `Program.cs` for
  `ISourceModule` DI registration (zero `MostaqlK.Sources.*` imports outside
  `Program.cs`).
- **Prohibited:** Zero reference to `apps/admin`, `apps/desktop`,
  `apps/mobile`, or `packages/MostaqlK.Maui.Shared`.
- **Do NOT reuse single-user desktop/mobile `INotificationSender` or
  `NotificationGrouper`:** they are `SourceId`-bucketed single-user primitives
  with no `TelegramChatId`, delivery ledger, or Telegram rate limits (`30/s`
  global, `1/s` per chat).

### 2.3 Telegram SDK Decision — Date, Don't Marry

- Official **`Telegram.Bot`** pinned in root `Directory.Packages.props` (verify
  latest stable `.NET 10`-compatible API surface before coding —
  `/api-design-patterns` T1 #18).
- Reject `Kippo`, `PRTelegramBot`, `MinimalTelegramBot`, `WTelegramClient`.
- **Hard Import Wall:** `using Telegram.Bot` (or qualified `Telegram.Bot.*`) is
  allowed **ONLY** in
  `apps/telegram/Infrastructure/Telegram/TelegramBotAdapter.cs`, enforced by
  `TelegramSdkImportWallGate` in `ParserTests`.

### 2.4 `T3` / `T4` Choices Locked in `docs/api/API-CONTRACT.md`

| Axis                         | Tier | Locked Choice                                                                                                                                                                                                                                                                                                                                       |
| ---------------------------- | ---- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Versioning Strategy          | `T3` | **Perpetual Stability** with URL prefix `/api/v1` (additive changes in v1; `/api/v2` only for breaking changes) + `Deprecation` (`RFC 9745`) & `Sunset` (`RFC 8594`) headers + `oasdiff breaking` in CI.                                                                                                                                            |
| Field / Query Casing         | `T4` | `camelCase` JSON fields and query params; `kebab-case` URL collection segments; American English canonical nouns.                                                                                                                                                                                                                                   |
| External Resource ID Format  | `T4` | **Crockford Base32 + Base37 Mod-37 checksum** (per-type 60-bit: 12 chars + 1 checksum = **13 chars**, prefixed `projects/{id}` in self-describing refs when needed). **Checksum NEVER stored in SQLite.** Invalid checksum -> `400`; valid checksum absent/unauthorized -> `404`.                                                                   |
| Wire Numbers & Nullability   | `T1` | `siteProjectId` / >53-bit `long` and exact `decimal` serialized as JSON **strings**; 4-state semantics (`value` / concrete zero / explicit `null` / absent via `PatchValue<T>`); UTF-8 NFC validated on IDs & map keys (`400 NON_NFC_STRING`); over-bounds rejected (`400`), never silently truncated.                                              |
| Deduplication Transport      | `T4` | **`Idempotency-Key` HTTP header** (CSPRNG format validated, SHA-256 canonical request hash, in-flight lock `409`, hash mismatch `409`, deliberate stale cached response, 5-minute sliding TTL, ACID DB table `api_idempotency_keys`).                                                                                                               |
| Pagination Defaults          | `T4` | `maxPageSize` default `25`, ceiling `100`, `< 0` -> `400`, `0` -> `400`, `> 100` -> `400` (strict rejection). AES-GCM encrypted opaque `pageToken` with 60-min uniform TTL + bound `filterDigest`. Sole termination: `nextPageToken` is `""`. Empty intermediate pages with non-empty `nextPageToken` are legal!                                    |
| Auth Tier per Consumer Class | `T3` | Human Admin UI: Identity Cookie (`"Administrator"`). Internal/trusted machine consumers (Telegram Bot #1): Scoped API Key (`api_consumers`, dual-key rotation, constant-time verify). Upgrade seam (`IRequestSignatureVerifier`): **Asymmetric `RFC 9421` + `RFC 9530 Content-Digest`** (Ed25519 / ECDSA P-256) for regulated/public B2B consumers. |
| Delete Semantics             | `T3` | Immutable `api_enriched_feed` / projects are read-only via Platform API v1 (`405` + `Allow: GET, HEAD`). Future mutable resources (webhooks, consumers) use explicit hard/soft delete rules per resource and `:purge` defaulting `force: false`.                                                                                                    |

---

## 3. Phase 0 — Documentation First (MANDATORY BEFORE ANY CODE)

### 3.1 New Documents to Create

| Path                                                                       | Contents                                                                                                                                                                                                                                                                                                                                                                                                                                                    |
| -------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `docs/api/API-CONTRACT.md`                                                 | Canonical API Contract locking Section 2.4 (`T1`–`T4` matrix), Domain Glossary, Abbreviation Dictionary, Verb Semantics Matrix (`remove` ≠ `archive` ≠ `delete` ≠ `expunge` ≠ `purge`), 5-Gray-Zone Compatibility Policy, 4-Pillar Security Model, and Temporal Type classifications (5 types: Instant UTC ISO-8601 `"O"`, Civil Date, Wall-Clock + IANA TZ `Africa/Cairo`, Legal Cutoff, Duration).                                                        |
| `apps/admin/src/MostaqlK.Admin/Api/Contracts/platform-api-v1.openapi.yaml` | **OpenAPI 3.1 SSOT** with `additionalProperties: false` response schemas (strict BOPLA leak prevention), `RFC 9457 ProblemDetails`, `GET /api/v1/projects`, `GET /api/v1/projects/{projectId}`, `GET /api/v1/sources`, `GET /api/v1/categories`, security schemes (`ApiConsumerKey`, future `HttpMessageSignature`), headers (`ETag`, `If-None-Match`, `If-Match`, `Idempotency-Key`, `Retry-After`, `RateLimit`, `Deprecation`, `Sunset`, `X-Request-Id`). |
| `docs/decisions/platform-api-and-telegram-bot-architecture.md`             | Unified ADR recording the `apps/admin` Platform API v1 refactor, immutable `api_enriched_feed` decision (citing `projects.enriched_at` mutability & `SchemaParityGate`), Option 1 autonomous `telegram.sv1.db`, `Telegram.Bot` import wall, and `RFC 9421` upgrade seam.                                                                                                                                                                                    |
| `docs/features/telegram-bot.md`                                            | Bot UX & domain spec: commands (`/start`, `/prefs`, `/lang`, `/pause`, `/resume`, `/stop`, `/help`), Mermaid onboarding state machine, `ar`/`en` message templates (`standard_card`, `compact_alert`, `digest_item`), `/fc` degradation matrix, `/ff` flag table, and rate limits.                                                                                                                                                                          |
| `apps/telegram/CHANGELOG.md`                                               | Per-app changelog scaffold.                                                                                                                                                                                                                                                                                                                                                                                                                                 |
| `apps/telegram/.env.example`                                               | Template only (`MOSTAQLK_TG_BOT_TOKEN`, `MOSTAQLK_TG_PLATFORM_API_URL`, `MOSTAQLK_TG_API_KEY`, `MOSTAQLK_TG_DATA_ROOT`, `MOSTAQLK_TG_POLL_INTERVAL_SECONDS`, `MOSTAQLK_TG_CHANNEL`, `MOSTAQLK_FF_*` notes). Zero real secrets.                                                                                                                                                                                                                              |

### 3.2 Existing Documents to Update

| Path                                                                                                    | Exact Update                                                                                                                                                                                                                                                                 |
| ------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `docs/decisions/repository-topology.md`                                                                 | Add `apps/telegram` to `apps/` tier, runnable targets table, and ASCII tree.                                                                                                                                                                                                 |
| `docs/architecture/db-architecture.md`                                                                  | Append `apps/telegram` -> `telegram.sv{N}.db` row and register 3NF `AdminPlatformApiSchemaModule` (`admin.platform_api`) and `TelegramBotSchemaModule` (`telegram.bot`). *(Do NOT edit §1 stale `project_details` line — owned by Agent A in `core-3nf-migration-plan.md`.)* |
| `docs/architecture/display-architecture.md`                                                             | Add **Telegram Message** surface class (`4096` UTF-16 message, `64` UTF-8 byte callback, `1024` caption, BiDi `\u2068...\u2069`, fallback ladder) and record `apps/telegram` as live caller of `LexiconResolver` & `LanguageDictionaryService`.                              |
| `docs/architecture/error-architecture.md`                                                               | Add **`TG`** (`TG-001`..`TG-010`) and **`API`** (`API-001`..`API-015`) module codes to `{DOMAIN}-{NNN}` + RFC 9457 3-audience mapping.                                                                                                                                       |
| `docs/architecture/seams-architecture.md`                                                               | Register `Telegram.Bot` behind `ITelegramTransport` and `IRequestSignatureVerifier` behind `PlatformApi` auth seam (1-file swap test + import walls).                                                                                                                        |
| `docs/feature-flags/index.md` & `docs/feature-flags/ff.config.json`                                     | Add `FeatureSurface.TelegramBot` + 5 flags (`platform.api_v1`, `telegram.bot_delivery`, `telegram.new_signups`, `telegram.digest_batching`, `telegram.webhook_mode`).                                                                                                        |
| `docs/TYPES_CATALOG.md`                                                                                 | Register new Tier-2 brands (Section 4.1).                                                                                                                                                                                                                                    |
| `docs/releases.md`, `docs/index.md`, `docs/steering/index.md`, `CHANGELOG.md` (index only), `AGENTS.md` | Add `apps/telegram` version/channel entries and Platform API v1 references.                                                                                                                                                                                                  |

---

## 4. Phase 1 — Shared Contracts: `/typing`, `/ff` & `/bugfree`

### 4.1 New Tier-2 Brands (`packages/MostaqlK.Types/Brands/`)

Private constructors, `From(...)`/`TryFrom(...)`, XML `<summary>`, zero raw CLR
leaks, update `packages/MostaqlK.Types/PublicAPI.Unshipped.txt`.

| Brand                  | Tier-1 Base      | Validation                                                                                                                          |
| ---------------------- | ---------------- | ----------------------------------------------------------------------------------------------------------------------------------- |
| `ApiConsumerId`        | `NonEmptyString` | ASCII URL-safe identifier (`[a-z0-9_-]{3,64}`), UTF-8 NFC.                                                                          |
| `ApiProjectId`         | `NonEmptyString` | Valid Crockford Base32 + Base37 Mod-37 checksum (13 chars canonical uppercase; forgiving decode maps `i/l->1`, `o->0`, strips `-`). |
| `TelegramChatId`       | `PlainLong`      | `!= 0` (allows negative group/channel IDs).                                                                                         |
| `TelegramMessageId`    | `PositiveInt`    | `> 0`.                                                                                                                              |
| `OpaquePageToken`      | `NonEmptyString` | Non-blank, UTF-8 NFC, `<= 2048` chars.                                                                                              |
| `TelegramCallbackData` | `NonEmptyString` | Non-blank, `Encoding.UTF8.GetByteCount(v) <= 64` (Telegram hard wire limit, critical for multi-byte Arabic!).                       |

### 4.2 Feature Flags (`packages/MostaqlK.Foundation/Core/FeatureFlags/`)

Add `TelegramBot` to `FeatureSurface` enum (`FeatureSurface.cs` +
`PublicAPI.Unshipped.txt`). Register in `FeatureFlags.cs` + `Defaults`:

| Key                        | Constant                              | Type                | Default | Owner      | Review By    | Chokepoint & OFF Behavior                                                                                                                     |
| -------------------------- | ------------------------------------- | ------------------- | ------- | ---------- | ------------ | --------------------------------------------------------------------------------------------------------------------------------------------- |
| `platform.api_v1`          | `FeatureFlags.PlatformApiV1`          | `ops` (kill switch) | `true`  | `admin`    | `2027-06-01` | Platform API group filter — returns **`404 Not Found`** RFC 9457 (never `403`, OFF looks nonexistent).                                        |
| `telegram.bot_delivery`    | `FeatureFlags.TelegramBotDelivery`    | `ops` (kill switch) | `true`  | `telegram` | `2027-06-01` | `DispatchDeliveriesUseCase` — sends **0** messages; feed sync & DB ledger remain intact.                                                      |
| `telegram.new_signups`     | `FeatureFlags.TelegramNewSignups`     | `ops`               | `true`  | `telegram` | `2027-06-01` | `HandleTelegramUpdateUseCase` (`/start` for unknown chat) — replies localized paused notice (`TG-008`); active subscribers continue normally. |
| `telegram.digest_batching` | `FeatureFlags.TelegramDigestBatching` | `release`           | `false` | `telegram` | `2027-06-01` | `DispatchDeliveriesUseCase` — OFF: `standard_card` (1/project); ON: `digest_item` grouped bursts.                                             |
| `telegram.webhook_mode`    | `FeatureFlags.TelegramWebhookMode`    | `release`           | `false` | `telegram` | `2027-06-01` | `Program.cs` transport selection — OFF: long polling; ON: signed webhook (Phase 6).                                                           |

**`/ff` Rules:** Evaluate once at the chokepoint and pass down (never scatter
inside `Core/`). Never drop tables/data when toggling OFF. Layer `/ff` cleanly
over `/fc` (never encode source limitations as flags).

### 4.3 `/bugfree` Reuse & New Single-Origin Helpers

- **Reuse existing owners:** `Presence.IsBlank`, `Placeholder` (`"—"`),
  `CanonicalTimestamp` + injected `TimeProvider` (zero
  `DateTime.Now`/`UtcNow`), `CanonicalEnum`, `TextNormalization`,
  `StringNormalization`, `LanguageDictionaryService` + `LexicalNumericRule`,
  `CanonicalEntityKey`, `Jitter` (non-additive retry backoff),
  `BudgetBandProfile`, `HttpFailurePolicy`, `BudgetFormatter` +
  `ISourceDescriptor.CurrencyPlacement`.
- **New single-origin helpers (one file per layer):**
  - `packages/MostaqlK.Foundation/Core/Primitives/CrockfordBase32Id.cs`
    (CSPRNG/deterministic 60-bit/120-bit Crockford Base32 + Base37 Mod-37
    encoder/decoder; zero DB checksum storage).
  - `packages/MostaqlK.Foundation/Core/Primitives/PatchValue.cs` (4-state
    `PATCH` representation: `Unspecified` vs explicit `null` vs value).
  - `apps/telegram/Core/TelegramHtmlEscaper.cs` (HTML `& < >` escape + BiDi
    First-Strong Isolate `\u2068...\u2069`).
  - `apps/telegram/Core/SentenceExcerptExtractor.cs` (total over
    null/empty/HTML-dirty text, preserves decimals like `$12.50`, splits on
    `.`, `؟`, `!`, newlines).
  - `apps/telegram/Core/TelegramMessageProfile.cs` (Bugfree Rule #7 notation
    profile table: `standard_card`, `compact_alert`, `digest_item`).

---

## 5. Phase 2 — `apps/admin` OCP Platform API v1 Refactor & Implementation

### 5.1 New Schema Module: `AdminPlatformApiSchemaModule : ISchemaModule`

File:
`apps/admin/src/MostaqlK.Admin/Persistence/AdminPlatformApiSchemaModule.cs`

- `ModuleId = "admin.platform_api"`, `Version = 1`,
  `DependsOn = ["core", "admin.ingestion"]`.
- Register in `AdminDatabaseMigrator.cs` and `Program.cs`. *(Minor XML doc
  drift `version 6 -> 7` in `AdminIngestionSchemaModule.cs` is handled by Agent
  A in `core-3nf-migration-plan.md`.)*
- **Tables (Dumb-Store SQLite Law — `INTEGER` 0/1 with `CHECK`, `TEXT` UTC
  ISO-8601 `"O"`, zero `datetime('now')`):**

```sql
-- 3NF immutable, strictly monotonic keyset feed for enriched projects
-- (no transitive dependency on source_id/site_project_id; leaves Core `projects` untouched!)
-- Note: read indexes `ix_projects_source_id_project_id` and `ix_project_skills_project_id`
-- are owned by Agent A in `0014_core_3nf_normalization.sql` (core-3nf-migration-plan.md).
CREATE TABLE IF NOT EXISTS api_enriched_feed (
    seq                   INTEGER PRIMARY KEY AUTOINCREMENT,
    project_id            INTEGER NOT NULL UNIQUE,
    first_enriched_at_utc TEXT NOT NULL,
    FOREIGN KEY (project_id) REFERENCES projects(project_id)
);

-- 3NF multi-consumer registry (Telegram #1, Discord, Webhooks, Mobile/Web, AI Agents)
CREATE TABLE IF NOT EXISTS api_consumers (
    consumer_id        TEXT PRIMARY KEY,
    name               TEXT NOT NULL,
    key_hash           TEXT NOT NULL,
    secondary_key_hash TEXT NULL,
    rate_limit_rpm     INTEGER NOT NULL CHECK (rate_limit_rpm > 0),
    status             TEXT NOT NULL CHECK (status IN ('active', 'revoked')),
    created_at_utc     TEXT NOT NULL,
    revoked_at_utc     TEXT NULL
);

-- Eliminates 1NF `scopes_json` array column violation
CREATE TABLE IF NOT EXISTS api_consumer_scopes (
    consumer_id TEXT NOT NULL,
    scope       TEXT NOT NULL,
    PRIMARY KEY (consumer_id, scope),
    FOREIGN KEY (consumer_id) REFERENCES api_consumers(consumer_id) ON DELETE CASCADE
);

-- ACID Idempotency-Key deduplication store for all mutating Platform API endpoints.
-- Note: response_headers_json / response_body_json are opaque HTTP wire-replay snapshots
-- (deliberate staleness per Ch. 26), NOT relational entity attributes — 3NF holds.
CREATE TABLE IF NOT EXISTS api_idempotency_keys (
    caller_id             TEXT NOT NULL,
    endpoint              TEXT NOT NULL,
    idempotency_key       TEXT NOT NULL,
    request_sha256        TEXT NOT NULL,
    status                TEXT NOT NULL CHECK (status IN ('in_progress', 'completed')),
    status_code           INTEGER NULL,
    response_headers_json TEXT NULL,
    response_body_json    TEXT NULL,
    created_at_utc        TEXT NOT NULL,
    expires_at_utc        TEXT NOT NULL,
    PRIMARY KEY (caller_id, endpoint, idempotency_key)
);

CREATE INDEX IF NOT EXISTS ix_api_idempotency_expires
    ON api_idempotency_keys (expires_at_utc);
```

- **One-time migration backfill:**
  `INSERT OR IGNORE INTO api_enriched_feed (project_id, first_enriched_at_utc)`
  selecting existing enriched rows from `projects` ordered by
  `COALESCE(enriched_at, discovered_at), project_id`.
- **Atomic feed append:** In `AdminIngestionStore.CommitEnrichmentAsync`,
  execute
  `INSERT OR IGNORE INTO api_enriched_feed (project_id, first_enriched_at_utc)`
  inside the **same SQLite transaction** as enrichment completion (never
  mutates `projects`; `RepositoryOwnershipGate` compliant!). Querying projects
  joins `api_enriched_feed f JOIN projects p ON p.project_id = f.project_id`.
- **Seed/CLI provisioning:** Provide a clean CLI/admin helper command to
  provision/rotate a consumer key (`api_consumers`), printing the plaintext key
  **once** and storing only its salted/SHA-256 hash.

### 5.2 Platform API Cross-Cutting Infrastructure (`apps/admin/src/MostaqlK.Admin/Api/Platform/`)

Build reusable, OCP-compliant middleware and primitives — mirroring
`IAdminPageModule`:

1. **`V1ApiRoutes.cs` (Centralized Typed Route Registry & URL-Encoded
   Builders):**
   - `Prefix = "/api/v1"` mounted **once** via
     `app.MapGroup(V1ApiRoutes.Prefix)`.
   - Zero hardcoded `/api/v1/...` strings anywhere else in code or tests
     (verified by `H6` static gate!).
   - Dynamic segment builders always call `Uri.EscapeDataString(segment)`.
2. **`IPlatformApiModule.cs` (OCP Endpoint Registration):**
   - `void MapEndpoints(RouteGroupBuilder group);`
   - Adding a new resource area (e.g. `WebhooksApiModule`,
     `OperationsApiModule`, `ExportsApiModule`) requires registering one class
     in DI — zero edits to `Program.cs` route blocks!
3. **Global RFC 9457 `ProblemDetails` + 3-Audience Error Mapper
   (`PlatformApiProblemMapper.cs`):**
   - Wire `builder.Services.AddProblemDetails()`, `app.UseExceptionHandler()`,
     `app.UseStatusCodePages()` so **every** `/api/*` error (including `400`,
     `401`, `403`, `404`, `405` + `Allow`, `413`, `429`, `500`, `503`) emits
     `application/problem+json`.
   - Shape:
     `{ type, title, status, code, detail, instance, traceId, errors: [{ field,
     offset, token, reason, suggestion }] }`.
   - Golden Machine-First Rule: deleting `detail` loses **zero** actionable
     information.
   - Refactor `DashboardEndpoints.Problem` to reuse the shared
     `PlatformApiProblemMapper` (eliminating duplicate error mapping).
4. **Strict JSON Serialization (`ConfigureHttpJsonOptions`):**
   - `UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow` (rejects
     unknown / mass-assignment fields with `400`).
   - Custom `JsonConverter<long>` and `JsonConverter<decimal>` emitting/reading
     exact strings (>53-bit JS safety).
   - UTF-8 NFC guard filter rejecting non-NFC IDs/map keys
     (`400 NON_NFC_STRING`).
5. **Security & Auth (`ApiConsumerAuthenticationHandler.cs` +
   `IRequestSignatureVerifier.cs`):**
   - Dedicated `"ApiConsumer"` scheme reading `X-Api-Key` (or
     `Authorization: Bearer`) and matching against `api_consumers` (`key_hash`
     or `secondary_key_hash` for zero-downtime dual-key rotation) via
     **`CryptographicOperations.FixedTimeEquals`**.

   - Scope policies: `"Scope:projects:read"`, `"Scope:sources:read"`,
     `"Scope:consumers:manage"`. Completely isolated from `"Administrator"`
     cookie auth (OWASP API5 / BFLA).
   - `IRequestSignatureVerifier` seam (`NoOpInternalVerifier` for key-only
     internal tier; `Rfc9421SignatureVerifier` ready for Phase 6 verifying
     `Content-Digest` over raw buffered body bytes +
     `Signature-Input`/`Signature` + 5-min replay window + strict `alg`
     allowlist + mandatory covered components).
   - Upgrade `AdminAuditService` with `RecordConsumerAsync(...)` (never
     requires interactive human `administrator_id`).
6. **Rate Limiting, Timeouts, Body Caps & Correlation:**
   - ASP.NET Core `AddRateLimiter` / `UseRateLimiter` partitioned by consumer
     ID hash (falling back to client IP for unauthenticated ingress) -> `429`
     RFC 9457 with **integer `Retry-After` seconds** (never HTTP-date) +
     `RateLimit` / `RateLimit-Policy` headers.
   - Kestrel timeouts + explicit `RequestSizeLimit` (`413 Content Too Large`).
   - W3C `traceparent` / `X-Request-Id` propagation middleware + centralized
     sink redaction (`Authorization`, `X-Api-Key`, `Cookie`, `Signature`, bot
     tokens).
   - `Deprecation` (`RFC 9745`), `Sunset` (`RFC 8594`), and `Link rel="sunset"`
     response header helper.
7. **Pagination, Hermetic Filtering, `FieldMask` & Idempotency Primitives:**
   - **`EncryptedPageTokenService.cs`:** AES-GCM authenticated encryption (via
     `IDataProtectionProvider` purpose `"MostaqlK.PlatformApi.PageToken.v1"` —
     **never** raw Base64!), encoding `{ seq, filterDigest, issuedAtUtc }`,
     uniform **60-minute TTL**. Reject tampered, expired, or
     `filterDigest`-mismatched tokens with `400`.
   - **`HermeticFilterParser.cs` (AIP-160 Subset AST):** Parses string DSL into
     an allowlisted AST (max 20 predicates, max depth 4), emitting
     **parameterized SQL only** (zero string interpolation!).

     - Allowlisted indexed fields for `projects`: `sourceId`, `categorySlug`,
       `publishedAtUtc`, `proposalCount`, `budgetMin`, `budgetMax`.
     - Rejects unknown fields (with closest-match `suggestion`), syntax errors
       (with char `offset`), type mismatches, unindexed fields, external joins,
       and array indexing (`skills[0]`) with **`400 INVALID_FILTER_*`**.
   - **`FieldMaskParser.cs`:** Parses repeated `?fieldMask=` query params with
     all 5 escaping rules (`.`, `*`, string map keys, backtick quoting, doubled
     backticks). Rejects `PATCH` `items.*.field` and `items[0]` globally.
     Unknown fields resolve silently to `undefined` (forward compatibility!).
   - **`IdempotencyMiddleware.cs`:** Implements the exact Ch 26 / IETF state
     machine over `api_idempotency_keys`
     (`(caller_id, endpoint, idempotency_key)` + `SHA-256` request hash +
     `in_progress` lock -> `409` + hash mismatch -> `409` + exact cached
     **deliberately stale** response + 5-min sliding TTL + fail-closed `503` on
     store outage). Ready for every mutating Platform API endpoint!
   - **Structured JSON Health Writer:** Keep `/health/live` strictly DB-free;
     emit structured JSON on `/health/live`, `/health/ready`,
     `/health/enrichment`.

### 5.3 Consumer-Agnostic Platform API v1 Modules (`IPlatformApiModule`)

All modules enforce chokepoint `FeatureFlags.PlatformApiV1` (`404` when OFF)
and `Cache-Control: private, no-store` (or
`private, max-age=0, must-revalidate` + strong `ETag` / `If-None-Match` ->
`304`) + `Vary: Authorization, X-Api-Key, Accept-Language`:

| Module                    | Endpoints                                                    | Key Contracts                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                  |
| ------------------------- | ------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **`ProjectsApiModule`**   | `GET /api/v1/projects`<br>`GET /api/v1/projects/{projectId}` | `projects:read` scope. **List:** keyset over `api_enriched_feed.seq ASC` (`maxPageSize` default `25`, max `100`, strict `400` on `<0`/`0`/`>100`), encrypted `pageToken`, hermetic `filter`, universal `?fieldMask=`, `{ results, nextPageToken }` (`""` terminates; intermediate empty page with non-empty token legal). **Get:** Crockford Base32 Mod-37 `ApiProjectId` (`400` bad checksum, `404` missing/masked), strong `ETag` + `304`, `?fieldMask=`. Unsupported methods -> `405` + `Allow: GET, HEAD`. |
| **`SourcesApiModule`**    | `GET /api/v1/sources`                                        | `sources:read` scope. Returns registered `ISourceModule` metadata dynamically: `sourceId`, `displayName`, `currencyIso`, `currencyPlacement`, full `/fc` `CapabilityManifest`, and `SourceLexicon` (`ar`/`en`) — OCP discovery for every consumer!                                                                                                                                                                                                                                                             |
| **`CategoriesApiModule`** | `GET /api/v1/categories`                                     | `sources:read` scope. Returns canonical `SharedFilterVocabulary` categories localized by `Accept-Language` (`ar`/`en`).                                                                                                                                                                                                                                                                                                                                                                                        |

**Documented Future Extension Modules (Contract-Ready in `API-CONTRACT.md`,
Zero Premature Tables):**

- `ConsumersApiModule` (`/api/v1/consumers` — Admin-managed CRUD + `:rotateKey`
  - `:revoke`)
- `WebhooksApiModule` (`/api/v1/webhooks` — outbound HMAC-signed webhook
  subscriptions, 5-min replay window, DLQ + `:replay`, **SSRF IP + redirect
  blocking**)
- `OperationsApiModule` (`/api/v1/operations/{id}` — LRO manager returning
  `200 OK` + `OperationError` on failed jobs, `:wait`, `:cancel`)

---

## 6. Phase 3 & Phase 4 — `apps/telegram` (Consumer #1, Clean 4-Circle Architecture)

### 6.1 Directory Layout (4-Circle Clean Architecture)

```text
apps/telegram/
├── Core/                               # CIRCLE 1–2: Pure Functional Core (0 I/O, 0 Telegram.Bot, 0 Arabic/source literals)
│   ├── OnboardingStateMachine.cs       # Pure (SubscriberSnapshot, BotInput) -> (SubscriberSnapshot, IReadOnlyList<BotAction>)
│   ├── ProjectMatchPolicy.cs           # Pure matching using SharedFilterVocabulary + SourceId (empty categories = all)
│   ├── TelegramMessageFormatter.cs     # Profile engine + CapabilityEvaluator (/fc) + LexiconResolver + LanguageDictionaryService
│   ├── TelegramMessageProfile.cs       # Bugfree Rule #7 notation table (standard_card, compact_alert, digest_item)
│   ├── TelegramHtmlEscaper.cs          # Single-origin HTML escape (& < >) + BiDi isolate (\u2068...\u2069)
│   ├── SentenceExcerptExtractor.cs     # Single-origin total extractor (preserves decimals, splits Arabic ؟ / . / ! / newline)
│   ├── ITelegramCopyPack.cs            # OCP copy contract keyed by LanguageTag
│   ├── BuiltInTelegramCopyPacks.cs     # ar + en packs with BCP-47 fallback (ar-EG -> ar -> en)
│   ├── DeliverySchedulerPolicy.cs      # 30/s global, 1/s per chat, Retry-After integer seconds + Bugfree Jitter + retry budget
│   └── TelegramErrors.cs               # DomainError factory (TG-001..TG-010); Throw / Result<T> / Neither contract discipline
├── Ports/                              # Dependency-Inversion Interfaces (MostaqlK.Types brands + Result<T> only)
│   ├── ITelegramTransport.cs
│   ├── IPlatformApiClient.cs           # FetchProjectsPageAsync, FetchSourcesAsync, FetchCategoriesAsync
│   ├── ISubscriberRepository.cs
│   ├── IDeliveryLedgerRepository.cs
│   └── IFeedCursorRepository.cs
├── Application/                        # Thin Use-Case Orchestrators (chokepoint /ff checks, BatchResult<T>)
│   ├── HandleTelegramUpdateUseCase.cs  # /start, /prefs, /lang, /pause, /resume, /stop, /help + edit-in-place callbacks
│   ├── SyncFeedAndEnqueueUseCase.cs    # Pages Platform API v1 -> matches active subscribers -> atomic ledger enqueue + cursor save
│   └── DispatchDeliveriesUseCase.cs    # Claims due rows -> formats -> paces -> sends -> updates ledger & 403 blocked state
├── Infrastructure/                     # CIRCLE 4: Sealed Details & Vendor Adapters
│   ├── Telegram/TelegramBotAdapter.cs  # ONLY file importing Telegram.Bot (long-polling now; webhook Phase 6)
│   ├── PlatformApi/PlatformApiHttpClient.cs # OWASP API10 strict validation, timeouts, Retry-After seconds, Jitter, 10% retry budget
│   └── Persistence/
│       ├── TelegramBotSchemaModule.cs  # ISchemaModule (telegram.bot v1) on telegram.sv1.db
│       ├── SqliteSubscriberRepository.cs
│       ├── SqliteDeliveryLedgerRepository.cs
│       └── SqliteFeedCursorRepository.cs
├── Hosting/                            # BotPollingHostedService, FeedBroadcastHostedService
├── Configuration/TelegramBotOptions.cs # Startup-validated fail-fast 3-bucket Config SSOT
├── Program.cs                          # Pure DI Composition Root (sole site for ISourceModule registration if needed)
├── MostaqlK.Telegram.csproj
├── .env.example
└── CHANGELOG.md
```

### 6.2 `apps/telegram` Error Codes (`TelegramErrors.cs`) & Display/FC Rules

- **3 Error Contracts:** `Throw` (startup config & schema faults), `Result<T>`
  (all expected transport/HTTP/validation/SQLite errors via `TelegramErrors.cs`
  ONLY — `ErrorHandlingAudit` Rule A), `Neither` (telemetry tagged
  `[NeitherContract]` / `[ErrorOutcome]`). Never catch
  `OperationCanceledException`. Aggregate loop faults in `BatchResult<T>`.
- **Codes:** `TG-001` invalid/oversized callback · `TG-002` Telegram `429` rate
  limit · `TG-003` Telegram `403` blocked · `TG-004` Platform API
  transient/timeout/`5xx` · `TG-005` Platform API `404` (`platform.api_v1` OFF)
  · `TG-006` Platform API `400` (bad token / schema drift) · `TG-007` >4096
  UTF-16 fallback · `TG-008` signups paused (`telegram.new_signups` OFF) ·
  `TG-009` SQLite busy/write error · `TG-010` unrecognized command.
- **`/fc` Graceful Degradation:** Query `CapabilityEvaluator` per field
  (`budget`, `proposalCount`, `duration`, `skills`, `ownerRating`): `Full` ->
  render value (or Bugfree `Placeholder` `"—"` if listing omitted); `Partial`
  -> render with caveat; `Unavailable` -> **omit line completely** (never `"0"`
  or `"—"`!).
- **Adaptive `LexiconResolver`:** Single-source alert cards use **native**
  marketplace terms; multi-source onboarding/`/prefs`/digest headers use
  **neutral** terms.

- **Currency & Plurals:** `ISourceDescriptor.CurrencyPlacement`
  (`Prefix`/`Suffix`) via `BudgetFormatter`, BiDi-wrapped `\u2068...\u2069`,
  Arabic plurals via `LexicalNumericRule` (`1` / `2` / `3–10` / `11+`),
  progressive truncation ladder guaranteeing valid balanced HTML `<= 4096`
  UTF-16 code units.
- **Dynamic Discovery via Platform API (or Registry):** Source list and
  category choices come dynamically from `GET /api/v1/sources` and
  `GET /api/v1/categories` (cached with `ETag`/`304`), proving true OCP
  extensibility when a 3rd source ships!

### 6.3 `TelegramBotSchemaModule : ISchemaModule` (`telegram.sv1.db`)

Serialized via `DbWriteContext` + `WritePolicies` (`WAL`, `foreign_keys = ON`,
`busy_timeout = 5000`, `synchronous = NORMAL`, zero `datetime('now')`, UTC
ISO-8601 `"O"`):

```sql
CREATE TABLE IF NOT EXISTS telegram_subscribers (
    chat_id         INTEGER PRIMARY KEY CHECK (chat_id <> 0),
    display_name    TEXT NOT NULL,
    language_tag    TEXT NOT NULL DEFAULT 'ar',
    state           TEXT NOT NULL CHECK (state IN ('onboarding', 'active', 'paused', 'blocked')),
    onboarding_step TEXT NOT NULL CHECK (onboarding_step IN ('sources', 'categories', 'confirm', 'complete')),
    row_version     INTEGER NOT NULL DEFAULT 1,
    created_at_utc  TEXT NOT NULL,
    updated_at_utc  TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS telegram_subscriber_sources (
    chat_id   INTEGER NOT NULL,
    source_id TEXT NOT NULL,
    PRIMARY KEY (chat_id, source_id),
    FOREIGN KEY (chat_id) REFERENCES telegram_subscribers(chat_id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS telegram_subscriber_categories (
    chat_id       INTEGER NOT NULL,
    category_slug TEXT NOT NULL,
    PRIMARY KEY (chat_id, category_slug),
    FOREIGN KEY (chat_id) REFERENCES telegram_subscribers(chat_id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS telegram_cached_projects (
    source_id        TEXT NOT NULL,
    site_project_id  TEXT NOT NULL,
    title            TEXT NOT NULL,
    description      TEXT NULL,
    category_slug    TEXT NULL,
    budget_text      TEXT NULL,
    budget_min       TEXT NULL,
    budget_max       TEXT NULL,
    currency_iso     TEXT NULL,
    proposal_count   INTEGER NULL,
    duration_text    TEXT NULL,
    owner_rating     TEXT NULL,
    url              TEXT NOT NULL,
    published_at_utc TEXT NULL,
    cached_at_utc    TEXT NOT NULL,
    PRIMARY KEY (source_id, site_project_id)
);

CREATE TABLE IF NOT EXISTS telegram_cached_project_skills (
    source_id       TEXT NOT NULL,
    site_project_id TEXT NOT NULL,
    skill_name      TEXT NOT NULL,
    PRIMARY KEY (source_id, site_project_id, skill_name),
    FOREIGN KEY (source_id, site_project_id)
        REFERENCES telegram_cached_projects(source_id, site_project_id) ON DELETE CASCADE
);

-- Strictly 3NF delivery ledger: no duplicated payload_snapshot_json per subscriber!
-- Retries and digest_batching join telegram_cached_projects (+ skills) cleanly.
CREATE TABLE IF NOT EXISTS telegram_delivery_ledger (
    chat_id             INTEGER NOT NULL,
    source_id           TEXT NOT NULL,
    site_project_id     TEXT NOT NULL,
    status              TEXT NOT NULL CHECK (status IN ('pending', 'sent', 'failed_retryable', 'failed_permanent')),
    telegram_message_id INTEGER NULL,
    attempt_count       INTEGER NOT NULL DEFAULT 0,
    next_retry_at_utc   TEXT NULL,
    last_error_code     TEXT NULL,
    created_at_utc      TEXT NOT NULL,
    sent_at_utc         TEXT NULL,
    PRIMARY KEY (chat_id, source_id, site_project_id),
    FOREIGN KEY (chat_id) REFERENCES telegram_subscribers(chat_id) ON DELETE CASCADE,
    FOREIGN KEY (source_id, site_project_id)
        REFERENCES telegram_cached_projects(source_id, site_project_id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS idx_delivery_ledger_due
    ON telegram_delivery_ledger (status, next_retry_at_utc, created_at_utc);

CREATE TABLE IF NOT EXISTS telegram_feed_cursors (
    feed_name          TEXT PRIMARY KEY,
    opaque_page_token  TEXT NOT NULL,
    last_synced_at_utc TEXT NOT NULL
);
```

### 6.4 Key Resilience Rules in `SyncFeedAndEnqueueUseCase` & `PlatformApiHttpClient`

- **Atomic 3NF Sync + Cursor Save:** Insert project facts once into
  `telegram_cached_projects` + `telegram_cached_project_skills`, enqueue
  `INSERT OR IGNORE` pending rows into `telegram_delivery_ledger`, **and**
  update `telegram_feed_cursors["projects"]` inside the **same SQLite
  transaction**.
- **3-Tier Retry Matrix:** `408`/`421`/`425`/`429`/`503` -> always retriable
  (honor integer `Retry-After` seconds + Bugfree `Jitter`).
  `400`/`401`/`403`/`404`/`405`/`412` -> never auto-retry. `500`/`502`/`504` ->
  retriable only on idempotent `GET` or `Idempotency-Key`-protected calls.
- **Client Retry Budget:** Halt outbound retry amplification if retries exceed
  `10%` of recent traffic.

---

## 7. Phase 5 — Verification: 4 Rings + 6 Hostile Suites (`H1`–`H6`) + 16 Headless E2E + 12 CI Gates

### 7.1 Ring 1 — Pure Functional Core Unit Tests (Mock-Free)

Place in `apps/admin/tests/MostaqlK.Telegram.Tests/` (added to `MostaqlK.slnx`
and `MostaqlK.Web.slnx`) and `apps/admin/tests/MostaqlK.Admin.Tests/`:

- `CrockfordBase32Id` round-trip, forgiving decode (`i/l->1`, `o->0`, `-`),
  invalid checksum rejection, DB checksum strip invariant.
- `HermeticFilterParser` valid AST, SQL parameterization, unknown field +
  `suggestion`, char `offset`, unindexed field `400`, `skills[0]` `400`,
  predicate cap (`> 20`).
- `FieldMaskParser` 5 escaping rules, backticks, nested `.`, `*`, unknown field
  -> `undefined`, ban `PATCH items.*.x` & `items[0]`.
- `PatchValue<T>` 4-state (`unspecified` vs explicit `null` vs zero-value vs
  value).
- `OnboardingStateMachine`, `ProjectMatchPolicy`, `TelegramHtmlEscaper`,
  `SentenceExcerptExtractor`, `TelegramMessageFormatter` (3 profiles, `4096`
  cap, balanced HTML, `/fc`, `LexiconResolver`, `ar`/`en` plurals),
  `DeliverySchedulerPolicy`, and all 6 new `/typing` brands.

### 7.2 Ring 2 — Real-Engine SQLite Tests (Prod-DB Abort Guard + Same Engine)

- `AdminPlatformApiSchemaModule` and `TelegramBotSchemaModule` via
  `SchemaMigrationRunner`: verify checksums, `PRAGMA foreign_key_check == 0`,
  `api_enriched_feed` backfill & immutable `seq` under re-enrichment
  (`UpsertDetailsAsync` twice -> `seq` unchanged, single row!), 3NF FK cascades
  (`api_consumers` -> `api_consumer_scopes`; `telegram_cached_projects` ->
  `telegram_cached_project_skills` & `telegram_delivery_ledger`), **500
  subscribers matching 1 project store exactly 1 row in
  `telegram_cached_projects`**, `INSERT OR IGNORE` dedup, atomic rollback on
  simulated mid-transaction fault, and `DbWriteContext` concurrency.

### 7.3 Ring 3A — 6 Hostile Torture Suites (`H1`–`H6`) Against `WebApplicationFactory` + Real Temp `admin_live.db`

- **`H1` — Serialization, Temporal & Unicode:** Decomposed Unicode (`"e\u0301"`
  -> `400 NON_NFC_STRING`), `\u0000`, `Int64.MaxValue` exact string round-trip,
  `decimal` `0.1 + 0.2`, `null` vs `""` vs omitted, DST/civil dates, Eastern
  Arabic digits (`١٢٣`) on ingress, invalid Base32 checksum (`400`) vs valid
  absent (`404`).
- **`H2` — Concurrency & Idempotency:** 20 simultaneous identical mutations
  with one `Idempotency-Key` -> **exactly 1 execution** + identical cached
  response (and `409` on concurrent `in_progress`); same key + mutated body ->
  `409`; `ETag`/`If-Match` concurrent race -> 1 success + `412`; concurrent
  duplicate unique insert -> `409` (zero `500`).
- **`H3` — OWASP Security, BFLA/BOLA/BOPLA & Replay:** Admin cookie without API
  key -> `403`; wrong/revoked key -> `401`; dual-key rotation (old secondary
  key still `200`, revoked `401`); mass-assignment extra JSON field -> `400`
  (`UnmappedMemberHandling.Disallow`); strict OpenAPI
  `additionalProperties: false` schema validation (zero leaked DB columns);
  SQLi in `filter` -> `400`; `405` + `Allow` on
  `POST`/`DELETE /api/v1/projects`; `RFC 9421` `alg="none"` / tampered digest /
  10-min replay -> `401` (unit test against verifier seam); zero stack
  traces/SQL/keys in any RFC 9457 body.
- **`H4` — Scale, Rate-Limit & Pagination:** Sparse multi-page scan with an

  **intermediate empty page `{ results: [], nextPageToken: "..." }`** proving
  client never terminates early; `maxPageSize=-1`/`0`/`101`/`abc` -> `400`;
  tampered/expired/filter-swapped `pageToken` -> `400`; burst hitting consumer
  rate limit -> `429` + **integer `Retry-After` seconds**; oversized body ->
  `413`.
- **`H5` — Recovery & Real Durability:** Full host restart proving
  `api_enriched_feed`, `api_consumers`, `api_idempotency_keys`, and
  `telegram.sv1.db` state persist cleanly; `platform.api_v1 = false` ->
  **`404`**.

- **`H6` — Static Implementation Hygiene (`ParserTests`):** Zero hardcoded
  `/api/v1/` strings outside `V1ApiRoutes.cs`, zero raw ORM returns, zero empty
  `catch {}`, zero `localhost` checks in handlers, zero `isTest`/fixtures in
  prod assemblies, prod-DB abort guard present, `ar`/`en` copy-pack key parity
  100%, `TopologyBoundaryGate` updated, **`TelegramSdkImportWallGate`**, and
  zero unjustified `#pragma warning disable`.

### 7.4 Ring 3B — Headless End-to-End Bot Suite (`TG-E2E-01` .. `TG-E2E-16`)

Zero live Telegram calls, zero UI automation — real `WebApplicationFactory`
Platform API v1 + real temp `admin_live.db` + real `PlatformApiHttpClient` +
real temp `telegram.sv1.db` + Contract-Verified `FakeTelegramTransport`:

| ID          | End-to-End Scenario                                                                 | Key Assertion                                                                                                |
| ----------- | ----------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------ |
| `TG-E2E-01` | Full `/start` onboarding (`sources` -> `categories` -> `confirm`)                   | Persisted in `telegram.sv1.db`; survives full host rebuild                                                   |
| `TG-E2E-02` | Admin enriches project -> `api_enriched_feed` -> sync -> dispatch                   | Matching subscriber gets 1 card; ledger marked `sent` + `telegram_message_id`                                |
| `TG-E2E-03` | Crash-recovery idempotency (fault injected after send / mid-batch)                  | Restart yields **0 duplicate** sends and completes remaining `pending` rows                                  |
| `TG-E2E-04` | Re-enrichment of existing project (`enriched_at` changes!) + late-enriched `T0->T2` | `api_enriched_feed.seq` stays immutable; **0 skips, 0 dupes**                                                |
| `TG-E2E-05` | `/fc` graceful degradation (`Unavailable` vs `Full` omitted)                        | `Unavailable` row omitted completely (never `"0"`); `Full` omitted renders `"—"`                             |
| `TG-E2E-06` | `/fc` `LexiconResolver` native vs neutral terminology                               | Single-source card = native term; multi-source onboarding = neutral term                                     |
| `TG-E2E-07` | `/architecture` Display BiDi & `4096` wire cap                                      | `$100.00 - $250.00` wrapped in `\u2068...\u2069`, `CurrencyPlacement`, valid balanced HTML `<= 4096`         |
| `TG-E2E-08` | Multi-language `/lang en` & `/lang ar` + `LexicalNumericRule`                       | Copy switches immediately; Arabic 1/2/3-10/11+ plural forms accurate                                         |
| `TG-E2E-09` | Telegram `429` (`Retry-After: 30`)                                                  | Ledger `failed_retryable`, `next_retry_at_utc = now + 30s`, succeeds after `TimeProvider` advance            |
| `TG-E2E-10` | Telegram `403` (bot blocked)                                                        | Ledger `failed_permanent`; subscriber `blocked`; future syncs skip subscriber                                |
| `TG-E2E-11` | `/pause`, `/resume`, `/prefs`, `/stop` lifecycle                                    | Exact state transitions and alert suppression/resumption                                                     |
| `TG-E2E-12` | `/ff` `telegram.bot_delivery = false`                                               | Sync still enqueues; **0 sends**; flipping ON drains backlog                                                 |
| `TG-E2E-13` | `/ff` `platform.api_v1 = false`                                                     | Platform API returns **`404`**; bot logs `TG-005` cleanly, cursor intact                                     |
| `TG-E2E-14` | `/ff` `telegram.new_signups = false`                                                | Unknown `/start` gets `TG-008`; active subscribers keep receiving alerts                                     |
| `TG-E2E-15` | `/ff` `telegram.digest_batching = true`                                             | Burst of 5 projects collapses into 1 `digest_item` message                                                   |
| `TG-E2E-16` | OCP 3rd-source proof (synthetic `ISourceModule` in Admin)                           | Appears dynamically via `GET /api/v1/sources` in bot onboarding & alerts with **0 edits** to `apps/telegram` |

### 7.5 12 Mandatory CI Quality Gates Mapping

1. OpenAPI lint (`spectral lint` on `platform-api-v1.openapi.yaml`).
2. Backward-compat diff (`oasdiff breaking` on PRs).
3. Strict static typing & analyzers (`EnforceCodeStyleInBuild`,
   `TypingTiersGate`, `PublicApiAnalyzers`).
4. Wire serialization & temporal (`H1`).
5. OWASP security, authz, masking & rate-limit (`H3`, `H4`).
6. Partial update `FieldMask` & strict `Filter` (`H1`, `H3`).
7. Pagination keyset + sparse empty page + atomic batch (`H4`, `TG-E2E-04`).
8. Safety, `ETag`/`If-Match` `412`, `Idempotency-Key` SHA-256 `409` (`H2`).
9. LRO/revision contract checks (when `OperationsApiModule` lands).
10. Real-engine SQLite parity, prod-DB abort guard, restart durability
    (`Ring 2`, `H5`).
11. `ar`/`en` translation-key parity, ASCII wire digits, strict OpenAPI
    response validation (`H6`, `TG-E2E-08`).
12. `Directory.Packages.props` alignment + `dotnet list package --vulnerable` +
    dead-code scan.

---

## 8. Phase 6 — Deferred Production Hardening (Webhook, `RFC 9421` & Public Deploy)

1. Implement `TelegramWebhookEndpoint` inside
   `apps/telegram/Infrastructure/Telegram/` (gated by `telegram.webhook_mode`),
   verifying `X-Telegram-Bot-Api-Secret-Token` in constant time
   (`FixedTimeEquals`) and deduplicating on `update_id`. **Zero edits** to
   `Core/`, `Ports/`, or `Application/`.
2. Enable `Rfc9421SignatureVerifier` behind `IRequestSignatureVerifier` for
   regulated/public B2B consumers.
3. Harden Linux `DataProtection` key-ring encryption at rest (X.509 cert / KMS
   / encrypted mount).
4. Add outbound `WebhooksApiModule` (HMAC + 5-min replay + DLQ + `:replay` +

   **SSRF IP & redirect blocking**) and `OperationsApiModule`
   (`/api/v1/operations/*`) as Consumers #2+.

---

## 9. Ordered Execution Checklist & Verification Commands

- [ ] **Phase 0:** Branch `feat/telegram` off `canary`; author/update all docs
  in Section 3 (including `docs/api/API-CONTRACT.md` and
  `platform-api-v1.openapi.yaml`).
- [ ] **Phase 1:** Add 6 `/typing` brands + `PublicAPI.Unshipped.txt`,
  `FeatureSurface.TelegramBot` + 5 `/ff` flags, `CrockfordBase32Id`,
  `PatchValue<T>`.
- [ ] **Phase 2:** Refactor `apps/admin` Platform API infrastructure
  (`AdminPlatformApiSchemaModule`, `V1ApiRoutes`, `IPlatformApiModule`, global
  `ProblemDetails`, `UnmappedMemberHandling.Disallow`,
  `ApiConsumerAuthenticationHandler`, `IRequestSignatureVerifier`,
  `AdminAuditService.RecordConsumerAsync`, `RateLimiter`,
  `EncryptedPageTokenService`, `HermeticFilterParser`, `FieldMaskParser`,
  `IdempotencyMiddleware`, structured JSON health checks, `ProjectsApiModule`,
  `SourcesApiModule`, `CategoriesApiModule`).
- [ ] **Phase 3–4:** Scaffold `apps/telegram` (`MostaqlK.slnx`,
  `MostaqlK.Web.slnx`, `Directory.Packages.props`), build `Core/`, `Ports/`,
  `TelegramBotSchemaModule` (`telegram.sv1.db`), `TelegramBotAdapter`,
  `PlatformApiHttpClient`, 3 Use Cases, `TelegramBotOptions`, `Hosting/`,
  `Program.cs`.
- [ ] **Phase 5:** Implement Ring 1, Ring 2, `H1`–`H6`,
  `TG-E2E-01`..`TG-E2E-16`, update `TopologyBoundaryGate`, add
  `TelegramSdkImportWallGate`, extend
  `TestNoSourceIdStringLiteralsInSharedCode` & `ErrorHandlingAudit`.

```powershell
## Fast repo gates + ParserTests (Topology, Typing, Bugfree, FF, FC, Import Wall, H6)
powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1 -Quick

## Platform API v1 Hostile Suites + Admin regression tests
dotnet test apps/admin/tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj

## Telegram Bot unit + SQLite + headless TG-E2E-01..16 suite
dotnet test apps/admin/tests/MostaqlK.Telegram.Tests/MostaqlK.Telegram.Tests.csproj

## Core & Engine regression tests
dotnet test apps/admin/tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj

## Dependency vulnerability audit (Gate 12)
dotnet list MostaqlK.slnx package --vulnerable --include-transitive
```
