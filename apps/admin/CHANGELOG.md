# Changelog

All notable changes to this project will be documented in this file.

The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased] — shared Engine and Blazor Admin

### Added

- Unified staged flow control, topology & Q4 HTTP library trio (ADR-0024 v2.1):
  single generic 4-stage SEDA `FlowExecutionKernel<TKey, TWork, TFetchResult, TCommitResult>`
  replacing duplicated scheduling loops; `SqliteWriteBarrier` (`BEGIN IMMEDIATE` +
  optional coalescing with single-row rollback replay + `busy_timeout = 5000`
  before one-time per-path `WAL`); decoupled `AdminIngestionIoConcurrency`
  (`1..16`, default `8`) from `HangfireWorkerCount` (`1..4`, default `2`);
  `FlowCoordinator`, `FlowRequestGate`, `DelayWheel`, and `IFlowGovernorPlugin`
  (Gradient2 `[0.85, 1.15]` deadband + AIMD + non-zero `MinWorkRpmFloor`);
  sealed `PooledStreamFactory` (`Microsoft.IO.RecyclableMemoryStream 4.0.1`) and
  `InternalApiHttpClientBuilder` (`Microsoft.Extensions.Http.Resilience 11.1.0` +
  `Meziantou.Framework.Http.Caching 2.0.16`/`.InMemory 2.0.17`, strictly isolated
  from scraping, zero hedging); `DevicePushTokensApiModule`,
  `IPushChannelAdapter` (FCM HTTP v1 / APNs HTTP/2), `GET /api/v1/flow/telemetry`
  + `FlowTelemetryStrip.razor`; and `FlowControlGate`,
  `MobileStoreComplianceGate`, and `DST-1..DST-9`.

### Changed (1.0.13)

- Migrated the whole solution from .NET 10 to .NET 11: all `net10.0` TFMs are
  now `net11.0`, `global.json` pins SDK `11.0.101`, and the Microsoft.* / EF
  Core / SQLite / Extensions packages moved to the `11.0.x` train (Admin,
  tests, tools, and the shared
  `packages/`/`capabilities/`/`runtime/`/`sources/` libraries all ride this
  bump).

### Added

- Access vessel & configuration bounds (ADR-0021,
  `docs/architecture/access-and-configuration-bounds.md`): a six-soul
  `AccessPipeline` (feature-flag → security → host capability → source
  capability → entitlement plan → usage quota) emits typed `AccessVerdict`s
  with audit trails; `EffectiveConfigResolver` intersects the six bound
  layers (system → source → surface → channel/environment → plan → user)
  with safety-first tie-breaking; a 3NF entitlement authority
  (`billing_plans`, `plan_feature_entitlements`, `plan_quota_limits`,
  `plan_config_bounds`, `subject_subscriptions`, `subject_quota_usage`,
  `upgrade_callback_intents`) backs `SqliteEntitlementRepository`;
  `AccessApiModule` serves `GET /api/v1/access/evaluate` (ETag/304, zero-leak
  Hidden→404) and `POST /api/v1/access/upgrade-intents` (idempotency-keyed)
  plus admin CRUD with `If-Match`/`row_version` concurrency and audit
  entries; the Access admin page (`AdminPageKey.Access`) edits plans,
  entitlements, quotas, bounds, and subscriptions; admin/source runtime
  clamps now resolve through the bounds engine instead of hardcoded `28`/`4`
  ceilings; `AccessVesselGate` + golden precedence/bounds matrices and the
  `InMemoryEntitlementAuthority` contract fake verify the whole surface.
- Lossless source-attribute layer (core schema v15, ADR-0022):
  `source_attribute_definitions` + `project_attributes` + `owner_attributes`
  pure-3NF tables, `AttributeKey`/`AttributeSectionKind`/`AttributeValueKind`
  brands, atomic repository writes inside `UpsertDetailsAsync`, read-back on
  `GetDetailsAsync`/`GetAllDetailsAsync`, `attributes`/`ownerAttributes` fields
  on the Platform API v1 project resources, generic `SchemaSections` rendering
  on Desktop/Mobile details, and parser emission from `FieldProvenance` +
  `og:`/`twitter:`/`description`/`author` meta tags across mostaql, nafezly,
  and upwork.
- Upwork detail enrichment via the embedded Nuxt SSR payload
  (`__NUXT_DATA__` → `vuex.jobDetails.job`/`buyer`): devalue resolver
  (`UpworkNuxtData`), payload→`ProjectDetails` mapper
  (`UpworkNuxtJobDetails`) covering budget/engagement/client-activity/
  segmentation/qualification facts as typed attributes, honest `Failed`
  downgrade when required columns are absent, and DOM-heuristic fallback for
  payload-less pages. `UpworkFetcher` migrated onto `SourceTransportPipeline`
  (Auto→Cffi on DataDome).
- Master plans closure (Waves 0–9): restored root `global.json` (`11.0.101`,
  MTP), deduplicated `PublicAPI.Unshipped.txt` (0 `RS0025`), fixed `0016`
  trigger drop order + shape coherence triggers + `ProjectRepository`
  `COALESCE`/band-offset reads, enforced anti-aggregate-poisoning currency/shape
  partitioning in DuckDB & `DashboardPageReader`, mounted `Upwork` behind
  `rel.sources.upwork.enabled` + `TransportHostCapabilityProbe` (D2),
  refactored `PlaywrightElharefaBrowserFallback` into
  `ISourceTransportContribution` (D3), seeded `ff_definitions` at startup,
  hardened `AccessApiModule` / `AccessHttpProblemMapper` / `FlagsApiModule` /
  `IdempotencyMiddleware` / `CrockfordBase32Id`, suffixed Admin auth cookie by
  channel, and brought `ErrorHandlingAudit` strictly within `repoBaselineMax`.
- Elharefa source module (`sources/MostaqlK.Sources.Elharefa`): public JSON-API
  source — paginated `GET /jobs?Index&Size` discovery (full payloads per item,
  zero per-job listing calls) + URI-escaped `find-by-permalink` detail,
  verified enum code→label maps (status/experience/commitment/duration/
  jobType/currency from the site's own i18n + Angular bundle), honest
  `ClientIdentityState.AuthGated` with `client_name = NULL` (no fabricated
  client labels; client profiles are auth-gated), 10-hex id encoding,
  lossless Bronze `currency_code` + attribute emission, icon/banner assets;
  mounted on desktop/mobile/admin behind `rel.sources.elharefa.enabled`.
- Elharefa Playwright browser fallback (admin host):
  `IElharefaBrowserFallback` seam in the source module (no-op default) +
  `PlaywrightElharefaBrowserFallback` — the repo's second declared
  `Microsoft.Playwright` production seam — retries the same JSON API URL once
  through headless Chromium only after a primary-path failure, gated by
  `ops.sources.elharefa_fallback.enabled` (default off). API base overridable
  via `MOSTAQLK_ELHAREFA_API_BASE_URL` (Environment SSOT).
- Transport ladder (4-tier plugin architecture,
  `docs/decisions/transport-tiers-plugin-architecture.md`): `Requests`/`Cffi`/
  `Custom`/`Auto` tiers resolved per source through `ISourceDescriptor.Transport`,
  a pure audited decider (`transport-ladder-rules.json` + `ladder_audit.py`),
  `SourceTransportPipeline` interpret boundary with per-hop SSRF/redirect/WAF
  guards, `runtime.transport_state` persistence
  (`TransportStateSchemaModule`), admin diagnostics
  (`GET /api/v1/admin/transports`, `POST .../resetLadder`), Loxifi-backed
  `ICffiHttpEngine` adapter, signal-aware `EnrichmentWorker` retries, and
  `MostaqlFetcher`/`NafezlyFetcher` pipeline migration (cached WAF token on
  attempt 1, `Retry-After` delta + HTTP-date honored).
- Environment SSOT (repo-wide, `docs/decisions/environment-ssot.md`): new pure
  core module
  `packages/MostaqlK.Foundation/Core/Environment/` — canonical `MOSTAQLK_ENV`
  mode
  (`dev|test|staging|production`), the capability matrix
  (`EnvironmentCapabilities`), the
  variable registry (`EnvironmentRegistry` + `EnvironmentVariableNames`),
  strict boot
  validation (`ENV-001`…`ENV-006`, names never values), loopback rules, and
  ambient
  `EnvironmentContext`. Admin resolves mode in `AdminEnvironment.Initialize` at
  boot
  (`MOSTAQLK_ENV` wins, `ASPNETCORE_ENVIRONMENT` maps, unknown ⇒ production)
  and validates
  eagerly; the E2E fixture seam now requires `CanUseLocalSeededData` plus the
  explicit
  `MOSTAQLK_E2E_ALLOW_FIXTURE=1` opt-in under production-behavior modes. All
  scattered
  `MOSTAQLK_*` diagnostic/test hooks in runtime, sources, and MAUI shared are
  routed through
  `ProcessEnvironment` and dead unless the mode capability permits them.
  Enforcement:
  `EnvironmentSeamGate` + `EnvironmentHygieneGate` (loopback literals,
  unguarded hooks,
  `.env.example`/astro-schema ↔ registry drift) in ParserTests; mode-matrix and
  validator
  coverage in `EnvironmentModuleTests`.
- `.env` loading now runs through DotNetEnv (`NoClobber` — process environment
  always
  wins): gains `export` prefixes, escapes, multiline values and `${VAR}`
  interpolation,
  and strict fail-fast parsing with the file path in the error. Note: an env
  var set to
  an empty string now counts as "set" (previously the file value filled it).
- Platform API v1 `GET /api/v1/skills` (`projects:read`): the distinct
  `project_skills` names present in `api_enriched_feed` as
  `{ slug, labels: { ar, en } }`.
  This is the subscription/matching vocabulary — project
  `skills[]`/`categorySlug`
  values are drawn from it, so consumers (Telegram bot) can pick values that
  actually
  match projects. `/categories` remains the canonical `SharedFilterVocabulary`
  query-filter axis; the two vocabularies are deliberately different. OpenAPI
  contract
  and `API-CONTRACT.md` updated; field-mask default `skills → [slug, labels]`.
- Platform API v1 saved-search registration (`queries:write` scope):
  `POST /api/v1/queries` accepts a pasted projects URL or bare query string,
  canonicalizes it once (`SavedQueryCanonicalizer` — `QueryHelpers`-backed:
  param order, key case, `True`/`true` literals, percent-encoding case, and
  `+`/`%20` all collapse to one dedup hash `SHA-256(sourceId + canonical)`),
  and validates via ONE live listing ping through the source's own pipeline
  (`SourceAccessPolicy` + shared rate budget + `ISourceDiscovery`) — skipped
  entirely when an `active` row already exists. SSRF-guarded: URL hosts must
  equal a registered `ISourceDescriptor.Domain`; param keys are slug-validated.
  `POST /api/v1/queries/{id}/subscribers` adjusts the global subscriber count
  (±100, non-zero) that the P2 query scheduler will use. New
  `api_saved_queries`
  table (schema v2) + problem codes `API-004`/`API-016` (`422` on site
  rejection). OpenAPI + `API-CONTRACT.md` updated.
  **Amended:** validation is now asynchronous — `POST /queries` answers
  `202 { status: "validating" }` (empty `queryId`) while
  `SavedQueryValidationCoordinator` runs the ping off-request, because the live
  fetch can queue ~2 min behind the source's serialized request gate under
  ingestion load (measured live) — far past any client timeout. Consumers
  re-POST with a fresh `Idempotency-Key` per poll; refusals are cached per hash
  for ~5 min, infra failures never are.
- Platform API v1 saved-search P2 — query polling + per-query feed:
  `GET /api/v1/queries/{queryId}/projects` (`projects:read`) serves the
  projects a
  saved query's listing surfaced that reached the enriched feed,
  keyset-paginated
  like `/projects` with page tokens digest-bound to `savedquery:{queryId}`.
  `api_project_query_hits` (schema v3) attributes every surfaced project to its
  query. The `mostaqlk-admin-query-discovery` Hangfire job
  (`Admin:QueryPollCron`,
  default `*/5 * * * *`) claims up to 10 due rows per tick — `active`,
  `subscriber_count>0`, `last_polled_at_utc` older than the 5-minute floor,
  oldest-first — and polls each through the SAME guards as primary discovery
  (`SourceAccessPolicy` + shared `runtime.Rate` budget + `ISourceDiscovery`),
  feeding results into `SaveDiscoveryBatchAsync` so enrichment is unchanged.
  Failures stamp `consecutive_failures` per query (auto-disable at threshold);
  operator-disabled sources skip without a failure stamp; hits-attribution
  failures are self-healing and never fail the poll. Attributed projects get
  `WorkPriority.Expedited` on their pending enrichment items
  (`ExpeditePendingEnrichmentAsync`) so subscriber-waited query results do not
  queue behind the entire discovery backlog — re-ordering only, rate budgets
  and lease fencing still apply.

### Fixed

- Platform API v1 hostile-suite remediation: RFC 9457 problem responses now
  actually
  carry `application/problem+json` (`PlatformApiProblemMapper` serialized via
  `WriteAsJsonAsync`, which overwrote the content type with
  `application/json`);
  `PlatformFeedStore.QueryFeedAsync` emitted `...$afterSeqORDER BY...` — a
  missing
  newline between the keyset bound and the ORDER BY clause made every
  `/projects`
  page a SQL syntax error surfaced as API-014. Both defects were invisible
  until
  exercised over real HTTP.
- Platform API v1 audit remediation: `publishedAtUtc` filter predicates now
  evaluate
  `COALESCE(projects.enriched_at, projects.discovered_at)`, matching the wire
  projection
  (`enriched_at ?? discovered_at`) so discovered-but-not-yet-enriched projects
  are filterable;
  `API-CONTRACT.md` corrected to the shipped semantics — fixed one-minute
  rate-limit window,
  24-hour idempotency expiry with status+body replay, `labels.en` mirroring
  `ar` until English
  category captions ship, and feed rows documented as immutable
  first-enrichment snapshots.
- Analyzer-warning burn-down (repo-wide sweep to zero): Platform API stores now
  use
  `IsDBNullAsync`/`ExecuteReaderAsync` throughout (`PlatformFeedStore` row
  mapping
  deduplicated into one reader), the provisioning CLI writes via
  `Console.*.WriteLineAsync`,
  and string comparisons use ordinal `string.Equals`. No behavior or contract
  change.

### Changed (1.0.12)

- Core SQLite schema v14 — zero-data-loss 3NF normalization
  (`0014_core_3nf_normalization.sql`, `CoreSchemaModule.SchemaVersion` 13 →
  14): `projects.is_unread` moved to
  `project_read_state(source_id, site_project_id, read_at_utc)` (unread =
  absence of a row; repositories read via `LEFT JOIN`), `project_skills` gains
  `PRIMARY KEY (project_id, name)` + `ix_project_skills_project_id`,
  `project_bidders.display_name` dropped (reads `LEFT JOIN performers`; the
  repository upserts `performers` before bidders),
  `user_bids.project_title`/`category` dropped (transitively determined by
  `projects`), `user_profile.completeness_missing_json` exploded into
  `user_profile_missing_fields(source_id, field_key)` via `json_each`, and
  `projects` gains `ix_projects_source_id_project_id`. `SchemaMigrationRunner`
  now toggles `PRAGMA foreign_keys` outside each step transaction and asserts
  `PRAGMA foreign_key_check` before commit so DROP/RENAME rebuilds stay safe.
  `0000_bootstrap_v10.sql` rewritten to the identical v14 shape (fresh installs
  converge with upgrades; also picks up the previously missing
  `trg_projects_url_shape_*` triggers). DuckDB `projection_projects.is_unread`
  is preserved and fed by `LEFT JOIN project_read_state`;
  `AnalyticsPersistenceSchema` outbox triggers drop the column.
  `SchemaParityGate`/`RepositoryOwnershipGate`, `DbMigrationTests` (new v13→v14
  fixture suite), `SchemaMigrationTests`, `AnalyticsTests`,
  `MobileBackendWiringE2ETests` (real v13 replay → v14 parity),
  `DataSyncTests`, `seed_populated_admin.py`, and
  `tools/parity/export_samples.py` updated to the new shape.

### Fixed (1.0.12)

- `SettingsCatalog.Builtin` `save` row `CommandName` corrected from `"save"` to
  `"Save"` to match the ordinal lookup in the shared settings-row command
  resolution, and the `session-cookie` `CookieEditor` descriptor gained the
  `Upload` control-automation-id mapping (`Settings_UploadCookieButton`)
  backing the file-upload affordance in `MostaqlK.Maui.Shared`'s `SettingsRow`.

### Added (1.0.11)

- Expedited per-project enrichment seam (`admin.ingestion` schema v7):
  `admin_work_items` gains a `priority` column
  (`WorkPriority.Normal=0`/`Expedited=1`) that `ClaimNextAsync` orders
  **intra-lane only** — an expedited item wins the next claim inside its lane
  but never bypasses DWRR lane scheduling, source rate budgets, enablement, or
  lease fencing. New port
  `AdminIngestionStore.RequestEnrichmentAsync(source, project, priority)` is
  the single writer of expedited state: it rejects undiscovered projects
  (`EnrichmentRequestOutcome.ProjectUnknown`), refuses to steal a live lease
  (`AlreadyRunning`), resets attempts for a fresh mandate, and never downgrades
  an existing expedite (`MAX` semantics) — closing the silent-cancel flaw of
  hand-editing `due_at_utc`. Priority self-cleans: terminal
  `CommitAsync`/`MarkFailureAsync` reset it to 0 while retryable failures keep
  it. `IPipelineCoordinator.RequestProjectEnrichmentAsync` is the in-process
  surface (enablement check → store → `IngestionWorkSignal.Pulse` →
  `enrichment.request` audit row). The
  `.debugging/instruments/nafezly-enrichment-e2e` instrument gains
  `--enqueue-live <adminDb> <projectId> [source]`, which drives the real store
  port against a live `admin_live.db` and polls until `Enriched` — replacing
  the manual queue-surgery workflow. Ring-3 conformance:
  `EnrichmentRequestTests` (9 tests) covers schema v7, claim ordering vs.
  overdue score, no-downgrade, in-flight safety, unknown project, and priority
  reset on terminal/retryable/commit paths. Test infrastructure: new shared
  `MostaqlK.TestSupport` project (`TestDatabase` migrated-SQLite fixture,
  `StubClock` on `Microsoft.Extensions.TimeProvider.Testing`,
  `ProjectGenerator`/`WorkItemGenerator`, `AdminWorkItemSeeder`) per
  `docs/testing-architecture.md`.

### Added (1.0.10)

- Nafezly project attachments are now captured: the project card renders them
  publicly (no session) as `thumbnail-nafezly` anchors pointing at direct CDN
  objects
  (`nafezly-production.fra1.cdn.digitaloceanspaces.com/uploads/projects/{uid}_{hash}_{name}`)
  — filename in the `direction: ltr` span, size chip («0M») in a sibling
  `font-small` span, fancybox lightbox on click.
  `NafezlyDetailParser.ExtractAttachments` extracts them module-locally (the
  shared `HtmlStructureEngine` scanner's `data-file-type`/`bdi`-badge signals
  don't match this markup, so its selectors stay neutralised), scoped to the
  `/uploads/projects/` CDN path so the same widget class reused by
  proposals/messages can never leak in; filename extension is validated against
  `KnownFileExtensions` and auth-substring URLs still mark `RequiresAuth`.
  Live-verified anonymous on project 60254 — new fixture
  `detail-attachments.html` (+`.meta.json` provenance) and
  `TestNafezlyAttachments` (7 checks) pin the behavior; `capture-manifest.md`
  §1.11 corrected (the original read looked for a `المرفقات` header that
  nafezly never renders). Offer/bid attachments remain session-gated and are
  not captured. Two downstream gaps the live E2E exposed and fixed: (1) nafezly
  serves attachment bytes from its own DigitalOcean Spaces host outside
  `nafezly.com`, so the same-site approval gate rejected every download — new
  default-implemented `ISourceDescriptor.AttachmentContentHosts` declares exact
  CDN asset hosts (nafezly: the `fra1.cdn.digitaloceanspaces.com` bucket)
  consumed ONLY by `AssetDownloadService` and an opt-in `additionalUriApproval`
  predicate on `SourceHttpRequestExecutor`, leaving page-fetch and redirect
  approval same-site-only; (2) `EnrichmentService` discarded the
  `AttachmentResolution`, so even successful downloads persisted
  `local_path`/`size_bytes` as NULL and orphaned the bytes — a `Downloaded`
  resolution is now written back onto the asset before `UpsertDetailsAsync`
  (fixes mostaql too). Verified end-to-end against the live site: project 60254
  fetched, parsed, enriched, the 33 KB jpg downloaded to the attachments
  directory, and the `projects`/`assets` rows carry `local_path` +
  `size_bytes`. The `attachments` capability is now declared `Public` for
  nafezly in `CapabilityManifest` (was `Unsupported` — the stale claim that
  brief attachments require a session; only offer/bid attachments remain
  gated), lifting its baseline parity coverage to 16/20 (80%); analysis docs
  (`platform-registry`, `data-asymmetry`, `attachment-lift`) updated to match.

### Fixed (1.0.9)

- Canonical project-URL contract enforced at every layer (`/typing` + DB): the
  live DB carried `https://mostaql.com/project/900002` — a slugless fetch
  shortcut stored as if it were the project's address — because `EnrichAsync`
  overwrote the page-declared canonical link with `BuildProjectUrl(id)`
  (`/project/{id}`, no slug). New Tier-2 brands in
  `packages/MostaqlK.Types/Brands/UrlBrands.cs`: `UrlSlug` (percent-encoded
  UTF-8 or raw Unicode letters, `-_.~`, well-formed `%XX` triplets, ≤1024
  chars, ≥1 letter/digit — language-agnostic) and `CanonicalProjectUrl`
  (absolute HTTP/HTTPS whose path is exactly `/project/{digits}-{slug}`;
  `FromParts(siteRoot, id, slug)` is the single construction point).
  `SlugGenerator.TryFromTitle` (`Core/Formatting`) derives the slug from the
  project title — letters/numbers kept per script, separators collapse to `-`,
  non-ASCII percent-encoded — matching the sites' own slug form.
  `ISourceDescriptor.BuildCanonicalProjectUrl(id, title)` exposes it per
  source; `BuildProjectUrl(id)` remains the slugless *fetch* address. Both
  `EnrichAsync` implementations now keep the parser's canonical link when valid
  and otherwise rebuild from the parsed title — never the fetch URL; both
  listing parsers rebuild non-canonical hrefs from id+title before storing.
  Schema step 12 (`0012_add_project_url_shape_trigger.sql`) installs
  `trg_projects_url_shape_ins`/`_upd`: any row on a real source host must carry
  the canonical shape (UPDATE re-validates only when `url`/`source_id` changes;
  fixture/mirror hosts exempt). Live `admin_live.db` migrated to v12, 43
  slugless real rows healed to canonical form, and 120 fixture-pollution rows
  (`site_project_id` 900xxx + `example.invalid`) removed with their 1,142
  orphaned child rows and stale FTS entries — the DB now reports zero contract
  violations. `TYPES_CATALOG.md` registers the brands; `TypingBrandsTests` pins
  accept/reject shapes; `CONTRACTS.md` C-015 records the decision.

### Fixed (1.0.8)

- Scraped detail attributes hardened at the type level (`/typing` Tier-2): six
  new brands in `packages/MostaqlK.Types/Brands/ScrapedDetailBrands.cs` —
  `BudgetText`, `ProjectStatusText`, `ProjectTypeText`, `RenewalPeriodText`,
  `ClientMetaText`, `PersonName` — now type
  `ProjectDetails.Budget/ProjectType/RenewalPeriod/ProjectStatus/ClientMeta/ExecutorName`
  and `ProjectSummary.Budget/ProjectStatus/ClientMeta` (previously plain
  `NonEmptyString?`). All brands are trimmed, non-empty and length-capped; the
  vocabulary fields additionally require at least one Unicode letter, so
  shape-invalid captures like the live `project_status='1370.047'` mis-latch
  cannot be constructed at all. `MostaqlK.Core.Parsing.ScrapedText` is the
  single coercion point for parser output (invalid shapes degrade to absent,
  never throw); `RowMaps` re-validates stored strings through `TryFrom` so
  legacy corrupt rows degrade on read. Both detail parsers' contract gates now
  count brand-coercion failure as unresolved for `budget`/`project_status`,
  marking the parse `Failed` instead of letting it reach the repository
  `DB-005` guard and poison-retry. `docs/TYPES_CATALOG.md` registers the
  brands; `TypingBrandsTests` pins the invariants;
  `field-nullability-traceback.md` §5c documents the layer.

### Fixed (1.0.7)

- Enriched-contract enforcement moved below the application layer: schema step
  11 (`Migrations/0011_add_enriched_contract_triggers.sql`, mirrored at the
  foot of `0000_bootstrap_v10.sql` for fresh installs) adds
  `trg_projects_enriched_contract_ins`/`_upd` — SQLite
  `BEFORE INSERT`/`BEFORE UPDATE` triggers that abort any write leaving
  `enrichment_status='Enriched'` without `budget`, `project_status`, a
  non-empty `client_name`, `enriched_at`, and either `delivery_days` or
  `renewal_period` (recurring contracts). The UPDATE trigger re-validates only
  on status transition or contract-column change, so unrelated writes
  (`is_unread`, FTS refreshes, diagnostics) and legacy rows are untouched until
  enrichment data actually moves. `ProjectRepository` mirrors the contract
  app-side — `InsertSummaryAsync`/`UpsertDetailsAsync` return a typed
  `DB-005 ContractViolation` naming the missing field instead of surfacing a
  raw SQLite abort, and the `InsertIfMissing` summary INSERT now persists
  `budget`/`delivery_days`/`project_status` (previously dropped, which would
  have made an Enriched summary unrepresentable). `CoreSchemaModule` is at
  version 11; `DbMigrationTests` proves the v5→current upgrade chain recreates
  the triggers and fresh installs carry them. Test fixtures that wrote
  contract-impossible `Enriched` rows (null `client_name`/budget/delivery-days)
  were corrected — the triggers immediately caught 51 admin tests doing exactly
  what the contract forbids.

### Fixed (1.0.6)

- Enrichment null-safety hardening — contractual detail fields can no longer
  ship null or fabricated: `ParseProfile.RequiredDetailFields` lets each source
  declare the fields its detail card always renders (mostaql:
  budget/project_status/duration; nafezly: project_status/budget/duration), and
  both detail parsers now mark the parse `Failed` (with `EnrichedAt` left
  empty) when a required field stays unresolved instead of silently writing
  Enriched-with-nulls. Inference-sourced resolutions of required fields are
  downgraded to absent — the inference engine scans the whole page and was
  observed fabricating `budget='5.0'` (confidence 0.04, actually a rating) and
  mis-latching `budget='25$'` (confidence 0.94, actually a related-service card
  price), so contractual facts now demand anchored provenance (label-pair
  structural or JSON-LD). Mostaql duration is exempt when the
  recurring-contract «يتجدد كل» label is present (that row replaces «مدة
  التنفيذ» by site design). `ProjectRepository.UpsertDetailsAsync` now
  COALESCE-guards every nullable detail column
  (budget/project_type/renewal_period/delivery_days/executor_name/owner_id)
  plus empty/NULL `client_name`, so a degraded re-parse can never erase
  known-good data — previously `budget = excluded.budget` overwrote
  unconditionally. New `EnrichmentBacklogHealthCheck` degrades `/health` when
  enrichment work items sit pending/retryable > 30 minutes, surfacing the
  silent-backlog failure mode that hid the 1.0.5 incident. ParserTests gained
  `TestEnrichmentContractGate` (row-removal ⇒ Failed on both sources,
  recurring-contract exemption) and the adversarial-markup assertion now pins
  the inference-rejection contract; `EnrichmentNullPreservationTests` proves
  degraded re-enrichment preserves stored fields end-to-end. `client_meta`
  extraction shipped on both sources — mostaql resolves the owner card's
  `meta_items` profession link (job title, e.g. «مدير تنفيذي»), nafezly
  resolves the `fa-map-marker-alt` country sub-line in the owner person block
  («مصر»); the column was already plumbed end-to-end (model → COALESCE-guarded
  upserts → detail readers → feed/admin stores → MAUI card + analytics), only
  the parser selectors were missing. Health-only startup fixed:
  `IAnalyticsMaintenanceService`/`IAnalyticsMaintenanceDispatcher` were
  registered unconditionally while depending on `AdminIngestionStore`
  (bootstrap-only), so Development's validate-on-build crashed the host before
  `/health/enrichment` could serve — both registrations now live inside the
  `bootstrapConfigured` block. Desktop parity for contract-Failed parses:
  `EnrichmentWorker` now stamps `ENRICH-003` (DetailsIncomplete, terminal) via
  `MarkEnrichmentFailedAsync` when the parser rejects a page — previously the
  upsert wrote `Failed` while clearing
  `enrichment_error`/`enrichment_error_at`, leaving an undiagnosable row (admin
  already stamped `INGEST-ENRICH-002`).
  `ProjectDetailsWritePolicy`/`OverwriteStatus` removed entirely — it was an
  unused opt-in that could write `project_status = NULL` over a known value;
  the details upsert now always COALESCE-guards it. Nafezly `client_meta`
  country extraction rescoped to the «صاحب المشروع» person row so the
  executor's own country line can never leak in.

### Fixed (1.0.5)

- Mostaql enrichment unblocked end-to-end: `SourceAccessPolicy` no longer
  hard-fails enrichment when a session-gated source has no stored cookie —
  Mostaql detail pages are public (budget, status, delivery days, owner stats,
  skills all render anonymously; verified live), so a missing session now
  selects `AuthMode.Anonymous` instead of returning `INGEST-SESSION-001`
  forever (all 209 real Mostaql projects were stuck `Pending` with null
  budget/status/delivery-days). The session cookie is still required for gated
  content — project attachments resolve to a register stub for anonymous
  visitors — so `NeedsSessionForFullEnrichment` stays `true` and authenticated
  ingestion remains the path for attachments. `MostaqlFetcher`/`NafezlyFetcher`
  now pass the caller token into `SourceHttpRequestExecutor.SendAsync` so the
  per-source request gate's spacing wait is never charged against the HTTP
  timeout — previously every redirect hop (`/project/{id}` → slug) re-acquired
  a permit whose spacing (up to 60s at RPM 2) exceeded the 15s fetch timeout,
  making detail enrichment uncompletable (`HTTP-003`). Each send remains capped
  by `HttpClient.Timeout`; the HTML body read keeps its own CTS. Verified live:
  first real Mostaql project enriched anonymously with budget/status/owner
  stats/skills.

### Added (1.0.4)

- Gate-0 parity baseline & contracts freeze: `tools/parity/parity_audit.py`
  measures live per-platform capability coverage (12 baseline + exclusive
  capabilities, null-vs-zero semantics) and value taxonomies into committed
  `docs/parity/parity-baseline.json` + `parity-audit-report.md`;
  `MostaqlK.Core.Parity` adds `CapabilityFidelity`/`TemporalParityStatus`,
  schema-v1 baseline/snapshot models, `ParityGateEvaluator` (Wilson 95% lower
  bound, N>=100 sample guard, 2% warn / 8% block bands, `ComparePlatforms`
  cross-platform diff), and flag-gated `ParityMetricsObserver`
  (`core.parity_metrics`) for daily drift metrics; admin freezes OCP contracts
  (`IPlatformDescriptor` + Mostaql/Nafezly descriptors,
  `IAdminPageModule`/`IExclusiveChartModule`, `MultiPlatformSeries<T>`,
  `AggregationScaleMode`, `CapabilityGateNotice`) with `AdminPageCatalog` now
  DI-composed and stubbed reader seams (`IMultiPlatformAggregator`,
  `IParityDashboardReader`, `IClientsDashboardReader`, `IAbuseDashboardReader`,
  `IExtendedChartsReader`).

### Added (1.0.3)

- Full cross-solution `/typing` three-tier adoption
  (`packages/MostaqlK.Types/`): extracted shared `net10.0` assembly containing
  Tier-1 `Primitives` (`PlainString`, `NonEmptyString`, `LowercaseString`,
  `UppercaseString`, `PlainInt`/`NonNegativeInt`/`PositiveInt`,
  `PlainLong`/`NonNegativeLong`/`PositiveLong`,
  `PlainDecimal`/`NonNegativeDecimal`/`PositiveDecimal`/`PercentageDecimal`,
  `PlainDouble`/`FiniteDouble`, `PlainBool`, `UtcInstant`, `EnumPrimitives`,
  `CanonicalBrandJsonConverter<T>`), Tier-2 `Brands` (`SourceId`,
  `CapabilityId`, `FeatureFlagKey`, `SettingKey`, `SiteProjectId`,
  `InternalProjectId`, `OwnerId`, `EntityCompositeKey`, `SecretCookie`,
  `AuthToken`, `DurationDays`, `ProposalCount`, `RateLimitRpm`,
  `PollIntervalSeconds`, `ProjectTitle`, `ProjectUrl`, `SkillName`,
  `VersionTag`, `FilePathBrand`, `UtcTimestamp`, `DiagnosticMessage`, plus
  relocated catalog/lineage/language brands), and Tier-3 `Shapes`
  (`SchemaColumnRef`, `AsyncOperationState<TData>`); upgraded Engine pure
  domain APIs
  (`Core/{Domain,Business,FeatureFlags,Capabilities,Terminology,Analysis/Winnability}`,
  `PlatformEnablement`) and Admin domain services (`SourceAccessPolicy`) onto
  typed contracts, backed by
  [`docs/TYPES_CATALOG.md`](../../docs/TYPES_CATALOG.md), ADR
  `docs/decisions/full-typing-tiers-adoption.md`, and `TypingTiersGate`
  (`ParserTests`).
- Hierarchical Feature Capability Orchestrator
  (`packages/MostaqlK.Engine/Core/Capabilities/`): dot-delimited `CapabilityId`
  (`Feature` -> `Micro` -> `Column`), schema-bound `CapabilityCatalog` /
  `SourceCapabilityManifest`, `CapabilityEvaluator` (`Full` / `Partial` /
  `Unavailable` coverage + dynamic parity matrix builder + optional `/ff`
  feature-flag evaluation), and generalized `FieldSpec.RequiredCapability`.
- Platform Terminology (`packages/MostaqlK.Engine/Core/Terminology/`):
  `SourceLexicon` and `LexiconResolver` resolving single-source native
  Arabic/English labels (e.g. مستقل vs منفّذ) versus multi-source neutral
  terminology.
- Polymorphic Canonical Values & T→T+1 Schema Evolution
  (`packages/MostaqlK.Engine/Core/Canonical/`,
  `Services/Diagnostics/FieldDriftLogger.cs`): `CanonicalMoney`,
  `CanonicalQuantity`, `CanonicalDuration`, `ISourceNormalizer` /
  `CanonicalValueNormalizer` (inference-first recovery marking `InferredDrift`
  vs single-field `Unrecoverable` without blocking ingestion or poisoning
  cross-source aggregates), and dedicated rotating `FieldDriftLogger` (`5 MiB`,
  `20` files/day, `7`-day retention via `LogDirectoryPurger`).
- Admin data layer & projection parity: SQLite `admin.ingestion` v6
  (`project_snapshots` canonical shape/currency/billing/quality columns +
  `field_drift_events` + `FieldDriftLogger` DI wiring in
  `AdminIngestionStore`), DuckDB projection v5 (`projection_bidders` +
  canonical budget columns + unrecoverable-excluded aggregates), multi-source
  `AnalyticsScope` / `?sources=` endpoint + `SourceLineageSummary` on
  `QueryEnvelope<T>`, and lineage-aware `ExportQueryCatalog` (`economics`,
  `lifecycle`, `projection_bidders`-backed `freelancers`).
- Mechanical drift gate
  (`apps/admin/tools/ParserTests/CapabilityAndLexiconGate.cs`),
  `.repertoire/design/admin/mostaqlk_multi_platform_admin_v3_5.html` archive +
  codebase reconciliation README, `/dtb` ADR
  `docs/decisions/capability-orchestrator-and-lineage.md`, and
  `docs/CONTRACTS.md` (`C-008`–`C-011`) + `docs/UNITS.md` updates.
- OCP Language Tree & Dictionary Service
  (`packages/MostaqlK.Engine/Core/Languages/`): BCP-47 `LanguageTag` fallback
  chains (`ILanguagePack`, `LanguagePack`, `BuiltInLanguagePacks`,
  `LanguageDictionaryService`, `LexicalNumericRule`, `DurationUnitScale`),
  universal `TextNormalization` digit/diacritic/BiDi primitives (zero duplicate
  digit/diacritic loops across 531 files), and 100% dictionary-driven
  `CanonicalValueNormalizer` (zero inline Arabic literals).
- Three-tier `/typing` contracts
  (`packages/MostaqlK.Engine/Core/Types/{Brands,Shapes}/`): `LanguageTag`,
  `LabelKey`, `FieldKey`, `SectionKey`, `CurrencyIso`, `FailureCode`,
  `AdminPageKey`, `BudgetBandKey`, `ExtractionPath`, `AnalyticsCohort`, and
  `SchemaColumnRef`; single-origin `FieldCatalog` shared across
  `MostaqlSource`/`NafezlySource`; typed boundaries in `MostaqlK.Admin`
  (`DashboardPageReader`, `ProjectionFactMapper`, `AdminIngestionStore`,
  `AnalyticsScope`, `AdminPages`, `DashboardQueryService`, `ExportService`).
- Hardened mechanical gates (`BugfreeLayerAndGuardGate`,
  `CapabilityAndLexiconGate`, `TestNoSourceIdStringLiteralsInSharedCode`
  covering `apps/admin/src/MostaqlK.Admin`), `/dtb` ADR
  `docs/decisions/language-tree-and-type-hardening.md`, and `C-012`–`C-013`
  contract registry entries.

### Added (1.0.2)

- Scrape-failure diagnostics on the project row: schema step 10
  (`projects.enrichment_error` + `enrichment_error_at`) stores the bounded
  "CODE: message" detail and timestamp of the last enrichment failure. The
  desktop worker stamps it via `MarkBacklogFailedAsync` (Failed status only
  when terminal) and the admin store stamps it on
  `MarkFailureAsync`/parser-level `MarkProjectEnrichmentFailedAsync`; both
  upsert paths clear it on success. `ProjectDetails` reads the columns back for
  future UI surfacing.

### Added (1.0.1)

- Mostaql recurring-contracts fields (site feature live 2026-11-12): the detail
  parser now resolves the «نوع المشروع» (`project_type`: مبلغ ثابت / عقد متجدد)
  and «يتجدد كل» (`renewal_period`) meta rows through the shared
  label-driven/structural combinator, `ProjectDetails` carries both verbatim,
  schema step 9 (`Migrations/0009_add_project_type.sql`) adds the two nullable
  `projects` columns, both repository upserts and details readers persist them,
  and Mostaql's `SchemaMap` renders them as «نوع المشروع»/«يتجدد كل» rows in
  site order. Nafezly and pre-feature pages simply omit the rows (capability
  truth — null ⇒ no row).

### Added (dev100)

- Cross-source row identity (ADR-0016): `ISourceDescriptor.InternalIdCapacity`,
  `SourceRegistry` rejection of invalid and overlapping id windows and
  out-of-window site ids, and schema step 7
  (`Migrations/0007_owners_composite_key.sql`) rebuilding `owners` on the
  composite `(source_id, owner_id)` key that the upserts already claimed to
  arbitrate.
- Per-source rate ceiling on the descriptor (`MaxRequestsPerMinute`), enforced
  by `SourceCadence`, and Admin Hangfire recurring schedules derived from each
  source's declared minimum safe poll interval instead of one global minute.
- `tools/MockupBaselines`: re-renders every mockup frame at its declared
  viewport and rewrites the mockup baseline manifest, so the visual gate
  compares an actual viewport render rather than a cropped full-page capture.
- `docs/deployment/railway.md` — operator runbook listing only the
  configuration the code actually reads, plus the ADR index in `docs/toc.yml`.
- Desktop regression coverage from the Engine extraction: process-wide crash
  sink that survives a suspended UI thread, release channel stamped into the
  desktop host, `FilePreferences` reload after external writes, backgrounded
  admin polling, crash-artifact globbing in `StressTest`, and a sticky
  readiness fault instead of a silent per-cycle retry.

### Fixed (dev100)

- Owner upserts conflict on `(source_id, owner_id)` in both writers and
  `ProjectRepository` owner joins carry `source_id`, so a numeric collision
  between platforms can no longer overwrite another platform's rows; Nafezly's
  name-derived owner id is folded into its own window instead of overflowing
  through `Math.Abs`.
- The Admin awaits schema installation before source readiness starts, closing
  a first-boot `SQLITE_BUSY` race against the analytics outbox's own
  self-install on an empty volume.
- Container and platform configuration: `linux-x64` framework-dependent
  publish, `RAILWAY_RUN_UID=1000` so the mounted volume belongs to the running
  user, healthcheck timeout at the platform default with a 30-second drain,
  heap hard limit matching ADR-0011, `libstdc++6` verified at build time, and
  `UseStaticWebAssets` limited to Development.
- Memory reporting: the cgroup reader uses the container limit instead of the
  host's RAM, the memory governor measures the managed heap against that
  ceiling rather than total commit, and the disk usage probe measures the
  volume that actually holds `Admin:DataRoot` on both Windows and Linux. An
  explicitly configured `Admin:HangfireWorkerCount` now outranks the value the
  settings UI persisted.
- Four dashboard states that reported something other than the truth: the
  prerendered pass no longer paints an error before interop, a lost circuit now
  raises the stale-data banner with a reload action, the "last updated" stamp
  advances on background refreshes instead of freezing at first render, and
  exports are verified through the response instead of assumed from a button
  click. Browser listeners are released on teardown and data regions carry
  `aria-busy` while they reload.
- Chart legends use the dataset name instead of a literal, data tables say when
  the query capped their rows instead of implying the result was complete, and
  every displayed timestamp is formatted as UTC rather than silently shifted to
  the server's local time.
- Mobile layout composes data before chrome: the metric grid renders above the
  status band and the scope controls collapse into a disclosure that opens only
  when a filter is actually in effect, so the fold test can assert real content
  above the viewport line.
- E2E fidelity: the offline dashboard fixture states the same per-page status,
  warnings and missing-value cells the real query service produces; the chart
  gate asserts chart population against that status and waits for the paint;
  the visual gate compares against both the mockup reference and the approved
  implementation baselines and refuses baselines that are not viewport renders;
  export requests wait out the single-flight gate instead of failing on a 429;
  concurrent harness runs are blocked by a named mutex.
- The visual gate rejected its own perfect matches: the heatmap guard demanded
  two distinct colors even when nothing changed, so fourteen identical-pair
  comparisons failed with pixel similarity 1.000. It now fires only when the
  comparison reports changed pixels that the difference image cannot show.
- A failing E2E run no longer erases its own evidence: `dotnet test`'s stderr
  `[FAIL]` line was a terminating error under `Stop`, so the artifact manifest
  recorded zero counts and no test-name categories precisely when the detail
  was needed. The exit code is the only verdict now.
- `SourceReadiness` no longer replays a stale fault: a waiter that was already
  cancelling left the faulted initialization cached, so every later fetch
  inherited it instead of retrying.
- Each page's own filter panel collapses into a disclosure on compact layouts,
  as the shared scope filters do, so economics and lifecycle keep their metrics
  above the phone fold; the fold gate reports every offending route rather than
  the first.
- Interaction chrome follows the mockup's own values: toast entry animation,
  pressed states for rail and navigation controls and the primary button, and
  the dialog surface (radius, border, padding, width cap, shadow, backdrop)
  instead of MudBlazor's Material defaults.
- Exports during a projection rebuild are now described rather than discovered:
  the rebuild drops and rewrites `projection_meta`, so
  `analytics.projection_stale` (HTTP 503) is the honest answer for the duration
  of the job, and the offline browser suite waits for the job instead of
  failing on the window it opened. No recurring job performs a full rebuild, so
  this is operator-triggered or first-seed only — recorded in
  `docs/deployment/railway.md`.
- `Pages/Index.razor` declares `[AllowAnonymous]`: it is a redirect and renders
  no data, but the assembly-wide rule that every route except the sign-in set
  is administrator-only cannot hold if the anonymous surface is implicit.
- The rail is no longer `inert` while the viewport is unknown, so the
  prerendered desktop navigation stays reachable; it is `inert` only when the
  layout is known to be mobile and the drawer is closed.
- The storage summary walks the data volume on a worker thread instead of the
  Blazor circuit, the analytics operation log awaits its gate and appends
  asynchronously, and its timestamps use the shared UTC formatter.
- A browser journey test drives the real filter round trip — scope a page,
  refresh, reset — and asserts the selection survives the circuit re-render and
  the reset clears it, alongside the existing sign-in, export, rebuild, drawer
  and circuit-loss journeys.
- Run keys, export filenames and parsed dates use the invariant culture,
  removing the sites where a non-Latin locale changed a job identity or a
  column header.
- Removed Admin package references that no code path uses (`Humanizer.Core.ar`,
  `TimeZoneConverter`, `FusionCache`) — recorded in ADR-0017.

### Added (dev99)

- Platform-neutral `MostaqlK.Engine` containing the existing domain, source,
  parser, HTTP, SQLite, settings, notification, and pipeline code. The MAUI
  desktop references the Engine and remains an independently shipped runtime.
- Standalone .NET 10 Blazor Server Admin with one administrator, ASP.NET Core
  Identity, persisted Data Protection keys, source-scoped encrypted cookies,
  MudBlazor Calm Sea UI, 11 routes, 20 chart positions, responsive navigation,
  explicit loading/empty/error/stale/partial/unavailable states, real filters,
  exports, maintenance, telemetry, and storage controls.
- Admin operational persistence with SQLite leases and fencing tokens, durable
  retryable/terminal outcomes, immutable snapshots, lifecycle events,
  transactional outbox, idempotent Hangfire job evidence, and bounded DWRR
  ingestion that preserves Mostaql, Nafezly, and future-source identity.
- Rebuildable DuckDB analytics projection, ZSTD Parquet archive with SHA-256
  manifest, bounded streaming CSV/Parquet exports, and Hangfire recurring
  pipeline, lifecycle, archive, maintenance, rollup, and health jobs.
- Monotonic source-scoped analytics outbox with immutable snapshot facts,
  one-time legacy backfill, incremental projection, exact-key archive
  exclusion, changed-date rollups, and authoritative snapshot retention.
- Dockerfile and Railway configuration for one non-root replica with persistent
  `/data`, dynamic `$PORT`, forwarded headers, health endpoints, and graceful
  shutdown; direct Windows `.ps1` runners do not require Docker.
- xUnit, bUnit, Playwright, migration, parser, crash-path, persistence,
  resource, and browser-verification projects for the Engine and Admin.

### Fixed (shared Engine and Blazor Admin)

- Hardened cross-host redirects and attachment downloads, private-network
  destination rejection, bounded HTML reads, fail-closed source readiness,
  durable backlog outcomes, bounded queues and worker recovery, atomic
  preferences/settings writes, and surfaced persistence failures.
- Corrected DuckDB streaming first-row handling, SQLite/DuckDB parameter
  binding, Parquet readback verification, Hangfire service-based recurring
  registration and SQLite path configuration, Hangfire SQLite shared-connection
  serialization and single-replica locking, Razor string-parameter bindings,
  and SSR administrator sign-in redirects.
- Preserved Windows desktop capability resolution after Engine extraction by
  initializing platform identity from the MAUI host; hardened source and
  attachment redirects, cookie transport, login throttling, durable
  backlog/settings/schema writes, ingestion attempt accounting, run identity,
  RPM increases, reopen state, and cookie-clear failure reporting.
- Closed final Admin review gaps: duplicate export parameters now fail before
  audit/export, incremental refreshes publish accurate row counts and deletion
  rollups, metric definition controls expose explicit `aria-expanded` state,
  and component tests use the real query/authentication cascading boundaries.
- Annotated the Windows watchdog's Windows-only event wait so cross-target
  format analysis no longer reports a false Android reachability warning.
- Fixed AnalyticsResourceProbe host registration so the published
  Production-like Admin resolves its DataRoot dependency and starts
  successfully; added a real host smoke regression.
- Added an opt-in E2E dashboard fixture service for Blazor Server browser
  tests; offline visual/chart runs are deterministic, while live and normal
  production runs always use the real analytics query service.
