# MostaqlK Blazor Admin/Scraper Backend and Data Specification Inventory

## Purpose, authority, and evidence boundary

This report is a read-only discovery artifact for the parent agent. It extracts the proposed backend/data system from the seven supplied requirement documents, identifies conflicts and missing decisions, and verifies only the current-code claims needed to avoid treating proposed work as existing implementation.

- Inspected worktree: `D:/.Private/MostaqlK-Canary-Blazor`.
- Verified commit: `e5f71ae9877de4aa73b662d4c7f6ba4286b79ec1` (`git rev-parse HEAD`).
- Requested snapshot: branch `feat/blazor-mostaql-scraper`, based on canary.
- Authority used: project-local read-only research plus writing this report.
- No source/configuration edits, installs, builds, migrations, database writes, deployments, credential access, or external network calls were performed.
- The requirement documents are proposals, not evidence that the proposed projects, packages, schemas, jobs, or tests exist.
- Statements about Mostaql behavior, traffic, rate limits, DuckDB 2.0 features, Render, and Railway are claims inside the supplied documents. They were not independently validated.
- Skill used: `document`, job A (write), comprehensive mode. `C:/Users/karim/.qoder/skills/document/SKILL.md`, `references/write.md`, and `references/comprehensive.md` were read in full.

### Classification used throughout

| Tag | Meaning |
|---|---|
| **REQ** | Explicit proposed requirement, target behavior, constraint, or invariant. |
| **DEF** | Explicit default, schedule, threshold, formula, or configurable safe range. |
| **REC** | Recommendation, alternative, optional capability, or future item. |
| **EX** | Illustrative code, SQL, DDL, package list, filename, or example. Not proof of implementation. |
| **CODE** | Claim verified by read-only inspection of the worktree at the commit above. |
| **OPEN** | Contradiction, ambiguity, unsupported premise, or missing decision. No option is selected here. |

A citation such as `(DB:123-167)` resolves through the source register below to an exact absolute file path and line range.

## 1. Exact files read

### 1.1 Required documents, read completely

| ID | Absolute path | Lines read | Main contribution |
|---|---|---:|---|
| REF | `D:/.Private/MostaqlK-Canary-Blazor/docs/requirements/mostaql-scraper/mostaqlk_blazor_admin_refactoring_plan.md` | 1-336 | Engine extraction, project boundaries, Blazor host, adapters, Docker/cloud deployment, desktop regression gates. |
| TECH | `D:/.Private/MostaqlK-Canary-Blazor/docs/requirements/mostaql-scraper/mostaqlk_admin_tech_stack.md` | 1-99 | UI/auth/storage/job/cache package stack and production reminders. |
| DB | `D:/.Private/MostaqlK-Canary-Blazor/docs/requirements/mostaql-scraper/mostaqlk_admin_analytics_database_duckdb_2_0_architecture.md` | 1-500 | Hybrid lakehouse, CQRS-lite interfaces, lifecycle schema, DuckDB catalog/queries, Parquet, breaking-change checklist, `/data` layout. |
| JOBS | `D:/.Private/MostaqlK-Canary-Blazor/docs/requirements/mostaql-scraper/mostaqlk_admin_scheduled_background_jobs.md` | 1-127 | In-process job architecture, complete recurring-job table, scheduling patterns, operational guardrails. |
| DWRR | `D:/.Private/MostaqlK-Canary-Blazor/docs/requirements/mostaql-scraper/mostaqlk_anti_starvation_dwrr_load_balancer_lifecycle_scheduler.md` | 1-573 | Empirical premises, load model, DWRR, lifecycle state machine, leasing, adaptive limiting, parameters, stress invariants. |
| HARD | `D:/.Private/MostaqlK-Canary-Blazor/docs/requirements/mostaql-scraper/mostaqlk_scraper_consistency_hardening_playbook.md` | 1-870 | Memory laws, bounded ingest/export, SQLite/DuckDB discipline, cgroup governor, Docker hardening, reliability standards, test/triage protocol. |
| CAT | `D:/.Private/MostaqlK-Canary-Blazor/docs/requirements/mostaql-scraper/mostaqlk_complete_market_intelligence_analytics_catalog.md` | 1-273 | Full demand/supply analytics catalog, bidder schema/queries, statistical guardrails, phased roadmap. |

### 1.2 Supporting current-code files, read completely

| Path | Lines read | Why inspected |
|---|---:|---|
| `D:/.Private/MostaqlK-Canary-Blazor/MostaqlK.csproj` | 1-244 | Verify current target frameworks, MAUI coupling, package versions, and absence of proposed web projects. |
| `D:/.Private/MostaqlK-Canary-Blazor/Infrastructure/Database/SqliteConnectionFactory.cs` | 1-373 | Verify `dbPath` constructor, WAL behavior, current schema version, source-aware identity, and proposed-schema mismatch. |
| `D:/.Private/MostaqlK-Canary-Blazor/Infrastructure/Database/ProjectRepository.cs` | 1-777 | Verify store-and-forget/write-once behavior, Dapper use, current schema assumptions, and unbounded-query claim. |
| `D:/.Private/MostaqlK-Canary-Blazor/Services/Pipeline/TokenBucketRateLimiter.cs` | 1-207 | Verify the claimed 1-second safe spacing, default 2 RPM, and fast-mode multiplier. |
| `D:/.Private/MostaqlK-Canary-Blazor/Services/Pipeline/PollService.cs` | 1-306 | Verify discovery/diff/summary persistence and absence of lifecycle re-polling in this service. |
| `D:/.Private/MostaqlK-Canary-Blazor/Services/Pipeline/WorkerPool/WorkerPool.cs` | 1-179 | Verify current worker default/reconfiguration and shutdown behavior. |
| `D:/.Private/MostaqlK-Canary-Blazor/Services/Pipeline/DiffEngine/DiffEngine.cs` | 1-59 | Verify current new-versus-known diff semantics. |
| `D:/.Private/MostaqlK-Canary-Blazor/Services/Pipeline/DiffEngine/IKnownStateProvider.cs` | 1-13 | Verify the existing abstraction cited by DB. |

Read-only `ls`, `Glob`, and `Grep` checks also established that the worktree has no `MostaqlK.Engine`, `MostaqlK.Admin`, DuckDB, Hangfire, Blazor, `IProjectIngestionStore`, or `IPipelinePolicy` implementation files; only the MAUI app and standalone tool/test projects were found. Directory listings showed current Mostaql code under `Sources/Mostaql/`, not a `MostaqlScraper` class, and current parser files under `Sources/Mostaql/Parsing/` plus `Core/Parsing/FieldInferenceEngine.cs`.

## 2. Executive architecture synthesis

### 2.1 Intended runtime and data-flow diagram

```text
EXISTING / EXTRACTED DESKTOP PROCESS
MAUI Desktop (net10.0-windows / mobile targets)
  -> MostaqlK.Engine (proposed pure net10.0 library)
  -> Desktop adapters: FilePreferences, DPAPI/mobile secret protector, directory provider
  -> DesktopSqliteStore -> local mostaqlk.db
  -> conservative feed pipeline: about 2 RPM, 3 workers, store-and-forget

PROPOSED ADMIN PROCESS (one always-on Linux container)
Browser
  <-> Blazor Interactive Server / SignalR circuits
       -> Engine services injected in the same Admin process
       -> AdminLiveSqliteStore -> /data/admin_live.db (WAL, OLTP + scheduling)
       -> DuckDbAnalyticsService -> /data/analytics.duckdb (OLAP + VARIANT telemetry)
              -> READ_ONLY SQLite attachment to admin_live.db
              -> /data/archive/*.parquet (ZSTD history)
  -> protected Minimal API bulk exports (separate from SignalR circuit memory)

Admin in-process pipeline
  P1 ListingPoll (reserved 1 request / 60s)
    -> diff against known IDs -> persist summary -> P2 NewProjectEnrichment
    -> detail + bids + owner/profile parse
    -> SQLite project/snapshot/bid writes
    -> DuckDB parser telemetry
  DWRR Hot / Warm / Cold dispatcher
    -> leased LifecycleReCheck rows
    -> upsert project + append snapshot + compute next schedule

Admin in-process operational jobs
  lifecycle dispatcher, checkpoints, Parquet archive, anomaly/rollup,
  disk guard, cgroup memory governor
```

This diagram is a synthesis of REF:5-11, REF:47-92, REF:180-235, DB:8-17, DB:31-39, DB:43-92, JOBS:7-27, DWRR:70-115, and HARD:41-84. It is not a claim that these components exist.

### 2.2 Boundary interpretation

- **Shared code, independent runtime/data:** REF requires Desktop and Admin to reference the same Engine library (REF:5-11, REF:47-78). DB requires Admin to be completely independent from Desktop and not share a schema or storage engine (DB:8-17). These can coexist only if “independent” means separate processes, databases, and deployment, while `MostaqlK.Engine` remains shared source code. The documents do not explicitly reconcile the wording.
- **No general REST API, but export endpoints exist:** REF says no extra REST API is needed because Razor pages inject Engine services and use SignalR (REF:10). HARD later requires protected ASP.NET Core Minimal API endpoints for bulk exports (HARD:80-84, HARD:368-371). The consistent interpretation is “no general-purpose REST API,” with a narrow HTTP export surface.
- **Desktop and Admin are not two replicas of one database:** Desktop remains local-first/store-and-forget; Admin is continuous lifecycle tracking with a hybrid lakehouse (DB:10-17). Data migration, synchronization, or historical import between them is not specified.

## 3. Requirement inventory

### 3.1 Architecture, runtime, and process boundaries

| ID | Class | Requirement / intended decision | Evidence | Status or consequence |
|---|---|---|---|---|
| A01 | REQ | Target .NET 10; Admin is a Blazor Web App using Interactive Server on Linux via Docker. | TECH:1-3; REF:5-11 | Explicit target. |
| A02 | REQ | Keep MAUI XAML/desktop packaging intact; do not put `.Web.cs` files in MAUI `UI/`. | REF:5-9 | Explicit architectural constraint. |
| A03 | REQ | Extract platform-agnostic models, SQLite/FTS repositories, HTTP/scraper/parsers, diff/rate limiter/worker pipeline, status and notification services into pure `net10.0` `MostaqlK.Engine`, with zero MAUI references. | REF:9, REF:47-62, REF:105-159 | Proposed extraction; current tree has no Engine project. |
| A04 | REQ | Desktop references Engine and keeps platform adapters for settings, secrets, notifications, tray, Sentry, pages, and view models. Preserve assembly name `MostaqlK` so binaries, mutexes, and tray registration remain stable. | REF:64-74, REF:163-176 | Explicit zero-regression boundary. |
| A05 | REQ | Admin references Engine only and owns Razor components, web host adapters, and analytics implementation. | REF:76-92, REF:180-188 | Explicit project dependency direction. |
| A06 | REQ | Provide full local solution `MostaqlK.sln` and cloud-only `MostaqlK.Web.sln` containing Engine + Admin only; Docker must not build MAUI. | REF:37-45, REF:239-243, REF:332-336 | Explicit build boundary. |
| A07 | REQ | Introduce `ISettingsStore`, `ISecretProtector`, and move/reuse `IAppDirectoryProvider` to remove MAUI dependencies from Engine. | REF:127-144 | Interfaces are examples, but the abstraction requirement is explicit. |
| A08 | REQ | Split write and read concerns: shared `IKnownStateProvider`, shared `IProjectIngestionStore`, shared `IPipelinePolicy`; Admin-only `IMarketAnalyticsService`; Desktop and Admin storage implementations. | DB:43-92 | Proposed CQRS-lite boundary. |
| A09 | REQ | Shared write contract includes discovered batches, enriched projects, snapshots, and parser telemetry. | DB:68-78 | The four method signatures are **EX**; the contract scope is **REQ**. |
| A10 | REQ | Admin analytical contract covers time-to-hire, skill opportunity, proposal velocity, heatmaps, client quality, and parser drift. | DB:80-92 | Six methods are **EX**; broader CAT catalog is additional scope. |
| A11 | REQ | Run `PollService` and `WorkerPool` inside Admin via `PipelineBackgroundHost`; start on boot and shut down on `SIGTERM`. | REF:189-194, REF:217-218 | Host ownership explicit; exact drain budget conflicts. |
| A12 | REQ | Web adapters resolve `MOSTAQLK_DATA_DIR` (local `./data`, Docker `/data`), store settings in `{DataDir}/settings.json`, persist DataProtection keys under `{DataDir}/keys`, and broadcast recent web notifications. | REF:189-194, REF:199-215 | Settings locking stated; notification persistence “memory/SQLite” unresolved. |
| A13 | REQ | Razor pages subscribe to pipeline/status events, marshal UI updates with `InvokeAsync(StateHasChanged)`, and unsubscribe in `Dispose`. | REF:231-234; HARD:868 | Explicit leak-prevention requirement. |
| A14 | REQ | One stateful, always-on Admin instance; no horizontal replicas. | TECH:95-100; JOBS:7-14, JOBS:122-125; DB:496-501 | Explicit due to SQLite/DuckDB/in-process job constraints. |
| A15 | REQ | Bind to `http://0.0.0.0:${PORT:-8080}`, expose `/health`, and support proxy HTTPS via forwarded headers. | REF:220-229, REF:269-270, REF:319-328; TECH:95-98 | Health content/readiness semantics unspecified. |
| A16 | REQ | Linux web build must succeed with no MAUI workloads; Desktop Windows build and existing tests must still pass. | REF:176, REF:332-337 | Explicit release gates. |
| A17 | REC | Railway/Render deployment may use root Dockerfile or native build; `railway.toml` and `render.yaml` are optional. | REF:239-315 | Alternative deployment forms, not simultaneous requirements. |
| A18 | REC | Optional remote DuckDB access through `quack`, behind private networking and a strong token. | DB:410-424 | Future/opt-in only; no MVP requirement. |
| A19 | REQ | Bulk exports must use protected Minimal API endpoints, not Blazor `@onclick`, SignalR JSInterop blobs, or `DotNetStreamReference`. | HARD:80-84, HARD:355-371 | Explicit egress boundary. |
| A20 | OPEN | The current code is already source-aware and multi-project, whereas the proposed schema and narrative are Mostaql-specific. | CODE `SqliteConnectionFactory.cs:228-264, 291-372`; CODE `ProjectRepository.cs:22-25, 35-56`; DB:123-212 | Canonical Admin identity model must be decided before schema work. |

### 3.2 Ingestion, parsing, and lifecycle behavior

#### Empirical and platform premises

| ID | Class | Premise / requirement | Evidence | Evidence status |
|---|---|---|---|---|
| I01 | REQ | About 120 new projects/day, average 5/hour, peaks 12-15/hour; about 20% awarded in first 24 hours. | DWRR:11-14 | Stated as empirical; no measurement source or observation window supplied. |
| I02 | REQ | Mostaql rate-limit cliff is approximately 220 requests under concurrent/burst traffic. | DWRR:14; DWRR:92; DWRR:308-314 | No time window, endpoint scope, header behavior, or evidence supplied. |
| I03 | REQ | Open bidding lasts exactly 21 days/504 hours, followed by automatic close. | DWRR:16-18 | Unverified platform rule; conflicts with DB’s 14-day stop. |
| I04 | REQ | Clients may close early, reopen closed/cancelled projects, and accept existing offers for up to 45 days/1,080 hours after publication. | DWRR:18-20 | Unverified platform rules central to lifecycle design. |
| I05 | REQ | Clients have a three-closed-projects cap per 30 days. | DWRR:21 | Unverified; no owner-counter schema supplied. |
| I06 | REQ | Winning amounts are private and awarded price/duration may be edited up to six times; economic rollups must be labeled “Estimated GMV (Budget Midpoint).” | DWRR:22; DWRR:241 | Labeling requirement explicit; edit-count capture not designed. |
| I07 | REQ | Assume 40% of projects are ghost projects that never formally close; unbounded 2 requests/day polling grows linearly without retirement. | DWRR:28-42 | Modeling assumption, not measured fact. |
| I08 | REQ | Desktop uses conservative store-and-forget; Admin must capture continuous multi-snapshot lifecycle time series. | DB:10-17; CAT:8-19 | Explicit workload separation. |

#### Discovery and enrichment pipeline

| ID | Class | Requirement / behavior | Evidence | Notes |
|---|---|---|---|---|
| I09 | DEF | P1 discovery has a guaranteed reserved floor of one request per 60 seconds and cannot be starved by re-checks. | DWRR:74-78, DWRR:124-128, DWRR:535-542 | Listing pagination and completeness are unspecified. |
| I10 | REQ | Diff listing results against committed and in-flight IDs; enqueue only genuinely new projects. | CODE `DiffEngine.cs:24-57`; REF:120-125 | Existing behavior verified; new Admin lifecycle needs more than “new only.” |
| I11 | REQ | Persist discovery summaries immediately, before/as well as enrichment, and maintain persistent backlog recovery. | CODE `PollService.cs:202-235`; CODE `ProjectRepository.cs:28-98, 462-540`; CODE `WorkerPool.cs:53-83` | Existing desktop behavior verified. |
| I12 | REQ | Three-tier priority: P1 `ListingPoll`, P2 `NewProjectEnrichment`, P3 `LifecycleReCheck`. | DB:105-108; JOBS:20-23 | DWRR later folds new enrichment into Hot lane; integration is unclear. |
| I13 | REQ | Enrichment must capture full project details, owners, skills, attachments metadata, bids/freelancers when in scope, and field provenance. | REF:120-125; DWRR:213-218; CAT:50-117, CAT:229-239 | Shared ingestion interface does not expose all these writes. |
| I14 | REQ | Cross-validate structural extraction against inference and record field-level mismatches/fallbacks in DuckDB `VARIANT` telemetry; alert if any field fallback rate exceeds 5%. | HARD:723-731; CAT:243-249 | Telemetry schema supports aggregate counts but not all requested dimensions. |
| I15 | REQ | Use one pooled `SocketsHttpHandler`/`HttpClient`; pooled lifetime 15 minutes, idle timeout 2 minutes, max 8 connections/server, decompression, 15-second connect timeout, 30-second total timeout, Chrome-like headers. | HARD:90-119 | Values are **DEF** inside an **EX** implementation. |
| I16 | REQ | Read HTML with `ResponseHeadersRead`, 64 KB pooled buffers, and a hard 2 MB body cap; never retain raw HTML on domain models, exceptions, or cache entries. | HARD:121-169 | Attachment binaries are not covered by the HTML cap. |
| I17 | REQ | Parse in a tight scope, project immediately to compact DTOs, and release `HtmlDocument`/raw HTML before awaiting DB writes or channeling. | HARD:163-169 | Explicit DOM-amplification control. |
| I18 | REQ | Bound producer/consumer queues by estimated bytes, not item count; default 16 MB and 256 slots in the example. | HARD:172-245 | 32 MB budget is specified for 1 GB containers at HARD:31-37. |
| I19 | REQ | Persist extracted fields once in SQLite and mismatch diagnostics in DuckDB; never dump raw HTML into JSONL checkpoints, Sentry breadcrumbs, or debug logs. | HARD:249-254 | Explicit single-store/no-sensitive-raw-payload rule. |
| I20 | REQ | Rotate local logs, with example 5 MiB per file and two retained files; no permanent production debug logging. | HARD:251-254 | Exact values are **EX/DEF**, rotation itself **REQ**. |

#### Rate limiting, fairness, and backpressure

| ID | Class | Requirement / default | Evidence | Conflict or gap |
|---|---|---|---|---|
| I21 | REQ | Make RPM, worker count, concurrency, and policy injectable rather than desktop-hardcoded. | DB:96-108 | Required for shared Engine. |
| I22 | DEF | DWRR/hardening steady cap is 28 RPM, floor 6 RPM, 4 workers, minimum spacing 1,500 ms, ±10% jitter, 10-minute cooldown. | DWRR:88-96, DWRR:303-340, DWRR:535-562; HARD:729-731 | Conflicts with DB’s 30-100 RPM / 8-15 workers and ±15% jitter. |
| I23 | DEF | Dynamic spacing is `max(MinSpacingMs, 60000 / activeRpm)` plus jitter; maintain dedicated P1 reserve of one permit/60 seconds. | DWRR:535-542 | Interaction between reserve, shared bucket, and capacity is not specified. |
| I24 | REQ | On any 429/403: halve active RPM to floor 6, freeze Lane 3 for 10 minutes, reset clean-window counter; add 2 RPM after each 5 clean minutes. | DWRR:138-146, DWRR:535-542 | DB instead says halve for 5 minutes and ramp gradually (DB:100-102). |
| I25 | REQ | DWRR uses lane quanta 6:3:2, idle-deficit reset, spare-bandwidth reuse, and relative-lateness ordering inside each lane. | DWRR:124-136, DWRR:343-532 | Implemented example is **EX**; fairness requirement **REQ**. |
| I26 | DEF | Relative urgency is `(Now - next_recheck_at_utc) / max(1, scheduled_interval_min)`. | DWRR:130-136; DWRR:270-299 | Requires persisted scheduled interval; added by DWRR schema. |
| I27 | REQ | After restart/outage/rate-limit pause, do not replay missed ticks; give each overdue project one check now and compute the next schedule from now. | DWRR:138-139; HARD:723-727 | Explicit no-debt recovery invariant. |
| I28 | DEF | Every minute, due count <30 uses 1.00x; 30-99 uses 1.35x; >=100 uses 1.75x interval stretching. | DWRR:140-145 | How already-overdue rows are rescheduled is unspecified. |
| I29 | REQ | Claim due rows atomically with a 2-minute lease using `UPDATE ... RETURNING`; crashed workers’ rows become claimable later. | DWRR:247-299; HARD:723-726 | No fencing token, lease renewal, or lease-clear rule. |
| I30 | REQ | Idempotent project upserts, unique `(project_id, freelancer_id)` bids, and unique normalized skills must prevent duplicate rows on reprocessing. | HARD:727 | Snapshot idempotency is not specified. |
| I31 | REQ | Project memory residency must be O(concurrency + bounded buffers), not O(total projects/snapshots/export rows). | HARD:5-15 | Fundamental acceptance invariant. |
| I32 | REQ | Account for managed heap, native SQLite/DuckDB/glibc, page cache, sockets, and kernel slab in cgroup memory. | HARD:17-25 | `.NET GC.GetTotalMemory()` alone is insufficient. |

#### Lifecycle schedule and state machine

| ID | Class | Requirement / default | Evidence | Notes |
|---|---|---|---|---|
| I33 | DEF | Smooth active interval: `min(720, 2 + (718/336) * age_h)` minutes from publication, or reopened time when applicable. | DWRR:44-55; DWRR:391-480 | Starts at 2 minutes and reaches 12 hours at Day 14. |
| I34 | DEF | Milestones: 0h=2m, 1h=4.1m, 6h=14.8m, 24h=53.3m, 7d=361m, 14d=720m. | DWRR:49-55 | Explicit reference values for tests. |
| I35 | REQ | Lanes: Hot 0-2h, Warm 2-24h, Cold 1-14d; DWRR example labels Lane 1 as Hot plus new enrichment. | DWRR:80-85, DWRR:156-160, DWRR:479-480 | Conflicts with DB’s 0-3h / 3-48h / 2-14d phases. |
| I36 | REQ | After age >48h and three unchanged checks, multiply interval by 1.5, capped at 720 minutes. | DWRR:117-119, DWRR:329-333, DWRR:468-470 | “Unchanged” definition is proposal count or status only. |
| I37 | REQ | At Day 14, open projects enter `DormantTail` with zero polling until one Day-21.5 confirmation check. | DWRR:117-121, DWRR:163-167, DWRR:449-460 | Direct conflict with DB stop at 14 days. |
| I38 | REQ | Closed projects receive one Day-45.5 audit, then settle if still closed/cancelled; an `InProgress` result enters completion watching and is tagged `Latent_21_45d`. | DWRR:121, DWRR:168-175, DWRR:430-447 | Requires 45-day latent-hire premise. |
| I39 | REQ | `InProgress` projects are checked every 48h until `Completed` or Day 60, then settle. | DWRR:122, DWRR:174-175, DWRR:409-428 | DB instead says Closed/settled stops tracking. |
| I40 | REQ | Completed/Cancelled/Deleted settle immediately. | DWRR:177, DWRR:405-407 | Status enum must include these values. |
| I41 | REQ | Closed first observed before age 20.5d is `ManualClose`; at/after 20.5d is `AutoClosed_21d`. | DWRR:187-190, DWRR:430-446 | Observation gaps can misclassify boundary cases. |
| I42 | REQ | Still open at Day 21.5 settles as `Expired_DelayedClose`. | DWRR:166, DWRR:449-451 | Needed to bound ghost debt. |
| I43 | REQ | Reopened IDs seen on P1 page 1 increment `reopened_count`, append a `Reopened` snapshot, set `reopened_at_utc`, and re-enter Active/Warm using reopened time as the new active anchor. | DWRR:179-186, DWRR:400-403 | Reopens not visible on page 1 are not detected by this rule. |
| I44 | REQ | Two consecutive detail 404/410 responses mark `Deleted` and settle immediately. | DWRR:190 | No consecutive-404 counter exists in the proposed schema. |
| I45 | REQ | Increment owner-level rolling 30-day close count for unfilled manual/auto closes. | DWRR:191 | No owner close-count/event schema is supplied. |
| I46 | REQ | Official fill rate uses 21d+ matured cohorts and a separate 45d audited fill rate; recent 14-day view uses calendar flow and unbiased same-day award rate. | DWRR:230-241 | Conflicts with CAT’s 14-day maturity rule and DB’s 14-day query. |
| I47 | REQ | Survival extends to Day-21 auto-close, shading Days 14-21 as interval-censored Dormant Tail. | DWRR:238 | CAT’s listed survival points stop at Day 14. |
| I48 | REQ | Exact time-to-hire quantiles use Active-Window awards <=14d; late/post-close awards >14d are reported separately. | DWRR:239 | “Exact” is limited by polling observation times. |

#### Proposed state diagram

```text
Active (Hot -> Warm -> Cold by age)
  |-- InProgress --> CompletionWatcher --48h--> Completed or Day 60 --> Settled
  |-- Closed --> classify ManualClose / AutoClosed_21d --> PostCloseAudit at Day 45.5
  |                |-- InProgress --> CompletionWatcher (Latent_21_45d)
  |                `-- Closed/Cancelled --> Settled
  |-- Completed/Cancelled/Deleted --> Settled
  `-- Open at Day 14 --> DormantTail (no requests)
                           |-- Day 21.5 Closed --> PostCloseAudit (AutoClosed_21d)
                           |-- Day 21.5 InProgress --> CompletionWatcher (Late_14_21d)
                           |-- Day 21.5 Still Open --> Settled (Expired_DelayedClose)
                           `-- P1 sees reopen --> Active/Warm

DormantTail / PostCloseAudit / Settled
  `-- P1 sees known Closed project reappear --> Active/Warm, reopened_count++
```

Evidence: DWRR:150-191 and DWRR:391-480. This is the DWRR model only; DB’s simpler model remains a conflicting proposal.

### 3.3 Scheduled and background jobs

| ID | Job | Schedule / trigger | Pattern | Responsibility | Evidence |
|---|---|---|---|---|---|
| J01 | `PipelineBackgroundHost` | Continuous from boot | Event-driven + `Channel<T>` | Orchestrate P1/P2/P3 workers. | JOBS:20-22 |
| J02 | `LifecycleRePollerScheduler` | Dispatcher every 1-5 minutes | `PeriodicTimer` | Query due `next_recheck_at_utc`, enqueue Priority 3 using tiered backoff. | JOBS:23 |
| J03 | `DatabaseMaintenanceJob` | Every 6 hours + `SIGTERM` | `PeriodicTimer` + `StopAsync` | DuckDB `CHECKPOINT`; SQLite `wal_checkpoint(TRUNCATE)`. | JOBS:24, JOBS:33-70 |
| J04 | `ParquetArchiveJob` | Daily 03:00 UTC (`0 3 * * *`) | `Cronos` + `PeriodicTimer` | Export Settled/Expired snapshots and telemetry older than 90 days to ZSTD Parquet, then delete archived live rows. | JOBS:25, JOBS:72-118 |
| J05 | `AnomalyAndRollupJob` (Phase 4) | Hourly at `:05` (`5 * * * *`) | `Cronos` + `PeriodicTimer` | Compute volume/budget Z-score anomalies (`abs(Z)>2.5`), update rollups, warm cache. | JOBS:26 |
| J06 | `HealthAndDiskGuardJob` | Every 30 minutes | `PeriodicTimer` | Check `/data` against 1 GB+ quota; warn at 80%; emergency Parquet rotation at 90%. | JOBS:27 |
| J07 | `CgroupMemoryGovernor` | Every 10 seconds on Linux | `BackgroundService` / `PeriodicTimer` | Sample cgroup v2 and apply soft/hard relief. | HARD:541-675 |
| J08 | Manual job triggers | Admin action | Service interface | Expose checkpoint/archive core methods as “Run Now” in settings/telemetry. | JOBS:126 |

Additional job requirements:

- **REQ:** All scheduled tasks run in-process as `IHostedService`/`BackgroundService`; no external cron daemon, `supervisord`, Hangfire, or Quartz.NET. (JOBS:3-14)
- **REQ:** Jobs share host lifetime/cancellation and coordinate DuckDB, write queue, and shutdown. (JOBS:11-14)
- **REQ:** Catch and log non-cancellation exceptions inside each service loop so one job failure does not terminate the host. (JOBS:127)
- **REQ:** Final shutdown flushes in-flight batches and runs a checkpoint. (JOBS:128)
- **REQ:** Disk guard also sweeps `/data/tmp` files older than one hour; above 80% it triggers archive early and cache eviction. (HARD:729-730)
- **OPEN:** TECH explicitly requires Hangfire + SQLite storage and a separate `/data/hangfire.db` (TECH:39-46, TECH:79-82, TECH:100), directly contradicting JOBS:11-14.
- **OPEN:** Manual “Run Now” has no stated concurrency gate, overlap prevention, or idempotency contract with scheduled executions.
- **OPEN:** A 1-5 minute lifecycle dispatcher cannot reliably honor the 2-minute Hot interval unless configured near the low end; no canonical dispatcher default is selected.

### 3.4 Storage engines, interfaces, and persistence guarantees

#### Engine and database responsibilities

| ID | Class | Requirement | Evidence |
|---|---|---|---|
| S01 | REQ | Desktop SQLite remains local OLTP for personal feed and alerts. | DB:10-17 |
| S02 | REQ | Admin SQLite `admin_live.db` is the operational write store for upserts, re-check state, leasing, and normalized analytics inputs. | DB:31-37, DB:121-212 |
| S03 | REQ | `analytics.duckdb` is the OLAP catalog for VARIANT telemetry, rollups, chart queries, and live/archive union views. | DB:31-37, DB:214-261 |
| S04 | REQ | DuckDB attaches SQLite `READ_ONLY` using the `sqlite` extension. | DB:223-226 |
| S05 | REQ | Parquet ZSTD is the long-term compressed archive; `v_all_snapshots` unions live snapshots and archive files with `union_by_name=true`. | DB:36-37, DB:243-261 |
| S06 | REQ | Initialize DuckDB outside explicit transactions; set memory/thread limits; load `sqlite` and `icu`; create nested telemetry schema. | DB:219-241 |
| S07 | DEF | Example DuckDB settings: memory 256 MB and two threads; HARD refines this to 128 MB on 512 MB hosts. | DB:219-224; HARD:275-278 |
| S08 | REQ | SQLite uses WAL, `synchronous=NORMAL`, `busy_timeout=5000`, bounded cache, and WAL autocheckpoint. | DB:123-125; HARD:256-273 |
| S09 | DEF | HARD’s per-connection pragmas: `cache_size=-8000`, `wal_autocheckpoint=4000`; six-hour/shutdown `wal_checkpoint(TRUNCATE)` and `shrink_memory`. | HARD:258-273 |
| S10 | REQ | Deterministically dispose HTTP responses, streams, SQLite/DuckDB connections, and readers. | HARD:755-766 |
| S11 | REQ | UI list queries use keyset pagination and `LIMIT <=100`; no OFFSET or unbounded `ToListAsync`. Full scans are limited to compact DuckDB aggregates and streaming export endpoints. | HARD:531-537 |
| S12 | REQ | Every singleton collection, notification history, telemetry buffer, and in-flight tracker must have a hard eviction cap. | HARD:762-763 |
| S13 | REQ | Cache dashboard query results for 2-5 minutes with manual refresh; cache must be size-bounded to <=20 MB. | DB:498-500; HARD:278 |
| S14 | OPEN | Cache abstraction conflicts: FusionCache with eager stale-while-revalidate (TECH:44), `IMemoryCache` TTL (DB:499), and `IMemoryCache` in governor code (HARD:576, 641-645). |

#### Proposed `/data` layout

```text
/data/
  admin_live.db                  # canonical in DB/JOBS/HARD
  admin_live.db-wal
  analytics.duckdb              # DuckDB storage v69 asserted
  settings.json
  keys/                         # ASP.NET Core DataProtection
  archive/
    snapshots_seed.parquet      # empty schema-matching first-boot seed
    snapshots_YYYY_MM.parquet
    telemetry_YYYY_MM.parquet
  tmp/                          # added by HARD for exports
  hangfire.db                   # only if TECH's Hangfire option is selected
```

Evidence: DB:481-494; HARD:684-715; TECH:43-46. **OPEN:** REF instead registers `Path.Combine(dataDir, "mostaqlk.db")` and repeatedly names `mostaqlk.db` (REF:191-215, REF:323, REF:337). No document selects the canonical operational filename.

#### Consolidated proposed SQLite schema

The following is a union of the proposed DDL, not an implementation-ready migration. Duplicate columns and incompatible state vocabularies are called out after the tables.

| Table | Fields explicitly proposed | Keys / indexes / constraints | Evidence |
|---|---|---|---|
| `projects` | `project_id`, `title`, `url`, `owner_id`, `category`, `description`, `description_word_count`, `budget_raw`, `budget_min`, `budget_max`, `budget_mid`, `budget_tier`, `delivery_days`, `daily_rate_est`, `published_at_utc`, `discovered_at_utc`, `first_enriched_at_utc`, `awarded_at_utc`, `completed_at_utc`, `closed_at_utc`, `time_to_award_minutes`, `current_status`, `current_proposal_count`, `attachments_count`, `seriousness_score`, `tracking_state`, `recheck_count`, `last_checked_at_utc`, `next_recheck_at_utc` | `project_id` PK; recheck index `(tracking_state,next_recheck_at_utc)`; tier/publish index `(budget_tier,published_at_utc)`. | DB:127-167, DB:208-211 |
| `projects` scheduling additions | `close_reason`, `award_window`, `lane`, `scheduled_interval_min`, `unchanged_streak`, `reopened_count`, `reopened_at_utc`, `lease_until_utc` | DWRR partial index `(tracking_state,lane,next_recheck_at_utc)`. DWRR also re-adds `tracking_state` and `next_recheck_at_utc`. | DWRR:247-268 |
| `project_snapshots` | `snapshot_id`, `project_id`, `captured_at_utc`, `minutes_since_publish`, `status`, `proposal_count` | Autoincrement snapshot PK; FK to projects; `(project_id,captured_at_utc)` index; append-only intent. | DB:169-178, DB:210 |
| `owners` | `owner_id`, `name`, `profile_url`, `registered_at_raw`, `rating`, `hiring_rate_percent`, `completed_projects_count`, `open_projects_count`, `in_progress_projects_count`, `first_seen_at_utc`, `last_seen_at_utc` | `owner_id` PK. | DB:180-193 |
| `skills` | `skill_id`, `name_normalized`, `display_name` | Autoincrement PK; unique normalized name. | DB:195-200 |
| `project_skills` | `project_id`, `skill_id` | Composite PK; skill-first index. | DB:202-206, DB:211 |
| `freelancers` | `freelancer_id`, `username`, `display_name`, `job_title`, `star_rating`, `reviews_count`, `is_verified`, `primary_category`, `first_seen_at_utc`, `last_seen_at_utc` | `freelancer_id` PK; unique username. | CAT:79-96 |
| `project_bids` | `bid_id`, `project_id`, `freelancer_id`, `bid_submitted_at_utc`, `bid_discovered_at_utc`, `bid_rank_order`, `bid_amount_usd`, `bid_delivery_days`, `freelancer_rating_at_bid`, `freelancer_title_at_bid` | Autoincrement bid PK; unique `(project_id,freelancer_id)`; FKs to projects/freelancers; project/time and freelancer/time indexes. | CAT:98-117 |
| `admin.telemetry.parser_events` (DuckDB) | `captured_at`, `project_id`, `structural_hits`, `inference_fallbacks`, `mismatch_count`, `mismatch_payload VARIANT`, `http_status` | No explicit event ID, unique key, source, parser version, URL/page type, or duration. | DB:232-241 |

Additional stores:

- **REQ:** Identity persistence and migrations through EF Core SQLite (TECH:30-33), but the exact Identity database is not stated.
- **OPEN:** Hangfire storage is `/data/hangfire.db` if TECH wins (TECH:43-46).
- **REQ:** Settings in JSON with thread-safe locking (REF:192).
- **REQ:** DataProtection keys in `/data/keys` (REF:193, REF:203-205).
- **REQ:** Encrypted Mostaql cookies are stored through the shared secret protector; Admin uses Linux-safe DataProtection (REF:136-143, REF:193).
- **OPEN:** `assets` metadata needed by attachment analytics has no Admin DDL. Current code has an `assets` table (CODE `SqliteConnectionFactory.cs:343-355`), but DB’s Admin schema only has `attachments_count`.

#### Schema and consistency defects to resolve

1. **Duplicate columns:** `tracking_state` and `next_recheck_at_utc` already exist in DB’s `projects` DDL, but DWRR’s `ALTER TABLE` adds both again. Applying both snippets unchanged would fail. (DB:162-166; DWRR:252-262)
2. **State vocabulary mismatch:** DB defines `tracking_state` as Active/Settled/Expired and status as Open/InProgress/Completed/Closed. DWRR requires Active/DormantTail/PostCloseAudit/CompletionWatcher/Settled and uses Reopened, Cancelled, and Deleted. (DB:156-166; DWRR:185-191, DWRR:346-353)
3. **Missing lifecycle fields:** two consecutive 404/410 handling and owner rolling 30-day close counts have no persisted counter/event fields. (DWRR:190-191)
4. **Snapshot idempotency missing:** snapshots are append-only, but no unique observation key or deduplication rule prevents duplicate snapshots after retry/restart. (DB:169-178; HARD:727)
5. **Cross-store atomicity missing:** project upsert, snapshot insert, lease release, next-schedule update, bid writes, and telemetry append are described as a sequence, not one transaction or an outbox protocol. (DWRR:206-223; DB:71-77)
6. **Lease fencing missing:** the lease begins before rate-limiter acquisition; there is no renewal, fencing token, conditional commit, or explicit lease clear. A delayed worker could overlap a reclaimed row. (DWRR:206-223, DWRR:270-299)
7. **Owner schema mismatch:** CAT requires `ongoing_communications_count` and refers to `registered_at`; DB provides `registered_at_raw` and omits communications count. (CAT:174-187; DB:180-193)
8. **Source identity mismatch:** current code uses internal IDs plus `source_id` and `site_project_id`; proposed Admin DDL uses bare Mostaql IDs. (CODE `SqliteConnectionFactory.cs:228-264, 291-372`; DB:127-212)
9. **Bid history limitation:** unique `(project_id,freelancer_id)` stores one bid per freelancer/project, not edited/withdrawn/rebid history. Point-in-time rating/title update semantics are not stated. (CAT:99-117)
10. **Missing archival coverage:** archival DDL covers snapshots and telemetry only, while analytics joins archived snapshots to live `projects` and reads live bids/freelancers/owners. Deletion scope and long-term dimension retention are undefined. (DB:243-260, DB:375-406; CAT:119-170)
11. **Missing recovery contract:** no backup, restore, corruption handling, archive manifest/checksum, migration rollback, or disaster-recovery objective is specified.
12. **No canonical migration path:** the docs do not state whether Admin starts empty, imports Desktop data, or backfills Mostaql history.

#### DuckDB and Parquet requirements

| ID | Class | Requirement | Evidence |
|---|---|---|---|
| S15 | REQ | Treat DuckDB storage v69 as incompatible with 1.x tools; pin all tooling to the same 2.0 line. | DB:428-446 |
| S16 | REQ | Keep `DuckDB.NET.Data` and native bindings on matching 2.0 versions; avoid 1.x/2.x mixing. | DB:435 |
| S17 | REQ | Handle `HUGEINT` as `Int128` or cast to BIGINT/DOUBLE; handle strict fractional-to-integer reads explicitly. | DB:436-437 |
| S18 | REQ | Open a connection before `Prepare`; roll back on any transaction error; do not probe optional tables/files inside a transaction. | DB:438-439 |
| S19 | REQ | Use Python-style lambdas, guard division/modulo by zero, cast untyped NULLs, and anchor regexes when full matches are intended. | DB:440-443 |
| S20 | REQ | Upsert-heavy operational tables stay in SQLite if DuckDB UPDATE/DELETE triggers are used; deduplicate MERGE sources. | DB:444-446 |
| S21 | REQ | Use native timezone conversion for Cairo/Riyadh rather than hardcoded offsets. | DB:26, DB:337-351; TECH:54-55 |
| S22 | REQ | Archive settled/expired snapshots older than 90 days to ZSTD Parquet. | DB:377-392; JOBS:25 |
| S23 | REQ | Rotate parser telemetry older than 90 days using the proposed DML-in-CTE delete/export statement. | DB:394-406 |
| S24 | REQ | Ensure an empty schema-matching seed Parquet exists on first boot so archive glob reads do not fail. | DB:243-244, DB:490-493 |
| S25 | REQ | Use DuckDB native logging rather than removed v1 settings. | DB:500 |
| S26 | OPEN | The “pre-install extensions at Docker build time” snippet only sets a directory and runs `mkdir`; it does not download/install `sqlite` or `icu`. Offline cold-start behavior is therefore not established. | DB:463-479 |

### 3.5 Analytics requirements and complete catalog

#### Query service and core SQL examples

- **REQ:** Admin-only `IMarketAnalyticsService` exposes time-to-hire, skill matrix, velocity, heatmap, client quality, and parser drift. (DB:80-92)
- **EX:** Core queries implement cohort-safe time-to-hire, blue-ocean skill matrix, proposal velocity, DST-aware heatmap, and parser drift. (DB:265-371)
- **DEF:** Time-to-hire example uses a 14-day maturity cutoff, fill rate, median/P75/P90 hours, proposals at award, and estimated awarded GMV. (DB:269-288)
- **DEF:** Skill example uses 90-day projects, minimum 10 projects, median budget/proposals/daily rate, and fill rate. (DB:290-307)
- **DEF:** Velocity example uses Open snapshots and buckets 0-15m, 15-60m, 1-3h, 3-6h, 6-24h, 24h+. (DB:309-335)
- **DEF:** Heatmap example uses Cairo local day/hour, 60-day projects, count, median budget, and median proposals. (DB:337-352)
- **DEF:** Parser drift example uses 30 days, fallback/mismatch rates, 403/429 count, and `variant_keys`. (DB:354-371)
- **OPEN:** The 14-day query cutoff conflicts with DWRR’s 21d+/45d rules. The velocity query also joins all snapshots to live projects, so archival deletion of project dimensions would break history.

#### Exhaustive metric inventory

| Area | Required metrics / capabilities | Evidence |
|---|---|---|
| Project lifecycle | Time-to-hire P25/P50/P75/P90 by six budget tiers; Kaplan-Meier-style survival at 1h/6h/24h/72h/7d/14d; proposal velocity at 5m/15m/30m/1h/6h/24h/award by tier/category; Golden Window saturation cutoff; full Open→InProgress→Completed vs Closed/Cancelled funnel; ghost-project rate; planned vs actual delivery duration; decision-paralysis analysis for 50+ vs 8-20 proposals. | CAT:8-19 |
| Macro economics | Posted, Awarded, and Completed GMV; effective daily rate; underpriced-trap index; skill price inflation/deflation; Pareto spend concentration; budget-tier migration. | CAT:23-33 |
| Skills and competition | Blue/Red Ocean matrix; proposals per $100; skill co-occurrence and bundle premium; WoW/MoM skill momentum; focused vs kitchen-sink briefs; fill rate by skill. | CAT:37-46 |
| Bidder quality | Star-rating distribution by tier; job-title/persona profiling; verification/badge/seniority mix; title-to-project relevance. | CAT:50-60 |
| Bid cadence | Time-to-first-bid; inter-arrival P25/P50/P90 and rank-band gaps; burst/decay phases; speed-vs-quality/rating correlation. | CAT:62-68 |
| Bidder behavior | BCQI; automated/copy-paste sniper detection; supply concentration and hyper-active bidders; cross-tier mobility; repeat targeting of whale clients; bid pricing dynamics only when visible/authenticated. | CAT:70-77 |
| Client intelligence | Whale/serious newcomer/window shopper/broker segmentation; account-age cohorts; communication-to-award signal; posting cadence; duplicate/repost detection; rating sensitivity. | CAT:174-187 |
| Temporal/seasonality | Cairo/Riyadh 24×7 heatmaps for volume, bidder density/response speed, median budget/fill; payday/month-billing effects; weekday/weekend; Ramadan/Eid/academic/Q4 seasonality; real-time abs(Z)>2.5 anomalies. | CAT:191-202 |
| Brief/attachment forensics | Attachment conversion lift by file type/size; brief-length and structure buckets; Arabic urgency/retention/entity/red-flag keywords; bilingual brief premium; future semantic embedding clusters. | CAT:206-216 |
| Composite/predictive scores | Project Seriousness 0-100; Sniper/Opportunity 0-100; fair price/time-to-hire estimator; empirical fill-probability estimator. | CAT:220-225 |
| New extraction signals | Average bid; project category; freelancer bid cards; client verification badges; country/currency/dialect cues. | CAT:229-239 |
| Operational telemetry | Per-field DOM drift; discovery latency median/P95; 200/403/429/5xx envelope versus RPM; lifecycle queue distribution/backlog age/P1-P2-P3 RPM split; DB/DuckDB/Parquet growth versus quota. | CAT:243-251 |

#### Supply-side schema and query requirements

- **REQ:** Capture normalized public freelancer metadata and individual observed bids using `freelancers` and `project_bids`. (CAT:79-117)
- **REQ:** Preserve point-in-time bidder rating/title on each bid so later profile changes do not rewrite history. (CAT:108-109; CAT:262)
- **EX:** Bidder-quality query breaks down five-star, high-rated, unrated, and verified shares by budget tier. (CAT:119-138)
- **EX:** Inter-arrival query computes rank, lag, first-bid latency, gaps for bids 2-5 and 6-15, and five-star/unrated response times. (CAT:140-170)
- **OPEN:** The query comment says “Top 3 most common job titles,” but the SQL returns `LIST(...) AS raw_titles_sample`, not a ranked top-three aggregation. (CAT:130-131)
- **OPEN:** Bid amount and delivery days are nullable/conditional; no authentication/access policy defines when they may be captured. (CAT:77, CAT:106-107)

#### Statistical and semantic guardrails

| ID | Class | Guardrail | Evidence | Conflict or gap |
|---|---|---|---|---|
| G01 | REQ | Lead with medians and P25/P75 or P90, not averages. | CAT:255-259 | Explicit. |
| G02 | REQ | No right-censoring: exclude last 14 days for Fill Rate/Ghost Rate. | CAT:260 | Direct conflict with DWRR 21d+/45d maturity. |
| G03 | REQ | Suppress/badge metrics below 10 projects or 30 bids. | CAT:261 | Per-metric application is not fully specified. |
| G04 | REQ | Preserve bidder point-in-time rating/title. | CAT:262 | Update/dedup semantics missing. |
| G05 | REQ | Keep freelancer/owner views aggregated; avoid raw PII and unauthorized private endpoints. | CAT:263 | Authorization and export redaction not designed. |
| G06 | REQ | Label GMV as Estimated GMV (Budget Midpoint), not exact winning price. | DWRR:22, DWRR:241 | Currency/FX still unspecified. |
| G07 | REQ | Split Active <=14d, Late 14-21d, and Latent 21-45d awards. | DWRR:239-240 | Needs award-window field supplied by DWRR. |
| G08 | REQ | Separate calendar flow/cashflow from matured cohort realization. | DWRR:237, DWRR:241 | Date/timezone basis needs canonical definition. |
| G09 | OPEN | “Exact” transition and award timing is based on first poll observation, not platform event timestamps. | CAT:12-18; DB:147-155; DWRR:239 | Sampling uncertainty/interval censoring must be represented. |
| G10 | OPEN | Seriousness, BCQI, Opportunity, fair-price, and fill-probability formulas/weights/training data/validation are unspecified. | CAT:71-72, CAT:220-225 | Cannot implement or accept scores without definitions. |

#### Analytics roadmap

| Phase | Timing | Data prerequisite | Unlocked analytics | Evidence |
|---|---|---|---|---|
| 1 | Day 1 | Existing `DetailParser`, normalized Admin SQLite, DuckDB | Posted GMV, tiers, skill matrix, client segments, heatmap, brief forensics, DOM telemetry. | CAT:267-271 |
| 2 | Week 1-2 | Lifecycle re-poller and snapshots | Time-to-hire, survival, velocity, Golden Window, true fill, ghost rate. | CAT:272 |
| 3 | Week 2-3 | New `BidParser`, bids/freelancers | Bidder mix, inter-arrival, speed-rating, sniper, BCQI. | CAT:273 |
| 4 | Month 1+ | Mature history and Parquet | Scores, fair price, bundle lift, seasonality, anomaly alerts, semantic clustering. | CAT:274 |

**OPEN:** The roadmap’s `MostaqlK.Scraping`/`DetailParser` naming does not match REF’s `MostaqlK.Engine/Infrastructure/Http` layout or the current `Sources/Mostaql/Parsing` layout. (CAT:229-231; REF:54-58; CODE directory inspection)

### 3.6 Security, authentication, privacy, and secrets

| ID | Class | Requirement | Evidence | Gap or conflict |
|---|---|---|---|---|
| SEC01 | REQ | Protect Admin routes with authorization before public exposure. | REF:235, REF:328 | Exact middleware/policy not supplied. |
| SEC02 | REQ | Use ASP.NET Core DataProtection for Mostaql cookies and Identity cookies; persist keys under `/data/keys`. | TECH:21-24; REF:193, REF:203-205 | Key backup/rotation/access control unspecified. |
| SEC03 | REQ | Use forwarded headers so Identity cookies work behind HTTPS proxies. | TECH:95-98 | Trusted proxy/network configuration unspecified. |
| SEC04 | REQ | Bulk export endpoints require authorization. | HARD:368-384 | Role/claim and audit requirements unspecified. |
| SEC05 | REQ | Do not expose raw PII; aggregate freelancer/owner intelligence; avoid unauthorized private endpoints. | CAT:263 | Export field allowlist/redaction unspecified. |
| SEC06 | REQ | Never log/store raw HTML, secrets, or session material in checkpoints/breadcrumbs/debug logs. | HARD:168, HARD:251-254 | Explicit cookie redaction and log-field policy not supplied. |
| SEC07 | REC | Optional `quack` remote analytics only behind private networking/strong token. | DB:410-424 | No MVP requirement or detailed auth design. |
| SEC08 | OPEN | Auth stack conflict: REF proposes cookie auth using `ADMIN_PASSWORD_HASH`; TECH mandates ASP.NET Core Identity with PBKDF2 and EF Core. | REF:235; TECH:21-33 | Choose canonical MVP auth and admin bootstrap. |
| SEC09 | OPEN | First-admin creation, password reset, lockout, session lifetime, CSRF policy, roles, login throttling, and security-event auditing are unspecified. | TECH:21-24; REF:235 | Blocks production exposure. |
| SEC10 | OPEN | DataProtection keys and encrypted cookies share a volume; theft of volume exposes both DB ciphertext and keys. No encryption-at-rest or volume-access policy is specified. | REF:323-328; TECH:24 | Threat model required. |
| SEC11 | OPEN | Scraped Arabic/HTML-derived text rendered in Razor, CSV exports, and logs needs encoding/injection/formula-injection rules; none are specified beyond CSV quote escaping in the example. | HARD:520-527; CAT:208-215 | Security review required. |
| SEC12 | OPEN | Hangfire monitoring dashboard, if selected, has no stated authorization restriction. | TECH:43 | Must not be publicly exposed. |

### 3.7 Deployment, memory, disk, and operational constraints

#### Deployment requirements

| ID | Class | Requirement | Evidence |
|---|---|---|---|
| O01 | REQ | Multi-stage Linux build publishes Admin only; runtime uses `mcr.microsoft.com/dotnet/aspnet:10.0`. | REF:245-270; HARD:684-715 |
| O02 | REQ | Exclude Desktop, tests, tools, docs, scripts, and repository metadata from Docker context. | REF:273-285 |
| O03 | REQ | Mount persistent storage at `/data`; without it DB, attachments, settings, and keys reset on deploy. | REF:319-324 |
| O04 | REQ | Render example disk is 1 GB; Railway uses Dockerfile health check and restart-on-failure. | REF:291-315 |
| O05 | REQ | Replica count stays one; free tiers that sleep after inactivity are disallowed. | JOBS:122-125 |
| O06 | REQ | Graceful `SIGTERM` handling drains/cancels fetches, flushes telemetry, checkpoints DuckDB and SQLite, and cleans temp exports. | REF:190, REF:327; DB:501; HARD:729 |
| O07 | DEF | HARD shutdown waits up to 15 seconds for in-flight commits. | HARD:729 |
| O08 | OPEN | REF says in-flight enrichment workers finish committing; HARD imposes a 15-second wait. Cancellation/commit outcome after timeout is unspecified. | REF:327; HARD:729 |
| O09 | OPEN | “Zero-downtime redeploy” with one replica and one local-disk writer is not backed by a handoff/leader-lock/readiness protocol. | REF:190; TECH:99; JOBS:124 |
| O10 | OPEN | No backup/restore, volume snapshot, region/redundancy, RPO/RTO, or disk-full recovery policy is supplied. | REF:319-328; JOBS:27 |

#### Explicit memory partition

| Pool | 512 MB container | 1 GB container | Enforcement | Evidence |
|---|---:|---:|---|---|
| .NET managed heap | 180 MB | 380 MB | `DOTNET_GCHeapHardLimit`, workstation/server GC choice | HARD:27-37 |
| DuckDB native | 128 MB | 256 MB | `memory_limit`, disk spill | HARD:27-37 |
| SQLite WAL page cache | 16 MB | 32 MB | per-connection cache cap | HARD:27-37 |
| In-flight channel/export buffers | 16 MB | 32 MB | byte-budgeted channel, 64 KB buffers | HARD:27-37 |
| OS/page cache/sockets/glibc/headroom | 172 MB | 324 MB | malloc arenas, sync/eviction | HARD:27-37 |

- **REQ:** Disable server GC, conserve memory, set a managed heap hard limit, cap glibc arenas to two, and configure malloc thresholds before process startup. (HARD:680-704)
- **REQ:** DuckDB uses disk spill for large aggregations; cache is explicitly size-limited. (HARD:275-278)
- **REQ:** After archival/checkpoint/export, use `fdatasync` before `posix_fadvise(POSIX_FADV_DONTNEED)` and delete temp files only after cache eviction. (HARD:280-351, HARD:450-517)
- **REQ:** Linux-only page-cache eviction and `malloc_trim` are best-effort and must not crash business flow. (HARD:304-349)
- **OPEN:** DB specifies DuckDB 256 MB generally for 512 MB-1 GB containers, while HARD requires 128 MB at 512 MB. (DB:498; HARD:277)

#### Cgroup governor states

| State | Entry | Exit | Required actions | Evidence |
|---|---|---|---|---|
| Normal | Usage below 75% | N/A | Nominal DWRR; exports allowed. | HARD:545-567 |
| SoftRelief | Usage >=75% | Below 70% | Evict archive/tmp/WAL page cache; shrink SQLite/cache; Gen1 GC. | HARD:548-561, HARD:612-621 |
| HardRelief | Usage >=88% | Below 80% | Freeze Lane 3 for 2 minutes; gate exports; compact LOH/full GC; clear cache; `malloc_trim(0)`. | HARD:550-566, HARD:596-610 |

- **REQ:** Sample every 10 seconds from cgroup v2 `memory.current`, `memory.max`, and `memory.stat`. (HARD:541-544, HARD:647-674)
- **REQ:** Exports return 503 under hard pressure and 429 when the export semaphore cannot be acquired within five seconds. (HARD:368-371, HARD:394-399, HARD:458-463)
- **DEF:** Export gate is one concurrent bulk export at 512 MB or two at 1 GB. The supplied code demonstrates one. (HARD:368-371, HARD:380)
- **REQ:** CSV/NDJSON streams row-by-row with `SequentialAccess` and 64 KB writer; Parquet uses DuckDB `COPY`, 50,000-row groups, 64 KB ArrayPool streaming, and temp cleanup. (HARD:373-517)
- **DEF:** CSV `lastDays` defaults to 90 and clamps to 1-3,650; mature-cohort Parquet example includes projects at least 21 days old. (HARD:402, HARD:474-491)
- **OPEN:** The Parquet example uses `SELECT * FROM live.projects`, so its export field list changes with schema and may expose more data than intended. (HARD:474-479)

#### Disk and archive guardrails

- **REQ:** Check `/data` every 30 minutes; warn at 80%; emergency rotation at 90%. (JOBS:27)
- **REQ:** HARD additionally triggers archive early above 80% and sweeps temp files older than one hour. (HARD:730)
- **OPEN:** One-hour temp cleanup can race with long slow-client exports; no active-export registry or minimum disk free-space check is described. (HARD:464-515, HARD:730)
- **OPEN:** Archive deletion is described after export, but there is no cross-engine transaction, manifest, cutoff ledger, or crash-recovery protocol. (JOBS:25; DB:375-406)
- **OPEN:** Multi-year retention is asserted on a 1 GB example disk without a retention/deletion/compression sizing policy. (DB:37; REF:298-301)

### 3.8 Testing and documented acceptance checks

#### Directly documented checks

| ID | Class | Check / pass criterion | Evidence |
|---|---|---|---|
| T01 | REQ | `MostaqlK.Web.sln` builds Release on Linux/Docker with zero MAUI workloads. | REF:334 |
| T02 | REQ | Desktop Windows target builds and existing smoke/UI tests pass. | REF:335 |
| T03 | REQ | Docker build ignores Desktop assets; dashboard serves on 8080; `/health` returns 200. | REF:336 |
| T04 | REQ | Container restart with `/data` volume preserves projects, settings, and encrypted cookies. | REF:337 |
| T05 | REQ | 365-day Monte Carlo at 120 projects/day and 40% ghosts: queue converges by Day 14 and total RPM stays about 11.5 through Day 365. | DWRR:566-570 |
| T06 | REQ | 360-project one-hour burst at 28 RPM: Cold lane gets >=18% of tokens and P1 runs every 60 seconds. | DWRR:571 |
| T07 | REQ | Six-hour outage: every overdue project gets exactly one catch-up check, no replay debt, and due count drains via pressure valve. | DWRR:572 |
| T08 | REQ | Two consecutive 429s: RPM drops 50%, Lane 3 freezes 10 minutes, recovery adds 2 RPM per 5 clean minutes. | DWRR:573 |
| T09 | REQ | Reopened project from DormantTail/PostCloseAudit increments count, returns Active, and preserves original publication timestamp. | DWRR:574 |
| T10 | REQ | Static audit covers byte-bounded queues, capped ingest, streaming exports, keyset limits, capped collections, deterministic disposal, runtime env, and cache eviction. | HARD:735-766 |
| T11 | REQ | Tier 1 micro-probe: 500 vs 2,000 parses and 25k vs 100k CSV/Parquet exports; peak-memory growth ratio <1.30 for ingest and export. | HARD:768-773 |
| T12 | REQ | Tier 2 soak: 5-10 minutes, four workers, 5 KB-1.5 MB payloads, 100k-row exports plus 50 KB/s slow client at `--memory=512m --memory-swap=512m`; cgroup usage <75%/<384 MB, file cache drops, second export gets 429. | HARD:773 |
| T13 | REQ | Tier 3 soak: 1-4 hours, accelerated 365-day DWRR, ghosts, 429s, hourly exports; stable sawtooth and zero RSS/FD/temp orphan drift. | HARD:774 |
| T14 | REQ | Permanent CI asserts relative memory scaling rather than brittle absolute MB thresholds. | HARD:776-839 |

#### Acceptance gaps and test-spec inconsistencies

- **OPEN:** The CI template samples `Process.GetCurrentProcess().WorkingSet64`, not cgroup `memory.current`, native heap, or page cache; it cannot by itself prove the container-memory invariant. (HARD:815-838)
- **OPEN:** Tier 1 requires CSV and Parquet relative scaling, but the permanent xUnit template contains ingestion and CSV tests only. (HARD:772, HARD:780-813)
- **OPEN:** No documented tests cover archive crash windows, duplicate snapshots, lease expiry/fencing, DuckDB attachment read-only behavior, offline extension loading, schema migration, backup/restore, auth, secret rotation, CSV formula injection, or concurrent manual/scheduled jobs.
- **OPEN:** The scheduler example uses wall-clock `DateTimeOffset.UtcNow` and `Random.Shared` directly, which complicates deterministic 365-day simulation and outage tests unless clock/RNG are injectable. (DWRR:376-388, DWRR:400-403, DWRR:473)
- **OPEN:** “Active queue converges by Day 14” needs a precise definition because DormantTail, PostCloseAudit, and CompletionWatcher intentionally retain projects beyond Day 14. (DWRR:117-123, DWRR:570)

## 4. Current-code verification: what exists versus what is proposed

| Finding | Evidence | Implication |
|---|---|---|
| Current app is a single multi-target MAUI project, not Engine + Desktop + Admin. | CODE `MostaqlK.csproj:1-19`; project glob found only app/tools/tests. | REF’s “before/after” structure is future work. |
| Current app already uses .NET 10, Dapper 2.1.89, HtmlAgilityPack 1.12.4, Microsoft.Data.Sqlite 10.0.10, and SQLitePCLRaw 3.0.5. | CODE `MostaqlK.csproj:129-145` | REF Engine package list omits Dapper even though current repository depends on it. (REF:113-119; CODE `ProjectRepository.cs:1`) |
| Current SQLite factory accepts `dbPath`, as REF claims. | CODE `SqliteConnectionFactory.cs:55-63` | This specific refactoring claim is verified. |
| Current schema is source-aware, version 5, with `source_id`/`site_project_id`, composite uniqueness, FTS, assets, owners, and backlog. | CODE `SqliteConnectionFactory.cs:13-18, 228-264, 291-372` | Admin cannot reuse it “zero changes” while adopting bare Mostaql IDs. |
| Current scraped project rows are write-once after discovery except pending enrichment and local read-state. | CODE `ProjectRepository.cs:41-53, 114-167, 574-577` | Desktop store-and-forget claim is verified; Admin needs a different write policy. |
| Current diff only classifies known versus new IDs; it does not reopen or re-poll known projects. | CODE `DiffEngine.cs:24-57` | DWRR requires additional known-project lifecycle detection. |
| Current limiter defaults to 2 RPM, safe spacing is one second, fast mode refills 10x with zero spacing. | CODE `TokenBucketRateLimiter.cs:26-42, 101-140` | DB’s description of the current baseline is substantially verified, but Admin needs adaptive policy. |
| Current WorkerPool defaults to three workers; decreasing count live only changes the property/next start, not already-running workers. | CODE `WorkerPool.cs:24-27, 128-149` | “Injectable 8-15” requires more than replacing a constant. |
| Current PollService persists summaries immediately and recovers persistent backlog. | CODE `PollService.cs:202-235`; CODE `WorkerPool.cs:53-83` | Useful behavior to preserve. |
| Current PollService has a periodic listing loop, not lifecycle re-check scheduling. | CODE `PollService.cs:99-154, 158-263` | Lifecycle scheduler is new scope. |
| HARD’s “four unbounded ProjectRepository queries” claim is not reproducible verbatim at this commit. | HARD:531-537; CODE `ProjectRepository.cs:281-303, 501-522, 703-775` | Current unbounded reads include known IDs, backlog, and three `GetAllDetailsAsync` queries; per-project child reads also lack explicit limits. The OOM hazard remains, but the audit count/location is stale. |
| `IKnownStateProvider` already exists, as DB states. | CODE `IKnownStateProvider.cs:1-13` | Verified reuse point. |
| `IAppDirectoryProvider` already exists in `AppPaths.cs`. | Grep evidence at CODE `Core/Platform/AppPaths.cs:11-14`; REF:144 | Verified reuse point. |
| No `MostaqlScraper` class, Engine/Admin project, DuckDB/Hangfire/Blazor implementation, `IProjectIngestionStore`, or `IPipelinePolicy` was found. | Read-only Grep/Glob across `*.cs` and `*.csproj`; directory listings. | REF and DB names/package lists must be mapped to the current source-module architecture before implementation. |

## 5. Contradiction and ambiguity register

No option below is selected. “Severity” indicates planning impact, not a decision.

| ID | Severity | Topic | Conflicting evidence | Decision required |
|---|---|---|---|---|
| C01 | Blocker | Operational DB filename | REF uses `/data/mostaqlk.db` (REF:215, 323, 337); DB/JOBS/HARD use `/data/admin_live.db` (DB:35, 485; JOBS:9; HARD:59). | Canonical filename and migration/backward-compatibility policy. |
| C02 | Blocker | Scheduler technology | TECH mandates Hangfire (TECH:43-46); JOBS rejects Hangfire and uses BackgroundService/PeriodicTimer/Cronos (JOBS:3-14). | One job runtime, persistence model, and monitoring approach. |
| C03 | Blocker | SQLite access/migrations | TECH says EF Core manages Identity, migrations, and OLTP (TECH:32); REF moves existing repositories with Microsoft.Data.Sqlite (REF:113-125); DB/HARD use raw SQLite/Dapper pragmas and DDL (DB:452-460; HARD:256-273). | EF Core versus Microsoft.Data.Sqlite/Dapper ownership per schema/table. |
| C04 | High | Independent Admin versus shared Engine | REF shares Engine in both processes (REF:9-11); DB says completely independent and no shared schema/engine (DB:10-17). | Confirm independent runtime/data with shared code only; define any data sync. |
| C05 | Blocker | Throughput/concurrency | DB targets 30-100 RPM and 8-15 workers (DB:15, 104); DWRR/HARD cap 28 RPM and four workers (DWRR:309-315, 559; HARD:731). | Safe MVP ceiling, worker count, and evidence-based validation plan. |
| C06 | High | Rate-limit recovery/jitter | DB: ±15%, halve for 5 minutes (DB:102); DWRR: ±10%, 10-minute Lane 3 freeze, +2 RPM/5 clean minutes (DWRR:146, 313-314, 541-542). | Canonical adaptive algorithm and tests. |
| C07 | Blocker | Lifecycle cutoff/state model | DB stops at >14 days or Closed (DB:110-117); DWRR uses DormantTail to 21.5d, audit to 45.5d, completion to 60d (DWRR:117-123). | Canonical state machine and platform-rule evidence. |
| C08 | Blocker | Cohort maturity | DB query uses 14 days (DB:271-287); CAT excludes last 14 days (CAT:260); DWRR requires 21d+ and 45d audited fill (DWRR:234-241). | Official versus exploratory metric definitions and labels. |
| C09 | Blocker | Schema duplicate/state values | DB creates `tracking_state`/`next_recheck_at_utc` and a smaller enum (DB:162-166); DWRR alters both again and uses new states/statuses (DWRR:252-262, 346-353). | One consolidated migration and enum contract. |
| C10 | Blocker | Multi-source identity | Current code has source-aware IDs (CODE `SqliteConnectionFactory.cs:228-264`); Admin DDL uses Mostaql IDs only (DB:129-206; CAT:85-112). | Admin Mostaql-only versus shared multi-source Engine/schema. |
| C11 | Blocker | Authentication | REF suggests `ADMIN_PASSWORD_HASH` cookie auth (REF:235); TECH requires Identity/PBKDF2/EF (TECH:21-33). | MVP auth stack, bootstrap, roles, recovery. |
| C12 | Medium | Cache stack | FusionCache (TECH:44), `IMemoryCache` TTL (DB:499), and governor `IMemoryCache` (HARD:576). | Cache abstraction, size ownership, invalidation. |
| C13 | High | DuckDB version/extensions | “2.0.1 LTS released” alongside `2.0.1-preview.1` and “upgrade when GA” (DB:3, 435, 459); extension pre-install snippet does not install anything (DB:463-479). | Supported exact version and offline extension acquisition/verification. |
| C14 | Blocker | Archive atomicity/coverage | COPY/delete across SQLite, DuckDB, Parquet is not one transaction; deletion scope/manifest/recovery absent (DB:375-406; JOBS:25). | Archive protocol, idempotency, retained dimensions, restore. |
| C15 | High | Shutdown drain | REF says in-flight workers finish committing (REF:327); HARD allows only 15 seconds (HARD:729). | Host grace period and commit/cancel semantics. |
| C16 | Medium | Disk 80% behavior | JOBS says warning at 80%, emergency at 90% (JOBS:27); HARD triggers archive early above 80% (HARD:730). | Exact thresholds/actions and hysteresis. |
| C17 | High | Temp cleanup race | Temp exports can be slow, but files older than one hour are swept (HARD:371, 464-515, 730). | Active-export tracking and cleanup safety. |
| C18 | High | DuckDB connection ownership | JOBS says jobs share a DuckDBConnection (JOBS:13); maintenance example duplicates it (JOBS:59); exports open read-only connections (HARD:406, 471). | Connection manager, concurrency, checkpoint coordination. |
| C19 | High | Single-replica redeploy | One writer/local disk and in-process jobs (JOBS:9, 124) versus zero-downtime redeploy language (REF:190). | Deployment overlap/handoff/readiness guarantee. |
| C20 | High | Stale refactoring map | REF lists `MostaqlScraper`, old directories, no Dapper package (REF:54-58, 113-125); current code uses source modules and Dapper (CODE csproj:131; CODE directory listings). | Updated file-by-file extraction map. |
| C21 | High | Discovery/reopen completeness | Reopen detection is limited to P1 page 1 (DWRR:186), but platform may reopen “at any time” (DWRR:20). | Pagination/category strategy and missed-reopen policy. |
| C22 | High | “Exact” lifecycle timing | Poll-derived first observations (DB:147-155; DWRR:239) are called exact, despite 2m-12h/45.5d sampling. | Event-time versus observation-time labels and uncertainty. |
| C23 | High | Missing analytical dimensions | CAT needs communications count and attachment metadata (CAT:176-186, 208); Admin DDL omits them (DB:180-193, 129-167). | Consolidated schema and capture ownership. |
| C24 | Medium | DuckDB memory at 512 MB | DB says 256 MB (DB:498); HARD says 128 MB (HARD:277). | Tier-specific memory profile. |
| C25 | Medium | Dispatcher cadence versus Hot interval | Dispatcher every 1-5 minutes (JOBS:23) versus 2-minute minimum schedule (DWRR:50, 318). | Fixed cadence and timing tolerance. |
| C26 | High | Memory CI metric | Requirement measures cgroup memory (HARD:19-25, 773); CI template samples process working set (HARD:819-837). | Container-aware memory measurement in CI. |
| C27 | High | P1/P2 versus DWRR lanes | DB defines P1/P2/P3 priorities (DB:105-108); DWRR puts new enrichment in Hot lane and applies 6:3:2 to lifecycle lanes (DWRR:81-83). | Single queue/fairness model and starvation guarantees. |
| C28 | Medium | Snapshot uniqueness/idempotency | Snapshots append-only but have no unique natural key (DB:169-178); idempotency list omits them (HARD:727). | Observation identity/dedup rule. |
| C29 | High | Unsupported empirical premises | Traffic, 220-request cliff, 21/45-day rules, close cap, ghost ratio, and six edits lack sources (DWRR:11-22, 35). | Evidence collection and safe fallback parameters. |
| C30 | Medium | Job manual overlap | “Run Now” required (JOBS:126) but no per-job gate/idempotency is defined. | Manual/scheduled concurrency contract. |

## 6. Raw Evidence

The following short excerpts anchor the most consequential conclusions. They are quoted from the supplied documents; they are not independent verification.

1. **Shared Engine but independent Admin runtime/data**
   - REF:9-11: extract business logic into pure `net10.0` Engine; Blazor Server runs in the same process as Engine; separate Linux cloud deployment.
   - DB:10: Admin runs “as a completely independent system” from Desktop and “must not share a database schema or storage engine.”

2. **Conflicting job runtimes**
   - TECH:43: “`Hangfire` (`Hangfire.AspNetCore` + SQLite Storage)” schedules recurring jobs.
   - JOBS:11: “Why Not Linux `crontab`, Hangfire, or Quartz.NET?”

3. **Conflicting DB names**
   - REF:215: `AddMostaqlkEngine(Path.Combine(dataDir, "mostaqlk.db"));`
   - DB:485: `admin_live.db` in the `/data` layout.

4. **Conflicting scale ceilings**
   - DB:15: Admin “30–100 RPM, 8–15 workers + priority queue.”
   - DWRR:309-315: `SteadyMaxRpm = 28.0`, `WorkerCount = 4`, `MinSpacingMs = 1500`.

5. **Conflicting lifecycle model**
   - DB:117: “`> 14 days` or Closed | Stop tracking.”
   - DWRR:120-122: DormantTail to Day 21.5, one-shot Day-45.5 audit, and 48-hour completion watching to Day 60.

6. **Conflicting statistical maturity**
   - DB:284: `published_at_utc <= NOW() - INTERVAL 14 DAY`.
   - DWRR:236: official fill rate on “21d+ matured cohorts” plus “45d Audited Fill Rate.”
   - CAT:260: never include projects from the last 14 days for Fill Rate/Ghost Rate.

7. **Memory invariant**
   - HARD:11-15: “Memory Residency = O(Concurrency), NOT O(Total Projects Scraped or Exported).”
   - HARD:31-37: explicit 512 MB/1 GB pool partitions.

8. **No-debt recovery and leasing**
   - DWRR:139: missed intervals are never replayed; one check now; next schedule from now.
   - DWRR:272: atomic claim with a two-minute lease.

9. **Privacy and GMV semantics**
   - DWRR:22: rollups labeled “Estimated GMV (Budget Midpoint).”
   - CAT:263: aggregate freelancer/owner views and avoid raw PII/unauthorized private endpoints.

10. **Verified current baseline**
    - CODE `TokenBucketRateLimiter.cs:27, 39, 42`: default 2 RPM, fast multiplier 10.0, safe spacing one second.
    - CODE `WorkerPool.cs:27`: `WorkerCount = 3`.
    - CODE `DiffEngine.cs:47-53`: known IDs become `AlreadyKnownProjectIds`; only unknown IDs become `NewProjectIds`.

## 7. Findings

1. **The target is a new Admin runtime, not a Blazor skin over the desktop DB.** The consistent architecture is shared Engine source, separate Desktop/Admin processes and stores, Admin SQLite OLTP plus DuckDB OLAP plus Parquet history.
2. **Implementation is absent at the inspected commit.** No Engine/Admin/Blazor/DuckDB/Hangfire projects or the new ingestion/policy contracts exist. Current code is a source-aware MAUI application with SQLite and a new-project enrichment pipeline.
3. **The requirements are not internally executable as written.** DB filename, job runtime, ORM ownership, auth stack, throughput, worker count, lifecycle cutoff, cohort maturity, and schema state model all conflict.
4. **The DWRR document is the most complete scheduler proposal, but it conflicts with the simpler DB lifecycle plan.** Its 21/45/60-day model also depends on unverified platform rules and contains missing persistence fields/fencing semantics.
5. **The data model is a union of incompatible drafts.** It re-adds existing columns, omits multi-source identity, lacks snapshot idempotency and archive coverage, and does not model several analytics inputs.
6. **Durability is under-specified.** Cross-store transactions, lease fencing, archive manifests/crash recovery, backups/restore, and migration/import policy are missing.
7. **Security is not production-defined.** Identity versus password-hash cookie auth, first-admin bootstrap, authorization policies, secret/key lifecycle, export redaction, and threat model remain open.
8. **Analytics definitions need product decisions.** Fourteen-day versus 21/45-day maturity, observation-time uncertainty, currency/FX, score formulas, and sample suppression are unresolved.
9. **Memory/export requirements are strong but validation is incomplete.** The container cgroup invariant is clear; the supplied CI test measures the wrong memory domain and omits Parquet relative scaling.
10. **Several “current code” statements are stale.** In particular, the repository audit count and refactoring file/package map need to be redone against the source-aware canary code.

## 8. Open Questions / Blockers

The parent should put these to the user before implementation planning. They are ordered so answers unlock the largest number of downstream decisions.

### Product and architecture

1. Is Admin **Mostaql-only**, or must it ingest every source already supported by the canary’s source registry? If multi-source, what are the canonical project/owner/freelancer/bid keys?
2. Does Admin start with an empty database, import Desktop history, or backfill Mostaql independently? Is any ongoing Desktop↔Admin synchronization required?
3. Does “independent Admin” mean separate runtime/data with shared Engine code only? Confirm that Desktop remains store-and-forget and Admin alone performs lifecycle re-polling.
4. Which document wins when they conflict: DWRR/HARD for scheduler and memory, DB for lakehouse, or a new consolidated decision?
5. What is the exact MVP scope versus Phase 4/future items: bidder intelligence, predictive scores, semantic clustering, remote `quack`, Hangfire dashboard, and native deployment alternatives?

### Storage and durability

6. Is the operational DB `/data/admin_live.db` or `/data/mostaqlk.db`? What happens to existing volumes on rename?
7. EF Core, Microsoft.Data.Sqlite/Dapper, or both? Which component owns Identity, operational migrations, and analytical schema?
8. What are the backup/restore method, frequency, RPO/RTO, retention, and volume snapshot expectations?
9. What exactly is archived after 90 days: snapshots only, telemetry, projects, bids, owners, skills, assets, or all dimensions? Are live dimension rows ever deleted?
10. What archive manifest/checksum/idempotency and crash-recovery protocol is required before any source deletion?
11. Must snapshot writes be unique per project/observation, and what is the transaction boundary across project, snapshot, lease, bid, and telemetry writes?

### Scheduler and platform behavior

12. What evidence supports 120 projects/day, 40% ghosts, the ~220-request cliff, exact 21-day bidding, 45-day latent hiring, three-close cap, and six post-award edits?
13. Which lifecycle wins: stop at Day 14/Closed, or DormantTail→21.5d→45.5d audit→60d completion watcher?
14. What are the approved RPM, worker count, spacing, jitter, circuit-breaker recovery, and P1 reserve? Is 28 RPM/4 workers the hard MVP ceiling?
15. How are P1 discovery, P2 new enrichment, and Hot/Warm/Cold lifecycle lanes reconciled into one fairness model?
16. How complete must discovery be across listing pages/categories, and how are reopened projects detected when not on page 1?
17. What fencing/renewal/commit rule prevents duplicate work when a two-minute lease expires before token acquisition or completion?
18. What is the fixed lifecycle dispatcher cadence, and how does it preserve the two-minute Hot interval?

### Analytics and data semantics

19. Are official Fill Rate/Ghost Rate cohorts 14d, 21d, or 45d? Which metrics are exploratory versus decision-grade?
20. Are award/close/completion timestamps event times or first-observation estimates? How should interval censoring and sampling uncertainty be displayed?
21. What currency/FX policy applies to budgets, bids, daily rates, and Estimated GMV? How are hourly, fixed-range, unknown, and non-USD budgets parsed?
22. What are the exact budget-tier boundaries and seriousness/BCQI/opportunity/fill-probability formulas, weights, training windows, and validation criteria?
23. Are bid edits/withdrawals/rebids in scope, or is one current bid per `(project_id, freelancer_id)` sufficient?
24. Which missing fields are mandatory for MVP: attachments metadata, communications count, owner close events, country/currency/dialect, parser version/page type, 404 streak?

### Security and operations

25. ASP.NET Core Identity or a single-admin password-hash cookie? How is the first admin created, recovered, locked out, and audited?
26. What roles/claims protect pages, exports, job controls, and any Hangfire dashboard? What data may each export contain?
27. How are DataProtection keys and encrypted Mostaql cookies backed up, rotated, access-controlled, and excluded from logs?
28. Which always-on Render/Railway plan, region, persistent disk, TLS/domain, proxy trust, and deploy-overlap policy are approved?
29. What is the host shutdown grace period, and what happens to work not committed within 15 seconds?
30. What disk-free-space, temp-cleanup, log-retention, and emergency-archive thresholds are authoritative?

## 9. Suggested Next Actions for Parent

1. **Interrogate in dependency order:** scope/multi-source → runtime/data ownership → DB filename/ORM → scheduler/job runtime → lifecycle/maturity → durability → security → analytics formulas → operations/testing.
2. **Ask for a conflict-winner declaration.** Have the user identify which document is authoritative for each contested area rather than allowing implementation to choose implicitly.
3. **Request evidence for platform premises.** Treat the traffic/rate-limit/lifecycle numbers as unverified until the user supplies measurements, saved responses, or operational logs that contain no secrets.
4. **Produce one consolidated backend contract after answers:** project boundaries, interface list, canonical schema/migration, state machine, queue/fairness model, job list, archive protocol, security policy, and acceptance matrix.
5. **Re-map the refactoring plan against current code.** The canary already has source-aware IDs, Dapper repositories, `IKnownStateProvider`, and `IAppDirectoryProvider`; the old `MostaqlScraper`/directory/package map is not sufficient.
6. **Create decision records for every blocker above before coding.** Do not resolve C01-C11, C14, C19, C22, C27, or C29 by inference.
7. **Design failure-first persistence tests.** Lease expiry, duplicate delivery, process kill during each archive phase, SQLite/DuckDB reopen, volume restart, key persistence, and schema migration should precede happy-path UI work.
8. **Validate external technical claims in an isolated approved spike later.** DuckDB 2.0/package/extension behavior, SQLite attachment semantics, DML-in-CTE archival, and cgroup eviction must be proven before they become acceptance assumptions. This report did not run that spike.
9. **Only then sequence implementation:** Engine extraction/zero-regression gate → canonical Admin store/schema → ingestion/leasing → lifecycle scheduler → telemetry/analytics → exports/jobs → security/operations → stress and recovery validation.
