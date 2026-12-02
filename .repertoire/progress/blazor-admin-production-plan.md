# MostaqlK Blazor Admin — Full-Project Production Plan

| Field | Value |
| --- | --- |
| Date | 2026-11-27 |
| Worktree | `D:\.Private\MostaqlK-Canary-Blazor` |
| Branch | `feat/blazor-mostaql-scraper` |
| Baseline commit | `e5f71ae9877de4aa73b662d4c7f6ba4286b79ec1` |
| Baseline app version | `1.0.4.dev85` / build `90` |
| Current desktop version | `1.0.4.dev99` / build `104` |
| Status | Implementation complete; final quality, browser, publish, and delivery-evidence validation in progress |
| Scope | Shared Engine extraction, preserved MAUI desktop, standalone single-administrator Blazor Admin, fresh isolated Admin store, lifecycle ingestion, analytics, all mockup pages, tests, deployment |

## 1. Objective and delivery boundary

Deliver a production-oriented Linux-hosted Blazor Admin that:

1. Reuses the canary application's source-neutral parsing, identity, and pipeline knowledge without coupling the web host to MAUI.
2. Discovers and enriches Mostaql projects through a bounded, source-aware pipeline.
3. Persists immutable lifecycle observations and supports re-polling without changing the desktop's write-once policy.
4. Serves operational telemetry, settings, jobs, session management, analytics, and streaming exports.
5. Recreates all 11 mockup routes and 20 chart positions with real data contracts and complete interaction states.
6. Preserves support for Nafezly and future sources through descriptors and composite identity.
7. Provides automated and browser evidence, restart persistence, resource-bound validation, and an honest production-readiness report.

The desktop application remains a separate shipped product. This plan does not migrate, delete, or synchronize a user's desktop database. It does not bypass Mostaql authentication, CAPTCHA, or rate limits. It does not claim Railway, Docker, or live Mostaql validation until those operations are actually executed.

## 2. Verified baseline and current constraints

### 2.1 Existing application

- One multi-target MAUI project targets Android, iOS, Mac Catalyst, and Windows.
- Windows is the shipped desktop target; the installed local workload is `maui-windows`.
- Mostaql and Nafezly modules already use `SourceId`, `SourceProjectId`, `ISourceDescriptor`, source registries, scoped settings, and per-source cookie jars.
- Local persistence uses Microsoft.Data.Sqlite, Dapper, SQLite FTS5, WAL, and `PRAGMA user_version=6` after the durable backlog-outcome migration.
- `DiffEngine` identifies new IDs only. It does not re-poll known projects or record lifecycle history.
- Mostaql's verified default is 2 RPM. `WorkerPool.WorkerCount` initializes to three, while the shipped settings default seeds two; Admin uses a separate bounded default of two, clamped to 1-4.
- `IAppDirectoryProvider` and `ISettingsRepository` already exist. `AppPaths` and MAUI preferences are platform-specific implementations.
- ParserTests links pure source files to stay headless. CrashPathTests covers crash-safety policies. There is no solution file, Engine project, Admin project, DuckDB implementation, Blazor project, or Admin test suite.

### 2.2 Imported requirements

All nine supplied files are imported under `docs/requirements/mostaql-scraper/`, totaling 7,049 lines. They define the Admin UI, analytics catalog, DuckDB/Parquet architecture, DWRR scheduler, background jobs, hardening constraints, and refactoring direction.

The HTML mockup contains 11 routes and 20 charts. It has no backend, authentication, persistence, or real operational actions. Several filters are partial and several success messages are simulated.

### 2.3 Environment evidence

- .NET SDK `10.0.404`, ASP.NET Core runtime `10.0.15`, and WindowsDesktop runtime `10.0.15` are installed.
- `DuckDB.NET.Data.Full 2.0.1-preview.1` exists on NuGet.
- Docker is not installed. Container build/run and cgroup tests are currently blocked.
- No Railway-specific MCP connector or Railway/Mostaql/DuckDB environment variable names were found.
- A header-less anonymous Mostaql request returned HTTP 403 with 118 bytes. Repeating it on 2026-11-27 with the production descriptor's exact User-Agent, Accept, and Accept-Language headers returned HTTP 200 with 174,655 bytes in 0.80 seconds. Anonymous listing reachability passed; authenticated ingestion remains not executed because no authorized session is configured.
- The built-in browser supports structural inspection but its visual viewport is unavailable. Project-local Playwright validation is planned if a browser binary can be installed.

### 2.4 Owner confirmations

The owner confirmed the brief's delivery model on 2026-11-27: refactor the existing codebase into a shared Engine while keeping the MAUI desktop intact; deploy one administrator only; start the Admin with a fresh isolated store; and perform live Mostaql validation only when credentials are securely configured and authorized. The owner also resolved the remaining specification conflicts: Railway is the primary deployment target, Hangfire is the required scheduler, and DuckDB.NET.Data.Full is pinned to the tested 2.0.1-preview.1 package. These are binding delivery decisions, not optional alternatives.

### 2.5 Governing decisions

The active decision records are:

- `docs/adr/ADR-0002-shared-engine-separate-runtimes.md`
- `docs/adr/ADR-0003-admin-storage-and-lifecycle.md`
- `docs/adr/ADR-0004-source-settings-currency-and-secrets.md`
- `docs/adr/ADR-0005-safe-scheduler-and-rate-policy.md`
- `docs/adr/ADR-0014-hangfire-background-jobs.md` (supersedes ADR-0006)
- `docs/adr/ADR-0007-data-access-ownership.md`
- `docs/adr/ADR-0008-admin-security-and-audit.md`
- `docs/adr/ADR-0009-admin-ui-and-state-contract.md`
- `docs/adr/ADR-0010-analytics-archive-and-export.md`
- `docs/adr/ADR-0011-deployment-memory-and-health.md`
- `docs/adr/ADR-0012-verification-and-production-evidence.md`
- `docs/adr/ADR-0013-canary-hardening-and-safe-verification.md`
- `docs/adr/ADR-0015-duckdb-preview-exception.md`

Implementation must not silently reverse these decisions. A change requires updating the affected ADR, contracts, tests, and this plan.

### 2.6 Executed Phase 0/1 evidence

- ParserTests: 663/663 passed after the Engine project reference and source relocation.
- Engine xUnit: 15/15 passed, covering attachment policy, public-network rejection, durable backlog outcomes, headless identity, and deferred-write failure surfacing.
- Admin security xUnit: 4/4 passed, covering settings round-trip/corrupt-file preservation, Data Protection round-trip/purpose isolation, and path/worker validation.
- DbMigrationTests: all checks passed through desktop schema v6, including v5 to v6 backlog outcome migration and idempotency.
- CrashPathTests: all checks passed against the Engine project reference.
- Engine build: 0 warnings / 0 errors. Windows canary and stable desktop builds against Engine: 0 warnings / 0 errors.
- Admin package/host build: 0 warnings / 0 errors after pinning SQLitePCLRaw 3.50.3 to remove the vulnerable transitive 2.1.11 native library.
- Isolated Admin runtime: Identity migration and single-admin bootstrap succeeded; `/health/live` and `/health/ready` returned HTTP 200; anonymous Hangfire dashboard returned HTTP 401; persisted Data Protection key and dedicated SQLite/Hangfire stores were created under the synthetic runtime root.
- Docker and Railway remain unexecuted environment gates. Authenticated Mostaql ingestion remains unexecuted without authorized credentials. Browser login E2E currently fails because the pre-enhancement form posts without named email/password fields; this is open and not claimed as passed.

## 3. Target architecture

```text
MostaqlK MAUI Desktop
  - existing UI, tray, notifications, window lifecycle
  - preferences.dat / mostaqlk.db
  - store-and-forward project policy
  - references MostaqlK.Engine
             |
             v
MostaqlK.Engine
  - SourceId / SourceProjectId / registries / descriptors
  - models, parsers, source modules, HTTP policy contracts
  - bounded pipeline algorithms and lifecycle policy primitives
  - no MAUI, WinUI, browser, Identity, or database-file dependencies
             |
             v
MostaqlK.Admin (Blazor Interactive Server)
  - Identity and authorization
  - operational commands and Minimal APIs
  - per-source DWRR scheduler and six Hangfire jobs
  - admin_live.db: authoritative operational data and job_runs audit
  - hangfire.db: dedicated durable scheduler/queue store
  - analytics.duckdb: rebuildable OLAP projection
  - archive/: verified Parquet ZSTD partitions
  - settings.json / keys/ / identity.db
```

### 3.1 Dependency rules

- Engine may depend on .NET, Microsoft.Extensions abstractions, HtmlAgilityPack, and narrowly scoped contracts.
- Engine may not depend on MAUI, WinUI, ASP.NET Core Identity, MudBlazor, DuckDB, or `AppPaths`.
- Admin may depend on Engine and Admin infrastructure. It may not reference the MAUI project.
- Desktop may depend on Engine. Engine may not depend on Desktop.
- UI components call application services. They do not construct `HttpClient`, connections, or DuckDB objects.
- Background jobs and API commands share the same application services and transaction boundaries.
- Source-specific strings and behavior stay inside `Sources/<Source>/` or descriptor data.

## 4. Repository structure and ownership

New projects and paths:

```text
MostaqlK.Engine/
  Core/
  Models/
  Sources/
  Pipeline/
  MostaqlK.Engine.csproj

MostaqlK.Admin/
  Program.cs
  appsettings.json
  Components/
  Features/
    Overview/
    Lifecycle/
    Economics/
    Skills/
    Clients/
    Freelancers/
    Timing/
    Content/
    Scoring/
    Telemetry/
    Settings/
    Shared/
  Infrastructure/
    Identity/
    Data/
    Analytics/
    Archive/
    Exports/
    Http/
  Jobs/
  MostaqlK.Admin.csproj

tests/
  MostaqlK.Engine.Tests/
  MostaqlK.Admin.UnitTests/
  MostaqlK.Admin.IntegrationTests/
  MostaqlK.Admin.E2E/

MostaqlK.Web.sln
Dockerfile
.dockerignore
```

Existing root paths remain owned by the desktop unless a file is deliberately moved into Engine during Phase 1. `tools/ParserTests` and `tools/CrashPathTests` remain desktop regression gates. Admin tests get their own projects and commands.

## 5. Shared contracts to freeze before parallel implementation

### 5.1 Engine contracts

- `SourceId` and `SourceProjectId` remain the only cross-layer project identity.
- `ISourceDescriptor` remains the authority for domain, display names, currency, cadence, capabilities, selectors, and URLs.
- `ISourceDiscovery` and `ISourceEnrichment` remain the parse/fetch seams.
- `ISettingsRepository` remains the settings abstraction; Desktop and Admin supply different stores.
- `ISecretRepository` and `ISecretProtector` isolate credential storage.
- `IAppDirectoryProvider` isolates filesystem roots.
- Add narrow contracts only where Engine needs them: `TimeProvider`, `IInteractionLogSink`, and an HTTP client factory/policy abstraction.
- Do not add a generic `IPipelinePolicy` unless the scheduler cannot be expressed through concrete, tested policy objects.

### 5.2 Query envelope

Every dashboard/analytics response uses:

- `data`: typed DTO or rows.
- `source`: active source and capability context.
- `currency`: present on monetary results; never inferred silently.
- `asOfUtc`: source/projection freshness timestamp.
- `projectionLag`: last committed outbox watermark difference when applicable.
- `sampleCount`: number of eligible projects/bids/observations.
- `cohort`: maturity and date-window definition.
- `definition`: stable metric key and human-readable explanation.
- `warnings`: small-sample, stale, partial, or unavailable-capability messages.
- `status`: `complete`, `partial`, `stale`, or `unavailable`.

A successful HTTP response with `status=unavailable` is not fabricated data. It is an explicit capability/readiness result.

### 5.3 Command envelope

Pause/resume, trigger poll, save settings, run job, and session operations use:

- authenticated administrator context;
- antiforgery validation;
- `Idempotency-Key`;
- validated request DTO;
- accepted/running/completed operation reference;
- safe error code and `ProblemDetails` on failure;
- audit record with correlation ID.

No command returns success before the underlying state transition or job acceptance is durable.

## 6. Operational data model

`admin_live.db` starts at its own schema version 1. It does not share the desktop's version sequence.

| Table | Purpose and key constraints |
| --- | --- |
| `sources` | Registered source id, enabled state, currency, capabilities, safe defaults |
| `projects` | Internal `project_pk`, unique `(source_id, site_project_id)`, canonical key, current lifecycle state, first/last seen, published observation, budget/currency |
| `project_snapshots` | Immutable normalized observation, `observed_at_utc`, content hash, status, proposals, budget, delivery days, parse provenance |
| `lifecycle_events` | Append-only transitions with evidence type, observation time, prior/new state, lease fencing token |
| `project_skills` | Source-scoped normalized skills and snapshot linkage |
| `owners` | Source-scoped owner identity and observed metadata |
| `owner_observations` | Point-in-time owner metadata rather than overwriting history |
| `assets` | URL, file name, media type/size when available, auth requirement, capture status |
| `freelancers` | Source-scoped freelancer identity when the source exposes it |
| `project_bids` | Source-scoped bid observations with point-in-time rating/title and observed time |
| `schedule` | Lane, interval, due time, unchanged streak, reopen count, lease expiry, fencing token |
| `ingestion_outbox` | Transactional events for DuckDB projection |
| `projection_watermarks` | Last applied event and idempotency state |
| `telemetry_events` | Bounded operational events, parser fallbacks, HTTP status/latency, queue/worker state |
| `job_runs` | Logical run key, Hangfire job id, fencing token, scheduled/manual state, attempt, outcome, duration, safe error |
| `archive_manifest` | Partition, row range/count, checksum, schema version, verification state |
| `audit_log` | Actor, action, target, outcome, timestamp, correlation id; no secrets or raw rows |

Rules:

- Internal integer keys simplify foreign keys; business identity remains composite.
- Snapshots are immutable. Corrections are new observations.
- Raw HTML is not retained by default. Store normalized facts, hashes, and parse provenance.
- Bidder/freelancer tables stay empty when the source lacks capability; the UI reports why.
- Money is stored as decimal plus currency code. No implicit USD conversion.
- All timestamps are UTC offsets/ISO strings at boundaries; local display conversion is explicit.

## 7. Ingestion, lifecycle, and scheduling flow

### 7.1 Discovery and enrichment

1. Select enabled source and validate its settings/capabilities.
2. Acquire the per-source P1 lease and rate token.
3. Fetch the listing with a pooled handler, `ResponseHeadersRead`, cancellation, and a 2 MB HTML cap.
4. Parse with the Engine source strategy. Zero parsed cards is a parse failure, not an empty marketplace.
5. Diff by `SourceProjectId`, enqueue new IDs, and commit an outbox event with the project insert.
6. Enrich bounded new IDs through the source detail parser with at most four workers.
7. Commit project details, owner, skills, assets, snapshot, and outbox event atomically.
8. Release in-flight/lease state in `finally`, including failure and cancellation paths.
9. Notify the Admin projection and update telemetry. Desktop notifications are not reused.

### 7.2 DWRR lanes

- Lane 1/P1: discovery reserve, one request per 60 seconds.
- Lane 2/P2: active enrichment and hot re-checks.
- Lane 3/P3: dormant, post-close, completion watcher, and archive-adjacent re-checks.
- Eligible work is ordered by relative lateness, then quantum weighting `6:3:2`.
- Due backlog below 30 uses multiplier 1.00; 30–99 uses 1.35; 100 or more uses 1.75.
- Every multiplier remains clamped by per-source RPM, spacing, and worker limits.
- A two-minute lease uses conditional `UPDATE ... RETURNING`; commits require the matching fencing token.
- Missed intervals use skip-to-now recovery.

### 7.3 Lifecycle state machine

States: `Open`, `Awarded`, `Completed`, `Expired`, `Deleted`, `Settled`, and `Unknown`.

- Active smooth decay runs from 2 minutes to 12 hours over 14 days.
- DormantTail runs from Day 14 to Day 21.5.
- PostCloseAudit runs at Day 45.5.
- CompletionWatcher runs every 48 hours until Completed or Day 60.
- Two consecutive definitive 404/410 responses are required for Deleted.
- Listing absence alone does not prove deletion.
- Reopen evidence returns the project to Open/Warm and increments reopen history.
- Settled requires the Day-60 watcher and no later contradictory evidence.

### 7.4 Rate safety

- Hard ceiling: 28 RPM per source and globally bounded host concurrency.
- Mostaql initial default: 2 RPM.
- Workers: 1–4, default 4 for Admin only.
- Minimum spacing: 1500 ms; jitter: plus/minus 10 percent.
- 429/403: halve current rate, floor no higher than base, freeze Lane 3 for 10 minutes.
- Recovery: plus 10 percent after five clean minutes, capped at base.
- Desktop defaults and pipeline behavior remain unchanged.

## 8. Analytics projection and metric rules

### 8.1 Projection

- SQLite commits an outbox event in the same transaction as the operational change.
- A single projector applies events to DuckDB in order with stable event IDs and a persisted watermark.
- Failed events are retried with bounded backoff; the watermark does not advance past a failure.
- DuckDB uses one owned connection, a bounded async gate, two threads maximum, and the selected memory limit.
- `sqlite` and `icu` extensions are loaded and verified at startup. Extension failure is a visible readiness error.
- Projection lag and rebuild status are shown on Telemetry.

### 8.2 Core metric definitions

| Metric | Definition and guardrail |
| --- | --- |
| Newly Discovered 24H | Distinct `SourceProjectId` first observed in the last 24 hours |
| Matured 14D Fill Rate | Awarded projects among cohorts published/observed at least 14 days ago; open projects remain censored |
| Matured 21D Fill Rate | Separate, explicitly labeled 21-day cohort; never substituted silently for the 14-day guardrail |
| Median Time-to-Hire | Median observed award time minus publication observation for awarded projects; report sample and censoring |
| Proposal Velocity | Cumulative observed proposal counts at snapshot times; median/P90 with snapshot counts |
| Golden Window | Data-derived interval associated with highest award/proposal response; show cohort and confidence, not a universal constant |
| Ghost Rate | Matured 14-day projects with expiry/deletion evidence and no award; denominator displayed |
| Estimated GMV | Sum of budget midpoint by event date and currency; label exactly `Estimated GMV (Budget Midpoint)` |
| Daily Rate | Budget midpoint divided by delivery days only when both are valid; median preferred |
| Skill Opportunity | Project count, proposal pressure, median budget, fill rate, and dated momentum; suppress below 10 projects |
| Bidder Quality | Point-in-time rating/title and observed bid behavior; suppress below 30 bids |
| BCQI | Versioned weighted bidder-quality index with component values and sample counts |
| Sniper Score | Versioned weighted sum; v1 uses four disclosed 0.25 components and is recalibrated only from matured outcomes |
| Timing Heatmap | UTC observations converted with `TimeZoneConverter`; counts, budget, and density use separate scales |
| Content Forensics | Attachment type/size, word count, structure, Arabic/English terms, and observed outcomes; unavailable fields are omitted |
| Operational Health | Queue age, RPM, spacing, workers, HTTP outcomes, parser fallback, projection lag, storage, and job state |

### 8.3 Statistical and privacy rules

- Prefer medians and quantiles over averages.
- Display cohort window, sample count, and suppression reason.
- Minimum 10 projects for project/skill/content metrics; minimum 30 bids for bidder metrics.
- Never mix currencies in one total.
- Never claim exact source event time from poll observation time.
- Freelancer/client production views are aggregate by default.
- No model score is shown without model version, component breakdown, and calibration status.

## 9. API and Blazor service contract

All endpoints require authentication as the single administrator. Mutations require antiforgery and idempotency.

| Method | Route | Purpose |
| --- | --- | --- |
| GET | `/api/v1/analytics/overview` | Overview envelope |
| GET | `/api/v1/analytics/lifecycle` | Lifecycle curves, funnel, quantiles |
| GET | `/api/v1/analytics/economics` | GMV, migration, estimator inputs |
| GET | `/api/v1/analytics/skills` | Opportunity matrix, momentum, bundles |
| GET | `/api/v1/analytics/clients` | Aggregate client cohorts/watchlist |
| GET | `/api/v1/analytics/freelancers` | Bidder quality and cadence |
| GET | `/api/v1/analytics/timing` | Timezone heatmaps and anomalies |
| GET | `/api/v1/analytics/content` | Brief/attachment analytics |
| GET | `/api/v1/analytics/scoring` | Queue, histogram, calibration |
| GET | `/api/v1/operations/status` | Pipeline, jobs, storage, freshness |
| GET | `/api/v1/operations/telemetry` | Bounded telemetry/VARIANT inspector |
| GET | `/api/v1/settings` | Validated global/per-source settings |
| PUT | `/api/v1/settings` | Persist validated settings |
| POST | `/api/v1/operations/pause` | Pause ingestion |
| POST | `/api/v1/operations/resume` | Resume ingestion |
| POST | `/api/v1/operations/poll` | Trigger one P1 poll |
| POST | `/api/v1/jobs/{jobId}/run` | Run one job through the coordinator |
| POST | `/api/v1/sessions/{source}/verify` | Verify a configured source session |
| POST | `/api/v1/sessions/{source}` | Upload/replace encrypted session metadata |
| DELETE | `/api/v1/sessions/{source}` | Clear a source session after confirmation |
| GET | `/api/v1/exports/{exportType}` | Authorized streaming CSV/Parquet export |

Delivered shape (dev100): the HTTP surface is deliberately smaller than the plan above. Two endpoints
exist — `GET /api/v1/dashboard/{page}` and `GET /api/v1/exports/{page}`, both under an authenticated
`/api/v1` group (`src/MostaqlK.Admin/Api/DashboardEndpoints.cs:18`) — plus `/health/live`,
`/health/ready`, the `/admin/hangfire` dashboard and the Blazor components themselves. The settings,
operations, job and session mutations in the table are performed over the interactive Blazor circuit
(`IPipelineCoordinator`, `AdminRuntimeSettingsState`, `ICookieStoreProvider`) rather than duplicated as
REST, because the brief asked for one administrator and no public API consumers; the antiforgery and
authorization checks live in the components. Nothing outside the app consumes a write API today, so
none was built.

Contract rules:

- Date range, source, filters, sort, and cursor are validated query parameters.
- Page size is at most 100. Keyset cursors are opaque and bound to the query.
- `ETag`/`If-None-Match` supports cheap freshness checks where useful.
- Interactive pages refresh operational status every 15 seconds while visible; no bulk data uses SignalR.
- Circuit disconnect/reconnect preserves server state and returns a safe reconnect banner.
- Errors use stable codes and `ProblemDetails`; no stack traces or secret-bearing messages.

## 10. UI route and chart implementation matrix

The shell uses the 11 routes below. Chart count is 20. Additional catalog panels fit inside these routes rather than creating abandoned navigation items.

| Route | Mockup panels and charts | Required real interactions | Special readiness states |
| --- | --- | --- | --- |
| `/admin/overview` | 4 KPI cards, Market Pulse chart (1), alerts | Source/date scope, freshness, alert drill-through, pause state | No ingestion, stale projection, partial alerts |
| `/admin/lifecycle` | Tier chips, survival, velocity, outcome, BoxPlot (4), quantile table | Tier filters every related panel, cohort details, definition popovers | Insufficient snapshots, immature cohorts |
| `/admin/economics` | GMV KPIs, GMV/migration charts (2), estimator, trap table | Source currency, date range, skill/days estimator, table sort | Missing budget/currency, no awards |
| `/admin/skills` | Bubble/dumbbell charts (2), momentum table, bundle cards, CSV | Search/ocean filters all related panels, debounce, reset, filtered export | Below 10-project threshold |
| `/admin/clients` | Segment KPIs, segment chart (1), cohort/watchlist tables | Aggregate filters, pagination, authorized drill-through | Missing owner history, privacy suppression |
| `/admin/freelancers` | Tier/rating chips, mix/speed charts (2), persona table | Filters all related panels, point-in-time definitions, pagination | No bidder capability, below 30-bid threshold |
| `/admin/timing` | Timezone/layer controls, heatmap/payday charts (2), anomaly cards | Real IANA conversion, layer changes, separate count/currency scales | Too few days, timezone conversion failure |
| `/admin/content` | Attachment/length charts (2), keyword table, categories | Category/search filters, Arabic isolation, export | Missing assets/NLP fields |
| `/admin/scoring` | Queue, threshold, export, Inspect dialog, histogram/calibration charts (2) | Threshold filters queue/export, accessible project Inspect, model/version details | No baseline, uncalibrated model, no open projects |
| `/admin/telemetry` | Pause/resume, trigger poll, KPIs, lane cards, drift chart (1), VARIANT inspector | Real commands, running states, retry, lane/job freshness | Source blocked, projection lag, no telemetry |
| `/admin/settings` | Rate/lifecycle form, six jobs, storage chart (1), source session cards | Validated save, dirty state, Run Now, source selection, masked session verify/replace/clear | Invalid config, job failed, secret missing |

### 10.1 Catalog completion inside the routes

- Lifecycle: distinct ghost rate, planned-versus-observed delivery, decision-paralysis view.
- Economics: skill inflation/deflation, Pareto concentration, accepted-price coverage.
- Skills: scope-focus/kitchen-sink signal, consistent fill-rate/sample encoding.
- Freelancers: verification/seniority mix, cross-tier mobility, repeat-client targeting when data exists.
- Clients: communication-to-award signal when source data exists.
- Timing: weekday/weekend and seasonal cohorts.
- Content: file-size/archive type and structural clarity.
- Scoring: model version, weights, Brier/calibration window, confidence/sample.
- Telemetry: discovery latency, HTTP health envelope, re-poller backlog age/distribution.
- Settings: archive integrity/rebuild status and backup readiness.

Each added panel has populated, empty, unavailable, and small-sample states.

## 11. Global state and component acceptance

Every data-driven component handles:

1. **Loading:** skeleton with accessible status and stable layout.
2. **Populated:** real values, sample count, source, currency, definition, and freshness.
3. **Empty:** route/panel-specific explanation and useful action.
4. **No results:** filter-specific explanation and reset action.
5. **Error:** safe message, correlation id, retry, and preserved filters.
6. **Stale:** last successful data plus stale badge and refresh action.
7. **Partial:** successful panels remain visible; failed panel identifies its scope.
8. **Unavailable:** missing source capability or immature data, with readiness requirement.
9. **Forbidden:** 403 state without leaking protected data.
10. **Offline/reconnect:** Blazor reconnect banner and safe state restoration.

Mutation components additionally handle idle, dirty, validating, pending, success, failure, and confirmation. Jobs expose queued/running/succeeded/failed/cancelled. Session cards never expose secret values.

## 12. Visual fidelity and accessibility acceptance

### 12.1 Tokens

- Rail `#15333E`, canvas `#EAF1F3`, surface `#F6FAFB`, accent `#1C6B7C`.
- Accent hover `#155766`, pressed `#104552`, focus `#56B4C4`.
- Semantic success/warning/danger colors from the mockup.
- Rail widths 280/76 px; topbar 68 px; content max width 1360 px.
- Radii: button 10, pill 12, zone 16, surface 18.
- UI duration 160 ms with `cubic-bezier(0.22, 1, 0.36, 1)`.
- Body 15 px to match the mockup; MudBlazor defaults are overridden deliberately.
- Plus Jakarta Sans, JetBrains Mono, IBM Plex Sans Arabic.

### 12.2 Layout and motion

- Desktop rail above 959 px; off-canvas drawer at or below 959 px.
- Compact topbar and reduced padding at or below 639 px.
- Wide tables scroll horizontally; charts resize without recreation on every input.
- Collapse state persists locally for the signed-in admin where appropriate.
- `prefers-reduced-motion` disables chart animation and nonessential transitions.
- No Tailwind preflight or CDN runtime dependency.

### 12.3 Accessibility

- Skip link, semantic landmarks, page-title/focus update, and `aria-current`.
- Named/focus-managed MudDialog and drawer; background inert; focus restored.
- Labels associated with every input; visible focus ring remains intact.
- Keyboard-operable tables, pagination, filters, and chart alternatives.
- Toasts have success/warning/error semantics and polite/assertive priority as appropriate.
- Arabic content uses `dir="auto"` and Unicode isolation.
- Color is never the only status signal.

## 13. Security and privacy implementation checklist

- Identity login/logout for exactly one administrator; no public registration or Viewer role.
- Single-administrator policy on every route, mutation, and export.
- Secure, HttpOnly, SameSite cookies; persisted DataProtection keys.
- Antiforgery on Blazor forms and command APIs.
- Login throttling and safe account lockout behavior.
- HTTPS and trusted forwarded headers only from the configured proxy.
- CSP and other secure headers compatible with Blazor/ApexCharts.
- Secrets injected by environment or encrypted upload; never returned or logged.
- Audit all operational actions with correlation IDs.
- Aggregate client/freelancer data by default.
- Parameterized SQL, output encoding, allowlisted export fields, and safe file names.
- Dependency and secret scanning before release.

## 14. Background jobs and operations

Hangfire is the authoritative scheduler and durable queue, using its own `/data/hangfire.db`. `BackgroundService` owns only process lifetime, the bounded continuous pipeline loop, and shutdown. There is no second PeriodicTimer/Cronos recurrence layer.

| Job | Schedule / queue | Responsibility | Manual behavior |
| --- | --- | --- | --- |
| `PipelineDispatcher` | Every minute / `pipeline` | Lease and enqueue one bounded DWRR batch | Stable run key; return active run if duplicate |
| `LifecycleRePollerDispatcher` | Every minute / `pipeline` | Lease due lifecycle work and enqueue bounded P3 batches | Same idempotency rule |
| `DatabaseMaintenance` | Every six hours / `maintenance` | WAL checkpoints, integrity checks, bounded cache maintenance | Bounded batch and cancellation |
| `ParquetArchive` | Daily 03:00 UTC / `analytics` | Verify/write/manifest partitions older than 90 days | Exclusive archive lock |
| `AnomalyAndRollup` | Hourly at minute 5 / `analytics` | Refresh rollups and anomaly baselines | Idempotent by window |
| `HealthAndDiskGuard` | Every 30 minutes / `maintenance` | Memory/disk pressure, cleanup, health evidence | Never deletes unverified data |

Hangfire workers default to two and are clamped to 1–4. `job_runs` in `admin_live.db` links the logical run key to the Hangfire job id and records fencing, outcome, duration, and safe error details. The Hangfire dashboard requires the single-administrator policy. DuckDB access remains serialized behind its bounded connection gate.

Shutdown sequence: readiness false, stop recurring dispatch and new HTTP work, stop new enqueueing, drain 15 seconds, checkpoint leases/batches, cancel remainder, flush logs, dispose stores. Persist `hangfire.db` with `/data`; include it in backups when job continuity is required.

## 15. Deployment configuration

### 15.1 Container

- Multi-stage SDK/runtime image for .NET 10.
- Non-root user; `/data` owned by that user.
- Dynamic `$PORT`; no hardcoded Railway port.
- Single replica.
- Persistent volume for all files under `/data`.
- Health checks use liveness/readiness endpoints.
- Image contains no credentials, cookies, database, settings secret, or test data.

### 15.2 Required configuration

Superseded by [docs/deployment/railway.md](../../docs/deployment/railway.md), which lists only what the
code actually reads. The plan's original sketch named keys that were never implemented
(`MostaqlK__DataDirectory`, `Hangfire__WorkerCount`, `MostaqlK__MemoryProfile`) and a
`ConnectionStrings__Hangfire` entry point that does not exist — Hangfire's SQLite file is derived from
the data root, not from a connection string. The real surface is:

- `ADMIN_EMAIL` / `ADMIN_PASSWORD` (also accepted as `AdminBootstrap:Email` / `AdminBootstrap:Password`) for first-administrator creation; without them the app starts in health-only mode.
- `Admin__DataRoot` (default `/data`) — the single knob for every file: `admin_live.db`, `identity.db`, `hangfire.db`, `analytics.duckdb`, `archive/`, `keys/`, `settings.json`, `attachments/`, `log/`.
- `Admin__HangfireWorkerCount` (default 2, clamped 1–4) — an explicitly set value outranks the settings UI.
- `Admin__MaxAttachmentBytes`, `Admin__TrustedProxyCidrs`.
- `PORT` (default 8080) and `ASPNETCORE_ENVIRONMENT`.
- Optional `MOSTAQLK_COOKIE_{SOURCE}` / `MOSTAQLK_COOKIE_{SOURCE}_FILE` for authenticated enrichment.
- No Sentry DSN or external telemetry secret is read; diagnostics go to the data root's `log/`.

### 15.3 Memory profiles

| Profile | DuckDB | Managed heap hard limit | SQLite cache | Threads |
| --- | --- | --- | --- | --- |
| 512 MB | 128 MB | 160 MB | bounded, target 16 MB per operational store | 2 DuckDB threads / 4 ingestion workers / 2 Hangfire workers |
| 1 GB | 256 MB | 384 MB | bounded, target 32 MB per operational store | 2 DuckDB threads / 4 ingestion workers / 2 Hangfire workers |

The governor throttles at 75 percent, sheds optional work at 88 percent, and recovers below 70/80 percent respectively. Runtime variables include workstation GC, conserve memory, heap hard limit, and malloc arena limits.

## 16. Test strategy and evidence

| Layer | Scope | Required evidence |
| --- | --- | --- |
| Engine unit | Parsers, identity, descriptors, normalization, scheduler primitives | xUnit results against the production Engine assembly |
| Admin unit | Metric reducers, validation, state reducers, score/version logic | xUnit boundary and guardrail tests |
| Integration | Real temporary SQLite/DuckDB/Hangfire, outbox, leases, schedules/retries/idempotency, archive/rebuild, Identity | xUnit executed results and artifact paths |
| Component | Every route/panel state and interaction | bUnit results |
| E2E | Login, navigation, filters, commands, settings, export, reconnect | Microsoft.Playwright traces/screenshots and assertions |
| Visual | Desktop/mobile mockup comparison | Structural, computed-style, and pixel diff evidence |
| Persistence | Write, stop, restart, read, verify settings/sessions metadata | Before/after queries without secret output |
| Resource | 1x/4x workload and bounded queues/buffers | Growth ratio below 1.30 where measurable |
| Desktop regression | ParserTests, CrashPathTests, DbMigrationTests, format, Windows canary/stable builds | Existing quality-gate output plus migration results |
| Container | Build, boot, health, SIGTERM, volume restart, memory | Blocked until Docker is available |
| Live Mostaql | Real authenticated discovery/enrichment/persistence/UI path | Anonymous listing returned 200 with production headers; authenticated path not executed until an authorized session is configured |
| Railway | Authorized deployment and live verification | Blocked until credentials/connector are available |

No fixture result is labeled production. No failed/not-executed test is marked passed.

## 17. Implementation phases and exit gates

### Phase 0 — Baseline and contract freeze

- Complete and verify all discovery reports.
- Run existing ParserTests, CrashPathTests, and DbMigrationTests.
- Run Windows canary and stable baseline builds.
- Record the verified pre-existing hardening backlog from ADR-0013 without changing behavior in this phase.
- Record package compatibility for .NET 10, especially EF Core, Hangfire.AspNetCore, Hangfire.Storage.SQLite, DuckDB, MudBlazor, ApexCharts, bUnit, and Playwright.
- Review ADRs and this plan against actual source.
- Create no application behavior changes in this phase.

Exit gate: baseline results recorded; no unexplained existing failure; shared contracts frozen.

### Phase 1 — Canary hardening and Engine extraction with zero desktop regression

- Apply the ADR-0013 prerequisites with focused regression tests: attachment host/cookie/path/size safety; durable backlog success/failure outcomes; readiness-before-network; explicit headless platform identity; injectable secrets; bounded source-scoped known-state/backlog reads; one settings queue; configurable worker state.
- Create `MostaqlK.Engine`.
- Move only platform-neutral domain/source/parser/pipeline code.
- Introduce adapters for paths, settings, secrets, time, logging, and HTTP.
- Update Desktop references and headless tests.
- Preserve namespaces where this reduces churn, but keep physical ownership in Engine.
- Preserve desktop write-once, disabled-source, source-identity, and notification semantics apart from the enumerated correctness/security fixes.

Exit gate: ParserTests, CrashPathTests, DbMigrationTests, new hardening tests, format, Windows canary/stable builds, and isolated desktop smoke pass. Version tag/build are incremented for rebuilt artifacts.

### Phase 2 — Admin skeleton, Identity, and operational persistence

- Create `MostaqlK.Web.sln`, Admin project, test projects, Docker skeleton.
- Add Identity, authorization, secure headers, health endpoints, and audit contracts.
- Add `identity.db`, `admin_live.db`, settings adapter, secret protector, and migration runner.
- Implement schema version 1 and repositories with temporary-file integration tests.
- Add application services and Minimal API scaffolding with no fake data.

Exit gate: authenticated login works; unauthorized access is denied; migrations are idempotent; restart persistence is verified; Health endpoints report correctly.

### Phase 3 — Real ingestion, DWRR, and lifecycle

- Register Mostaql first and Nafezly behind source capability.
- Implement pooled bounded HTTP, listing/detail ingestion, outbox, fenced leases, and DWRR.
- Register the six recurring jobs with Hangfire, implement bounded job methods and `job_runs` idempotency, and verify schedules, retries, manual Run Now, crash recovery, and shutdown against real temporary Hangfire SQLite storage.
- Add pause/resume/poll/settings/session commands with audit and idempotency.
- Test with captured sanitized fixtures and a local fake HTTP handler. Do not label fixture ingestion as live.

Exit gate: new-project and lifecycle paths commit real SQLite rows; duplicate polls are idempotent; lease fencing survives simulated worker crash; 429/403 behavior and shutdown drain pass.

### Phase 4 — DuckDB projection, analytics, archive, and exports

- Implement projection watermark/retry/rebuild.
- Create dimensions, facts, rollups, and live/archive union views.
- Implement metric services with cohort/sample/currency guards.
- Implement verified Parquet archive and manifest recovery.
- Implement bounded CSV/Parquet streaming exports.

Exit gate: projection can be deleted/rebuilt; archive verification failure preserves source rows; export limits/cancellation/pressure responses pass; no mixed-currency totals exist.

### Phase 5 — Blazor shell and design system

- Implement Calm Sea tokens, fonts, MudTheme, shell, navigation, topbar, drawer, and shared state components.
- Add chart wrapper, table, metric card, alert, dialog, toast, skeleton, and capability-state components.
- Implement responsive behavior, focus management, reduced motion, and reconnect UI.
- Keep preview modes in a development-only harness.

Exit gate: all 11 routes navigate; shell matches mockup tokens/breakpoints; accessibility checks pass; no page contains hardcoded production metrics.

### Phase 6 — Route implementation waves

Wave A: Overview, Telemetry, Settings. These prove the operational feedback loop first.

Wave B: Lifecycle, Economics, Skills. These prove snapshot analytics and currency/sample guards.

Wave C: Clients, Freelancers, Timing, Content, Scoring. These prove aggregate privacy, capability handling, timezone conversion, content analysis, and model transparency.

Each route is complete only when its populated, loading, empty, error, stale, partial, unavailable, and mutation states are implemented and tested. Every chart uses the query envelope and displays definition/sample/freshness.

Exit gate: 11/11 routes and 20/20 chart positions are functional or explicitly capability-unavailable with tested reasons; no abandoned page or fake action remains.

### Phase 7 — Full integration, browser, visual, and desktop regression

- Run all unit/integration/component/E2E suites.
- Make quality findings enforceable, gate release jobs on quality, and fail missing required artifacts.
- Run the Windows UI suite only after hermetic profile/database/network/process isolation is verified.
- Capture desktop/mobile screenshots and compare against the mockup.
- Verify persistence by stopping/restarting the Admin and reading data back.
- Run resource tests and archive/rebuild fault tests.
- Re-run existing desktop quality gate and builds.
- Perform code review, security review, secret scan, and dependency scan.

Exit gate: all executable gates pass; blocked gates are listed explicitly; no known high-severity issue remains.

### Phase 8 — Container and production-like validation

- Build/run Docker when available.
- Verify dynamic port, forwarded headers, volume persistence, memory limits, SIGTERM, backup/restore, and health behavior.
- If Railway access is available and authorized, deploy a non-production Railway service first and execute the real path. Render is not a required validation target.
- Attempt one controlled Mostaql operation only when authorized access works. Do not bypass a 403/CAPTCHA.
- Capture evidence with secrets and personal rows redacted.

Exit gate: production report separates passed, failed, not-executed, and simulated checks. Production readiness is claimed only for executed evidence.

## 18. Parallel execution plan

The main agent retains architecture, shared contracts, authentication, migrations, scheduler/lease correctness, archive durability, security, versioning, and final integration.

| Wave | Slice | Owned paths | Dependencies | Verification |
| --- | --- | --- | --- | --- |
| 1 | Canary hardening | Attachment HTTP/path policy, worker/backlog outcome, startup ordering, platform/secrets adapters, test isolation | Phase 0; main-agent review | ADR-0013 regression tests and desktop gates |
| 1 | Engine extraction | `MostaqlK.Engine/`, Desktop references, headless test references | Hardening contracts integrated | Existing gates and builds |
| 1 | Admin persistence/security skeleton | `MostaqlK.Admin/Infrastructure/Data`, `Identity`, `Program.cs` | Frozen contracts | Migration/auth/restart tests |
| 2 | Ingestion/Hangfire/jobs | `MostaqlK.Admin/Jobs`, ingestion services, Hangfire registration | Engine + schema | Lease/rate/schedule/retry/idempotency/shutdown tests |
| 2 | Analytics/archive/exports | `Infrastructure/Analytics`, `Archive`, `Exports` | Schema + outbox | Rebuild/archive/export tests |
| 3 | Shell/design system | `Components`, shared feature components, CSS | API envelope + route list | Component/accessibility/visual tests |
| 4 | Route Wave A | Overview, Telemetry, Settings feature folders | Shell + APIs | Route E2E/state tests |
| 4 | Route Wave B | Lifecycle, Economics, Skills feature folders | Shell + analytics APIs | Route E2E/metric tests |
| 4 | Route Wave C | Clients, Freelancers, Timing, Content, Scoring folders | Shell + analytics APIs | Route E2E/capability tests |
| 5 | Deployment/validation | Dockerfile, workflows, E2E/resources | Integrated app | Container/browser/resource evidence |

Rules:

- No two agents write the same file. Shared `Program.cs`, solution files, DI registrations, schemas, and global CSS have one owner.
- Each agent receives the exact baseline commit, ADR list, route/state contract, owned paths, and done-when checks.
- Agents do not access real credentials, existing databases, external deployment, or live Mostaql.
- A dependent wave starts only after the prior interface and tests are integrated.
- Main agent reviews actual diffs and re-runs critical checks rather than accepting summaries as proof.

## 19. Risks and blockers

| Risk/blocker | Current evidence | Required response |
| --- | --- | --- |
| Mostaql authenticated ingestion unexecuted | Header-less GET returned 403; exact production headers returned 200 with 174,655 bytes | Preserve conservative 2 RPM default; run authenticated end-to-end only with an authorized session; never bypass challenge |
| Docker unavailable | `docker: command not found` | Keep container gates not executed until runtime exists |
| Railway access unavailable | No connector or relevant env names | Do not deploy or claim production validation |
| Browser viewport unavailable | Built-in browser screenshot activation failed | Use project-local Playwright if available; otherwise mark visual gate blocked |
| DuckDB package is preview | NuGet confirms `2.0.1-preview.1` | Pin version, test extension/storage behavior, record upgrade boundary |
| Bidder/award data may not be public | Current schema/source capabilities lack these facts | Implement explicit unavailable states; never synthesize production data |
| Engine extraction may disturb desktop | Shared code currently linked into tests and MAUI | Baseline gates, staged moves, immediate regression runs |
| Inherited security/data-loss defects | Cross-host cookie/path traversal, backlog deletion after failure, startup race | ADR-0013 fixes and regression tests are Phase 1 prerequisites |
| Existing tests can affect real user state | Real DB/settings, global process termination, sensitive UIA output | Hermetic profile/DB/network/PID isolation before UI-suite acceptance |
| Quality/release checks can report false success | Error audit returns zero; release ignores quality; missing artifacts tolerated | Enforce findings, gate release on quality, fail on missing artifacts |
| Memory constraints | Native + managed + DuckDB + SQLite share container limit | Explicit profiles, governor, bounded buffers, cgroup tests when Docker exists |
| Archive cross-store failure | No supplied atomic protocol | Outbox, manifest verification, rebuildable DuckDB, fault tests |
| Specification conflicts | 30 cataloged conflicts | ADRs are authoritative; unresolved new conflict blocks affected implementation |

## 20. Definition of done

The work is complete only when all applicable items below are satisfied:

- [ ] Engine is platform-neutral and both runtimes build against it.
- [ ] ADR-0013 hardening tests pass; no attachment cookie/host/path/size or durable-backlog loss path remains.
- [ ] Desktop write-once behavior and existing quality gates remain green.
- [ ] Admin authentication, authorization, antiforgery, audit, and secret handling pass security tests.
- [ ] `identity.db`, `admin_live.db`, settings, keys, and archive survive restart.
- [ ] Real fixture-backed discovery/enrichment commits composite-identity snapshots and outbox events.
- [ ] DWRR leases, rate limits, 429/403 backoff, and shutdown drain pass fault tests.
- [ ] Hangfire schedules, bounded retries, manual Run Now idempotency, crash recovery, dashboard authorization, and dedicated-store persistence pass integration tests.
- [ ] DuckDB projection can be rebuilt from SQLite plus verified Parquet.
- [ ] All 11 routes and 20 chart positions are implemented with real contracts.
- [ ] Every page/component covers loading, empty, error, stale, partial, unavailable, and mutation states.
- [ ] Filters, pagination, exports, settings, jobs, and session actions perform real operations.
- [ ] Currency, cohort, sample, privacy, and model-version guards are visible and tested.
- [ ] Desktop/mobile visual and accessibility evidence is captured or explicitly marked blocked.
- [ ] Unit, integration, component, E2E, persistence, and resource tests pass where executable.
- [ ] UI tests use isolated synthetic state and PID-scoped cleanup; quality findings and required artifacts enforce nonzero failure.
- [ ] Docker/Railway/live Mostaql checks are reported as passed, failed, or not executed with evidence.
- [ ] No fake production data, secret leakage, abandoned page, or unverified success claim remains.
- [ ] Final delivery report lists changed files, commands/results, remaining blockers, and exact production status.

## 21. Required final evidence package

The final report must link or enumerate:

1. Commit hash and final version tag/build.
2. Test commands and unedited pass/fail summaries.
3. Browser screenshots/traces and visual comparison results.
4. Persistence/restart query evidence for operational, Identity, Hangfire, settings, keys, and archives, with secrets and personal rows excluded.
5. Resource/soak results and environment limits.
6. Docker build/run/health/SIGTERM evidence when available.
7. Railway deployment/health evidence when authorized and available.
8. Live Mostaql ingestion evidence only if actually executed.
9. Known failures, blocked checks, simulated checks, and follow-up actions as separate categories.
10. A page-by-page completion matrix for all 11 routes and 20 chart positions.
