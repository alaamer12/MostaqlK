# Master Plans Closure Plan — All 9 Root Plans (`canary-all @ df18fa2`)

> **Status:** Audit Complete — Ready for Wave-by-Wave Execution
> **Snapshot:** Branch `canary-all`, commit `df18fa2`, audited `2026-12-29`
> **Mode:** Read-only forensic synthesis across all 9 root `*-plan.md` files, live gate/test executions, and 5 cross-cutting architecture pillars (`Error`, `Display`, `Bugfree`, `Typing Tiers & Hardening`, `Docs / Units / Gates / Sync Blocks`).
> **Note on Audit Provenance:** 4 of 9 parallel `research` subagents delivered complete final reports (`Mobile Reactive UI`, `Transport Tiers Plugin`, `Access Vessel & Bounds`, `Cross-Cutting Standards`). The other 5 (`Mobile Backend Wiring`, `Core 3NF & Medallion`, `Telegram & Platform API`, `FF & FC Platform Matrix`, `Upwork/Elharefa & Live Probes`) reached ~200–256 inspection steps each before hitting a 429 quota cap; their findings were recovered in full from their persisted transcripts and spot-verified directly against live source files before inclusion here. Where an executing agent touches a recovered item without an exact line number, it should confirm the exact line inside the named file/method before editing.

---

## 0. Audit Snapshot, Live Gate Baseline & Binding Execution Rules

### 0.1 All 9 Root Plans Covered
1. [`core-3nf-migration-plan.md`](core-3nf-migration-plan.md)
2. [`medallion-bronze-silver-migration-plan.md`](medallion-bronze-silver-migration-plan.md)
3. [`mobile-backend-wiring-plan.md`](mobile-backend-wiring-plan.md)
4. [`mobile-reactive-ui-plan.md`](mobile-reactive-ui-plan.md)
5. [`telegram-bot-plan.md`](telegram-bot-plan.md)
6. [`ff-fc-platform-matrix-plan.md`](ff-fc-platform-matrix-plan.md)
7. [`transport-tiers-plugin-plan.md`](transport-tiers-plugin-plan.md)
8. [`ff-fc-access-vessel-followup-plan.md`](ff-fc-access-vessel-followup-plan.md)
9. [`sources-upwork-elharefa-plan.md`](sources-upwork-elharefa-plan.md)

### 0.2 Live Ground-Truth Gate & Test Baseline (Executed `2026-12-29`)

| Check / Suite | Result | Exit | Exact Evidence |
|---|---|---:|---|
| **`ParserTests`** | **1,361 passed, 5 FAILED** | `1` | 1. `bugfree-guards`: `sources/MostaqlK.Sources.Upwork/Parsing/UpworkNuxtJobDetails.cs:325` (`DateTimeOffset.TryParse` outside `Core/Primitives`)<br>2. `provider-literals`: `apps/admin/src/MostaqlK.Admin/MedallionReprojectCli.cs:51-52` (`MostaqlSource.Instance`, `NafezlySource.Instance`)<br>3. `docs-integrity`: `docs/architecture/language-conventions.md:16 -> ../../global.json` (broken link; `global.json` deleted in commit `9484ae7`)<br>4. `typing-tiers` (Brands/Shapes): `packages/MostaqlK.Types/Brands/CanonicalShapeBrands.cs:59` (`public static bool HasNumericBounds(this BudgetShapeKind shape)` returns raw `bool` instead of `PlainBool`)<br>5. `typing-tiers` (Unclassified boundaries): same `CanonicalShapeBrands.cs:59` |
| **Roslyn PublicAPI Analyzer** | **519 `RS0025` warnings** | — | Merge `114b23e` duplicated **384** symbol lines in `packages/MostaqlK.Types/PublicAPI.Unshipped.txt` and **135** symbol lines in `packages/MostaqlK.Foundation/PublicAPI.Unshipped.txt` |
| **`ErrorHandlingAudit`** | **FAILED (`1660 > 1632`)** | `1` | Scanned 1,077 files: `mobileSwallowed=0`, `total=1660` (`repoBaselineMax=1632`, overshoot `+28`). Breakdown: `D-MissingTag=693`, `A-FactoryBypass=576`, `B-SwallowedCatch=323`, `C-UnreadMessage=68`. Merge `114b23e` picked `1632` from one branch instead of summing both branches' additions. |
| **`dotnet test` (VSTest)** | **FAILED (all 3 MTP projects)** | `1` | `Microsoft.Testing.Platform.MSBuild.targets(395,5)`: VSTest target unsupported because commit `9484ae7` deleted `global.json` (`"test": { "runner": "Microsoft.Testing.Platform" }`). |
| **`DbMigrationTests`** | **PASS** | `0` | `user_version = 16`, v1→v16 chain, fresh bootstrap, idempotent re-run, FKs OK *(with seed blind spot documented in W1.1!)* |
| **`CrashPathTests`** | **PASS** | `0` | All crash-path checks passed |
| **`MostaqlK.Engine.Tests` (MTP `dotnet run`)** | **691 / 691 PASS** | `0` | `42s 387ms` |
| **`MostaqlK.Telegram.Tests` (MTP `dotnet run`)** | **125 / 125 PASS** | `0` | `5s 545ms` *(NOT wired into `tools/quality-gate.ps1` or CI!)* |
| **`MostaqlK.Admin.Tests` (MTP `dotnet run`)** | **386 / 386 PASS** (3 live skipped) | `0` | `40s 445ms` |

### 0.3 Binding Execution Rules for the Executing Agent
1. **Mandatory reads before Wave 0:** `AGENTS.md`, `docs/index.md`, `docs/architecture/{error-architecture,display-architecture,db-architecture,gates-architecture,access-and-configuration-bounds,plugin-architecture,language-conventions}.md`, `docs/TYPES_CATALOG.md`, `docs/UNITS.md`, `docs/reference/sync-blocks.md`, and `docs/reference/configuration-reference.md`.
2. **Do-Not-Revert Discipline:** Strictly honor Section 11 (Superseded Decisions Ledger). Older plans predate `ADR-0021`, `ADR-0022`, `ADR-0023`, `.NET 11`, and `Core/ConfigBounds/` — never revert newer architecture to match stale prose in an older plan.
3. **Zero Unverified Fixes:** Every wave ends by running its targeted checks plus `ParserTests` and `ErrorHandlingAudit` (with **0 `RS0025` warnings** after W0.2). Do NOT inflate `repoBaselineMax` to mask new violations; fix or properly tag violations.
4. **Golden Rules (`AGENTS.md` §14):** Nothing throws into WinUI (`TickerGuard.Run`); shared code never names a platform; settings writes go strictly through `ISettingsRepository`/`ScopedSettings`/`SettingsKeys`; channel identity comes strictly from `ChannelIdentity.cs`; secrets/cookies/user rows are never logged or committed; every new UI unit updates `docs/units/<app>.md`; rebuild-affecting changes bump the owning app's version and `CHANGELOG.md`.
5. **5-Tier Topology DAG:** `MostaqlK.Types` and `MostaqlK.Capabilities` remain at **0 `<PackageReference>`**; `Dunet 1.16.2` lives **only** in `MostaqlK.Foundation.csproj` with **no** `PrivateAssets="all"`.
6. **Shell Discipline:** PowerShell 5.1 (no `&&`/`||` chaining; keep `.ps1` files pure ASCII).

---

## 1. Executive Summary Matrix (All 9 Plans + Cross-Cutting)

| Plan / Pillar | Live Verdict | P0 | P1 | P2 | P3 | Primary Unclosed Themes | Closure Wave(s) |
|---|---|---:|---:|---:|---:|---|---|
| **1. `core-3nf-migration-plan.md`** | Partially closed (v14 solid; v15/v16 seams open) | 1 | 3 | 1 | 0 | `ProjectRepository` band-offset owner lookup, `0015` FK/label gaps, `RepositoryOwnershipGate` omissions | Wave 1 |
| **2. `medallion-bronze-silver-migration-plan.md`** | Structurally landed, **NOT closed** | 2 | 4 | 1 | 0 | `0016` trigger-order upgrade crash, `COALESCE` clearing bug, missing Silver reads, `Upwork` hash divergence, `Elharefa` Bronze currency loss, DuckDB aggregate poisoning, 0 UI shape rendering | Wave 1, Wave 8 |
| **3. `mobile-backend-wiring-plan.md`** | Wired with live crash/safety gaps | 4 | 5 | 2 | 0 | iOS DI permission mismatch, Android main-thread permission, `AppInfo` namespace, `MorePage` dual-parent label, background wake flush, `ProjectFiltersSheet` tap handlers, `OnboardingPage` skip bug | Wave 7 |
| **4. `mobile-reactive-ui-plan.md`** | Backbone complete, **4 P0 live bugs** | 4 | 8 | 8 | 3 | `HomePage.QueueUiRefresh` drop, `NotificationCenterViewModel._disposed` bug, off-UI-thread mutations, reversed `EnforcePerSourceCap`, `PipelineStoreBridge` Idle race, `SavedPage` clear/read-race, `PipelineRadarSheet` leaks | Wave 7 |
| **5. `telegram-bot-plan.md`** | Compiled & unit-tested, **critical prod defects** | 5 | 5 | 4 | 0 | `CrockfordBase32Id` 8.1% undecodable IDs, SQLite TEXT numeric filter bug, `IdempotencyMiddleware` lockout, `NoOpRequestSignatureVerifier`, `MarkBlockedAsync` never called, token truncation, `CurrencyPlacement` & `LexiconResolver` gaps, OpenAPI 3.1 drift | Wave 5 |
| **6. `ff-fc-platform-matrix-plan.md`** | Skeleton complete, **bypassed & unseeded** | 3 | 9 | 3 | 0 | `ff_definitions` unseeded, `FlagRuleEngine` negative rules broken, draft leak on consumer snapshot, `CapabilityEvaluator` ancestor ceiling bypassed, 5 Mobile controllers fail-open, `Elharefa` missing from `RepoPaths` & gates | Wave 0, Wave 3 |
| **7. `transport-tiers-plugin-plan.md`** | Skeleton complete (**plan header wrongly says COMPLETE**) | 6 | 9 | 5 | 3 | `TR-004` `PositiveInt(0)` crash, missing `TransportStateSchemaModule` on Desktop/Mobile, `AllowAutoRedirect=true` SSRF bypass on Android/iOS/Mac, iOS `Cffi` DoA, `HttpUrl.From` crash on non-HTTP URLs, broken `Dockerfile`, `Loxifi` races, JSON/C# drift | Wave 0, Wave 2 |
| **8. `ff-fc-access-vessel-followup-plan.md`** | Phase 0–3 mostly built, **Phase 4 orphaned + P0 security bugs** | 5 | 8 | 5 | 4 | `EntitlementPlanSoul` fail-open on null, `Retry-After` after body write (Kestrel crash), duplicate idempotency cross-tenant leak, live `EffectiveConfigResolver` bypasses, `LocalEntitlementSnapshotCache` cross-subject leak, vacuous `AccessVesselGate` regex, all UI gates unmounted | Wave 0, Wave 4 |
| **9. `sources-upwork-elharefa-plan.md`** | Modules built, **incomplete host rollout & extraction bugs** | 2 | 4 | 4 | 0 | `IHostCapabilityProbe` has 0 implementations, Upwork missing from Admin/Dockerfile, `UpworkSource` prefix/language bug, `UpworkNuxtJobDetails` missing `job.tools`/connects/ordinal reset, `ElharefaSource` contradictory capability/lexicon/ordinal bugs, Desktop banner assets | Wave 0, Wave 6 |
| **Cross-Cutting (`Error`, `Display`, `Bugfree`, `Typing`, `Docs/Gates`)** | **5 `ParserTests` fails + `ErrorHandlingAudit` fail + 519 `RS0025`** | 5 | 12 | 10 | 4 | `global.json` deleted, 519 `PublicAPI.Unshipped.txt` dupes, `HasNumericBounds` raw `bool`, `TP-001` rogue code, 20 `OperationCanceledException` catches, `App.razor` LTR vs RTL, `LexiconResolver` 0 callers, `TYPES_CATALOG` misclassifications, `docs/index.md` & `sync-blocks.md` & `docs/units/*.md` drift | Wave 0, Wave 8, Wave 9 |

---

## 2. Wave 0 — Immediate Red-CI, Post-Merge & Gate Stoppers (P0)

Execute Wave 0 **first** to restore a clean build, green `ParserTests`, green `dotnet test`, and truthful gates before fixing subsystem behavior.

### W0.1 — `[P0]` Deleted `global.json` Breaks `dotnet test` (MTP) & `DocsIntegrityGate`
- **Locations:** Repo root `global.json` (deleted in commit `9484ae7`); `docs/architecture/language-conventions.md:16-18`; `apps/admin/CHANGELOG.md:15`; `apps/desktop/CHANGELOG.md:52`; `apps/mobile/CHANGELOG.md:35`; `apps/telegram/CHANGELOG.md:11`.
- **Root Cause:** `9484ae7` deleted `global.json`, which contained `{"sdk":{"version":"11.0.101","rollForward":"latestFeature"},"test":{"runner":"Microsoft.Testing.Platform"}}`. Removing it broke `dotnet test` on all 3 MTP test projects and created the sole `docs-integrity` failure in `ParserTests` (also flagged by PreInvocation hook). Additionally, `language-conventions.md:17` cites `.NET 11.0.302` while all 4 `.NET` changelogs cite `11.0.101`.
- **Fix (Decision D1 — Approved):** Restore root `global.json` pinning the actually installed `.NET 11` SDK (`dotnet --version`) with `"rollForward": "latestFeature"` and `"test": { "runner": "Microsoft.Testing.Platform" }`, and reconcile the SDK version string in `docs/architecture/language-conventions.md:17`. This simultaneously fixes the broken `docs-integrity` link and restores `dotnet test` across all 3 MTP test projects.

### W0.2 — `[P0]` 519 Duplicate `RS0025` Entries in `PublicAPI.Unshipped.txt`
- **Locations:** `packages/MostaqlK.Types/PublicAPI.Unshipped.txt` (**384** duplicate lines, 2,479 non-empty entries, UTF-8 BOM); `packages/MostaqlK.Foundation/PublicAPI.Unshipped.txt` (**135** duplicate lines, 2,562 non-empty entries, UTF-8 BOM).
- **Root Cause:** Merge `114b23e` (`feat/sources-upwork-elharefa` into `feat/access-vessel`) retained both sides' appended lines (e.g., `ApiConsumerId*`, `ApiProjectId*`, `BucketSubjectKey*`, `CanonicalProjectUrlPattern*`, `DeadlineBudgetMs*`, `EscalationThreshold*`, `FlagRuleId*`, `ImpersonationProfile*`, `LadderRuleId*`, `OpaquePageToken*`, `TelegramCallbackData*`, `TelegramChatId*`, `TelegramMessageId*`, `Transport*`, `Placeholder.Unknown`, `NativeExceptionPolicy.*`, `ChannelIdentity.*`, `Environment*`).
- **Fix:** Deduplicate both files preserving line order, `#nullable enable` header, and UTF-8 encoding (without stray mid-file BOMs). Verify `0` `RS0025` warnings on rebuild.

### W0.3 — `[P0]` `TypingTiersGate` Failure: `BudgetShapeKind.HasNumericBounds` Returns Raw `bool`
- **Location:** `packages/MostaqlK.Types/Brands/CanonicalShapeBrands.cs:59-60` (and `packages/MostaqlK.Types/PublicAPI.Unshipped.txt:2477`).
- **Root Cause:** Commit `d3bc90e` added `public static bool HasNumericBounds(this BudgetShapeKind shape)` returning raw CLR `bool`. `TypingTiersGate.VerifyRawClrAbsenceInBrandsShapesAndDomain` only exempts `bool Try*(..., out ...)`. Compare peer extensions `TransportSignalKindExtensions.IsTerminal` (`TransportBrands.cs:222`) and `FailureDispositionExtensions.IsTerminal`, which both return `PlainBool`.
- **Fix:** Change return type to `PlainBool` (`PlainBool.From(shape is BudgetShapeKind.Exact or BudgetShapeKind.Range or BudgetShapeKind.HourlyRange)`), update all callers to `.Value`, and update `PublicAPI.Unshipped.txt`. Closes `ParserTests` failures #4 & #5.

### W0.4 — `[P0]` `BugfreeLayerAndGuardGate` Failure: Bare `DateTimeOffset.TryParse` in Upwork Parser
- **Location:** `sources/MostaqlK.Sources.Upwork/Parsing/UpworkNuxtJobDetails.cs:325-326`.
- **Fix:** Replace `DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, ...)` with the single-origin helper in `Core/Primitives` (`CanonicalTimestamp.TryParse*` or `UtcInstant.TryParse`). Closes `ParserTests` failure #1.

### W0.5 — `[P0]` `ProviderLiteralGate` Failure in `MedallionReprojectCli.cs`
- **Location:** `apps/admin/src/MostaqlK.Admin/MedallionReprojectCli.cs:49-64` (lines 51–52 trigger G1 for `MostaqlSource.Instance` and `NafezlySource.Instance`).
- **Root Cause:** `MedallionReprojectCli` is a standalone CLI composition root not allowlisted in `ProviderLiteralGate`, and it also omits `AdminEntitlementSchemaModule` and `UpworkSource`/`UpworkBronzeStore`/`UpworkProjector`.
- **Fix:** Route source module registration through the shared Admin composition helper (or explicitly allowlist `MedallionReprojectCli.cs` alongside `Program.cs` in `ProviderLiteralGate` while resolving sources dynamically via `ISourceModule` DI registration per W1.5) and add `AdminEntitlementSchemaModule`. Closes `ParserTests` failure #2.

### W0.6 — `[P0]` Vacuous Regex & Blind Spots in `AccessVesselGate.cs`
- **Location:** `apps/admin/tools/ParserTests/AccessVesselGate.cs:18, 21, 46-69, 230-275`.
- **Root Cause:** Line 21 declares `[GeneratedRegex(@"""(DateTime\.Now|DateTimeOffset\.Now|DateTime\.UtcNow|new\s+HttpClient|File\.|Directory\.|Random\.)", ...)]` — the stray leading `""` forces a literal double-quote `"` before the token, making `VerifyCorePurity`'s I/O & clock check completely dead against real C# code. Line 18 omits `upwork` and `elharefa` (and numeric host magic constants `28`, `120`, `24`, `10`, `6`). Lines 46–69 do not forbid `PrivateAssets="all"` on `Dunet`. Lines 230–275 skip `SettingsViewModel.cs`, `MorePage.cs`, and `SourceRequestGateBootstrap.cs`.
- **Fix:** Remove leading `""` from `IoOrClockPattern`; add `upwork|elharefa` + host limit constants check; assert no `PrivateAssets` attribute on `Dunet` in `MostaqlK.Foundation.csproj`; extend `VerifyBoundDrivenClamps` to scan `SettingsViewModel.cs`, `MorePage.cs`, `SourceRequestGateBootstrap.cs`, and reject optional `boundsResolver = null` bypasses.

### W0.7 — `[P0]` `RepoPaths.cs` Omits `SourcesElharefaRoot` (12+ Gates Silently Blind to Elharefa)
- **Locations:** `apps/admin/tools/ParserTests/RepoPaths.cs:21-30`; `CapabilityAndLexiconGate.cs:526-531`; `CurrencyPlacementContract.cs:24-25`; `TransportPluginGate.cs:22-31, 86`; `SessionProbeContract.cs`; `V4Completeness.cs`; `ParserTests/Program.cs`.
- **Fix:** Add `SourcesElharefaRoot` to `RepoPaths.cs` and include it in `AllCoreTierRoots` (restoring coverage across `BugfreeLayerAndGuardGate`, `EnrichmentQueueContract`, `FeatureFlagGate`, `NativeSdkWallGate`, `PreprocessorDirectiveGate`, `ProfileCrawlContract`, `RepositoryOwnershipGate`, `RuntimePlatformCheckGate`, `SchemaParityGate`, `SingleAxisFilenameGate`, `TypingTiersGate`, `WafMintContract`). Add `ElharefaSource` (and `UpworkSource` where missing) to every hardcoded source array listed above. In `TransportPluginGate.cs`, add `"elharefa"`, `"SourceId\\.Upwork\\b"`, `"SourceId\\.Elharefa\\b"`, `RegexOptions.IgnoreCase`, and raise `scanned >= 4`.

### W0.8 — `[P0]` Broken `apps/admin/Dockerfile` Restore Layer
- **Location:** `apps/admin/Dockerfile:5-13` vs `apps/admin/src/MostaqlK.Admin/MostaqlK.Admin.csproj:23, 27-44`.
- **Root Cause:** Restore stage omits `Directory.Build.props`, `Directory.Packages.props`, and `sources/MostaqlK.Sources.Elharefa/MostaqlK.Sources.Elharefa.csproj` (and `MostaqlK.Sources.Upwork.csproj` once wired in W6.1).
- **Fix:** Add `COPY Directory.Build.props Directory.Packages.props ./` and `COPY sources/MostaqlK.Sources.Elharefa/MostaqlK.Sources.Elharefa.csproj sources/MostaqlK.Sources.Elharefa/` (plus Upwork per Decision D2) before `RUN dotnet restore`.

### W0.9 — `[P1]` Solution, `quality-gate.ps1` & CI Coverage Gaps
- **Locations:** `tools/quality-gate.ps1:183-186, 337-344`; `apps/admin/MostaqlK.Web.slnx:12-15`; `MostaqlK.slnx`; `.github/workflows/build-and-release.yml`.
- **Fixes:**
  1. Invoke `apps/telegram/tests/MostaqlK.Telegram.Tests/MostaqlK.Telegram.Tests.csproj` in `tools/quality-gate.ps1` (so CI runs the 125 Telegram tests).
  2. Invoke `python .agents/skills/ladder/scripts/ladder_audit.py docs/architecture/transport-ladder-rules.json` in `tools/quality-gate.ps1` and CI (already claimed `active` T1 in `docs/architecture/gates-architecture.md:69`).
  3. Add `MostaqlK.Sources.Upwork` and `MostaqlK.Sources.Elharefa` to `tools/quality-gate.ps1:337-344` ("restore tier assets") and `apps/admin/MostaqlK.Web.slnx:12-15` (so `dotnet format` covers both).
  4. Add `apps/desktop/tools/ErrorHandlingAudit/ErrorHandlingAudit.csproj` (and consider `TelegramBotApiEmulator` in `MostaqlK.Web.slnx`) to `MostaqlK.slnx`.

### W0.10 — `[P0]` Reconcile `ErrorHandlingAudit` `+28` Post-Merge Overshoot (`1660 > 1632`)
- **Location:** `apps/desktop/tools/ErrorHandlingAudit/Program.cs:112`.
- **Root Cause:** Merge `114b23e` kept `repoBaselineMax = 1632` instead of reconciling the new untagged violations from `feat/access-vessel` (`+83` over `1505`) and `feat/sources-upwork-elharefa` (`+127` over `1505`).
- **Fix:** Tag/fix the newly added sites in `sources/MostaqlK.Sources.{Mostaql,Nafezly,Upwork,Elharefa}`, `apps/telegram/`, `runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/`, and `apps/admin/src/MostaqlK.Admin/Api/Platform/` (detailed in W2.5, W4.1, W5.2, W8.1) to bring `total <= 1632` — **do NOT raise `repoBaselineMax`** blindly.

---

## 3. Wave 1 — Core 3NF & Medallion Bronze/Silver Migration Closure (`core-3nf-migration-plan.md` + `medallion-bronze-silver-migration-plan.md`)

### W1.1 — `[P0]` `0016_medallion_canonical_projection.sql` Mid-Migration Trigger Abort & Missing Checks
- **Location:** `runtime/MostaqlK.Runtime/Infrastructure/Database/Migrations/0016_medallion_canonical_projection.sql:41-44, 132-171`; `apps/desktop/tools/DbMigrationTests/Program.cs`.
- **Defect:** Lines 41–44 execute `UPDATE projects SET client_name = NULL, client_identity_state = 'auth_gated' WHERE client_name = 'Elharefa client'` (and `'Upwork client'`) **before** lines 132–133 drop the old v11/v14 triggers `trg_projects_enriched_contract_{ins,upd}`! On any real v15 database containing enriched legacy `'Elharefa client'` / `'Upwork client'` rows, migration 0016 **aborts mid-upgrade**. Additionally:
  - Lines 140–141 / 164–165 mix `OR` and `AND` without explicit outer parentheses around `((NEW.client_name IS NULL OR NEW.client_name = '') AND COALESCE(NEW.client_identity_state, 'unknown') NOT IN ('anonymous', 'auth_gated'))` (SQLite precedence works today, but explicit grouping prevents regression).
  - Shape-coherence triggers omit validation for `anonymous`/`auth_gated` rows still carrying non-null `client_name`, and `duration_shape = 'unset'` carrying non-null `delivery_days`.
  - `DbMigrationTests` seeded no enriched `'Elharefa client'` / `'Upwork client'` rows and tested an older simulated DB by altering `user_version` while leaving newer schema columns/triggers intact.
- **Fix:** Move `DROP TRIGGER IF EXISTS trg_projects_enriched_contract_{ins,upd}` **above** the backfill `UPDATE` statements (line 27); add missing parentheses and coherence triggers for `anonymous`/`auth_gated` + `duration_shape = 'unset'`; upgrade `DbMigrationTests` to build a genuine historical v15 schema seeded with enriched `'Elharefa client'` and `'Upwork client'` rows and assert clean upgrade to v16.

### W1.2 — `[P0]` `ProjectRepository.cs` `COALESCE` Clearing Trap, Missing Silver Shape Reads & Band-Offset Bug
- **Location:** `runtime/MostaqlK.Runtime/Infrastructure/Database/ProjectRepository.cs:359-372, 609-639, 836-905, 1317-1322, 1456-1465` (and `FtsQueryService`).
- **Defects:**
  1. Lines 364–369 clear `budget_min`/`budget_max`/`budget_currency` only `WHEN @budget_shape = 'unset'` — re-projecting a legacy row to `'qualitative'` or `'unknown'` preserves stale numeric bounds via `COALESCE`, triggering `trg_projects_budget_bounds_upd` abort! Same defect for `client_identity_state IN ('anonymous', 'auth_gated')` leaving stale `client_name`, and `duration_shape IN ('bucket', 'unset')` leaving stale `delivery_days`.
  2. Read queries (`GetByIdAsync`, feed/list queries, `FtsQueryService`) omit the v16 Silver shape columns (`budget_shape`, `budget_min`, `budget_max`, `budget_currency`, `duration_shape`, `client_identity_state`, `bronze_synced_at_utc`), so downstream UI/API consumers always receive defaults/nulls.
  3. Line 1317–1322 (`GetOwnerRecentAsync` and parallel lookup queries) bind raw `ownerId.Primitive.Value` instead of applying `SourceRegistry` band-offset conversion (compare `Upsert` at line 398), causing non-Mostaql owner queries to return **0 rows**. Also verify nullable `internalOwnerId.Value` unwrapping in `existsCommand` (line 611).
- **Fix:** Update `UPDATE` `CASE` expressions to null out bounds/currency for all non-numeric shapes (`@budget_shape IN ('unset', 'qualitative', 'unknown')`), null out `client_name` for `('anonymous', 'auth_gated')`, and null out `delivery_days` for `('bucket', 'unset')`; add all 7 v16 shape columns to every `ProjectSummary`/`ProjectDetails`/search projection; route every `owner_id` / `project_id` lookup through `SourceRegistry` band-offset conversion with null guards.

### W1.3 — `[P1]` `0015_full_parse_3nf_attributes.sql` Constraints & Null Definition Labels
- **Location:** `runtime/MostaqlK.Runtime/Infrastructure/Database/Migrations/0015_full_parse_3nf_attributes.sql:19-62`; `ProjectRepository.cs:590-640`.
- **Defects:**
  - `project_attributes` and `owner_attributes` lack `FOREIGN KEY (source_id, attribute_key) REFERENCES source_attribute_definitions(...)` (or explicit `CHECK (ordinal >= 0)`), and duplicate `section`/`value_kind`/`unit` columns already owned by `source_attribute_definitions`.
  - Writers insert `NULL` into `source_attribute_definitions.label`, leaving UI schema sections without human-readable titles.
- **Fix:** Add `CHECK (ordinal >= 0)` and FK/trigger consistency against `source_attribute_definitions` (normalizing `section`/`value_kind`/`unit` or documenting intentional snapshot semantics if upstream kind can drift); populate localized non-null `label` values from source attribute catalogs.

### W1.4 — `[P1]` `BronzeSilverCoordinator` Error Handling, Connection Isolation & Re-Projection Completeness
- **Location:** `runtime/MostaqlK.Runtime/Infrastructure/Database/Medallion/BronzeSilverCoordinator.cs` (verify exact lines in file).
- **Defects:** Lets raw `SqliteException` escape `Result<T>` boundaries; risks concurrent transactions on an actively streaming reader connection; mutates caller timestamps outside projectors; omits summary rows and bidder collections during offline re-projection; leaves stale child rows when an enriched re-crawl legitimately returns empty skills/attachments/bidders.
- **Fix:** Catch `SqliteException` (`when (ex is not OperationCanceledException)`) returning `Result<T>.Err(DatabaseErrors.*)` with `[ErrorOutcome]`; buffer/page Bronze reads separately from Silver write transactions; keep timestamp assignment inside projectors; re-project summaries and bidder collections; reconcile child tables to delete removed rows when an enrichment explicitly supplies an empty collection.

### W1.5 — `[P1]` Per-Source Bronze Store, Schema & Projector Defects + OCP Self-Registration
- **Locations:** `sources/MostaqlK.Sources.{Mostaql,Nafezly,Upwork,Elharefa}/{*Module.cs, Persistence/*}`; `apps/admin/src/MostaqlK.Admin/Persistence/AdminDatabaseMigrator.cs:15-24`.
- **Defects & Fixes:**
  1. **OCP Self-Registration:** `*Module.cs` files do not register their own Bronze `ISchemaModule`, `IBronzeStore`, and `ISilverProjector`, forcing every host (`MauiProgram.cs`, `Admin/Program.cs`, `MedallionReprojectCli.cs`) to hardcode concrete types. Move registration into each `ISourceModule` extension; ensure `AdminDatabaseMigrator.Modules` includes all active Bronze schema modules plus `AdminFeatureFlagSchemaModule` and `AdminEntitlementSchemaModule`!
  2. **Mostaql & Nafezly Bronze:** Restore source-owned canonical URL validation triggers (retired from Core in `0016`), add `ON DELETE CASCADE` on child tables, add `CHECK (col IN (0, 1))` on integer booleans, remove volatile timestamps from payload hashes (which broke idempotent change detection), complete `MostaqlProjector` shape/budget/duration/identity derivations, add historical backfill paths, and add `[ErrorOutcome]` tags.
  3. **Upwork Bronze (`UpworkBronzeStore.cs` vs `UpworkNuxtJobDetails.cs`):** Both compute owner hash differently, and signed FNV-1a returning `0` throws inside `OwnerId` (`PositiveLong`). Extract ONE shared single-origin helper in `Upwork` (or `Foundation`) mapping `0 -> 1` and removing mutable timestamps from payload hashes.
  4. **Elharefa Bronze (`ElharefaBronzeStore.cs:237-255`):** Line 240 nulls `currency_code` in Bronze whenever `details.BudgetCurrency` is null (e.g., `0/0` unset budgets!) — Bronze must preserve raw upstream `currency_code` losslessly (only Silver nulls `budget_currency` for non-numeric shapes!). Fix attribute key mismatches for `total_proposals`, `owner_country`, and asset byte size between `ElharefaJson` and `ElharefaBronzeStore`; add integer-enum lookup tables, `ON DELETE CASCADE`, state `CHECK`s, and legacy backfill.

### W1.6 — `[P1]` Admin DuckDB / SQL Analytics Anti-Aggregate-Poisoning & `RepositoryOwnershipGate`
- **Locations:** `apps/admin/src/MostaqlK.Admin/Analytics/{DashboardPageReader.cs:120-210+, DuckDbAnalyticsProjection*.cs, ProjectionFactMapper.cs}`; `apps/admin/src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs`; `apps/admin/tools/ParserTests/RepositoryOwnershipGate.cs`.
- **Defects & Fixes:**
  1. Filter budget aggregates (`AVG`, `MEDIAN`, `SUM`, bands) strictly by `budget_shape IN ('exact', 'range', 'hourly_range')` and **separate `hourly_range` rates from fixed project budgets**!
  2. Partition/group budget medians and sums by `budget_currency` (never aggregate USD + EGP + SAR together).
  3. Fix `CASE` budget-band classification so `NULL` budgets land in `'unset'`/`'unknown'` rather than falling into the top tier, and display `Placeholder.Unknown` (`"—"`) instead of coercing null medians to `0`.
  4. Stop historical snapshot projection rebuilds from joining mutable current `projects` attributes (prevents later edits from retroactively corrupting immutable snapshots).
  5. Stop `AdminIngestionStore` from re-parsing raw budget strings when structured Medallion shape/bounds/currency exist, and stop writing `bronze_synced_at_utc` outside projectors.
  6. Add v15/v16 tables (`project_attributes`, `owner_attributes`, `source_attribute_definitions`, `user_bids`, Bronze tables) to `RepositoryOwnershipGate.cs`.

---

## 4. Wave 2 — Transport Tiers Plugin & Ladder Closure (`transport-tiers-plugin-plan.md`)

> Note: `transport-tiers-plugin-plan.md:3` wrongly claims `Status: COMPLETE`. All 23 findings below are verified against `canary-all @ df18fa2`.

### W2.1 — `[P0]` Five Critical Runtime & Security Blockers
1. **Unconditional `ArgumentOutOfRangeException` on `TR-004` / Zero-Attempt Exhaustion:** `runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/SourceTransportPipeline.cs:122-128, 539-540`; `packages/MostaqlK.Types/Brands/TransportBrands.cs:565-578`. `TransportCostUnits` wraps `PositiveInt`, so `From(0)` always throws. **Fix:** Add Tier-2 `SpentTransportCost` (`NonNegativeInt`, `Zero`) for `TransportAuditTrail.SpentCost`, update `PublicAPI.Unshipped.txt` & `TYPES_CATALOG.md`, and test `TR-004` through `SourceTransportPipeline.SendAsync`.
2. **`TransportStateSchemaModule` Missing on Desktop & Mobile:** `apps/desktop/MauiProgram.cs:179-190` and `apps/mobile/MauiProgram.cs:163-173` omit `new TransportStateSchemaModule()` even though both register `SqliteTransportLadderStateStore`. Every hysteresis read/write fails with `no such table: source_transport_state`. **Fix:** Register `TransportStateSchemaModule` on both hosts and add a `ParserTests` gate enforcing this invariant.
3. **Android / iOS / MacCatalyst `AllowAutoRedirect = true` SSRF Bypass:** `apps/mobile/MauiProgram.cs:207-213`, `apps/desktop/MauiProgram.cs:220-222`, `HandlerBackedCffiHttpEngine.cs:66-70`. Native `AndroidMessageHandler` and `NSUrlSessionHandler` follow redirects by default, bypassing `sec.public_ip_only`, `sec.no_downgrade`, `sec.approved_uri`, `sec.max_redirects`, cookie stripping, and per-hop rate gates. **Fix:** Set `{ AllowAutoRedirect = false, UseCookies = false }` on `AndroidMessageHandler` and `{ AllowAutoRedirect = false }` (plus `DisableCaching = true`) on `NSUrlSessionHandler`; add a raw `302` contract test.
4. **iOS & MacCatalyst `Cffi` Dead-on-Arrival (`ChromeLatest` Rejected with `TR-006`):** `NafezlySource.cs:102-105`, `UpworkSource.cs:97-100`, `CffiTransportPlugin.cs:24-25`, `HandlerBackedCffiHttpEngine.cs:56-62`. On iOS/MacCatalyst, `HandlerBackedCffiHttpEngine` only advertises `[SafariIos]`, rejecting `ChromeLatest`. **Fix:** In `CffiTransportPlugin`, use `preferredProfile` only if in `engine.SupportedProfiles`, else fall back to `engine.SupportedProfiles[0]` with a structured diagnostic mark (and test Safari-only engine with `ChromeLatest`).
5. **`HttpUrl.From` Crash on Non-HTTP URLs / Redirects (`file://`, `ftp://`, `javascript:`):** `SourceTransportPipeline.cs:259,369,400,407,414,421,441,456,572,581,584`; `TransportErrors.cs:60`. **Fix:** Accept `NonEmptyString rawTarget` in `TransportErrors.SecurityViolation` so unparseable/non-HTTP URLs return `Exhausted` + `TR-007` without throwing; add Ring-2 tests for `file:///etc/passwd`.

### W2.2 — `[P1]` `LoxifiCffiHttpEngine`, `HandlerBackedCffiHttpEngine` & `TransportPluginRegistry` Defects
- **Locations:** `apps/admin/src/MostaqlK.Admin/Infrastructure/LoxifiCffiHttpEngine.cs:49-67, 92-126, 154-207`; `apps/desktop/Platforms/Windows/LoxifiCffiHttpEngine.cs:51-69, 94-128, 156-209`; `HandlerBackedCffiHttpEngine.cs:73-81, 94`; `TransportPluginRegistry.cs:22-23, 82-107`.
- **Fixes:**
  1. Filter `NativeLibraryRelativePaths` by current OS/arch (`OperatingSystem.IsLinux()`/`IsWindows()` + `RuntimeInformation.ProcessArchitecture`) so stray cross-OS NuGet binaries don't fake `IsAvailable = true`.
  2. Guard `GetClientAsync` inside `try/catch`, check `_available`, replace unsafe `Dictionary` with `ConcurrentDictionary`.
  3. Pass `timeoutCts.Token` (not outer `cancellationToken`) and `request.Url` (not `response.RequestMessage?.RequestUri ?? ""`) into `ReadBoundedAsync` on BOTH `LoxifiCffiHttpEngine` and `HandlerBackedCffiHttpEngine`; pre-check `ContentLength`.
  4. Attach `message.Content` **before** the header loop and route content headers (`Content-Type`, etc.) to `message.Content.Headers` on both engines.
  5. Deduplicate the verbatim 220-line `LoxifiCffiHttpEngine` copy where topology permits.
  6. Make `TransportPluginRegistry` caches `ConcurrentDictionary<..., Lazy<ITransportPlugin>>` and implement `IDisposable` on `RequestsTransportPlugin` and `TransportPluginRegistry`.

### W2.3 — `[P1]` `PlaywrightElharefaBrowserFallback` Bypasses Ladder-A Guards
- **Locations:** `apps/admin/src/MostaqlK.Admin/Infrastructure/PlaywrightElharefaBrowserFallback.cs:31, 47-103`; `sources/MostaqlK.Sources.Elharefa/ElharefaSourceServices.cs:56-65, 189-198`; `TransportVendorImportWallGate.cs:26-29`; `docs/decisions/transport-tiers-plugin-architecture.md:156`.
- **Fix (Decision D3 — Approved):** Re-architect `PlaywrightElharefaBrowserFallback` as an `ISourceTransportContribution` (`TransportTier.Custom`) running strictly inside `SourceTransportPipeline` so Ladder-A SSRF/same-site/rate/size guards cannot be bypassed (preserving ADR §6). Skip fallback invocation on terminal errors (`TR-007`, `404`, `429`), and update `plugin-architecture.md` §4 and `TransportVendorImportWallGate.cs` accordingly.

### W2.4 — `[P1]` `transport-ladder-rules.json` SSOT Drift, `HttpFailurePolicy` 3-Tier Matrix & Runtime Guarantees
- **JSON vs C# Drift:** `docs/architecture/transport-ladder-rules.json:69-73` omits `signal == null` on `start.probe_requests`, `start.requests`, and `start.stay_cffi`, shadowing `win.clean` (p19) for real `active_tier` values (`TransportLadderDecider.cs:90-98`). **Fix:** Add `signal == null` / `phase` predicate and a Ring-1 parity test loading `transport-ladder-rules.json` directly against `TransportLadderDecider`.
- **3-Tier HTTP Retry Matrix:** `capabilities/MostaqlK.Capabilities/Core/Business/HttpFailurePolicy.cs:34-47, 58-108`; `SourceTransportPipeline.cs:341`; `EnrichmentWorker.cs:387-393`; `apps/admin/src/MostaqlK.Admin/{Ingestion/IngestionProcessor.cs:193, Services/PipelineCoordinator.cs:731, Services/SavedQueryPoller.cs:140}`. **Fix:** Map `TR-007` & `TR-008` → `SecurityViolation`, `TR-004` → terminal, `408|421|425` → retriable, `501` → non-retriable `ClientError4xx`; treat non-empty `Idempotency-Key` header as idempotent in `SourceTransportPipeline.cs:341`; mark `TR-004`/`TR-005`/`TR-008` terminal in `EnrichmentWorker.IsTerminalTransportError`; migrate all 3 Admin callers from legacy `Classify` (which conflates `403` with `429`) to `ClassifyTransport`.
- **Missing Ladder-B Runtime Guarantees:** `SourceTransportPipeline.cs:185-186, 205-239, 314, 323-336, 387, 451-471`; `SqliteTransportLadderStateStore.cs:27-30, 85, 106, 146, 238-252`. **Fix:** Add exponential backoff + Bugfree jitter (honoring `Retry-After` on 503) before `RetrySameRung`; add sliding-window 10% retry budget; emit `Meter("MostaqlK.Transport")` `Counter<long>("transport_escalation_total")` tagged `{source, from, to, reason}`; sniff Cloudflare `"Just a moment..."` / `503` JS interstitials; wire `EscalationThreshold` (counting `403` blocks, not `WafTokenRequired`, with `BaseCooldown..MaxCooldown` backoff); wrap `plugin.SendAsync` in `try/catch` (`when (ex is not OperationCanceledException)`); eliminate duplicate DNS lookup / hardcoded `TlsDowngradeBlocked`/`RedirectCount`/`BodyBytes`; serialize SQLite writes through `DbWriteContext`; reconcile `ResetAsync` (`DELETE`) vs `PreviewResetAsync`.
- **Stale WAF Token Trap:** `MostaqlFetcher.cs:222, 240`; `SourceWafTokenBridge.cs:45`; `MostaqlWafTokenProvider.cs:100-105`. **Fix:** Add `Invalidate()` / `forceRefresh: PlainBool` so a rejected warm cached token triggers a fresh mint instead of retrying the dead token for 300s.

### W2.5 — `[P1/P2]` `TransportsApiModule`, Standards, Typing & Test Closure
- **`TransportsApiModule.cs:54, 152, 163-175, 335, 354, 360-409`:** Deserialize into typed DTO with `JsonUnmappedMemberHandling.Disallow` so wrong-typed `{"validateOnly": "true"}` returns `400` instead of executing a real reset; enforce `MaxMutatingBodyBytes` while streaming chunked bodies; expose recent escalation metrics on `GET /api/v1/admin/transports`; add `[ErrorOutcome]` + Warning logs on `SafeReleaseAsync`/`SafeAuditFailureAsync`.
- **Error/Display/Bugfree/Typing:** Replace inline `new DomainError("TP-001", ...)` (`SourceTransportPipeline.cs:567-570`) with `TransportErrors.BudgetExhausted(...)`; pass `descriptor.DisplayNameAr` (not `"site"`) into `TR-005` (`:584`) and adjust terminal `TR-005` `FixMessage`; switch `TransportErrors.ResponseTooLarge` to `ByteSize`, `ISurfaceConfigEnvelope.AllowedTransportTiers` to `IReadOnlySet<TransportTier>`, `SqliteTransportLadderStateStore` ctor to `EscalationThreshold`; extract single-origin `RetryAfterParser` (injecting `TimeProvider` + jitter) and `HttpContentLimits.MaximumHtmlBytes` into `Foundation`; update all 4 sources' `User-Agent` to Chrome 131 matching `sec-ch-ua`; lazily allocate legacy `_httpClient` and validate URL before loading cookies; add `Capabilities/Core/Transport/` to `TypingTiersGate`; reconcile `TYPES_CATALOG.md` (`TryFrom`/`ParseOrDefault`) & `TransportAuditTrail` fields (`MatchedCount`/`SpentMs`/`FactsHash`); optionally clamp `ProbeEngine.cs` redirects (`AllowAutoRedirect = false`).
- **Missing Tests (Ring 1–3):** Add in-tier shuffle determinism + mutation checks + JSON parity test (`TransportLadderDeciderTests`); restart-before-cooldown test (`TransportAutoEscalationE2ETests`); `TR-004`/`TR-008`/`500`/`502`/`504` idempotency/`408`/`421`/`425`/`501` (`TransportPipelineContractTests`); create `UpworkFetcherPipelineTests.cs`; add BOPLA, wrong-type `validateOnly`, chunked 413, and `Cache-Control` assertions (`TransportsApiModuleTests`).

---

## 5. Wave 3 — FF × FC Platform Matrix Closure (`ff-fc-platform-matrix-plan.md`)

### W3.1 — `[P0]` Seed `ff_definitions` & Persist Admin Flag Evaluation in SQLite
- **Locations:** `apps/admin/src/MostaqlK.Admin/Persistence/AdminFeatureFlagSchemaModule.cs:1-110`; `SqliteFeatureFlagRepository.cs`; `apps/admin/src/MostaqlK.Admin/Program.cs`.
- **Defect:** `ff_definitions` is created empty with zero startup seed logic across the repo; Admin's runtime `IFeatureFlagEvaluator` reads ephemeral settings rather than SQLite + `LocalFlagSnapshotCache`, so overrides reset on restart and fresh DBs return empty snapshots.
- **Fix:** Seed all 17 catalog flags idempotently at startup (without clobbering operator-mutated `status`/`safe_default`/`row_version`), and back Admin's `IFeatureFlagEvaluator` with SQLite + `LocalFlagSnapshotCache` wired to `IAuthorityBus`.

### W3.2 — `[P0]` `FlagRuleEngine` Negative Rules, Draft Isolation & `FlagsApiModule` Defects
- **Locations:** `packages/MostaqlK.Foundation/Core/FeatureFlags/FlagRuleEngine.cs:87-100`; `apps/admin/src/MostaqlK.Admin/Api/Platform/FlagsApiModule.cs:58-140+`.
- **Defects & Fixes:**
  1. `FlagRuleEngine.EvaluateRules` (`:96-99`) hardcodes `PlainBool.True` on rule match — it cannot return `false` for an explicit negative rule overriding a `SafeDefault = true` flag. Update rule matching/return shape to honor the rule's target outcome (or `Enabled` semantics) with unit tests.
  2. Filter `FlagStatus.Draft` and `FlagStatus.Retired` out of consumer snapshots & consumer ETag hashes (tombstone retired ops flags; never let `Draft` evaluate `true` via targeting rules).
  3. Read `source` and `capability` query params in `FlagsApiModule.TryReadContext` so targeting rules match correctly.
  4. Include `row_version` and `status` in Admin ETag hash (closing stale `If-Match` bypass); stop using `COALESCE` on PATCH so nullable fields (`cleanup_ticket`, `parent_key`) can be cleared; validate JSON token types safely (no 500s); map unknown-flag FK errors to `404` (not `503`); scope override bus events by `(surface, channel, environment, source)`; include affected sources in blast-radius preview; exclude `OperationCanceledException` from catches.

### W3.3 — `[P0]` `CapabilityEvaluator` Top-Down Ancestor Ceiling & Surface APIs
- **Locations:** `capabilities/MostaqlK.Capabilities/Core/Capabilities/CapabilityEvaluator.cs:81-160+`; `SourceCapabilityManifest.cs:1-157`; `apps/admin/src/MostaqlK.Admin/Api/Platform/SourcesApiModule.cs`; `apps/admin/src/MostaqlK.Admin/Analytics/DashboardPageReader.cs` (`ReadFreelancersAsync`, `ReadClientsAsync`).
- **Fixes:**
  1. Enforce top-down ancestor ceiling in `SourceCapabilityManifest.Resolve` / `CapabilityEvaluator`: an `Unavailable` (or disabled-by-flag) parent MUST cap every descendant (children can never widen a blocked ancestor), and `Partial` availability must never promote to `Full`.
  2. Route `SourcesApiModule` through `CapabilityEvaluator.EvaluateEffective` + `LexiconResolver` honoring `Accept-Language` and returning neutral multi-source terms without dropping `Plural`/`Reason`.
  3. Wire `CapabilityEvaluator` into `DashboardPageReader.{ReadFreelancersAsync,ReadClientsAsync}` so unsupported capabilities return honest unavailable envelopes instead of empty states, and stop `PlatformContracts` from filtering out `Partial` capabilities.

### W3.4 — `[P1]` Cache, Fail-Closed Mobile, Ingestion/Fallback Bypasses, Channel Cookies & Catalog Sync
- **`LocalFlagSnapshotCache.cs`:** Guard `TimeSpan.MaxValue + grace` overflow, filter `OperationCanceledException`, log `Warning+` on stale fallback, reject non-positive TTLs, fix conditional `If-None-Match` handling.
- **`SettingsFlagEvaluator`:** Normalize hyphens in source IDs, invalidate cached source snapshots on authority-bus changes, fail loud on unregistered keys in Development.
- **Fail-Closed Mobile Background Controllers:** Fix all 5 (`AndroidBackgroundPollController`, `IosBackgroundPollController`, `PollJobService`, `PollForegroundService`, `BoundedBackgroundCycle`) so `facade == null` returns **`false`** (fail-closed kill-switch), never `true`.
- **Bypass Closures:** Gate `AdminIngestionStore` bidder persistence behind `core.bid_history` flag; route `PlaywrightElharefaBrowserFallback` through Domain Facade; remove `LegacyDefaultSource` startup crash coupling from `SourcePipelineOrchestrator` & `GlobalAppStatusService`.
- **Channel Isolation:** Suffix Admin auth cookies via `ChannelIdentity` (`apps/admin/src/MostaqlK.Admin/Program.cs`); verify `apps/web/src/lib/session/action-flash.ts` channel suffixing.
- **Telegram Remote Flags:** Load `.env` `MOSTAQLK_FF_*` into flag overrides (not process-only env), consume remote snapshot cache (`GET /api/v1/flags/evaluate`), and ensure `ops.telegram.enabled = false` halts `FeedSyncService` and utility commands.
- **Catalog & Wire Parity:** Add missing cleanup tickets for `RelSourcesMostaql`/`RelSourcesNafezly` and resolve colliding ticket ID on `RelSourcesElharefa` in `MostaqlKFlags.cs`; align wire spellings (`rolling_out` vs `rolling-out`, `soft_gate` vs `soft-gate`); reconcile `FF-001..008`/`FC-001..007` with `docs/architecture/error-architecture.md`; retire legacy `SourceCapabilities`/`PlatformEnablement` dead couplings and Arabic literal matching in `ProjectCardViewModel.cs`.
- **Gates:** Deepen `FeatureFlagGate` and `CapabilityAndLexiconGate` to check metadata parity (status, tickets, review dates) and scan `Elharefa`, `apps/telegram`, and Razor pages (`Access.razor`).

---

## 6. Wave 4 — Multi-Soul Access Vessel & 6-Layer Config Bounds Closure (`ff-fc-access-vessel-followup-plan.md`)

> Verified complete report from Subagent #7 (23 findings across `canary-all @ df18fa2`).

### W4.1 — `[P0]` Five Critical Security, Crash, Bypass & Corruption Bugs
1. **`EntitlementPlanSoul` Fails Open When `EntitlementSnapshot` Is Null:** `capabilities/MostaqlK.Capabilities/Core/Access/AccessSouls.cs:168-174`. Check `_policy.RequirementFor(context.Feature)` **first**; if required and `context.Entitlement is null`, return `AccessRequiresUpgrade` (never `SoulStepOutcome.Pass`!). Also make `SourceCapabilitySoul:136` default arm throw `ArgumentOutOfRangeException` instead of failing open, and update `FeatureFlagSoul:41` to call `_flags.Evaluate(key)` retaining `Origin`/`MatchedRuleId`.
2. **`Retry-After` Header Set After Body Write (Kestrel Crash):** `apps/admin/src/MostaqlK.Admin/Api/Platform/AccessHttpProblemMapper.cs:30-43`. Move `http.Response.Headers[V1ApiRoutes.Headers.RetryAfter]` assignment **above** `await PlatformApiProblemMapper.WriteAsync(http, problem)`.
3. **`AccessApiModule` Cross-Tenant Idempotency Leak, BOLA & Incomplete Ladder:** `apps/admin/src/MostaqlK.Admin/Api/Platform/AccessApiModule.cs:36, 43-46, 230-292, 399-414, 479-492, 553-580, 601-606, 665-682, 745-749, 851-865`.
   - Remove the duplicate manual idempotency state machine (`CallerId = "admin"` collides across tenants!) — rely solely on `IdempotencyMiddleware` for consumer mutations.
   - Pin `RecordUpgradeIntentAsync` subject to `consumer.ConsumerId.ToString()` (closing BOLA at line `274`).
   - Wire all 6 souls (Tier 10/20/30/40/50/60) + `EffectiveConfigResolver` + `SourceRegistry` into `AccessApiModule` (making `Hidden` 404, `QuotaExceeded` 429, and `?includeBounds=true` 6-layer effective bounds real).
   - Scope `DeletePlanBoundAsync(planId, boundId)` by `plan_id`.
   - Reject malformed `If-Match` with `412`/`400` (never return `null` to bypass optimistic concurrency).
   - Replace throwing `JsonNode.GetValue<T>()` outside `try` with safe `TryGetValue<T>` helpers; add `Idempotency-Key` on Admin mutations; filter `OperationCanceledException`.
4. **Live Settings & Request-Gate Bypasses of `EffectiveConfigResolver`:**
   - Register `EffectiveConfigResolver` in DI in `apps/desktop/MauiProgram.cs` and `apps/mobile/MauiProgram.cs`.
   - Route `SettingsViewModel.cs:1407-1473`, `MorePage.cs:776-838` (remove hardcoded `1..5` parallel & raw `descriptor.MaxRequestsPerMinute`), `SourceRequestGateBootstrap.cs:19-23` (Elharefa default `20` > Mobile max `10`!), `SourcePipelineOrchestrator.cs:125`, `BoundedBackgroundCycle.cs:81`, and `JobRegistry.cs:108` through `EffectiveConfigResolver.Resolve(...)`.
   - Make `boundsResolver` non-optional in `SourcePipelineFactory` and `SourceRuntimeCollection` (remove redundant `SourceRuntime.cs:620`).
5. **`LocalEntitlementSnapshotCache` Cross-Subject Leak, Infinite Grace Reset & File Destruction:** `runtime/MostaqlK.Runtime/Features/Access/LocalEntitlementSnapshotCache.cs:105, 118, 122-128, 158, 160, 185-192, 305`. Pass subject-filtered `entitlement`/`quota` (not `pair?.Entitlement`/`pair?.Quota`) into `WithinGrace`; persist `RefreshedAtUtc` inside `SnapshotFileDto`; preserve corrupt JSON files untouched instead of overwriting them on refresh; filter `OperationCanceledException` and log `Warning+`; only emit `AccessSnapshotUpdated` on actual change.

### W4.2 — `[P1]` Scoped `plan_config_bounds`, `upgrade_message`, Multi-Axis `SettingsCatalog` & `Access.razor`
- **Scoped Plan Bounds & Upgrade Metadata:** `Snapshots.cs:17-22`; `IConfigBoundsContributor.cs:49-56`; `SqliteEntitlementRepository.cs:102, 119-122, 674-716`. Upgrade `EntitlementSnapshot` to carry `(SettingKey, FeatureSurface?, SourceId?, NumericBound, PlanTierId? RequiredPlan, UpgradeActionKey?, NonEmptyString? Message)`, remove `WHERE surface IS NULL AND source_id IS NULL` filter in `LoadConfigBounds`, propagate `e.upgrade_message` from `RequirementFor`, and wire `Entitlement` into `SourcePipelineFactory.cs:160` & `SourceRuntime.cs:640` (per Decision D6).
- **Channel/Env Bounds & `SettingsCatalog`:** `ConfigBoundsComposition.cs:28` (accept optional channel/env bound rows); `SettingsCatalog.cs:24-174` (fold bounds); `SettingsCatalog.Builtin.cs:90, 230` (replace old `IntMin` Arabic error strings with `IntRange` `بين {0} و {1}`).
- **`apps/admin/src/MostaqlK.Admin/Pages/Access.razor:56, 86-90, 95, 135, 228, 239, 250-252, 353-355, 386-394, 396-476, 526-528`:** Delete 3 stray `}` after Razor comments (`:95,135,239`); fix `SelectPlanAsync` to read `_detail` **after** awaiting `GetPlanAsync` (including `_planRank`/`_planActive`); fix placeholder `"sources.max_requests_per_minute"` → `"settings_max_requests_per_minute"`; wire all 6 souls + direction selector + `EvaluatedConstraints` breakdown into live preview; add `expired` status; wrap mutations in `try/catch` + `RowVersion` concurrency + `IAdminAuditService.RecordAsync`.

### W4.3 — `[P1/P2]` Cross-Surface UI Mounting, `IAccessUpgradeHandler`, Dunet `.Match(...)` & Tests
- **Mount Orphaned Components (Decision D6 — Approved):** Implement `DesktopAccessUpgradeHandler` (modal dialog) and `MobileAccessUpgradeHandler` (`Plugin.Maui.BottomSheet` paywall sheet); replace no-op `flagResolver: _ => null` in `Desktop/MauiProgram.cs:259-262` and `Mobile/MauiProgram.cs:246-249` with real Tier 10/30/40 souls now, deferring HTTP billing/financial sync until the billing backend ships; wire `AccessGateView` and `ClampProvenanceBadge` into Settings/`MorePage` and gated features; wire `AccessGate.razor` & `TelegramAccessRenderer` (`BotCallbackKind.Upgrade`).
- **Fix Component Defects:** `AccessGateView.cs:94, 147, 162-176, 184, 198, 207, 297` (add `UpgradeButton` to `BlurredOverlay`, replace `async void` / `_ = ...` with fault-logged async helpers, use `SetDynamicResource`, localize `PolicyCode`/`Remediation` and fix quota `"المقاس"` + BiDi timestamps); `ClampProvenanceBadge.cs:98` (fault-logged async helper + `SetDynamicResource`); `AccessGate.razor:35-66` (conditional `@ChildContent`, LockedBadge CTA, Arabic copy); `ITelegramCopyPack.cs:154-165, 230-241` (`TelegramHtmlEscaper.Escape` all interpolated tokens!).
- **Dunet `.Match(...)` & Typing/Error Alignment:** Replace `switch` + `_ => throw` with Dunet `.Match(...)` across all 5 interpreters (`AccessGateView`, `ClampProvenanceBadge`, `TelegramAccessRenderer`, `AccessHttpProblemMapper`, `AccessGate.razor`); localize `AccessErrors.cs` Arabic `ExternalMessage` + `FixMessage` + `Exception? cause` and emit `ACC-002`/`ACC-007` in cache; add `Foundation/Core/{Access,Configuration}` & `Capabilities/Core/{Access,ConfigBounds}` to `TypingTiersGate.cs:137-168`; align `AccessVerdict` symbol names and `FeatureFacades`/`MobileFlags`/`TelegramFlags` helpers.
- **Tests:** Add `null` entitlement commercial-feature test (`AccessPipelineTests`); `Upwork`, `Elharefa`, `Telegram` `0..0`, `HigherIsSafer`, and tampered-5000 `SourcePipelineFactory` E2E (`EffectiveConfigResolverTests`); real `AccessGateView`/bUnit tests (`AccessGateBehaviorTests`); mount `IdempotencyMiddleware` and test `404`/`429`+`Retry-After`/`403`/`422`/`501`, cross-consumer idempotency, hostile JSON types, and cross-plan delete (`AccessApiTests`).

---

## 7. Wave 5 — Telegram Bot & Platform API v1 Closure (`telegram-bot-plan.md`)

### W5.1 — `[P0]` Platform API Correctness & Security Stoppers
1. **`CrockfordBase32Id` Corrupts ~8.1% (`3/37`) of Valid IDs:** `packages/MostaqlK.Foundation/Core/Primitives/CrockfordBase32Id.cs:65, 114-138`. `Normalize()` runs `I/L -> 1` and `O -> 0` over **all 13 characters**, corrupting valid Mod-37 checksum characters `I`, `L`, and `O` at index 12! **Fix:** Normalize `I/L -> 1`, `O -> 0` ONLY on the 12-char payload; only trim + uppercase index 12 (checksum). Add an exhaustive round-trip unit test covering all 37 checksum remainders (`0..36`).
2. **SQLite `TEXT` Numeric Filters, Timestamp Precision & Query Parsing:** `apps/admin/src/MostaqlK.Admin/Api/Platform/PlatformFeedStore.cs` & `FilterQueryParser.cs`. Bind numeric/decimal budget filters as `double`/`REAL` (not `TEXT` — fixes inverted/empty range filters); normalize ISO-8601 filter timestamps to canonical UTC `"O"`; normalize Eastern Arabic digits via `ToAsciiDigits`; handle operators without whitespace; split field masks respecting backtick-quoted keys with dots/commas; enforce NFC across all free-text params; reject duplicate query parameters (HPP).
3. **`IdempotencyMiddleware` Permanent Lockout & Outage Handling:** `apps/admin/src/MostaqlK.Admin/Api/Platform/IdempotencyMiddleware.cs:85-126`. **Fix:** Wrap `_next(context)` in `catch` calling `ReleaseIdempotencyKeyAsync` before rethrow (prevents permanent `"in_progress"` 409 lockouts); purge/replace expired rows before `INSERT` (prevents PK lockouts); map store outages to `503` Problem Details; validate cryptographic key entropy/format; preserve replay headers (`Content-Type`, etc.); cover Admin mutating routes.
4. **Auth Signature Verification, Key Splitting, Crypto Random & Health Leaks:** `apps/admin/src/MostaqlK.Admin/Program.cs:416`; `ApiConsumerStore.cs`; `DashboardEndpoints.cs`. **Fix:** Wire real HMAC/RFC-9421 `IRequestSignatureVerifier` (replacing `NoOpRequestSignatureVerifier`); fix `ApiConsumerStore` key parsing when IDs/secrets contain `_`; sanitize unauthenticated health endpoints (never leak raw SQLite exceptions); replace `Random.Shared` with `RandomNumberGenerator` for opaque/security IDs; fix kill-switch path filter so disabling external consumer API doesn't block Admin UI; route `DashboardEndpoints` through `PlatformApiProblemMapper`.
5. **Cursor TTL Expiry Halt & Kill-Switch Data Destruction:** `EncryptedPageTokenService.cs`; `apps/telegram/Application/FeedSyncService.cs:70-156`. **Fix:** Inject `TimeProvider` and ensure cursor TTL >= max poll interval; persist updated token cleanly on empty/final pages; reset cursor on expired-token `400` rather than halting forever; **never wipe local subscriber datasets** on transient 404/kill-switch responses.

### W5.2 — `[P0/P1]` Telegram Bot Delivery, State Machine, Client & Display Fixes
- **`DeliveryWorkerService.cs` + `SqliteBotStores.cs`:**
  - Call `MarkBlockedAsync` on Telegram `403 Forbidden` (currently **0 production callers** — blocked users spin forever!).
  - Add per-chat 1 msg/sec pacing alongside global rate limit; attach inline URL button to project cards.
  - Route writes through `DbWriteContext` + atomic SQLite transactions (enqueue + cursor save atomic; `ClaimDue` validates `rowsAffected` and returns post-increment attempt count).
  - Inject `TimeProvider` (replacing `DateTimeOffset.UtcNow` at `SqliteBotStores.cs:191, 239`); replace bare `DateTimeOffset.TryParse` (`SqliteBotStores.cs:425`) with `CanonicalTimestamp.TryParse*`; sanitize skill FK upserts.
- **`OnboardingStateMachine.cs` & `BotCommandService.cs`:**
  - Fix incomplete language switch (`103-107`) and resolve response copy using the **new** language pack; fix dead cancel-callback branch; paginate category picker (prevent Telegram inline-keyboard button cap failures); display localized names (not raw wire IDs) on prefs review.
  - Handle `BotCallbackKind.Upgrade` via `PlatformApiHttpClient.RecordUpgradeIntentAsync` + `TelegramAccessRenderer`.
  - Log oversized callback drops, guard update-id narrowing casts, and add `[ErrorOutcome]` to `BotCommandService.cs:283, 298` and `TelegramBotAdapter.cs:96`.
- **`PlatformApiHttpClient.cs`:** Stop truncating encrypted page tokens; preserve `CurrencyPlacement` & `ProposalCountText` in `ToCachedProject` and `SourceDisplayName`/`DisplayNameEn`/lexicon on source descriptors; send `Idempotency-Key` on mutations; honor `ETag`/`If-None-Match` (`304 Not Modified` = cache hit, not error); add multi-tier retry + `429 Retry-After` + jitter; preserve `Exception` in `DomainError.Cause`; add `EvaluateAccessAsync` & `RecordUpgradeIntentAsync`; don't cache empty sources for 5 min after startup fetch failure.
- **`TelegramMessageFormatter.cs:19, 195-217`, `SentenceExcerptExtractor.cs`, `ITelegramCopyPack.cs`:** Honor `SourceDescriptorDto.CurrencyPlacement` (`Prefix` vs `Suffix`); render `BudgetMax` when `BudgetMin` is null; populate `SourceDisplayName` during delivery; escape ALL dynamic tokens & URLs with `TelegramHtmlEscaper.Escape`; reuse `BudgetFormatter`, `TextTruncator`, and `Placeholder.Unknown` (no local `const string Placeholder = "—"`) per W8.5; integrate `LexiconResolver` & `LanguageDictionaryService` (pluralization); fix word/surrogate-pair boundary truncation, missing ellipsis, and ASCII `?` sentence terminator; render Medallion v16 honest labels (`unset`/`auth_gated`/`anonymous`/`bucket`).
- **Cross-App Reuse Alignment (Decision D5 — W8.5):** Reuse `MostaqlK.Types` Brands & Medallion v16 shapes inside `CachedProject`/`SourceDescriptorDto` (aligned with `Capabilities/Models/ProjectSummary.cs`), compose `PlatformApiResult<T>`/`TelegramTransportResult<T>` over `Foundation/Core/Result.cs`, reuse `Foundation/Core/Shorthands/Jitter.cs` inside `DeliverySchedulerPolicy`, move `ITelegramCopyPack.cs` to `Localization/` and `SubscriberStateCodec.cs` to `Infrastructure/Persistence/`.

### W5.3 — `[P1/P2]` Platform API Contract, OpenAPI 3.1 & Hostile/E2E Tests
- Reconcile `apps/admin/src/MostaqlK.Admin/Api/Contracts/` OpenAPI 3.1 spec (replace OpenAPI 3.0 `nullable: true` with JSON Schema `type: [..., "null"]`, fix `allOf` + `additionalProperties: false`, add `canonicalUrlPattern`, Medallion v16 fields, `/flags`, `/transports`, `/access` endpoints, align flat vs nested lexicon schema).
- Fix `PlatformFeedStore` delivery duration missing units, hardcoded null ratings, and primary skill mapped as category slug; fix RFC 9110 `Accept-Language` quality weights; make ETags opaque (never leak internal DB IDs) and emit `ETag`/`Cache-Control` revalidation headers on resource endpoints.
- Deepen `PlatformApiHostileTests` (null bytes `\u0000`, concurrency races, idempotency collisions, signature checks, H1–H6) and `TelegramBotLiveE2E` (real `WebApplicationFactory`, assert `MarkBlockedAsync` persisted, test 4 sources, crash-recovery & cursor-expiry).
- Audit/remove unused direct `Mostaql`/`Nafezly` `<ProjectReference>`s from `apps/telegram/MostaqlK.Telegram.csproj` if Telegram resolves sources strictly via Platform API.

---

## 8. Wave 6 — Upwork, Elharefa & Live Probes Closure (`sources-upwork-elharefa-plan.md`)

### W6.1 — `[P0]` `IHostCapabilityProbe` Implementations & Multi-Host Rollout
- **Root Cause:** `IHostCapabilityProbe` has **0 production implementations** anywhere in the repo, leaving Tier-30 `HostCapabilitySoul` completely inactive. Meanwhile `MostaqlK.Sources.Upwork` is omitted from `apps/admin/src/MostaqlK.Admin/MostaqlK.Admin.csproj`, `Admin/Program.cs`, `AdminDatabaseMigrator.cs`, `MedallionReprojectCli.cs`, and `apps/admin/Dockerfile` (so Admin/Platform API/Telegram cannot ingest or serve Upwork even when enabled).
- **Fix (Decision D2 — Approved):** Implement `IHostCapabilityProbe` per host (Desktop Win/Mac, Mobile Android/iOS, Admin Linux/Win, Telegram headless) reporting real `TransportTier.Cffi` availability into `AccessPipelineComposition`. Mount `MostaqlK.Sources.Upwork` in Admin behind `rel.sources.upwork.enabled` + `HostCapabilitySoul` (and update `Dockerfile` + `MedallionReprojectCli`). Keep Mobile Desktop-Canary-only until non-CFFI read-only Platform API feed mode lands.

### W6.2 — `[P1]` `UpworkSource` & `UpworkNuxtJobDetails` Extraction & Display Fixes
- `sources/MostaqlK.Sources.Upwork/UpworkSource.cs:70-76, 97-100`: Override `CurrencyPlacement => CurrencyPlacement.Prefix` (and clean `CurrencySuffix`), override `PrimaryLanguage => LanguageTag.English`, and align `TransportRequirement` (`Auto` vs `Cffi` per `UpworkRolloutTests` & Transport spec).
- `sources/MostaqlK.Sources.Upwork/Parsing/UpworkNuxtJobDetails.cs`: Extract skills from `job.tools` JSON payload (not DOM anchors alone), capture `connects_cost` and screening questions, reset attribute `ordinal` per `(project_id, attribute_key)` instead of one shared counter, replace 8 inline `.ToString("0.00")` & hardcoded `$` calls with Bugfree currency/number formatters, and extract duplicated HTML meta-tag extractor into shared helper.

### W6.3 — `[P1]` `ElharefaSource`, `ElharefaJson` & Capability Manifest Fixes
- `sources/MostaqlK.Sources.Elharefa/ElharefaSource.cs:19-21, 119, 143-144`: Remove stale `"Elharefa client"` comment; reconcile contradictory `ColumnOwnerHireRate`/`ColumnOwnerCountry` (`Public` vs `Clients = Partial` auth-gated); complete missing `SourceLexicon` `SemanticTerm`s; populate `project_type` when declared `Public`; wire query parameters & facet filters (currently empty); stop `BuildProjectUrl` from overwriting valid permalinks; guard numeric lower bounds; inject `TimeProvider`; reset attribute `ordinal` per key; add `ISourceSettingsContribution`; replace inline `.ToString("0.##")` (`ElharefaJson.cs:177-178`) and redundant zero-bound budget range formatting.

### W6.4 — `[P1/P2]` Desktop Banner Assets, Live Probes & Gate/Test Coverage
- `apps/desktop/MostaqlK.Desktop.csproj`: Ensure `upwork` and `elharefa` banner assets are included in Windows toast output/publish copy rules; add missing Arabic attribute-section localization keys in `BuiltInLanguagePacks`.
- `tools/live-probes/engine/ProbeEngine.cs` & `tools/live-probes/README.md`: Enforce ASCII lowercase slugification matching `AttributeKey` regex, fix enumeration fallback ordinal increment, set `AllowAutoRedirect = false` + `allowedHosts` redirect validation, and reconcile README selectors/permalink docs with live code.
- Ensure `BrandIconContract`, `CapabilityAndLexiconGate`, `CurrencyPlacementContract`, `TransportPluginGate`, and `UpworkFetcherPipelineTests` cover all 4 sources.

---

## 9. Wave 7 — Mobile Backend Wiring & Reactive UI Closure (`mobile-backend-wiring-plan.md` + `mobile-reactive-ui-plan.md`)

### W7.1 — `[P0]` Six Critical Mobile Runtime, Reactive & Thread-Safety Bugs
1. **`HomePage.QueueUiRefresh` Silently Drops `ApplyFeedSnapshot`:** `apps/mobile/Features/Home/Views/HomePage.cs:590-594, 637-654, 704-712`. Single `int _uiRefreshQueued` drops subsequent distinct `Action` callbacks during multi-event bursts (reproducing `0/0/0`!). **Fix:** Switch to interlocked dirty bitflags (`DirtyPower|DirtyPipeline|DirtyStats|DirtySource`) + `Interlocked.Exchange(ref _pendingSnapshot, snapshot)` + parameterless `FlushPendingUiUpdates()` checking `if (!_isAppearing) return;` and wrapped in `try/catch` → `InteractionLogger.Fault`.
2. **`NotificationCenterViewModel.Dispose()` Never Sets `_disposed = true`:** `packages/MostaqlK.Maui.Shared/Features/Notifications/ViewModels/NotificationCenterViewModel.cs:27, 74-94, 205-209`. Return visits to `NotificationsPage` become permanently deaf. **Fix:** `if (_disposed) return; _disposed = true; Unsubscribe();` + add `Dispose() -> Resume() -> HistoryChanged` test.
3. **`NotificationDispatcher.EnforcePerSourceCap()` Evicts NEWEST Rows:** `packages/MostaqlK.Maui.Shared/Services/NotificationDispatcher.cs:180-182, 235-248`. Reverse loop removes index `0` (newest arrivals) once count exceeds 25! **Fix:** Walk forward (`0 -> Count - 1`), keeping newest 25 per source and removing older excess rows.
4. **Off-UI-Thread UI / `ObservableCollection` Mutations After `.ConfigureAwait(false)`:** Wrap UI mutations, `ObservableCollection` writes, Clipboard, and Navigation in `MainThread.InvokeOnMainThreadAsync(...)` (or drop `.ConfigureAwait(false)` on Page UI methods) across:
   - `apps/mobile/Features/More/Views/SavedPage.cs:299-349, 641-650`
   - `packages/MostaqlK.Maui.Shared/Features/Notifications/ViewModels/NotificationCenterViewModel.cs:188-200`
   - `apps/mobile/Features/More/Views/MorePage.cs:1253, 1278`
   - `packages/MostaqlK.Maui.Shared/Features/Projects/ViewModels/ProjectDetailsViewModel.cs:750-795, 816-883`
   - `apps/mobile/Features/Info/Views/InfoPage.cs:298-299`
   - `apps/mobile/Features/Onboarding/Views/OnboardingPage.cs` (step transitions) & `ProfileEditPage.cs`.
5. **iOS Permission DI Mismatch, Android Main-Thread Permission & `AppInfo` Namespace:** `apps/mobile/MauiProgram.cs:279-280` & `apps/mobile/Platforms/iOS/IosNotificationPermissionService.cs:16` (register concrete `IosNotificationSender` or inject `INotificationSender` to avoid DI crash); `AndroidNotificationPermissionService.cs` (marshal permission prompt to `MainThread` and fail-closed on null context); replace nonexistent `Microsoft.Maui.Essentials.AppInfo` with `Microsoft.Maui.ApplicationModel.AppInfo`; guard `MobileLaunchArgs` capture cleanly under `#if DEBUG`.
6. **`MorePage` Dual-Parent Label Reuse & Settings Bugs:** `apps/mobile/Features/More/Views/MorePage.cs` (unique label instances per row to prevent dual-parent crash; clear old bindings before rebuild on grouping toggle; lock prompt-sheet concurrency flag before awaiting; enforce visibility flags on contributed settings rows; fix data-clear confirmation copy for preserved categories).

### W7.2 — `[P1]` Mobile Pipeline, Sheets, Navigation & Reactive Propagation Fixes
- **`BoundedBackgroundCycle.cs:149-158` & Wake Ownership:** Make `NotificationGrouper.FlushNowAsync()` awaitable before OS wake release; fix `IsBackgroundServiceOwningLoops` (paused pipelines must not count as owned) and `PollService.IsPaused` cold-wake initialization; replace cold-start notification delay loop with event-driven onboarding completion.
- **`PipelineStoreBridge.cs:78-123` + `EnrichmentWorker.cs:119-174`:** Add direct `event Action<SourceProjectId, PlainBool>? ProjectEnrichmentFinished;` on `SourcePipelineStatus` (eliminating worker-index correlation race with the uncancelled 2s `WorkerState.Idle` timer) and guard Idle reset with assignment token.
- **`ProjectDetailsPage.cs:69, 413-448`:** Replace plain `bool _renderQueued` with `Interlocked` dirty-bit coalescing + `if (!_isSubscribed) return;`; remove hardcoded regional currency string on bidder amounts (use descriptor currency); fix `"Accent"` → `"Brand"` token lookup; validate avatar URLs with `Uri.TryCreate`; forward display params through pagination VM ctor; auto-mark-read projects outside top-100 (`ProjectDetailsViewModel.cs:488-489`).
- **`ProjectFiltersSheet.cs` & `MobileSheetService.cs:113`:** Attach missing tap `GestureRecognizer` to sort chips; stop `ShowProjectFiltersAsync` from resolving transient `ProjectFeedViewModel` (permanent singleton leak!) and implement `IDisposable` on `ProjectFeedViewModel`.
- **`NotificationDispatcher.cs` + `NotificationsPage.cs` + `MorePage.cs`:** Add batched `UpdateProjectSummaries` with value-delta comparison driven by `SourceFeedStore`/`PipelineStoreBridge` (not per-item loop in `NotificationsPage.cs:273-279`); reconcile `RecentNotifications` via `KeyedCollectionSync`; subscribe `ApplyRowState` to `item.PropertyChanged`; sync `_globalStatus.UnreadNotificationCount` on mark-read; read `MorePage._alertsCountLabel` (`:738`) per active source; detach `_grouper.OnFlush` in `Dispose()`; lock `_hydratedSources`; add `-=` / `_isSubscribed` guards on `MorePage` & `NotificationsPage`.
- **`SavedPage.cs` + `SavedProjectsStore.cs`:** Inject `SourceFeedStore` and call `ApplyOptimisticRead` in `OpenProjectAsync` (`:692`); add description/status/enrichment badge + `KeyedCollectionSync` in-place patch (no `Clear()`); add `Action<Action>? marshal` to `SavedProjectsStore` & `NotificationDispatcher`; make `_hydrated` `volatile` set only on `IsOk`; fix un-save rollback return value (`PlainBool.From(!isSaved.Value)`); add `-=` guard on `_bridge.ProjectEnriched`.
- **`PipelineRadarSheet.cs:139-176, 229-233, 294-301`:** Track & detach `Workers.CollectionChanged` and `row.PropertyChanged`, marshal `UpdateWorkerCard` to `MainThread`, and update `stateLabel.Text`.
- **`CookieStore.cs:122-144`:** Publish `SessionCookiesUpdated` / `SessionCookiesChanged` from `SaveFromFileContentAsync` and subscribe in `MorePage` & `ProfilePage` so saving cookies in `SessionCookieSheet` refreshes status live.
- **`OnboardingPage.cs` & `ProfileEditPage.cs` & `InfoPage.cs`:** Fix skip action to navigate directly Home instead of rendering the completion panel; fix `UpsertAsync` failure returning success; add clipboard/export toast + main-thread marshaling in `InfoPage`.

### W7.3 — `[P2]` Performance, Edge Cases & Reactive Test Closure
- Filter `ProjectFeedCardView.OnCardPropertyChanged` (`461-470`) to prevent 30–35× full `Bind(card)` calls per update; cache `SavedProjectsStore` once in ctor.
- Add `SnapshotApplied` event on `ProjectFeedViewModel` + frame-coalesced `ProjectsPage.SyncStateViews()` (replacing accidental `ShowFeed` coupling).
- Always instantiate `SourceSwitcherSheet.totalChip` (`IsVisible = totalUnread > 0`); cancel fallback DB `Task.Run` on sheet close (`SourceSwitcherSheet.cs:93-117, 330-356`).
- Add `EnrichmentStatus` live updates to `SearchPage.SearchResultItem`; remove redundant `NotifyHasFlags()` (`:1260`); guard `_enablement is not null` (`:663`).
- Reset `MobileChromeViewModel.UnreadProjectsCount = 0` on null `Peek`; guard `LoadInitialsAsync` by `_globalStatus.ActiveSource == source`; retain & dispose `IAuthorityBus` handles.
- Dispose replaced `CancellationTokenSource`s and `using var linkedCts` in `SourceFeedStore.cs:657, 685-686`; read event invocation list **inside** `_marshal` lambda in `SourceFeedStore` & `PipelineStoreBridge`; refresh `ProfilePage._platformsList` on any source's `SourceEnablementChanged`.
- Expand `MobileReactiveHarness.cs:118` to mount `Elharefa` (+ 4-source `Upwork` test), update stale `"SQLite v13"` comments to `v16`, and expand `MobileContractsGate.cs` RX-12 to check **every** `+=`/`Subscribe<` + `PipelineRadarSheet.cs`.

---

## 10. Wave 8 & Wave 9 — Cross-Cutting Standards, Documentation & Final Verification

### Wave 8 — Cross-Cutting Standards Closure

#### W8.1 — Error Architecture (`docs/architecture/error-architecture.md`)
- Eliminate remaining 9 inline `new DomainError(...)` calls outside `*Errors.cs`: `CookieStore.cs:127, 163`, `InProcessAuthorityBus.cs:50`, `AnalyticsMaintenanceDispatcher.cs:31`, `E2EFixtureDashboardQueryService.cs:30`, `ExportService.cs:325`, `DashboardEndpoints.cs:183`, `DuckDbAnalyticsProjection.Archive.cs:117`, `DuckDbAnalyticsProjection.cs:421` (plus `"TP-001"` handled in W2.5).
- Add `when (ex is not OperationCanceledException)` to all **20 verified broad `catch (Exception)` blocks returning `Result.Err`**:
  - `AnalyticsMaintenanceDispatcher.cs:55, 83`
  - `PipelineCoordinator.cs:393, 415, 422, 444, 467, 474`
  - `IosBackgroundPollController.cs:77, 94`
  - `AndroidBackgroundPollController.cs:78, 117, 140, 175`
  - `UpworkSourceServices.cs:62, 109`, `NafezlySourceServices.cs:67, 121`, `MostaqlSourceServices.cs:58, 103`.
- Tag empty catches (`SourceFeedStore.cs:284-287`, `EnrichmentWorker.cs:172`, `BotCommandService.cs:283, 298`, `TelegramBotAdapter.cs:96`) and replace unguarded `async void` lambdas in `SavedPage`, `NotificationsPage`, `ProfilePage`, `MorePage` with fault-logged helpers.
- Fix `RequestsTransportPlugin.cs:151` control-flow throw (`TransportBodyTooLargeException`) and `PlatformApiErrors.cs:122` (`ConsumerRotationFailed` returning `InvalidOperationException` instead of `DomainError`).
- Harden `apps/desktop/tools/ErrorHandlingAudit/Program.cs`: exclude `tests/`, include `tools/live-probes`, recognize `ILogger`, detect bare `Result.Err(...)` outside `*Errors.cs`, and extend swallowed-catch hard fail beyond `apps/mobile/`.
- Reconcile `docs/architecture/error-architecture.md:40, 56` (`PROF` vs `PROFILE`, add `BG`, `INGEST`, `ENV`, `analytics.*`, resolve missing `FC-007`).

#### W8.2 — Display Architecture (`docs/architecture/display-architecture.md`)
- Implement honest **Medallion v16 shape rendering** (`BudgetShapeKind.Unset`/`Qualitative`, `DurationShapeKind.Bucket`, `ClientIdentityState.AuthGated`/`Anonymous`) across `DetailSchemaRenderer.cs`, `ProjectCardViewModel`, Desktop, Mobile, Platform API v1, and Telegram (`unset` / `"غير محدد"` / `"—"`, never `$0` or silently omitted).
- Wire `LexiconResolver` into production single-source vs multi-source surfaces (composing `CapabilityEvaluator.EvaluateEffective`), and replace the 6 nonexistent facade names in `docs/architecture/display-architecture.md:84-85` with real facades (`ISourcesFeatureFacade`, `IPersonalizationFeatureFacade`, `IAnalyticsFeatureFacade`, `IMobileFeatureFacade`, `IPlatformApiFeatureFacade`, `ITelegramFeatureFacade`).
- **Deferred — `apps/admin/src/MostaqlK.Admin/App.razor:4` Arabic/English & RTL/LTR (Decision D4):** Keep `App.razor` untouched in this closure wave. Full bilingual Arabic + English + RTL/LTR support across every line of code in the project is explicitly deferred to the upcoming dedicated i18n wave. Add a brief deferral note at `docs/architecture/display-architecture.md:18` recording this deferral instead of changing Admin direction now.
- Replace hardcoded `FlowDirection.LeftToRight` on budgets (`SavedPage.cs:506`, `SearchPage.cs:1041`) and inline `Budget.Contains('$')` (`ProjectCardViewModel.cs:265`) with `DetailSchemaRenderer.MoneyNeedsLtr`; wrap mixed rate text in `\u2068...\u2069` and update stale `"اسحب للتحديث"` empty copy (`HomePage.cs:214, 902-904, 1095`).
- Migrate or explicitly scope Arabic literals inside `capabilities/MostaqlK.Capabilities/Core/Formatting/{ArabicNameFormatter,ArabicProposalParser,ArabicRelativeTime,LastScanText,PipelineTelemetryFormatter}.cs` and `Core/Terminology/SourceLexicon.cs`.

#### W8.3 — Bugfree Single-Origin Discipline
- Replace inline Arabic pluralization with `LexicalNumericRule` / `LanguageDictionaryService` (`ProjectsPage.cs:987`, `InfoPage.cs:300`, `SearchPage.cs:497-504`).
- Replace inline `"—"` fallbacks with `Placeholder.Unknown` (`TelegramMessageFormatter.cs:19`, `DashboardPageReader.cs:825, 911-914`, `Access.razor:80`, `ProjectCardViewModel.cs:200`, `HomePage.cs:903`).
- Centralize repeated numeric formatters (`UpworkNuxtJobDetails.cs:247,440,445,448,559,563,565,569`, `ElharefaJson.cs:177-178`, `ProjectDetailsViewModel.cs:190,212,224,376,496`, `ProfileEntryViewModel.cs:502`, `DashboardPageReader.cs:912-913,1274,1277`).
- Migrate newly merged `DateTime.UtcNow`/`DateTimeOffset.UtcNow` call sites (`SqliteBotStores.cs:191,239`, `ElharefaFetcher.cs:172`, `UpworkFetcher.cs:172`, `NafezlyFetcher.cs:178,201`, `ApiConsumerStore.cs:286`, `EncryptedPageTokenService.cs:66`, `EnrichmentBacklogHealthCheck.cs:41-42`, `InProcessAuthorityBus.cs:39`) to injected `TimeProvider` / `UtcInstant.Now`.
- Remove remaining literal worker/rate clamps in `AdminOptions.cs:64` (`1..4`), `SourcePipelineStatus.cs:145` (`1..16`), and `WorkerPool.cs:152`.
- Extend `BugfreeLayerAndGuardGate.cs` to scan `Elharefa`, `apps/telegram`, and all 4 Bronze stores (`sources/*/Persistence/`).

#### W8.4 — Typing Hardening & Tiers (`docs/TYPES_CATALOG.md`)
- Fix 9 Tier-column misclassifications in `docs/TYPES_CATALOG.md` (lines `102`, `182–187`, `192–193` list `*JsonConverter` types inside `Brands/*.cs` as `Tier 3` inside the Tier-2 table).
- Add `Foundation/Core/{Access,Configuration}`, `Capabilities/Core/{Access,ConfigBounds,Transport}`, Medallion projectors, and `Elharefa` to `TypingTiersGate.cs`.
- **Enforce Unified Full-Parity Typing on `apps/telegram` (Decision D5 — Approved, NOT a host-local exemption):** Add `apps/telegram` to `TypingTiersGate.GetProductionScanRoots` identically to `apps/admin` and `apps/{desktop,mobile}` via a dedicated `IsTelegramBoundaryRelativePath`:
  - **Wire/framework boundaries ONLY:** `Infrastructure/` (SDK, SQLite, HTTP), `Configuration/`, `Hosting/`, `Program.cs`, and localized UI copy (`ITelegramCopyPack.cs` relocated to `Localization/`). Relocate `SubscriberStateCodec.cs` from `Core/` to `Infrastructure/Persistence/`.
  - **Pure domain & application (`Core/`, `Access/`, `Application/`, `FeatureFlags/`):** enforce **0 raw CLR primitives** (~15–20 real signatures once `ITelegramCopyPack.cs`, `SubscriberStateCodec.cs`, and exempt `const string` error codes are properly zoned).
  - Add the `Telegram` row to the Boundary Classification Table in `docs/TYPES_CATALOG.md`.
- Upgrade primitive-obsessed APIs to existing Brands: `CachedProject` (`apps/telegram/Core/SubscriberModels.cs:81-102`), `Ports.cs:130,178,183-185,215,232,238,245,252`, `PlatformApiErrors.cs:122` (`ApiConsumerId`), `V1ApiRoutes.cs:51` (`ApiProjectId`), and `MobileChromeViewModel.cs:163-168` (`NonNegativeInt`/`PlainBool`).

#### W8.5 — Cross-App Maximum Reusability & Zero-Duplication Consolidation
Unify these **7 verified duplications** across `Desktop`, `Mobile`, `Admin`, `Telegram`, and `Sources` so every surface reuses one shared origin from `packages/MostaqlK.Types`, `packages/MostaqlK.Foundation`, or `capabilities/MostaqlK.Capabilities`:

| # | Duplication / Silo Found | Current Sites | Shared Single Origin to Reuse |
|---|---|---|---|
| **1** | Raw `string`/`long` project & source DTOs duplicating shared entity semantics | `apps/telegram/Core/SubscriberModels.cs:81-102` (`CachedProject`), `apps/telegram/Ports/Ports.cs:126-132` (`SourceDescriptorDto`) | Reuse `MostaqlK.Types` Brands (`SiteProjectId`, `ProjectTitle`, `CurrencyIso`, `ProposalCount`, `UtcTimestamp`, `SkillName`, `BudgetShapeKind`, `DurationShapeKind`, `ClientIdentityState`, `CurrencyPlacement`, `CapabilityId`, `CapabilityAvailability`) aligned with `capabilities/MostaqlK.Capabilities/Models/ProjectSummary.cs` |
| **2** | Inline budget formatting & `"—"` placeholders | `apps/telegram/Core/TelegramMessageFormatter.cs:19, 195-217`, `DashboardPageReader.cs:825, 911-914`, `Access.razor:80`, `ProjectCardViewModel.cs:200`, `HomePage.cs:903` | `capabilities/MostaqlK.Capabilities/Core/Formatting/BudgetFormatter.cs` (`CurrencyPlacement`) + `Placeholder.Unknown` in `Foundation` |
| **3** | Standalone excerpt / text truncation | `apps/telegram/Core/SentenceExcerptExtractor.cs` | `capabilities/MostaqlK.Capabilities/Core/Formatting/TextTruncator.cs` + promote sentence-excerpt helper into `Capabilities/Core/Formatting/` so Desktop, Mobile, Admin, and Telegram share it |
| **4** | 4× duplicated Backoff / Jitter / `Retry-After` logic | `apps/telegram/Core/DeliverySchedulerPolicy.cs` + `NafezlyFetcher.cs:161-189`, `UpworkFetcher.cs:155-183`, `ElharefaFetcher.cs:155-183` | `packages/MostaqlK.Foundation/Core/Shorthands/Jitter.cs` + one shared `RetryAfterParser` (accepting `TimeProvider`) in `Foundation` |
| **5** | Reinvented result envelopes (`bool Success`, `T? Value`, `DomainError? Error`) | `apps/telegram/Ports/Ports.cs:66-120` (`TelegramTransportResult<T>`, `PlatformApiResult<T>`) | Compose directly over `packages/MostaqlK.Foundation/Core/Result.cs` (`Result<T>`) carrying only extra transport metadata (`RetryAfterSeconds`, `NotFound`) |
| **6** | 220-line copy-pasted `LoxifiCffiHttpEngine` & duplicated parser helpers | `apps/admin/.../LoxifiCffiHttpEngine.cs` vs `apps/desktop/.../LoxifiCffiHttpEngine.cs`; HTML meta-tag & FNV-1a owner-hash across `Sources` | Extract one shared `LoxifiCffiHttpEngine` (or shared core helper behind OS-conditional compilation) + single-origin HTML meta-tag & FNV-1a `OwnerId` helpers so fixes happen once |
| **7** | Hand-rolled Arabic pluralization & unused terminology resolver | `ProjectsPage.cs:987`, `InfoPage.cs:300`, `SearchPage.cs:497-504`, `ITelegramCopyPack.cs` | `LanguageDictionaryService` + `LexicalNumericRule` + `LexiconResolver` across all 4 apps (also preparing cleanly for the deferred bilingual Arabic+English wave — D4) |

### Wave 9 — Documentation, Units, Sync Blocks & Changelogs Closure
- **`docs/index.md`:** Update all `.NET` versions (`Shared 1.0.11→1.0.13`, `Desktop dev124/129→dev127/131`, `Mobile dev6/6→dev10/10`, `Admin 1.0.12→1.0.13`, `Telegram 0.1.0→0.1.1`), contract count (`25→34`), `/ff` label (`lite→scale`), and link `access-and-configuration-bounds.md`.
- **`docs/reference/sync-blocks.md`:** Fix `ff.config.json` path (`docs/feature-flags/ff.config.json`), fix `Capabilities/Core/Configuration/` → `Capabilities/Core/ConfigBounds/`, and move `AccessPipelineComposition`/`IAccessVerdictFacade` attribution from `Runtime` to `Capabilities`.
- **Architecture, Contract, ADR & Reference Docs:** Reconcile `gates-architecture.md:47, 59-69` (update 7 already-active gates & stale branch tags), `access-and-configuration-bounds.md` (add `Elharefa`/`Upwork`/`Telegram`/`Enterprise` + worked tables for all 4 bounded keys + align `Access*`/`Config*` prefixes), `ADR-0021` (add `Elharefa` + record facade deviation), `configuration-reference.md:151` (`nafezly 8→6`, add `upwork 6`, `elharefa 20`), `pipeline-and-concurrency.md` (add `Elharefa 30`), `scoped_configuration_bounds.md:9` (`OoU` vs `AoU`), `http_failure_classification.md:27,30` (`TR-008`, `HTTP-004`), `plugin-architecture.md:57,60` & `seams-architecture.md:74` (real `Loxifi` paths, typo `` `ITokenMint`/`ITokenMint` ``, Playwright §4), `transport-tiers-plugin-architecture.md:3`, `SourceCadence.cs:23-25`, `apps/desktop/MauiProgram.cs:212-214`, `docs/api/API-CONTRACT.md` (add `/access/*`, `API-017..API-021`), and `docs/pages/mobile/about.md`.
- **`docs/units/*.md`:**
  - `maui.md`: Remove 4 stale paths (`AboutPage.xaml`, `WelcomePage.xaml`, `SourceChromeBar.cs`, `MobileChrome.cs`); add rows for `PipelineStoreBridge`, `KeyedCollectionSync`, `MobilePollingController`, `BoundedBackgroundCycle`, `Android/IosBackgroundPollController`, `FaIcon`, `ScreenStates`, `MobileSheetHost`, `PlatformsManagerSheet`, `SessionCookieSheet`, `ProjectFeedCardView`, `InfoPage`, `NotificationsPage`, `ProfileEditPage`, `SearchPage`, `PressableCheckBox/Picker/Switch`, `MarkBadge`, `TintableIcon`, `SemanticToken`, `ThemeTokenKeys`, `AppIconConverter`, `SourceRailContributionItem`.
  - `shared.md`: Add `TransportPluginRegistry`, `LoxifiCffiHttpEngine`, `HandlerBackedCffiHttpEngine`, `ElharefaSource`, `UpworkSource`, `PlaywrightElharefaBrowserFallback`.
  - `admin.md`: Add `AdminFiltersDialog`, `Access.razor`, `PlaywrightElharefaBrowserFallback`, and route pages.
- **Changelogs & Version Bumps:** Fix duplicate `### Added (dev126)` in `apps/desktop/CHANGELOG.md:29-31`; remove stale `"Elharefa client"` text in `apps/admin/CHANGELOG.md:63`; add ADR-0023 v16 entries to `admin`/`desktop`/`mobile` changelogs; align overclaimed `apps/mobile/CHANGELOG.md:18-21` and `apps/telegram/CHANGELOG.md:19-21` with reality; bump versions + add changelog entries when shipping each closure wave.

---

## 11. Do-Not-Revert Ledger (Intentionally Superseded Decisions)

| Older Plan Claim | Superseded By | Canonical Live Rule |
|---|---|---|
| Flat boolean `/ff` & single global RPM clamp (`mobile-backend-wiring`, `ff-fc-platform-matrix`) | `ff-fc-access-vessel-followup-plan.md` (`ADR-0021`) | 6-soul `AccessPipeline` (`/ff` is Tier 10) + 6-layer `EffectiveConfigResolver` |
| 2-source (`Mostaql`/`Nafezly`) & rigid non-null budget/client/duration (`core-3nf`, `mobile-reactive-ui`) | `ADR-0022` (v15) + `ADR-0023` (v16) | 4-source architecture, lossless Bronze, nullable Silver with `budget_shape`/`duration_shape`/`client_identity_state` |
| Fabricated `"Elharefa client"` / `"Upwork client"` defaults (`sources-upwork-elharefa`) | `medallion-bronze-silver-migration-plan.md` (`ADR-0023`) | Zero fabricated defaults — `ClientIdentityState.AuthGated` / `Anonymous` with `client_name = NULL` |
| Directory path `Capabilities/Core/Configuration/` (`ff-fc-access-vessel-followup`) | Live filesystem layout | `capabilities/MostaqlK.Capabilities/Core/ConfigBounds/` |
| `.NET 10` TFMs (`mobile-backend-wiring`, `mobile-reactive-ui`) | Solution-wide `.NET 11` migration | `net11.0` / MAUI `.NET 11` |
| Standalone `PipelinePage` on Mobile (`mobile-reactive-ui`) | `ADR-0020` data-first mobile chrome | Inline pipeline strip on `HomePage` + on-demand `PipelineRadarSheet` |
| Ban `#if WINDOWS`/`ANDROID`/`IOS` in `MauiProgram.cs` (`transport-tiers-plugin` §0) | `PreprocessorDirectiveGate.cs:15-20` | `MauiProgram.cs` & `PlatformSelect.cs` are allowlisted composition roots |
| Phase-2 spike candidates (`Texnomic`, `tls-client-sharp`, sidecar) | `transport-tiers-plugin-architecture.md` §4.1 | `Loxifi.CurlImpersonate 2.0.3` locked winner (`scratch/cffi-spike` removed) |
| `canary-all-mobile` branch refs (`transport-tiers-plugin:4`) | Branch consolidation | Single integration branch `canary-all` |

---

## 12. Settled Owner Decisions (Binding — Zero Open Questions)

Settled with the owner on `2026-12-30` — execute these directly without re-asking:

| # | Decision | Status | Settled Directive |
|---|---|---|---|
| **D1** | Deleted `global.json` (`9484ae7`) | **APPROVED** | Restore root `global.json` pinning installed `.NET 11` SDK + `Microsoft.Testing.Platform`, and reconcile `docs/architecture/language-conventions.md:16-17`. |
| **D2** | `Upwork` host rollout (Admin & Mobile) | **APPROVED** | Mount `MostaqlK.Sources.Upwork` on Admin behind `rel.sources.upwork.enabled` + `IHostCapabilityProbe` (including `Dockerfile` & `MedallionReprojectCli`); keep Mobile Desktop-Canary-only until non-CFFI read-only Platform API feed mode lands. |
| **D3** | `PlaywrightElharefaBrowserFallback` isolation | **APPROVED** | Refactor into an `ISourceTransportContribution` (`TransportTier.Custom`) inside `SourceTransportPipeline` (preserving Ladder-A guarantees and ADR §6). |
| **D4** | Admin Blazor Arabic/English & RTL (`App.razor:4`) | **DEFERRED** | Leave `App.razor` untouched in this closure wave; full bilingual Arabic + English + RTL/LTR support across every line of code is deferred to the upcoming dedicated i18n wave. Add a brief deferral note in `docs/architecture/display-architecture.md:18`. |
| **D5** | `apps/telegram` under `TypingTiersGate` & Cross-App Reusability | **APPROVED (Full Parity — NOT Exempt)** | Add `apps/telegram` to `TypingTiersGate.GetProductionScanRoots` identically to `admin` and `maui` via `IsTelegramBoundaryRelativePath` (`Infrastructure/`, `Configuration/`, `Hosting/`, `Program.cs`, and `Localization/ITelegramCopyPack.cs` as wire/UI boundaries; relocate `SubscriberStateCodec.cs` to `Infrastructure/Persistence/`; enforce **0 raw CLR primitives** across `Core/`, `Access/`, `Application/`, `FeatureFlags/`). Execute all 7 shared-origin consolidations in **W8.5**. |
| **D6** | Desktop/Mobile remote entitlement & financial sync | **APPROVED** | Wire real Tier 10/30/40 souls + `IAccessUpgradeHandler` + `AccessGateView`/`ClampProvenanceBadge` now; defer HTTP billing/financial sync until the billing backend ships. |

---

## 13. Master Final Verification Command Matrix

Run every command below after finishing Waves 0–9. All MUST exit `0` with **0 `RS0025` warnings**:

```powershell
# 1. Static architecture, docs, typing, bugfree, FF/FC, access, transport & mobile gates
dotnet run --project apps/admin/tools/ParserTests/ParserTests.csproj

# 2. Error-handling static audit (target: total <= 1632, mobileSwallowed=0; lower baseline after W8.1)
dotnet run --project apps/desktop/tools/ErrorHandlingAudit/ErrorHandlingAudit.csproj -- .

# 3. Ladder SSOT structural audit
python .agents/skills/ladder/scripts/ladder_audit.py docs/architecture/transport-ladder-rules.json

# 4. Schema migrations (v1->v16, including enriched legacy 'Elharefa client' / 'Upwork client' rows) & crash paths
dotnet run --project apps/desktop/tools/DbMigrationTests/DbMigrationTests.csproj
dotnet run --project apps/desktop/tools/CrashPathTests/CrashPathTests.csproj

# 5. All .NET test suites (uses `dotnet test` once D1 restores global.json; else `dotnet run --project`)
dotnet test apps/admin/tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj --verbosity minimal
dotnet test apps/telegram/tests/MostaqlK.Telegram.Tests/MostaqlK.Telegram.Tests.csproj --verbosity minimal
dotnet test apps/admin/tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj --verbosity minimal

# 6. Full repo quality gate (now includes Telegram tests, ladder_audit.py, Upwork & Elharefa restore/format)
powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1 -Quick

# 7. Admin Docker image build check (validates W0.8 Dockerfile fix + Linux Loxifi RSS when Docker is available)
docker build -f apps/admin/Dockerfile -t mostaqlk-admin:closure-check .
```
