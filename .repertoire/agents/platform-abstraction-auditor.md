# platform-abstraction-auditor

Read-only audit of platform/source abstraction integrity after the Engine extraction and the Blazor
Admin addition. Branch `feat/blazor-mostaql-scraper`, worktree
`D:\.Private\MostaqlK-Canary-Blazor`. **No source file was modified; this report is the only file
created.**

## Goal

Prove or disprove that, after extracting `src/MostaqlK.Engine` and adding `src/MostaqlK.Admin`, the
repo still satisfies: *"Mostaql is the first implemented platform; Nafezly and other existing or
planned sources must remain supported architecturally; no Mostaql-specific assumptions in shared
domain logic; platform behavior isolated behind abstractions."*

## Docs read (task-specific)

- `.repertoire/.steering/base/product/README.md`, `.repertoire/.steering/base/tech/README.md`
- `.repertoire/.steering/v1/product/README.md`, `.repertoire/.steering/v1/tech/README.md`
- `.repertoire/.steering/base/structure.md` (per-source module rule, line 70; line 59)
- `.repertoire/.steering/v1/structure.md` (line 41)
- `docs/adr/ADR-0002-shared-engine-separate-runtimes.md`
- `docs/adr/ADR-0004-source-settings-currency-and-secrets.md`, `ADR-0005-safe-scheduler-and-rate-policy.md`
- `docs/verification/blazor-admin-delivery.md`
- `docs/UNITS.md` (UI/unit boundary check)
- Prior art: `.repertoire/agents/site-literal-scatter-auditor.md`

Skill used: none of `.cursor/skills/` is present in this worktree (`.cursor` does not exist here);
the audit followed the repo's own `check-violations`-style census method (literal sweep → seam
trace → data-path trace → doc cross-check).

## Method

1. Literal census: `grep -rinP "mostaql(?!k)"` over `src/MostaqlK.Engine` and `src/MostaqlK.Admin`
   (the negative lookahead removes every `MostaqlK` namespace/assembly hit, which is what made the
   naive count look alarming: ~180 raw hits in Engine collapse to a handful of real ones).
   Cross-checked with an unrestricted whole-tree sweep of Admin (all file types, comments included).
2. Arabic-brand and currency sweeps (`مستقل`, `ر.س`) — these are invisible to a Latin `mostaql` grep.
3. Host/URL sweep (`https://`, `www.`) in shared Engine folders and all of Admin.
4. Seam trace: `SourceId`, `SourceProjectId`, `SourceRegistry`, `ISourceDescriptor`, `ISourceModule`,
   `ISourceDiscovery`/`ISourceEnrichment`, `SourceCapabilities`, `ParseProfile`, `PlatformEnablement`,
   `SharedFilterVocabulary`, `IHttpClientPolicyFactory`, `SourceCadence`.
5. Data-path trace: bootstrap schema + numbered migrations, both writers (Engine repositories vs
   `AdminIngestionStore`), outbox/triggers, watermarks, DuckDB projection DDL and rollups.
6. Host-comparison trace: MAUI `SourcePipelineOrchestrator`/`SourcePipelineFactory` vs Admin
   `PipelineCoordinator`/`SourceRuntime`/`IngestionProcessor`/`LifecyclePolicy`/`JobRegistry`.
7. Doc/claim cross-check against ADR-0002/0005 and the delivery report.

No builds, no test runs, no file edits.

## Verdict

**The requirement largely holds — and holds better than expected.** The literal census is close to
clean: `src/MostaqlK.Admin` contains **exactly two** non-namespace `Mostaql` references, both
legitimate composition-root registrations, and **zero** in markup, CSS, JS, JSON or UI copy. Shared
Engine code contains **no** site host literal, **no** Arabic brand literal, **no** currency literal
and **no** positional/enum switch on a source. The descriptor/registry seam is real and is actually
consumed by the Admin's UI, analytics and export layers.

Five things do not hold, and three of them are the classic post-extraction failure mode the brief
hypothesized — not a string welded into a template, but a **guard or a capability that silently
stopped applying to the code it guards** after the files moved.

---

## Findings (prioritized)

### CRITICAL

**C1 — Internal-id band contract is falsified for Nafezly owner ids; the cross-source owner upsert
has no composite conflict target, so a collision silently merges two sources' owner rows.**

- `src/MostaqlK.Engine/Core/Sources/ISourceDescriptor.cs:161-167` — the contract: "Later sources get
  a band so high that their ids can never collide with a Mostaql id." This only holds if a source's
  site-local ids stay **below the band width**. Nothing enforces that.
- `src/MostaqlK.Engine/Sources/Nafezly/Parsing/NafezlyDetailParser.cs:424` —
  `owner.OwnerId = name.Length > 0 ? StableHash(name) : 0;`
- `src/MostaqlK.Engine/Sources/Nafezly/Parsing/NafezlyDetailParser.cs:622-630` —
  `hash = hash * 31 + c` then `Math.Abs(hash)`. For any name over ~13 characters the multiplication
  overflows `long`, so the result is spread over `[0, long.MaxValue]`, unbounded.
- `src/MostaqlK.Engine/Sources/Nafezly/NafezlySource.cs:122` — `InternalIdBand => 1_000_000_000_000`.
  Band + unbounded hash ⇒ Nafezly owner internal ids occupy essentially the whole `long` space above
  1e12 (and can wrap negative past `long.MaxValue`), i.e. they do **not** stay inside Nafezly's band.
- `src/MostaqlK.Engine/Infrastructure/Database/OwnerRepository.cs:42` — desktop writer:
  `ON CONFLICT(owner_id) DO UPDATE SET …` (never updates `source_id` or `name`).
- `src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:1379` — Admin writer: identical
  `ON CONFLICT(owner_id) DO UPDATE SET …`, same omission (`:1380-1387`).
- `src/MostaqlK.Engine/Infrastructure/Database/SqliteConnectionFactory.cs:250-258` — Migration0003's
  own comment states the composite index exists precisely so that "an accidental band overlap would
  [not] let two sources' FNV-hashed owner ids silently overwrite each other through
  `ON CONFLICT(owner_id)`". The index was added; the conflict target was not changed. The stated
  mitigation is therefore not in effect.
- `tools/DbMigrationTests/Program.cs:289-298` proves coexistence using a **toy** owner id
  (`nafezlyBand + 900`), not the real hash output, so the gate is green on an assumption the parser
  breaks.

Consequence: today Mostaql owner ids (real profile numbers, band 0) and Nafezly's are accidentally
disjoint, so nothing is corrupt yet. The moment a third source is added — or a Nafezly name overflows
— two owners from different sources land on one `owner_id`; the upsert then rewrites the **other**
source's owner stats while keeping its `source_id` and `name`, and SQLite raises nothing because the
PK matched first. That is silent cross-source data corruption, which is the Critical bar.

Smallest correct fix: change both upserts' conflict target to the composite identity the schema
already declares — `ON CONFLICT(source_id, owner_id)` — in `OwnerRepository.cs:42` and
`AdminIngestionStore.cs:1379`. Separately, bound `StableHash` into the band (e.g.
`(StableHash(name) % bandWidth)`) or give `ISourceDescriptor` a `MaxSiteIdBelowBand` the registry
validates at startup, so the contract in `ISourceDescriptor.cs:161-167` becomes enforceable.

---

### REQUIRED

**R1 — The Admin ignores the descriptor's polling-tolerance capability entirely; the capability is
honored only by the MAUI host.**

- `src/MostaqlK.Engine/Core/Sources/ISourceDescriptor.cs:69-79` — `MinSafePollIntervalSeconds`,
  documented as "the smallest poll interval this site tolerates, whatever the user's system-wide
  setting says… Nafezly overrides this to 60 because Cloudflare answers a burst from one client with
  a 429/1015."
- `src/MostaqlK.Engine/Core/Sources/SourceCadence.cs:25-26` — the single clamp seam, whose own doc
  comment (lines 9-11) claims "Every consumer — the pipeline start-up, the live settings apply, and
  the feed header caption — goes through `ClampPollInterval`, because three copies of one clamp is
  three chances to lie."
- Call sites found by census: `Services/Pipeline/SourcePipelineOrchestrator.cs:93`,
  `Features/Onboarding/ViewModels/OnboardingViewModel.cs:232`,
  `Features/Projects/ViewModels/ProjectFeedViewModel.cs:929`,
  `Features/Settings/ViewModels/SettingsViewModel.cs:1227`, `tools/ParserTests/Program.cs:2605-2612`.
  **All five are MAUI-desktop or test-harness files. Zero in `src/MostaqlK.Admin`.**
- The Admin's substitute cadence is a hardcoded literal in two places:
  `src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:73` and `:105`,
  both `now.Add(TimeSpan.FromMinutes(1))`, driven by
  `src/MostaqlK.Admin/Hangfire/JobRegistry.cs:19` `EveryMinuteUtcCron = "* * * * *"`.
- `src/MostaqlK.Admin/Services/PipelineCoordinator.cs` never reads `SettingsKeys.PollIntervalSeconds`
  (full `SettingsKeys.` census in Admin yields only `IsPollingActive`, `MaxRequestsPerMinute`,
  `QueryParams`).

Consequence: the Admin's own `LifecyclePolicy.cs:8-9` advertises itself "Source-neutral… the only
source vocabulary consumed is the descriptor's completed-status text" — but the one *safety* fact the
descriptor carries is not consulted. 60 s happens to satisfy Nafezly today; a source whose floor is
higher (or an operator who shortens the cron) gets hammered with no guard, and the ADR-0005 promise
that work is "always clamped by the source ceiling" has no mechanism behind it.

Smallest correct fix: run the Admin's reservation interval through the same seam —
`Math.Max(descriptor.ClampPollInterval(AdminIngestionStore nextDelay), descriptor.MinSafePollIntervalSeconds)`
at `AdminIngestionStore.cs:73`/`:105` (pass the descriptor or a `SourceRegistry` lookup into the
reserve/release calls), so `SourceCadence` regains the single-home property its doc claims.

**R2 — `ISourceDescriptor` exposes no per-source request-rate ceiling, so an operator can drive any
source past what its own module declares safe.**

- `src/MostaqlK.Engine/Core/Sources/ISourceDescriptor.cs:81` — only `DefaultRequestsPerMinute`
  (a *default*, not a cap); there is no `MaxRequestsPerMinute` member.
- `src/MostaqlK.Engine/Sources/Nafezly/NafezlySource.cs:40-46` — the module states Cloudflare
  throttles "> ~6 req/min from one client" with 429/1015, yet sets `DefaultRequestsPerMinute => 8`.
- `src/MostaqlK.Admin/Ingestion/SourceRuntime.cs:586-589` — `Math.Min(Math.Clamp(configured, 1, 28),
  settings.SteadyMaxRpm)`; the only ceiling is the global `AdminRuntimeSettings.SteadyMaxRpm`
  (`src/MostaqlK.Admin/Components/AdminRuntimeSettings.cs:9`, validator bound `:44`, max 28).
- `docs/adr/ADR-0005-safe-scheduler-and-rate-policy.md` — "Raising it is an explicit operator action
  and remains bounded by source capability and the global ceiling." There is no "source capability"
  for rate to bound against.

Smallest correct fix: add `int MaxRequestsPerMinute => int.MaxValue;` to `ISourceDescriptor`, set
Nafezly's to 6, and `Math.Min` it into `SourceRuntime.ReadRpm` (`SourceRuntime.cs:589`). This also
removes the contradiction between Nafezly's own comment and its 8 rpm default.

**R3 — `MostaqlModule` registers module-internal strategies into the global container; a third
source registering the same seam silently re-point's Mostaql's parser.**

- `src/MostaqlK.Engine/Sources/Mostaql/MostaqlModule.cs:17-18` —
  `AddSingleton<IListingStrategy, MostaqlListingStrategy>()`,
  `AddSingleton<IDetailStrategy, MostaqlDetailStrategy>()`.
- `src/MostaqlK.Engine/Sources/Nafezly/NafezlyModule.cs:21-27` — the Nafezly module deliberately does
  **not** register them, with a comment naming the exact hazard: "A second source registering the
  same interface would, under DI's last-wins single injection, cross-wire MOSTAQL's discovery onto
  NAFEZLY's parser."
- `src/MostaqlK.Engine/Sources/Mostaql/MostaqlSourceServices.cs:21` and `:68` — the consumers that
  take the unkeyed interface.

The hazard is real but only avoided by convention inside one module, and the convention is asymmetric
(one module registers the seam, the other is forbidden to). Nothing in the contract says
`IListingStrategy`/`IDetailStrategy` are module-private.

Smallest correct fix: stop registering them — construct `MostaqlListingStrategy`/
`MostaqlDetailStrategy` directly in `MostaqlDiscovery`/`MostaqlEnrichment` exactly as the Nafezly
module already does, and delete `MostaqlModule.cs:17-18`. (Alternative: mark the two interfaces
`internal` to the module.)

**R4 — The site-literal guard stopped covering the code it guards after the extraction.**

- `tools/ParserTests/BrandIconContract.cs:100-111` — `NotificationCodeFiles` scans only
  `root/Core/Notifications` and `root/Infrastructure/Notifications`.
- After the extraction `root/Core/Notifications` **does not exist** (root `Core/` now holds only
  `Navigation`, `Platform`, `Sources`); the five files it was meant to police moved to
  `src/MostaqlK.Engine/Core/Notifications/` (`BrandBadge.cs`, `BrandImageDecoder.cs`,
  `BrandImageEncoder.cs`, `ToastAssets.cs`, `ToastBranding.cs`).
- `.Where(Directory.Exists)` (`:109`) hides the dead path, and the floor at `:96`
  (`scanned >= 4`) is still satisfied by the 10 surviving desktop files — so the check reports green
  while scanning none of the Engine's branding code.
- `tools/ParserTests/BrandIconContract.cs:19` — the module list is hardcoded
  `[MostaqlSource.Instance, NafezlySource.Instance]`, so a newly added third source escapes the
  icon/banner contract without any failure.

Verified clean today (`grep '"icon_[a-z0-9]*"'` finds nothing under `src/MostaqlK.Engine`), but the
guard is now decorative. Smallest correct fix: point both directory lists at
`src/MostaqlK.Engine/Core/Notifications` alongside the desktop ones, and derive `Modules` from
`SourceRegistry`/`ISourceModule` enumeration instead of a two-element literal.

**R5 — Adding a source is still an extension, not a refactor — but it touches more files than the
docs promise, and the steering docs are stale.**

Working answer to "list the exact files a developer must touch" for a third source:

1. New `src/MostaqlK.Engine/Sources/<Name>/` — descriptor, module, fetcher, parse profile, selectors,
   query vocabulary, source services, parsers, optional settings contribution (all new files).
2. `Resources/Images/icon_<name>.svg` and `Resources/Images/banner_<name>.png` (required by
   `ISourceDescriptor.cs:45-65`).
3. `src/MostaqlK.Admin/Program.cs` — one `AddXxxSource();` line beside `:121-122`.
4. `MauiProgram.cs` — one `AddXxxSource();` line beside `:137-138`.
5. `tools/ParserTests/BrandIconContract.cs:19` — **must** be edited or the new module is silently
   unverified (this is finding R4, not a design requirement).

No shared domain file needs editing — verified by census: no `switch` on a source, no
`registry.All[0]`, no `Count == 2`, no positional assumption anywhere in `src/`. Steps 3-5 are the
leak: `.repertoire/.steering/base/structure.md:70` still says adding a site means
"one new `Sources/<Name>/` module folder + one `AddXxxSource()` line in `MauiProgram.cs`" — one host,
not two, and no tool gate — and `structure.md:59` plus `v1/structure.md:41` still assert that
"a separate `src/` … directory is not needed for this single-project repository", which the
extraction has now contradicted. Smallest correct fix: amend the per-source module rule to name both
composition roots, and delete/correct the `src/` sentence.

**R6 — The delivery report is honest about Mostaql but silent about Nafezly.**

- `docs/verification/blazor-admin-delivery.md:9` claims "source-neutral Mostaql/Nafezly contracts"
  as delivered scope.
- `Nafezly` occurs **exactly once** in all of `docs/verification/` (that line). There is no Nafezly
  run in the Passed matrix (`:36-47`), and Nafezly-through-Admin is not listed under "Not executed"
  (`:69-75`), which otherwise carefully discloses Docker, Railway, authenticated Mostaql, cgroup soak
  and Appium.
- `:44` evidences "Real anonymous Mostaql pipeline: 25 projects…", and `:73` discloses authenticated
  Mostaql as not executed. A reader comparing the two lists would conclude Nafezly was exercised.

The code says Nafezly *should* work anonymously
(`src/MostaqlK.Engine/Sources/Nafezly/NafezlySource.cs:60-63`,
`NeedsSessionForFullEnrichment: false`), and the Admin enables every registered source by default
(`src/MostaqlK.Engine/Core/Sources/PlatformEnablement.cs:18-20`, `:106`), so the Admin is in fact
hitting `nafezly.com` every minute with an operator-settable budget up to 28 rpm (R1/R2) — with no
recorded evidence either way. Smallest correct fix: add one honest "Not executed" line —
Nafezly anonymous ingestion through the Admin has no recorded run — plus the per-source RPM ceiling
or cadence-floor statement once R1/R2 land.

---

### NIT

**N1 — `SourceId.Default` is a Mostaql constant inside the neutral identity type, and the domain
models fail open to it.**

- `src/MostaqlK.Engine/Core/Sources/SourceId.cs:38` `public static SourceId Mostaql { get; } = new("mostaql");`
  and `:44` `public static SourceId Default { get; } = Mostaql;`
- `src/MostaqlK.Engine/Models/ProjectSummary.cs:12`, `Models/ProjectDetails.cs:12`,
  `Models/Owner.cs:11` — `public SourceId Source { get; set; } = SourceId.Default;`

A model built without setting `Source` is a Mostaql model, silently. Both real parsers do set it
(`Sources/Mostaql/MostaqlSourceServices.cs:49,92,93`;
`Sources/Nafezly/NafezlySourceServices.cs:59,105,106`; `Sources/Nafezly/Parsing/NafezlyDetailParser.cs:394`)
and every DB read path overwrites it from the row (`Infrastructure/Database/RowMaps.cs:204,238,241`),
and the Admin re-stamps defensively before commit (`IngestionProcessor.cs:212-221`, including a
`SourceIdentityMismatch` terminal guard). So it is a latent trap, not a live bug. `SourceId.Default`
itself is legitimate as the legacy-row identity (`SourceId.cs:40-44`). Fix if desired: drop the
property initializer on the three models so an unset source is a compiler/nullable signal rather
than a Mostaql row.

**N2 — Dead, source-welded `HttpClient` registration in both composition roots.**

- `src/MostaqlK.Admin/Program.cs:109-110` — `AddSingleton<HttpClient>(sp => … .Create(… .Get(SourceId.Default)))`,
  copied verbatim from `MauiProgram.cs:131`.
- A full `HttpClient` census in Admin shows no consumer: the only injections are
  `IHttpClientPolicyFactory` (`Program.cs:108`, `SourceRuntime.cs:520`), and every fetcher builds its
  own client from its own descriptor (`Sources/Mostaql/MostaqlFetcher.cs:34`,
  `Sources/Nafezly/NafezlyFetcher.cs:41`, `Infrastructure/Http/AssetDownloadService.cs:110`).

Harmless today; any future bare `HttpClient` injection would inherit Mostaql's UA/Accept with no
per-source rate gate. Fix: delete the registration in both roots.

**N3 — MAUI host refuses to start without a Mostaql pipeline.**

- `Services/Pipeline/SourcePipelineOrchestrator.cs:53-56` throws
  `"No pipeline could be built for the default source '…'"` if `SourceId.Default` has no pipeline, and
  `:59` attaches global status to `SourceId.Default`. The Admin has no such requirement
  (`src/MostaqlK.Admin/Ingestion/SourceRuntime.cs:532-555` iterates `registry.All`). So the desktop
  cannot run a Nafezly-only registry. Fix: fall back to `registry.All.First()` (or the enabled
  source) instead of `SourceId.Default`.

**N4 — Two independent project-persistence implementations with non-identical upsert semantics.**

- Write-once desktop: `src/MostaqlK.Engine/Infrastructure/Database/ProjectRepository.cs:42-53` uses
  `INSERT OR IGNORE` ("Write-once: a project row is never overwritten once it exists"), matching the
  store-and-forget contract in `.repertoire/.steering/base/product/README.md` ("a project is scraped
  once and never re-fetched or updated").
- Re-observing Admin: `src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:1190-1216` uses
  `ON CONFLICT(source_id, site_project_id) DO UPDATE` with `COALESCE`/`CASE` merge rules, plus
  `:1429-1444` for details, because the Admin owns the lifecycle/reopen model.
- Conflict targets also differ: desktop details upsert on `ON CONFLICT(project_id)`
  (`ProjectRepository.cs:132`) where the Admin upserts on the composite (`AdminIngestionStore.cs:1429`).

This split is sanctioned by `ADR-0002:14,38` and `ADR-0003`, and both writers agree on the column
set (`client_meta` and `executor_name` included; both keep `projects_fts` live —
`ProjectRepository.cs:82,256` vs `AdminIngestionStore.cs:1225,1478`) and on internal-id derivation
(the Admin goes through the registry, `AdminIngestionStore.cs:1689-1690` — no duplicated band math).
So: divergence by design, worth one sentence in the ADR noting the differing write policy, and a
reason to keep the two writers' column lists in the same review. Note the base product README's
"never re-fetched or updated" line is desktop-scoped and now needs that qualifier.

**N5 — `DEFAULT 'mostaql'` in the numbered migrations.**

- `src/MostaqlK.Engine/Infrastructure/Database/SqliteConnectionFactory.cs:242,246,247` (and the
  reference file `Infrastructure/Database/Migrations/0002_add_source_identity.sql`).
- Correct and already documented in-place (`:233-240`: "only backfills pre-existing v1 rows; new
  writes always set source explicitly"), and the **bootstrap** schema carries no source default —
  `:309,335,373` declare `source_id TEXT NOT NULL` bare, with composite uniques at `:331,349,380`.
  Frozen migration history cannot interpolate `SourceId.Mostaql.Value` out of a `const string`.
  No action; recorded so the census is complete. Flagged identically by the earlier
  `site-literal-scatter-auditor` (`:67-70`).

**N6 — `E2EFixtureDashboardQueryService` returns the same payload for every source filter.**

- `src/MostaqlK.Admin/Services/E2EFixtureDashboardQueryService.cs:21-35` reads `query.Page` only; it
  never consults `query.Source`. `tests/Fixtures/populated-dashboard.json` carries a single real
  source value (`"source": "mostaql"`) and `tests/Fixtures/seed_populated_admin.py:15` is
  `SOURCE = "mostaql"`, seeding `admin_source_state` for that one id (`:237-250`, with `effective_rpm`
  hardcoded `2.0` = Mostaql's budget).
- Gated behind `MOSTAQLK_E2E_FIXTURE_PATH` (`src/MostaqlK.Admin/Program.cs:130-134`), so production
  uses `DashboardQueryService`, which does validate and filter by source
  (`Analytics/AnalyticsScope.cs:63-66,84-87,274-287`). Fix: have the fixture service honour
  `query.Source` (or error on a non-`all` value) so an E2E screenshot can never show "filtered to
  Nafezly" over Mostaql data.

**N7 — Shared parsing keeps engine-internal vocabulary tables that every module aliases.**

- `src/MostaqlK.Engine/Core/Parsing/FieldInferenceEngine.cs:110`
  `CurrencySyms = ["$", "usd", "دولار", "ريال", "sar", "egp", "جنيه"]`, `:114` `DurationUnits`,
  `:117` `RelativeDateWords`, `:121` `MonthNames`.
- Both modules import them rather than declaring their own:
  `Sources/Mostaql/MostaqlParseProfile.cs:18,67,74,81,89,139,147` and
  `Sources/Nafezly/NafezlyParseProfile.cs:17,50,57,64`.
- Sits in mild tension with `ISourceDescriptor.cs:95-101` ("A source's analysis behavior is this
  data, never engine-internal constants"). It is a pan-Arab-market superset rather than a Mostaql
  assumption, and it is what makes Nafezly's `$` parse correctly today, so it is not a neutrality
  break — but a source needing a currency word absent from the shared list can only get it by
  editing shared code. Fix if it ever bites: let `ParseProfile` supply optional extras that are union
  with the shared defaults.

**N8 — Admin test registries are predominantly single-source.**

- Of the `new SourceRegistry([...])` constructions in `tests/MostaqlK.Admin.Tests`, only
  `AnalyticsTests.cs:33` and `EngineRuntimeArchitectureTests.cs:141` register Nafezly;
  `AnalyticsPersistenceTests.cs:26,88,139`, `ArchiveLateRowTests.cs:25`, `ComponentTests.cs:163`,
  `CookieClearTests.cs:92`, `ExportFaultTests.cs:291`,
  `AnalyticsMaintenanceDispatchTests.cs:24,68` register `MostaqlSource.Instance` alone.
- The multi-source seams that *are* covered are well covered (round-robin source cursor, per-source
  rate gate registration at `EngineRuntimeArchitectureTests.cs:139-157`, identity-mismatch guard).
  The gap is that several Admin paths could regress on a second source and stay green. Not a code
  leak; a coverage note for whoever owns the gates.

---

## Seams actually in use (item 2 of the brief)

| Seam | Home | Evidence it is live, not decorative |
| --- | --- | --- |
| Source identity | `Core/Sources/SourceId.cs:8-46`, `SourceProjectId.cs:9-15` (`"source:projectId"`) | `IngestionProcessor.cs:182` addresses enrichment only by composite key |
| Descriptor | `Core/Sources/ISourceDescriptor.cs:11-205` (34 members: display, URLs, currency, cookies, capabilities, profile, selectors, schema, facets, band) | Admin labels/currency resolve through it, `Analytics/DashboardPageReader.cs:765-773` |
| Registry | `Core/Sources/SourceRegistry.cs:8-49` (`ToInternalId`/`FromInternalId`/`ToSiteProjectId`) | Admin UI filter lists come from `SourceRegistry.All` — `Components/AdminShell.razor:142`, `CookieVault.razor:89`, `DashboardPage.razor:263`, `TelemetryControls.razor:115`; id mapping at `AdminIngestionStore.cs:1689-1690` |
| Modules / DI | `Core/Sources/ISourceModule.cs:11-16`; `Sources/*/{Mostaql,Nafezly}Module.cs` | `src/MostaqlK.Admin/Program.cs:121-122`, `MauiProgram.cs:137-138` |
| Discovery / enrichment | `Core/Sources/ISourceDiscovery.cs`, `ISourceEnrichment` via `SourceId Source` | keyed dictionaries, never single-interface injection: `PipelineCoordinator.cs:68`, `IngestionProcessor.cs:23,398-407`, `SourcePipelineOrchestrator.cs:30-40` |
| Capabilities | `Core/Sources/SourceCapabilities.cs:47-50` | auth gate `Admin/Ingestion/SourceAccessPolicy.cs:36-41`; executor gate `Sources/Nafezly/NafezlySource.cs:60-63` |
| Enablement | `Core/Sources/PlatformEnablement.cs:30-121` (registry-derived, set-atomic, unknown ids inert) | gates every Admin loop: `IngestionProcessor.cs:62,101,145`, `PipelineCoordinator.cs:474,554,648` |
| Per-source watermarks | `Admin/Analytics/AnalyticsPersistenceSchema.cs:124` (`source_id TEXT PRIMARY KEY`), trigger `:267-276` | migrated off the old single-key table at `:106-113`; read `AnalyticsOutboxStore.cs:91-92` |
| Parsing vocabulary | `Core/Parsing/ParseProfile.cs:66+`, `SelectorMap`, `FieldSpec` | consumed by shared `Core/Parsing` engines; per-source instances in both modules |
| HTTP policy | `Infrastructure/Http/HttpClientPolicyFactory.cs:28-108,128-263` (per-descriptor headers, per-source gate, descriptor-owned host approval at `:256-257`) | `NafezlyFetcher.cs:41,64`, `MostaqlFetcher.cs:34,54`, `AssetDownloadService.cs:110,245` |

No data-assumption leaks found in the schema (item 4): composite uniques everywhere that matter —
`SqliteConnectionFactory.cs:331,349,380`, `AdminSchemaInstaller.cs:25`,
`Admin/Ingestion/IngestionSchema.cs:43,65,108,110` — all Admin SQL parameterizes `source_id`
(`AdminIngestionStore.cs` 18 sites), every DuckDB projection and rollup table carries
`source_id` in its primary key (`DuckDbAnalyticsProjection.cs:590,614,620,629,643,653,684,706`), and
both the overview and economics readers `GROUP BY p.source_id` and label per row
(`DashboardPageReader.cs:120-145,271-293,180,318-319`).

## Verification performed

- Literal census (Engine, Admin, all file types, comments included): 2 real Admin references
  (`Program.cs:32,121`), 13 real shared-Engine references, of which 3 are migration SQL (`C`/N5),
  1 is the `SourceId.Mostaql`/`Default` constant (N1) and 9 are doc comments.
- Arabic-brand census (`مستقل`): zero in `src/`. Currency census (`ر.س`): only
  `Sources/Mostaql/MostaqlSource.cs:40` plus one explanatory comment.
- Host/URL census (`https://`, `www.`): zero outside comments, in all shared Engine folders and all
  of Admin.
- Positional/enum-switch census on sources: zero.
- Cross-read of both writers, both schemas, the projection DDL, both lifecycle/rate paths, and both
  composition roots, as cited above.
- Nothing was built or executed (per instruction); no `.env`/config touched; no scratch files created
  or left behind.
