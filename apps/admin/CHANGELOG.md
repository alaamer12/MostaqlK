# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased] — shared Engine and Blazor Admin

### Added (1.0.3)

- Hierarchical Feature Capability Orchestrator (`packages/MostaqlK.Engine/Core/Capabilities/`): dot-delimited `CapabilityId` (`Feature` -> `Micro` -> `Column`), schema-bound `CapabilityCatalog` / `SourceCapabilityManifest`, `CapabilityEvaluator` (`Full` / `Partial` / `Unavailable` coverage + dynamic parity matrix builder + optional `/ff` feature-flag evaluation), and generalized `FieldSpec.RequiredCapability`.
- Platform Terminology (`packages/MostaqlK.Engine/Core/Terminology/`): `SourceLexicon` and `LexiconResolver` resolving single-source native Arabic/English labels (e.g. مستقل vs منفّذ) versus multi-source neutral terminology.
- Polymorphic Canonical Values & T→T+1 Schema Evolution (`packages/MostaqlK.Engine/Core/Canonical/`, `Services/Diagnostics/FieldDriftLogger.cs`): `CanonicalMoney`, `CanonicalQuantity`, `CanonicalDuration`, `ISourceNormalizer` / `CanonicalValueNormalizer` (inference-first recovery marking `InferredDrift` vs single-field `Unrecoverable` without blocking ingestion or poisoning cross-source aggregates), and dedicated rotating `FieldDriftLogger` (`5 MiB`, `20` files/day, `7`-day retention via `LogDirectoryPurger`).
- Admin data layer & projection parity: SQLite `admin.ingestion` v6 (`project_snapshots` canonical shape/currency/billing/quality columns + `field_drift_events` + `FieldDriftLogger` DI wiring in `AdminIngestionStore`), DuckDB projection v5 (`projection_bidders` + canonical budget columns + unrecoverable-excluded aggregates), multi-source `AnalyticsScope` / `?sources=` endpoint + `SourceLineageSummary` on `QueryEnvelope<T>`, and lineage-aware `ExportQueryCatalog` (`economics`, `lifecycle`, `projection_bidders`-backed `freelancers`).
- Mechanical drift gate (`apps/admin/tools/ParserTests/CapabilityAndLexiconGate.cs`), `.repertoire/design/admin/mostaqlk_multi_platform_admin_v3_5.html` archive + codebase reconciliation README, `/dtb` ADR `docs/decisions/capability-orchestrator-and-lineage.md`, and `docs/CONTRACTS.md` (`C-008`–`C-011`) + `docs/UNITS.md` updates.
- OCP Language Tree & Dictionary Service (`packages/MostaqlK.Engine/Core/Languages/`): BCP-47 `LanguageTag` fallback chains (`ILanguagePack`, `LanguagePack`, `BuiltInLanguagePacks`, `LanguageDictionaryService`, `LexicalNumericRule`, `DurationUnitScale`), universal `TextNormalization` digit/diacritic/BiDi primitives (zero duplicate digit/diacritic loops across 531 files), and 100% dictionary-driven `CanonicalValueNormalizer` (zero inline Arabic literals).
- Three-tier `/typing` contracts (`packages/MostaqlK.Engine/Core/Types/{Brands,Shapes}/`): `LanguageTag`, `LabelKey`, `FieldKey`, `SectionKey`, `CurrencyIso`, `FailureCode`, `AdminPageKey`, `BudgetBandKey`, `ExtractionPath`, `AnalyticsCohort`, and `SchemaColumnRef`; single-origin `FieldCatalog` shared across `MostaqlSource`/`NafezlySource`; typed boundaries in `MostaqlK.Admin` (`DashboardPageReader`, `ProjectionFactMapper`, `AdminIngestionStore`, `AnalyticsScope`, `AdminPages`, `DashboardQueryService`, `ExportService`).
- Hardened mechanical gates (`BugfreeLayerAndGuardGate`, `CapabilityAndLexiconGate`, `TestNoSourceIdStringLiteralsInSharedCode` covering `apps/admin/src/MostaqlK.Admin`), `/dtb` ADR `docs/decisions/language-tree-and-type-hardening.md`, and `C-012`–`C-013` contract registry entries.

### Added (1.0.2)

- Scrape-failure diagnostics on the project row: schema step 10 (`projects.enrichment_error` + `enrichment_error_at`) stores the bounded "CODE: message" detail and timestamp of the last enrichment failure. The desktop worker stamps it via `MarkBacklogFailedAsync` (Failed status only when terminal) and the admin store stamps it on `MarkFailureAsync`/parser-level `MarkProjectEnrichmentFailedAsync`; both upsert paths clear it on success. `ProjectDetails` reads the columns back for future UI surfacing.

### Added (1.0.1)

- Mostaql recurring-contracts fields (site feature live 2026-11-12): the detail parser now resolves the «نوع المشروع» (`project_type`: مبلغ ثابت / عقد متجدد) and «يتجدد كل» (`renewal_period`) meta rows through the shared label-driven/structural combinator, `ProjectDetails` carries both verbatim, schema step 9 (`Migrations/0009_add_project_type.sql`) adds the two nullable `projects` columns, both repository upserts and details readers persist them, and Mostaql's `SchemaMap` renders them as «نوع المشروع»/«يتجدد كل» rows in site order. Nafezly and pre-feature pages simply omit the rows (capability truth — null ⇒ no row).

### Added (dev100)

- Cross-source row identity (ADR-0016): `ISourceDescriptor.InternalIdCapacity`, `SourceRegistry` rejection of invalid and overlapping id windows and out-of-window site ids, and schema step 7 (`Migrations/0007_owners_composite_key.sql`) rebuilding `owners` on the composite `(source_id, owner_id)` key that the upserts already claimed to arbitrate.
- Per-source rate ceiling on the descriptor (`MaxRequestsPerMinute`), enforced by `SourceCadence`, and Admin Hangfire recurring schedules derived from each source's declared minimum safe poll interval instead of one global minute.
- `tools/MockupBaselines`: re-renders every mockup frame at its declared viewport and rewrites the mockup baseline manifest, so the visual gate compares an actual viewport render rather than a cropped full-page capture.
- `docs/deployment/railway.md` — operator runbook listing only the configuration the code actually reads, plus the ADR index in `docs/toc.yml`.
- Desktop regression coverage from the Engine extraction: process-wide crash sink that survives a suspended UI thread, release channel stamped into the desktop host, `FilePreferences` reload after external writes, backgrounded admin polling, crash-artifact globbing in `StressTest`, and a sticky readiness fault instead of a silent per-cycle retry.

### Fixed (dev100)

- Owner upserts conflict on `(source_id, owner_id)` in both writers and `ProjectRepository` owner joins carry `source_id`, so a numeric collision between platforms can no longer overwrite another platform's rows; Nafezly's name-derived owner id is folded into its own window instead of overflowing through `Math.Abs`.
- The Admin awaits schema installation before source readiness starts, closing a first-boot `SQLITE_BUSY` race against the analytics outbox's own self-install on an empty volume.
- Container and platform configuration: `linux-x64` framework-dependent publish, `RAILWAY_RUN_UID=1000` so the mounted volume belongs to the running user, healthcheck timeout at the platform default with a 30-second drain, heap hard limit matching ADR-0011, `libstdc++6` verified at build time, and `UseStaticWebAssets` limited to Development.
- Memory reporting: the cgroup reader uses the container limit instead of the host's RAM, the memory governor measures the managed heap against that ceiling rather than total commit, and the disk usage probe measures the volume that actually holds `Admin:DataRoot` on both Windows and Linux. An explicitly configured `Admin:HangfireWorkerCount` now outranks the value the settings UI persisted.
- Four dashboard states that reported something other than the truth: the prerendered pass no longer paints an error before interop, a lost circuit now raises the stale-data banner with a reload action, the "last updated" stamp advances on background refreshes instead of freezing at first render, and exports are verified through the response instead of assumed from a button click. Browser listeners are released on teardown and data regions carry `aria-busy` while they reload.
- Chart legends use the dataset name instead of a literal, data tables say when the query capped their rows instead of implying the result was complete, and every displayed timestamp is formatted as UTC rather than silently shifted to the server's local time.
- Mobile layout composes data before chrome: the metric grid renders above the status band and the scope controls collapse into a disclosure that opens only when a filter is actually in effect, so the fold test can assert real content above the viewport line.
- E2E fidelity: the offline dashboard fixture states the same per-page status, warnings and missing-value cells the real query service produces; the chart gate asserts chart population against that status and waits for the paint; the visual gate compares against both the mockup reference and the approved implementation baselines and refuses baselines that are not viewport renders; export requests wait out the single-flight gate instead of failing on a 429; concurrent harness runs are blocked by a named mutex.
- The visual gate rejected its own perfect matches: the heatmap guard demanded two distinct colors even when nothing changed, so fourteen identical-pair comparisons failed with pixel similarity 1.000. It now fires only when the comparison reports changed pixels that the difference image cannot show.
- A failing E2E run no longer erases its own evidence: `dotnet test`'s stderr `[FAIL]` line was a terminating error under `Stop`, so the artifact manifest recorded zero counts and no test-name categories precisely when the detail was needed. The exit code is the only verdict now.
- `SourceReadiness` no longer replays a stale fault: a waiter that was already cancelling left the faulted initialization cached, so every later fetch inherited it instead of retrying.
- Each page's own filter panel collapses into a disclosure on compact layouts, as the shared scope filters do, so economics and lifecycle keep their metrics above the phone fold; the fold gate reports every offending route rather than the first.
- Interaction chrome follows the mockup's own values: toast entry animation, pressed states for rail and navigation controls and the primary button, and the dialog surface (radius, border, padding, width cap, shadow, backdrop) instead of MudBlazor's Material defaults.
- Exports during a projection rebuild are now described rather than discovered: the rebuild drops and rewrites `projection_meta`, so `analytics.projection_stale` (HTTP 503) is the honest answer for the duration of the job, and the offline browser suite waits for the job instead of failing on the window it opened. No recurring job performs a full rebuild, so this is operator-triggered or first-seed only — recorded in `docs/deployment/railway.md`.
- `Pages/Index.razor` declares `[AllowAnonymous]`: it is a redirect and renders no data, but the assembly-wide rule that every route except the sign-in set is administrator-only cannot hold if the anonymous surface is implicit.
- The rail is no longer `inert` while the viewport is unknown, so the prerendered desktop navigation stays reachable; it is `inert` only when the layout is known to be mobile and the drawer is closed.
- The storage summary walks the data volume on a worker thread instead of the Blazor circuit, the analytics operation log awaits its gate and appends asynchronously, and its timestamps use the shared UTC formatter.
- A browser journey test drives the real filter round trip — scope a page, refresh, reset — and asserts the selection survives the circuit re-render and the reset clears it, alongside the existing sign-in, export, rebuild, drawer and circuit-loss journeys.
- Run keys, export filenames and parsed dates use the invariant culture, removing the sites where a non-Latin locale changed a job identity or a column header.
- Removed Admin package references that no code path uses (`Humanizer.Core.ar`, `TimeZoneConverter`, `FusionCache`) — recorded in ADR-0017.

### Added (dev99)

- Platform-neutral `MostaqlK.Engine` containing the existing domain, source, parser, HTTP, SQLite, settings, notification, and pipeline code. The MAUI desktop references the Engine and remains an independently shipped runtime.
- Standalone .NET 10 Blazor Server Admin with one administrator, ASP.NET Core Identity, persisted Data Protection keys, source-scoped encrypted cookies, MudBlazor Calm Sea UI, 11 routes, 20 chart positions, responsive navigation, explicit loading/empty/error/stale/partial/unavailable states, real filters, exports, maintenance, telemetry, and storage controls.
- Admin operational persistence with SQLite leases and fencing tokens, durable retryable/terminal outcomes, immutable snapshots, lifecycle events, transactional outbox, idempotent Hangfire job evidence, and bounded DWRR ingestion that preserves Mostaql, Nafezly, and future-source identity.
- Rebuildable DuckDB analytics projection, ZSTD Parquet archive with SHA-256 manifest, bounded streaming CSV/Parquet exports, and Hangfire recurring pipeline, lifecycle, archive, maintenance, rollup, and health jobs.
- Monotonic source-scoped analytics outbox with immutable snapshot facts, one-time legacy backfill, incremental projection, exact-key archive exclusion, changed-date rollups, and authoritative snapshot retention.
- Dockerfile and Railway configuration for one non-root replica with persistent `/data`, dynamic `$PORT`, forwarded headers, health endpoints, and graceful shutdown; direct Windows `.ps1` runners do not require Docker.
- xUnit, bUnit, Playwright, migration, parser, crash-path, persistence, resource, and browser-verification projects for the Engine and Admin.

### Fixed

- Hardened cross-host redirects and attachment downloads, private-network destination rejection, bounded HTML reads, fail-closed source readiness, durable backlog outcomes, bounded queues and worker recovery, atomic preferences/settings writes, and surfaced persistence failures.
- Corrected DuckDB streaming first-row handling, SQLite/DuckDB parameter binding, Parquet readback verification, Hangfire service-based recurring registration and SQLite path configuration, Hangfire SQLite shared-connection serialization and single-replica locking, Razor string-parameter bindings, and SSR administrator sign-in redirects.
- Preserved Windows desktop capability resolution after Engine extraction by initializing platform identity from the MAUI host; hardened source and attachment redirects, cookie transport, login throttling, durable backlog/settings/schema writes, ingestion attempt accounting, run identity, RPM increases, reopen state, and cookie-clear failure reporting.
- Closed final Admin review gaps: duplicate export parameters now fail before audit/export, incremental refreshes publish accurate row counts and deletion rollups, metric definition controls expose explicit `aria-expanded` state, and component tests use the real query/authentication cascading boundaries.
- Annotated the Windows watchdog's Windows-only event wait so cross-target format analysis no longer reports a false Android reachability warning.
- Fixed AnalyticsResourceProbe host registration so the published Production-like Admin resolves its DataRoot dependency and starts successfully; added a real host smoke regression.
- Added an opt-in E2E dashboard fixture service for Blazor Server browser tests; offline visual/chart runs are deterministic, while live and normal production runs always use the real analytics query service.
