# MostaqlK `scale`-Tier `/ff` × Full `/fc` Multi-Dimensional Platform Matrix — Master Architecture & Implementation Plan

> **Status:** Ready for execution (agent handoff specification — **plan only, zero source edits made yet**)
> **Base Branch:** Check active branch before creating `feat/ff-scale-fc-matrix` (working tree was observed on `canary-all-mobile`; confirm target integration branch with owner before branching).
> **Scope:** Upgrade ALL MostaqlK surfaces — `apps/desktop` (MAUI Windows/macOS), `apps/mobile` (MAUI Android/iOS), `packages/MostaqlK.Maui.Shared`, `apps/admin` (Blazor Server + Hangfire Ingestion + Platform API v1), `apps/telegram` (Bot host), and `apps/web` (Astro/Bun/PocketBase parity) — respecting MostaqlK's **5-tier Clean Architecture**, **3NF SQLite storage**, **Design Patterns**, **`/bugfree` 4-layer discipline**, **`/architecture` (all 12 pillars)**, **`/ff` (`scale` tier)**, and **full `/fc`**.

---

## 0. Non-Negotiable Repository Guardrails

1. **Documentation First:** Complete **Phase 0** in full before editing production source code.
2. **Respect the 5-Tier Clean Architecture (`docs/decisions/repository-topology.md`):** Keep `packages/MostaqlK.Foundation` **100% domain-agnostic** (Zero-Domain Purity: zero product flag names, zero Telegram/Mobile/Upwork/Admin facades, zero I/O in the rule engine!).
3. **Zero Big-Bang Mass Renames / Zero Flip Risk:** Migrate the 10 legacy `lite` flag keys via two-step `LegacyAliases` dual-read fallback (Step A adds canonical `scale` keys reading legacy env/settings when unset; Step B deletes aliases one release cycle later).
4. **Data Safety Rule (Non-Negotiable):** Toggling or closing ANY flag OFF **never** drops SQLite/DuckDB tables, columns, or persisted user data. Schema changes always use Expand → Dual-write/Flag → Backfill → Ramp → Contract.
5. **Compiler & Gate Laws:**
   - **`TypingTiersGate`:** Zero raw CLR primitives (`string`, `bool`, `int`) in pure core signatures (`MostaqlK.Foundation/Core/FeatureFlags/`, `MostaqlK.Capabilities/Core/Capabilities/`).
   - **`PublicApiAnalyzers` (`RS0016`/`RS0017`):** Record every new/changed public symbol in `MostaqlK.Types/PublicAPI.Unshipped.txt` and `MostaqlK.Foundation/PublicAPI.Unshipped.txt`.
   - **`PreprocessorDirectiveGate`:** **NEVER** write `#if CHANNEL_CANARY`, `#if WINDOWS`, `#if ANDROID`, `#if IOS`, or `#if MACCATALYST` in method bodies — use MSBuild conditional partial files (`*.Canary.cs` / `*.Stable.cs`) or runtime seams (`ChannelIdentity`).
   - **`EnvironmentSeamGate` & `TelegramEnvSeamGate`:** Route all env reads through allowed seams (`ProcessEnvironment.cs`, `DotEnvLoader.cs`, `AdminEnvironment.cs`, `TelegramEnvironment.cs`).
   - **`DocsIntegrityGate`:** Every subdirectory under `docs/` (including `docs/feature-flags/<key>/` dossiers) **MUST** contain an `index.md` file! *(Note: `docs/decisions/adr/core/ADR-0020-core-v14-3nf-normalization.md:11` is already clean as of commit `162fdb6`; full `docs/`/`design/` link scan returned `NO_BROKEN_LINKS`.)*
   - **`ErrorHandlingAudit`:** All `catch` blocks tagged `[ErrorOutcome]`, all `Result<T>.Err` routed through `*Errors.cs` factories, `OperationCanceledException` never swallowed into `Result.Err`.
6. **Minimal Diffs & Untracked Files:** Preserve unrelated working-tree files (e.g., `scraper-test.py`).

---

## 1. Verified Codebase Audit Findings (File:Line Evidence Ledger)

Every finding below was verified directly against the repository by 4 parallel read-only audits on `2026-12-26`.

### 1.1 Feature Flags (`lite` Tier) & Security/Leak Defects

| Area | File:Line | Verified Defect | Impact |
|---|---|---|---|
| **Surface silently ignored** | `packages/MostaqlK.Foundation/Core/FeatureFlags/FeatureFlagEvaluator.cs:26,33,36-75` | Stores `FeatureSurface Surface`, exposes it on `:33`, **never consults it inside `IsEnabled()`**. Zero `Channel`, `Environment`, `Source`, parent/child, targeting-rule, or evaluation-reason support. | Cannot target Desktop Canary vs Mobile Stable vs Admin vs Telegram. |
| **Silent default on typos** | `FeatureFlagEvaluator.cs:66-75` | Returns `PlainBool.False` silently for unregistered/typo'd `FeatureFlagKey` instead of failing loudly. | Typos mask dead flags permanently. |
| **Comment-only metadata** | `packages/MostaqlK.Foundation/Core/FeatureFlags/FeatureFlags.cs:13-50` | 10 flat 2-segment keys (`core.*`, `mobile.*`, `platform.*`, `telegram.*`); `owner`/`type`/`review-by` exist only in inline `//` comments; zero `parent`, `cleanup_ticket`, `mode`, `status`, `platforms`, or targeting rules. | Cannot enforce `scale` governance, parent cascades, or expiry gates. |
| **Dead `IAuthorityBus` signal** | `packages/MostaqlK.Foundation/Authority/AuthoritySignals.cs:35` | `FeatureFlagOverridden` has **0 publishers and 0 subscribers**. `FeatureFlagEvaluator` holds an immutable constructor snapshot and cannot live-reload. | Contradicts `docs/contract/feature_flag_gating.md:19-20`. |
| **OFF API returns `401` before `404`** | `apps/admin/src/MostaqlK.Admin/Api/Platform/PlatformApiEndpoints.cs:22-25,72` | `MapGroup` attaches `.RequireAuthorization(...)` (`:23`) **before** `.AddEndpointFilter(PlatformApiRequestFilter.InvokeAsync)` (`:24`). | Unauthenticated callers receive `401` when `platform.api_v1` is OFF, leaking route existence. |
| **OFF API `404` leaks flag existence** | `apps/admin/src/MostaqlK.Admin/Api/Platform/PlatformApiEndpoints.cs:84-85` | Returns `PlatformApiErrors.NotFound("Platform API v1 is not enabled.")`. | Violates `/ff` non-negotiable: OFF must return the **exact same** `404` body/headers/timing as an unknown route. |
| **`.env` flags silently ignored in Telegram** | `apps/telegram/Configuration/TelegramEnvironment.cs:171` & `apps/telegram/.env.example:34-39` | `ReadDotEnv` uses `DotNetEnv.Env.NoEnvVars().Load(path).ToDotEnvDictionary()` (never writes to process env), while `FeatureFlagEvaluator` reads `ProcessEnvironment.Get(...)`. Also `.env.example:34-39` omits `MOSTAQLK_FF_TELEGRAM_SAVED_QUERIES` and lists Admin's `MOSTAQLK_FF_PLATFORM_API_V1`. | Setting `MOSTAQLK_FF_*` in `apps/telegram/.env` **silently does nothing**. |
| **Undeclared env var in Telegram** | `apps/telegram/Configuration/TelegramEnvironment.cs:85` | Reads `MOSTAQLK_TG_MAX_QUERY_FEEDS_PER_CYCLE` — missing from `EnvironmentVariableNames.cs`, `EnvironmentRegistry.cs`, and `.env.example`. | Undocumented knob invisible to `EnvironmentHygieneGate`. |
| **Android `JobScheduler` kill-switch bypass** | `apps/mobile/Platforms/Android/Background/PollJobService.cs:112-152` | Never checks `MobileBackgroundPolling`. Meanwhile `AndroidBackgroundPollController.cs:95`, `PollForegroundService.cs:123`, `IosBackgroundPollController.cs:66`, and `BgAppRefresh.cs:118` fail-open when `_featureFlags is null`. | `StoreCompliant` Android background polling bypasses the kill switch. |
| **Telegram `/filter` leaks when OFF** | `apps/telegram/Application/CommandMenuRegistrar.cs:35-37` & `BotCommandService.cs:89-95` | Menu registers `/filter` from `TelegramBotCommands.Catalog` (`:46`) unconditionally when `TelegramSavedQueries` is OFF; `PendingInputKind.Query` routes to `HandleQueryInputAsync` without checking the flag. | Partial-disable leak (UI advertises & processes a closed feature). |
| **Admin fallback ctor drops overrides** | `apps/admin/src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:72` | Secondary constructor builds `new FeatureFlagEvaluator(FeatureSurface.AdminWeb)` **without `ISettingsRepository`**. | Silently ignores `ff_*` overrides outside DI. |
| **`CoreBidHistory` split-brain write** | `apps/admin/src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:1700-1713` | When `CoreBidHistory` is OFF, Admin **still writes `project_bidders`** (skips only `project_bid_observations`), diverging from `runtime/.../EnrichmentWorker.cs:200-209` (which skips `ReplaceForProjectAsync` entirely). | Inconsistent OFF semantics between Admin and Client pipelines. |
| **Dead / unbound FF plumbing** | `FeatureGates.cs` (0 prod callers; unregistered in Admin/Telegram), `FeatureFlagShortcuts.cs` (0 prod callers), `FeatureVisibleExtension.cs:36` (0 XAML uses, raw `string Flag`, static non-reactive), `ParityMetricsObserver.cs:119,580` (0 prod DI registrations), `SettingsViewModel.cs:268,274` (0 UI bindings), `TelegramDigestBatching` & `TelegramWebhookMode` (0 prod callers) | Built but unwired or partially wired. | Misleading surface area & zero live gating on UI views. |
| **Docs registry drift** | `docs/feature-flags/ff.config.json:1-3`, `docs/feature-flags/index.md:7,60`, `AGENTS.md:329` | `ff.config.json` is `{"tier": "lite"}`; no `README.md` with `<!-- ff-registry:start/end -->`; zero Flag Dossiers; `index.md:7` says "two" release flags (there are **3**); `index.md:60` claims all declared flags default `true`; `AGENTS.md:329` omits `MauiIos`, `TelegramBot`, `Web`. | Registry disagrees with live defaults and breaks `ff_check.py`. |

### 1.2 Axis Model, Environment SSOT & Channel Isolation Defects

| Area | File:Line | Verified Defect |
|---|---|---|
| **Divergent surface enums** | `packages/MostaqlK.Types/Brands/AppSurface.cs:13-26` vs `packages/MostaqlK.Foundation/Core/FeatureFlags/FeatureSurface.cs:6-13` | `AppSurface` has `{Desktop, Mobile, Admin, Web}` (**missing `Telegram`**; collapses Android/iOS). `FeatureSurface` has `{MauiDesktop, MauiAndroid, AdminWeb, MauiIos, TelegramBot}` (**missing `Web`**). |
| **Telegram misidentifies as Admin** | `CurrentPlatform.cs:42-48` & `apps/telegram/Program.cs` | `AppPlatform.Headless => AppSurface.Admin`. Telegram never initializes `CurrentPlatform`, so `LayerContext.Surface` and `SurfaceSelect` falsely report **`AppSurface.Admin`** inside `apps/telegram`. |
| **Missing `LayerAxis.Environment`** | `packages/MostaqlK.Foundation/Core/Layers/LayerAxis.cs:1-36`, `LayerContext.cs:1-42` | Only `{Source, Channel, Surface}` exist. `LayerContext.For(...)` cannot override `Channel` or `Environment` for offline matrix evaluation. |
| **Cross-source patch leak bug** | `runtime/MostaqlK.Runtime/Features/Settings/SettingsCatalog.cs:91,108-113` | Iterates `patches.Where(p => p.Value.Key == key)` **without checking `p.Key.Matches(ctx)`** (works only because callers pre-filter to 1 source). Filters `OnlyForSurface` manually instead of using `LayerAxis.Surface`. |
| **`EnvironmentCapabilities` missing FF gate** | `packages/MostaqlK.Foundation/Core/Environment/EnvironmentCapabilities.cs` | No `CanOverrideFeatureFlags` capability; `EnvironmentValidator.cs:27-30` skips wildcard `MOSTAQLK_FF_*`, so typos pass boot silently. |
| **Sentry env bypasses SSOT** | `apps/desktop/MauiProgram.cs:130-134`, `apps/mobile/MauiProgram.cs:120-124` | Uses `#if DEBUG "debug" #else "production"` instead of `EnvironmentModeParser.ToCanonicalName(EnvironmentContext.Mode)`. |
| **`apps/admin` zero channel isolation** | `MostaqlK.Admin.csproj`, `Program.cs:117`, `AdminOptions.cs:26-33`, `apps/admin/Dockerfile:19-25` | No `<Channel>` MSBuild props, never calls `ChannelIdentity.SetHostChannel`, hardcodes DataProtection `"MostaqlK.Admin"`, unsuffixed `admin_live.db`/`identity.db`/`hangfire.db`/`settings.json`, Dockerfile never passes `-p:Channel`. |
| **`apps/telegram` FALSE channel claim** | `EnvironmentRegistry.cs:184`, `apps/telegram/.env.example:25`, `SqliteSubscriberRepository.cs:14-16` | Docs claim `telegram.sv{N}.db` is `(channel-isolated)`, **but `TelegramDatabase.CreateFactory` hardcodes `Path.Combine(dataRoot, "telegram.sv1.db")` with ZERO `ChannelIdentity` usage** and no `<Channel>` MSBuild props. |
| **`apps/web` zero channel/FF + env drift** | `apps/web/astro.config.ts`, `apps/web/src/lib/env/mode.ts:5-21` | Comment claims `MOSTAQLK_ENV` is accepted as alias, **but code only reads `APP_ENV`**; omits `"tests"` and `"stg"` aliases accepted by `.NET`; zero channel/cookie isolation or FF plumbing. |

### 1.3 `/fc` Capability Tree, Manifests, `LexiconResolver` & Per-Surface Defects

| Area | File:Line | Verified Defect |
|---|---|---|
| **Flat manifest lookup (0 ancestor walk)** | `capabilities/MostaqlK.Capabilities/Core/Capabilities/SourceCapabilityManifest.cs:80,105-108` | `_byId.GetValueOrDefault(id)` does **no parent/ancestor walk**. `CapabilityGranularity` (`Feature\|Micro\|Column`) hardcodes a 3-tier assumption. `IsSupported` treats `AuthenticatedOnly` as fully supported even on anonymous hosts. |
| **Missing structural `Partial` state** | `CapabilityAvailability.cs:6-19` | Only `{Public, AuthenticatedOnly, Unsupported, Exclusive}` — cannot honestly declare partial structural support. |
| **`EvaluateWithFlag` ignores `surface`** | `CapabilityEvaluator.cs:157-185` | Validates `Enum.IsDefined(surface)` (`:169`), then ignores `surface` (`:174`). Callers must pass raw `FeatureFlagKey?` instead of consulting external `CapabilityFlagBindings`. |
| **Hardcoded bilingual row props** | `CapabilityEvaluator.cs:59-60` | `ParityMatrixRow` hardcodes `LabelEn`/`LabelAr` instead of resolving `LabelKey` + `LanguageTag` via `LanguageDictionaryService`. |
| **Mostaql manifest contradiction** | `sources/MostaqlK.Sources.Mostaql/MostaqlSource.cs:75,100` vs `SourceAccessPolicy.cs:40-44` | Declares `Attachments = Public` while `NeedsSessionForFullEnrichment = true` and `SourceAccessPolicy` states anonymous attachments resolve to a `/register?...` stub. `HasOwnProfileRead`/`HasWafTokenPath` stay `false` despite registered implementations. |
| **Nafezly manifest drift** | `sources/MostaqlK.Sources.Nafezly/NafezlySource.cs:118` vs `:187-199` | Declares `Attachments = Public`, yet `NafezlySource.SchemaMap` **omits `FieldKey.Attachments`**. |
| **Conflicting `Exclusive` mapping** | `apps/admin/.../SourcesApiModule.cs:71-76` vs `apps/telegram/Application/TelegramFieldSupport.cs:74` | Platform API maps `Exclusive → "Full"`, while Telegram maps `Exclusive → FieldSupport.Partial` (appends `" ~"` caveat marker!). |
| **Legacy `SourceCapabilities` still live** | `FieldCatalog.cs:48,58,75,88,106`, `DetailSchemaRenderer.cs:164`, `ProjectDetailsViewModel.cs:599,807`, `SettingsCatalog.cs:160-177` | `FieldSpec.RequiredCapability` has **0 production readers**. Rendering still uses `HasExecutorInfo`/`HasBidderRows` and untyped string `VisibilityFlag`, bypassing `CapabilityManifest` and `CoreBidHistory`. |
| **MAUI zero live `/fc` & `LexiconResolver` UI** | `SettingsViewModel.cs:215-281`, `LexiconExtension.cs:16-53`, `ProjectCardViewModel.cs:233-248` | All `SettingsViewModel` `/fc` & lexicon properties have **0 UI bindings**. `LexiconExtension` has **0 XAML usages**, is non-reactive, and returns `.Singular` only. `ProjectCardViewModel` checks `CatalogServices` as a proxy and matches literal `"عدد المقترحات"`. |
| **Admin Blazor zero live `/fc` & `LexiconResolver` UI** | `DashboardReaderContracts.cs:127-148`, `AdminPageCatalog.cs:125-152`, `DashboardPageReader.cs:765-811`, `PlatformContracts.cs:115-176` | `CapabilityParityDashboardReader` & `GateNoticesFor` are **never called**. `ReadFreelancersAsync` renders generic empty message for `mostaql` instead of `Reason` + `SuggestedSourcesToAdd`; `All sources` shows `Ok` with zero `Partial` banner; `ReadClientsAsync` prints `"—"` for `nafezly` hire rate; `MostaqlPlatformDescriptor`/`NafezlyPlatformDescriptor` hardcoded. |
| **Platform API v1 bypasses `/fc`, `LexiconResolver` & `PlatformEnablement`** | `SourcesApiModule.cs:40-105`, `CategoriesApiModule.cs:54`, `PlatformApiModuleSupport.cs:190`, `SavedQueriesApiModule.cs:82` | `SourcesApiModule` ignores `PlatformEnablement`, bypasses `CapabilityEvaluator`, drops `Plural` & `Neutral` lexicon fallback, hardcodes `DisplayNameAr`, never calls `TryReadMask`. `CategoriesApiModule` ignores `PlatformEnablement` & copies `LabelAr` into `["en"]`. `ownerRating` hardcoded `null`. Cached `SavedQueriesApiModule` ignores `PlatformEnablement`. |
| **Telegram breaks OCP completely** | `MostaqlK.Telegram.csproj:30-31`, `TelegramFieldSupport.cs:18-42`, `PlatformApiHttpClient.cs:341-377,420-426`, `BotCommandService.cs:354-356`, `DeliveryWorkerService.cs:63-64`, `TelegramMessageFormatter.cs:205-207` | Directly references `MostaqlK.Sources.{Mostaql,Nafezly}`; hardcodes `[MostaqlSource.Instance, NafezlySource.Instance]`; discards `capabilities`, `lexicon`, `DisplayName`, `CurrencyPlacement`, `ProposalCountText` from `/api/v1/sources`; coarse feature caps (`Budget→Economics`, `OwnerRating→Clients`) make `/fc` a no-op; renders raw lowercase IDs (`⬜ mostaql`); omits source line on alert cards; always puts currency as suffix. |
| **`LegacyDefaultSource` (`mostaql`) crash coupling** | `apps/desktop/MauiProgram.cs:175`, `apps/mobile/MauiProgram.cs:159`, `apps/admin/.../Program.cs:162`, `SourcePipelineOrchestrator.cs:58-64`, `GlobalAppStatusService.cs:52`, `SettingsShapesPage.xaml.cs:297,340,347,437-438,453` | Crashes with `KeyNotFoundException`/`InvalidOperationException` if `mostaql` is omitted/disabled; Desktop `SettingsShapesPage` imports `MostaqlSource.Instance`/`NafezlySource.Instance`. |
| **`IAuthorityBus` gaps** | `SettingsViewModel.cs:560`, `NotificationDispatcher.cs:74-92`, `apps/admin`, `apps/desktop` | `SettingsViewModel` double-publishes `SourceEnablementChanged` (`PlatformEnablement.TrySetEnabled:114` already publishes it); `NotificationDispatcher` only logs without flushing queued items; `apps/admin` and `apps/desktop` UI have **0 subscribers**. |

### 1.4 `ParserTests` Gate Blind Spots

| Gate | File:Line | Verified Blind Spot |
|---|---|---|
| **`FeatureFlagGate`** | `apps/admin/tools/ParserTests/FeatureFlagGate.cs:94-99` | **Omits `apps/telegram` and `apps/web`** from `scanRoots`; doesn't verify markdown `Default` values, `scale` metadata, parent cycles, cleanup tickets, expiry, or dossier drift. |
| **`TestNoSourceIdStringLiteralsInSharedCode`** | `apps/admin/tools/ParserTests/Program.cs:3922-4001` | **Omits `apps/telegram`**; matches quoted strings only in `*.cs` — misses `MostaqlSource.Instance`, `NafezlySource.Instance`, `SourceId.Mostaql`, `MostaqlPlatformDescriptor`, `.razor`, `.xaml`. |
| **`EnvironmentHygieneGate`** | `apps/admin/tools/ParserTests/EnvironmentHygieneGate.cs` | Checks `.env.example → EnvironmentRegistry` only (misses `code → EnvironmentRegistry`); wildcard `MOSTAQLK_FF_*` accepts typos. |
| **`CapabilityAndLexiconGate`** | `apps/admin/tools/ParserTests/CapabilityAndLexiconGate.cs:149,176-199,442-443` | Doesn't require all 20 baselines; checks `Reason` on `Unsupported` only (not `Partial`/`AuthenticatedOnly`); checks `SchemaColumnRef` only; doesn't cross-check `CapabilityManifest` vs `SourceCapabilities`/`SchemaMap` or live callers; hardcodes `[MostaqlSource.cs, NafezlySource.cs]`. |
| **`MobileContractsGate`** | `apps/admin/tools/ParserTests/MobileContractsGate.cs:259-266,290-295` | Checks poll controllers + `BgAppRefresh` for `MobileBackgroundPolling` but **misses `PollJobService.cs`**. |

---

## 2. Clean Architecture 5-Tier Placement (CCP / CRP / Zero-Domain Purity)

**Hard Rule fixing the earlier draft's flaw:** Product flag keys (`Telegram`, `Upwork`, `Personalization`) and host-specific domain facades (`ITelegramFeatureFacade`, `IMobileFeatureFacade`, `IPlatformApiFeatureFacade`) are **STRICTLY FORBIDDEN** inside `packages/MostaqlK.Foundation`. Every component sits in the exact tier matching its change cadence and actor (CCP/CRP), enforced mechanically by **`FoundationPurityGate` (`G9`)**:

| Tier | Owns (Exact Modules) | Constitutional Prohibition |
|---|---|---|
| **`packages/MostaqlK.Types`** *(Tier 1–3, zero deps)* | Value types ONLY: `FeatureFlagKey`, `FlagRuleId`, `BucketSubjectKey`, `ReleaseChannel`, `FlagType`, `FlagMode`, `FlagStatus`, `AppSurface`, `FeatureSurface`, `CapabilityId`. | Zero behavior engines, zero I/O, zero product names. |
| **`packages/MostaqlK.Foundation`** *(Zero-Domain Purity, neutral kernel)* | Generic **Functional Core** of `/ff`: `FeatureFlagDefinition`, `FlagEvaluationContext`, `FlagTargetingRule`, `FlagEvaluationResult`, `FlagSnapshot`, `FlagRuleEngine` (pure, zero I/O, zero `ISettingsRepository`/`ProcessEnvironment`!).<br>Ports/Seams: `IFeatureFlagSource` (Date-Don't-Marry), `IFeatureFlagEvaluator`, `IAuthorityBus` (`FeatureFlagOverridden` + `FeatureFlagOverrideCleared`).<br>Shared axes: `LayerAxis` (+ `Environment`), `LayerKey`, `LayerContext`, `LayerResolver`, `EnvironmentMode`, `EnvironmentCapabilities` (+ `CanOverrideFeatureFlags`), `ChannelIdentity`.<br>Bugfree primitives: `FlagBooleanParser`, `StickyBucketHash`, `FlagRuleMatch`, `FeatureFlagErrors` (`FF-001`..`FF-008`). | **ZERO product names** (`mostaql`, `nafezly`, `upwork`, `telegram`, `mobile`, `personalization`), **ZERO I/O**, **ZERO `IFeatureFlagSource` implementations**. |
| **`capabilities/MostaqlK.Capabilities`** *(Pure domain policy, zero I/O, zero NuGet)* | Cross-surface product flag catalog: `MostaqlKFlags` (`ops.sources.module.enabled`, `ops.personalization.module.enabled`, `ops.analytics.bid_history.enabled`, `ops.diagnostics.parity_metrics.enabled`, `rel.sources.upwork.enabled`).<br>External **`CapabilityFlagBindings`** (keeps manifests pure!).<br>Cross-surface **Domain Facades**: `ISourcesFeatureFacade`, `IPersonalizationFeatureFacade`, `IAnalyticsFeatureFacade`.<br>Full `/fc` engine: `SourceCapabilityManifest.Resolve` (ancestor walk), `CapabilityAvailability.Partial`, `ArtifactBindings`, `CapabilityEvaluator.EvaluateEffective`, `FeatureAccess`, `EffectiveSourceCatalog`, `LexiconResolver`, `ParityReport`, `CapabilityDegradationProfile` (Bugfree Rule #7 table), `CapabilityErrors` (`FC-001`..`FC-006`). | Zero I/O, zero SQLite/HTTP/NuGet, zero host-only flags (`MobileBackgroundPolling`, `PlatformApiV1`, `Telegram*`), zero hardcoded source IDs or Arabic literals. |
| **`runtime/MostaqlK.Runtime`** *(Imperative Shell & Adapters)* | `RuntimeFeatureFlagEvaluator` (composes `FlagRuleEngine` + `IAuthorityBus` lock-free `FrozenDictionary` swap + `ProcessEnvironment` + `IFeatureFlagSource` + `TimeProvider`).<br>`LocalFlagSnapshotCache` (atomic copy-on-write offline snapshot cache with TTL, stale-fallback, corrupt-file preservation).<br>`SettingsFeatureFlagSource` (`ISettingsRepository` adapter implementing `IFeatureFlagSource`).<br>**Null Objects:** `NullSourcePipeline`.<br>Fixed `SettingsCatalog.cs:91` (`p.Key.Matches(ctx)`). | Zero UI frameworks, zero `sources/*` imports, zero cross-app sync. |
| **`apps/mobile`** *(Owning host)* | `MobileFlags` (`ops.mobile.background_polling.enabled`), `IMobileFeatureFacade`, `NoOpBackgroundPollController` (Null Object), `PollJobService` kill-switch gate. | Never puts `MobileFlags` in `Foundation`. |
| **`apps/admin`** *(Owning host + 3NF authority)* | `AdminFlags` (`ops.platform_api.v1.enabled`), `IPlatformApiFeatureFacade`, **`AdminFeatureFlagSchemaModule`** (3NF SQLite server authority), `SqliteFeatureFlagRepository : IFeatureFlagSource`, `FlagsApiModule` (`GET /api/v1/flags/evaluate`, `GET/PATCH /api/v1/admin/flags`), channel isolation (`MOSTAQLK_CHANNEL`), live `/parity` view. | Never leaks raw flag table to consumer endpoints; never puts `AdminFlags` in `Foundation`. |
| **`apps/telegram`** *(Owning host)* | `TelegramFlags` (`ops.telegram.*`, `rel.telegram.*`), `ITelegramFeatureFacade`, `RemoteFlagSource : IFeatureFlagSource` (fetches `/api/v1/flags/evaluate` into `LocalFlagSnapshotCache`), `NoOpDeliveryWorker` (Null Object), channel-isolated `telegram[.canary].sv{N}.db`, `.env` bridge for `MOSTAQLK_FF_*`. | Zero direct `MostaqlK.Sources.*` refs; zero hardcoded `RegisteredSources`. |
| **`apps/desktop`** *(Owning host)* | Composes cross-surface facades (`ISourcesFeatureFacade`, `IPersonalizationFeatureFacade`, `IAnalyticsFeatureFacade`), `IAuthorityBus` UI subscriptions, `RemoteFlagSource`/`LocalFlagSnapshotCache` when connected. | Zero `MostaqlSource.Instance` refs in UI (`SettingsShapesPage`). |
| **`apps/web`** *(Isolated Astro/TS)* | `src/lib/flags/stickyBucketHash.ts` (verified against **shared C#/TS golden vectors**!), `APP_CHANNEL` + cookie suffix, `MOSTAQLK_ENV` + `"tests"`/`"stg"` parity in `mode.ts`. | Zero `.NET` coupling; never ships unreleased OFF flag names to client JS bundle. |

---

## 3. Data Storage & API Distribution Architecture (3NF SQLite + Platform API v1 + Offline Cache)

Replaces vague "remote snapshot / `ISettingsRepository`" with an explicit, production-grade **3NF storage, delivery, and offline-resilience architecture** obeying MostaqlK's Dumb-Store SQLite Law and `/api-design-patterns`.

### 3.1 Server Authority — `AdminFeatureFlagSchemaModule : ISchemaModule` (`admin.feature_flags` v1)
Lives in `apps/admin/src/MostaqlK.Admin/Persistence/AdminFeatureFlagSchemaModule.cs` (`DependsOn = ["core"]`). **Strict 3NF — zero JSON rule blobs, `INTEGER` `0`/`1` with `CHECK`, UTC ISO-8601 `"O"`, zero `datetime('now')` in SQL:**

```sql
-- 1. Flag definitions (single source of metadata; mirrors docs/feature-flags/README.md)
CREATE TABLE IF NOT EXISTS ff_definitions (
    flag_key       TEXT PRIMARY KEY,
    type           TEXT NOT NULL CHECK (type IN ('ops', 'release', 'experiment', 'permission')),
    mode           TEXT NOT NULL CHECK (mode IN ('soft_gate', 'hard_off')),
    status         TEXT NOT NULL CHECK (status IN ('draft', 'rolling_out', 'on', 'off', 'retired')),
    parent_key     TEXT NULL,
    owner          TEXT NOT NULL,
    safe_default   INTEGER NOT NULL CHECK (safe_default IN (0, 1)),
    review_by_utc  TEXT NOT NULL,
    cleanup_ticket TEXT NULL,
    description    TEXT NOT NULL,
    row_version    INTEGER NOT NULL DEFAULT 1,
    updated_at_utc TEXT NOT NULL,
    FOREIGN KEY (parent_key) REFERENCES ff_definitions(flag_key)
);

-- 2. Declarative 4D targeting rules (NULL column = wildcard; mapped 1:1 to FlagTargetingRule)
CREATE TABLE IF NOT EXISTS ff_targeting_rules (
    rule_id          TEXT PRIMARY KEY,
    flag_key         TEXT NOT NULL,
    priority         INTEGER NOT NULL,
    enabled          INTEGER NOT NULL CHECK (enabled IN (0, 1)),
    surface          TEXT NULL,
    channel          TEXT NULL CHECK (channel IS NULL OR channel IN ('stable', 'canary')),
    environment      TEXT NULL CHECK (environment IS NULL OR environment IN ('development', 'test', 'staging', 'production')),
    source_id        TEXT NULL,
    min_app_version  TEXT NULL,
    rollout_permille INTEGER NOT NULL DEFAULT 10000 CHECK (rollout_permille BETWEEN 0 AND 10000),
    UNIQUE (flag_key, priority),
    FOREIGN KEY (flag_key) REFERENCES ff_definitions(flag_key) ON DELETE CASCADE
);

-- 3. 1NF/3NF required client capabilities per rule (zero JSON array!)
CREATE TABLE IF NOT EXISTS ff_rule_capabilities (
    rule_id       TEXT NOT NULL,
    capability_id TEXT NOT NULL,
    PRIMARY KEY (rule_id, capability_id),
    FOREIGN KEY (rule_id) REFERENCES ff_targeting_rules(rule_id) ON DELETE CASCADE
);

-- 4. Scoped operational overrides (time-bounded kill switches; audited in audit_log)
CREATE TABLE IF NOT EXISTS ff_overrides (
    override_id    TEXT PRIMARY KEY,
    flag_key       TEXT NOT NULL,
    surface        TEXT NULL,
    channel        TEXT NULL CHECK (channel IS NULL OR channel IN ('stable', 'canary')),
    environment    TEXT NULL CHECK (environment IS NULL OR environment IN ('development', 'test', 'staging', 'production')),
    source_id      TEXT NULL,
    enabled        INTEGER NOT NULL CHECK (enabled IN (0, 1)),
    reason         TEXT NOT NULL,
    actor_id       TEXT NOT NULL,
    expires_at_utc TEXT NULL,
    updated_at_utc TEXT NOT NULL,
    FOREIGN KEY (flag_key) REFERENCES ff_definitions(flag_key) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS ix_ff_overrides_flag_expires
    ON ff_overrides (flag_key, expires_at_utc);
```

### 3.2 Platform API v1 Flag Delivery & Operator Endpoints (`/api-design-patterns` T1/T2 + OWASP)

| Endpoint | Policy & Scope | Contract & Security Guarantees |
|---|---|---|
| **`GET /api/v1/flags/evaluate`** | `"ApiConsumer"` (`flags:read`) | **Zero-delivery-leak consumer endpoint:** Evaluates server-side for the authenticated consumer's `(Surface, Channel, Environment, AppVersion, Subject)`. **NEVER** returns the full flag table; **NEVER** emits names of unreleased OFF flags (`draft`/`off` `release`/`experiment` flags are omitted completely). Response: `{ "flags": { "ops.sources.module.enabled": true }, "ttlSeconds": 300, "evaluatedAtUtc": "..." }`. Sets strong `ETag` + `If-None-Match` → **`304 Not Modified`**, `Cache-Control: private, max-age=60, must-revalidate`, `Vary: Authorization, X-Api-Key`. Client-supplied `platform`/`channel`/`version` headers are **never authorization**. |
| **`GET /api/v1/admin/flags`** | `"Administrator"` (BFLA) | Lists full `ff_definitions` + targeting rules + active overrides + overdue `review_by` warnings with BOPLA allowlisted DTOs (zero raw entity leakage). |
| **`PATCH /api/v1/admin/flags/{flagKey}`** | `"Administrator"` (BFLA) | Uses **`PatchValue<T>`** (4-state `unspecified`/`null`/value), **`UnmappedMemberHandling.Disallow`** (BOPLA `400`), **`ETag`/`If-Match` → `412 Precondition Failed`** (optimistic concurrency, never `409`), **`Idempotency-Key` + SHA-256 → `409`**, **`validateOnly: true` dry-run** (computes & returns exact blast-radius preview of affected surfaces/channels/sources with **zero DB writes** and never poisons dedup cache!), immutable `audit_log` entry, and `RFC 9457` `application/problem+json` errors. |
| **`POST /api/v1/admin/flags/{flagKey}:override`** / **`:clearOverride`** | `"Administrator"` (BFLA) | Custom methods (`:` verb, never overloaded `PATCH`!) for time-bounded kill-switch overrides with mandatory `reason`. Publishes `FeatureFlagOverridden` / `FeatureFlagOverrideCleared` on `IAuthorityBus` inside Admin immediately. |

### 3.3 Client Offline Persistence (`LocalFlagSnapshotCache` in `runtime/MostaqlK.Runtime`)
- Installed apps (`apps/desktop`, `apps/mobile`) and headless hosts (`apps/telegram`) persist the last evaluated snapshot atomically (`temp file + replace` inside channel-isolated `Settings/flags.snapshot.json`, or dedicated SQLite table):
  `{ "flags": { ... }, "etag": "\"...\"", "fetchedAtUtc": "...", "ttlSeconds": 300 }`
- **Failure semantics:**
  - First launch offline → compiled-in `SafeDefault` (`false` for `release`/`experiment`/`permission`, `true` for `ops`).
  - Online fetch `304 Not Modified` → refresh `fetchedAtUtc` without rewriting payload.
  - Network/server error with existing snapshot within TTL → serve cached snapshot silently.
  - Network/server error with stale snapshot past TTL → serve stale snapshot for `ops` (configurable grace window) and log `FF-004` warning; corrupt JSON → preserve corrupt file for forensics (never destructively overwrite) and fall back to compiled `SafeDefault`.

---

## 4. Design Patterns, `/bugfree` 4-Layer Discipline, Error Contracts & OCP Proof

### 4.1 Design Patterns Matrix
| Pattern | Where Applied | Problem It Eliminates |
|---|---|---|
| **Functional Core / Imperative Shell** | `FlagRuleEngine` + `CapabilityEvaluator` (pure in `Foundation`/`Capabilities`) vs `RuntimeFeatureFlagEvaluator` + `AdminFeatureFlagSchemaModule` (shell) | Makes 100% of targeting, cascade, bucketing, and coverage math deterministic and mock-free testable. |
| **Chain of Responsibility** | 6-step evaluation pipeline: (1) Ancestor ceiling → (2) `IAuthorityBus` override → (3) Env var (`__SOURCE` > global > `LegacyAlias`) → (4) `IFeatureFlagSource` (DB/cache/settings) → (5) `FlagTargetingRule[]` → (6) `SafeDefault`. | Eliminates scattered, inconsistent precedence logic. |
| **Specification Pattern** | Immutable `FlagTargetingRule` predicates mapped 1:1 to 3NF `ff_targeting_rules` + `ff_rule_capabilities`. | Targets arbitrary `(Surface, Channel, Environment, Source, AppVersion, Capabilities, RolloutPermille)` without forked flag keys. |
| **Strategy at the Edge** | `CaptureSnapshot(ctx)` evaluates once per HTTP request / poll tick / VM activation and selects concrete strategy at composition edge. | Eliminates intra-request split-brain and repeated `IsEnabled` checks inside loops. |
| **Null Object Pattern** | `NullSourcePipeline`, `NoOpDeliveryWorker`, `NoOpBackgroundPollController`. | Eliminates every nullable `_featureFlags` fail-open bug (`PollForegroundService`, `AndroidBackgroundPollController`, `BgAppRefresh`, `IosBackgroundPollController`). |
| **Adapter / Date-Don't-Marry Seam** | `IFeatureFlagSource` (`SettingsFeatureFlagSource`, `SqliteFeatureFlagRepository`, `RemoteFlagSource`, future `OpenFeatureSource` / `UnleashSource`). | Passes the 1-file swap test — moving to a SaaS flag provider later touches zero core/app code. |
| **Domain Facade** | Placed per-tier/per-app per CCP/CRP (§2). | UI & business logic never see flag keys, `FeatureFlagEvaluator`, or provider SDKs. |

### 4.2 `/bugfree` 4-Layer Single-Origin Helpers & Golden Vectors
1. **Conventions:** `FlagRuleMatch` (single definition of `null == wildcard` across C# and SQL filtering).
2. **Primitives:**
   - `FlagBooleanParser.TryParse(PlainString)` — total over `true/1/on` vs `false/0/off` (case-insensitive, trimmed), never throws on messy input.
   - `StickyBucketHash.ComputePermille(FeatureFlagKey, BucketSubjectKey)` — SHA-256 mod `10_000` returning `0..9999`, verified by **shared C# / TypeScript golden vectors** (`tests/fixtures/ff-sticky-bucket-vectors.json`) consumed by both `MostaqlK.Engine.Tests` and `apps/web` Vitest!
   - `FeatureFlagKey` canonical regex + env/settings/legacy-alias mappers (one definition).
3. **Shorthands:** `CoverageRollup` (`Full`/`Partial`/`Unavailable` algebra), `LayerKey` specificity/tie-breaker.
4. **Business / Notation Profiles (Bugfree Rule #7):**
   - **`CapabilityDegradationProfile`** (`capabilities/MostaqlK.Capabilities/Core/Capabilities/CapabilityDegradationProfile.cs`): ONE shared degradation engine configured by a declarative profile table (`maui_card`, `maui_detail`, `admin_kpi`, `admin_table`, `platform_api_dto`, `telegram_card`) defining exact rendering directives for `Full`, `Partial`, `UnavailableBySource`, `DisabledByFlag` — zero ad-hoc switches across 6 surfaces!

### 4.3 `/architecture` Error Contracts (`FF-NNN` & `FC-NNN`)
- **Throw:** Startup/registration invariants ONLY (parent cycle detected, duplicate `FlagRuleId`/`priority`, invalid `ff.config.json`, unregistered `FeatureFlagKey` typo in dev/test).
- **`Result<T>` (`FeatureFlagErrors.cs` `FF-001`..`FF-008`, `CapabilityErrors.cs` `FC-001`..`FC-006`):**
  - `FF-001` invalid flag key · `FF-002` parent cycle/missing · `FF-003` unregistered flag · `FF-004` remote/cache fetch failed (served stale/default) · `FF-005` corrupt snapshot preserved · `FF-006` override rejected (`Production` lock) · `FF-007` optimistic concurrency `412` (`If-Match` mismatch) · `FF-008` idempotency conflict `409`.
  - `FC-001` undeclared baseline leaf · `FC-002` missing degraded `Reason` · `FC-003` invalid artifact binding · `FC-004` missing lexicon translation · `FC-005` manifest/schema mismatch · `FC-006` conflicting `Exclusive` mapping.
- **`Neither`:** Non-critical telemetry tagged `[ErrorOutcome]`. `OperationCanceledException` is **never** caught into `Result.Err`.

### 4.4 OCP 4-Extension Proof Table
| Extension | Exact Files Touched | Shared Code Edited? |
|---|---|---|
| **1. Add a new flag** | Owning tier's flag file (`MostaqlKFlags` / `MobileFlags` / `AdminFlags` / `TelegramFlags`), `docs/feature-flags/README.md` row, optional dossier (`docs/feature-flags/<key>/index.md`). | **Zero** edits to `FlagRuleEngine`, `RuntimeFeatureFlagEvaluator`, or `ParserTests`. |
| **2. Add a new source (`upwork`)** | `sources/MostaqlK.Sources.Upwork/*`, host `.csproj` + 1-line `AddUpworkSource()`, `rel.sources.upwork.enabled` targeting rule + dossier. | **Zero** edits to `CapabilityEvaluator`, `LexiconResolver`, `runtime/`, `MostaqlK.Maui.Shared`, `apps/mobile`, `apps/admin`, `apps/telegram`, `Mostaql`, or `Nafezly`. |
| **3. Add a new surface (`DiscordBot`)** | Add enum member to `AppSurface`/`FeatureSurface` (`SurfaceMapper`), new host `apps/discord` with `DiscordFlags` + `IDiscordFeatureFacade`. | **Zero** edits to `FlagRuleEngine`, `CapabilityEvaluator`, `Sources.*`, or sibling hosts. |
| **4. Add a new targeting axis (`TenantTier`)** | Add property to `FlagEvaluationContext`, optional column on `ff_targeting_rules`, 1 predicate in `FlagRuleMatch` + `LayerAxis`. | **Zero** edits to any Domain Facade, view, or source manifest. |

---

## 5. `scale` Registry, Flag Dossiers & Two-Step Migration Table

- **`docs/feature-flags/ff.config.json`:** `tier: "scale"`, `dossier_form: "full"`, `registry: "required"`, `naming_pattern: "^(ops|rel|exp|perm)(\\.[a-z][a-z0-9_]*){2,4}$"`, `naming_enforced: true`, `require: { owner, review_by, cleanup_ticket, parent_resolves }`, `dossier_required_for: ["hard-off", "multi-platform"]`, `review_days: { release: 60, experiment: 45, ops: 180, permission: 180 }`, `code_roots: ["packages", "capabilities", "runtime", "sources", "apps"]`.
- **`docs/feature-flags/README.md`:** Machine-managed 11-column table inside `<!-- ff-registry:start -->` … `<!-- ff-registry:end -->` (`ff_check.py` compatible).
- **`docs/feature-flags/index.md`:** Map-first router linking `README.md` + every dossier (satisfies `DocsIntegrityGate`).
- **Full Flag Dossier (`docs/feature-flags/<key>/index.md`):** 17 YAML fields + all 12 mandatory sections (`What it is`, `Why it is flagged/closed`, `Design notes`, `Current state and scope`, `Platform matrix`, `Surface inventory` with 18 kinds & 5 states + drift anchors, `How to close` outside-in, `How to reopen` inside-out numbered steps, `Data and migrations`, `Verification`, `Drift log`, `References`).

| Legacy `lite` Key | New Canonical `scale` Key | Owning Tier / File | Type | Parent | Safe Default | Cleanup Ticket |
|---|---|---|---|---|---|---|
| *(new master)* | `ops.sources.module.enabled` | `Capabilities/MostaqlKFlags` | `ops` | — | `true` | — |
| `core.personalization` | `ops.personalization.module.enabled` | `Capabilities/MostaqlKFlags` | `ops` | — | `true` | — |
| `core.bid_history` | `ops.analytics.bid_history.enabled` | `Capabilities/MostaqlKFlags` | `ops` | — | `true` | — |
| `core.parity_metrics` | `ops.diagnostics.parity_metrics.enabled` | `Capabilities/MostaqlKFlags` | `ops` | — | `true` | — |
| `mobile.background_polling` | `ops.mobile.background_polling.enabled` | `apps/mobile/MobileFlags` | `ops` | — | `true` | — |
| `platform.api_v1` | `ops.platform_api.v1.enabled` | `apps/admin/AdminFlags` | `ops` | — | `true` | — |
| *(new master)* | `ops.telegram.module.enabled` | `apps/telegram/TelegramFlags` | `ops` | — | `true` | — |
| `telegram.bot_delivery` | `ops.telegram.delivery.enabled` | `apps/telegram/TelegramFlags` | `ops` | `ops.telegram.module.enabled` | `true` | — |
| `telegram.new_signups` | `ops.telegram.signups.enabled` | `apps/telegram/TelegramFlags` | `ops` | `ops.telegram.module.enabled` | `true` | — |
| `telegram.digest_batching` | `rel.telegram.delivery.digest_batching` | `apps/telegram/TelegramFlags` | `release` | `ops.telegram.delivery.enabled` | `false` | `TG-201` |
| `telegram.webhook_mode` | `rel.telegram.transport.webhook_mode` | `apps/telegram/TelegramFlags` | `release` | `ops.telegram.module.enabled` | `false` | `TG-202` |
| `telegram.saved_queries` | `rel.telegram.queries.saved_queries` | `apps/telegram/TelegramFlags` | `release` | `ops.telegram.module.enabled` | `false` | `TG-203` |
| *(new reference rollout)* | `rel.sources.upwork.enabled` | `Capabilities/MostaqlKFlags` | `release` | `ops.sources.module.enabled` | `false` | `SRC-101` |

---

## 6. Ordered Phased Execution Plan (Phases 0 → 8)

- **Phase 0 — Documentation First & `scale` Governance:** Author ADR `docs/decisions/ff-scale-and-fc-matrix-architecture.md`, upgrade `ff.config.json` → `scale`, create `docs/feature-flags/README.md` (11-column markers), rewrite `docs/feature-flags/index.md` (fixing `"two"` release flags & `"true for declared flags"` drift), add PR checklist, update pillar docs (`settings`, `display`, `seams`, `gates`, `db`, `error`), `docs/TYPES_CATALOG.md`, `AGENTS.md:329`.
- **Phase 1 — Unified 4D Axes, `LayerResolver` Fix & Full Channel Isolation:** Align `AppSurface`/`FeatureSurface`/`AppPlatform` (add `Telegram`, `PlatformApi`, `PublicWeb`; fix `CurrentPlatform.Surface` in Telegram), add `LayerAxis.Environment` + `CanOverrideFeatureFlags`, fix `SettingsCatalog.cs:91` (`p.Key.Matches(ctx)`), fix Desktop/Mobile Sentry env (`EnvironmentContext.Mode`), register `MOSTAQLK_CHANNEL` & `MOSTAQLK_TG_MAX_QUERY_FEEDS_PER_CYCLE`, add channel isolation to `apps/admin` (DataProtection + data root + Dockerfile), `apps/telegram` (`telegram[.canary].sv{N}.db`), and `apps/web` (`APP_CHANNEL` + cookie suffix + `mode.ts` `MOSTAQLK_ENV` + `"tests"`/`"stg"`).
- **Phase 2 — Pure `/ff` Core (`Foundation`), Runtime Shell (`Runtime`), 3NF Store & API (`Admin`), Tier-Owned Flags/Facades:** Build `FlagRuleEngine` + Bugfree helpers (`FlagBooleanParser`, `StickyBucketHash` + C#/TS golden vectors, `FlagRuleMatch`) + `FeatureFlagErrors` (`FF-001`..`FF-008`) + `IFeatureFlagSource` in `Foundation` (Zero-Domain Purity!); build `RuntimeFeatureFlagEvaluator` (`IAuthorityBus` lock-free swap + child cascade) + `LocalFlagSnapshotCache` + `SettingsFeatureFlagSource` in `Runtime`; build `AdminFeatureFlagSchemaModule` + `SqliteFeatureFlagRepository` + `FlagsApiModule` (`GET /api/v1/flags/evaluate`, `GET/PATCH /api/v1/admin/flags`, `:override`/`:clearOverride`) in `Admin`; place `MostaqlKFlags`/`MobileFlags`/`AdminFlags`/`TelegramFlags` and their Domain Facades in their owning tiers/apps; wire `LegacyAliases` dual-read; update `PublicAPI.Unshipped.txt`.
- **Phase 3 — Full `/fc` Engine, `/ff` × `/fc` Composition & Manifest Repair:** Add `CapabilityAvailability.Partial`, `SourceCapabilityManifest.Resolve` (top-down Restrictive Ceiling + fail-closed baseline), `ArtifactBindings`, `CapabilityFlagBindings`, `CapabilityDegradationProfile` (Bugfree Rule #7 table), `CapabilityErrors` (`FC-001`..`FC-006`), `EffectiveSourceCatalog`, `CapabilityEvaluator.EvaluateEffective` (fixing ignored `surface` bug & removing hardcoded `LabelEn`/`LabelAr`); fix `MostaqlSource` (`Attachments = AuthenticatedOnly`) and `NafezlySource` (`SchemaMap` parity); eliminate `LegacyDefaultSource` (`mostaql`) startup crash coupling everywhere.
- **Phase 4 — Close Every Audited Leak, Bypass & Authority Bug:** Fix `PlatformApiEndpoints.cs:22-25,84-85` (flag check before auth + byte-identical unknown-route `404`), `TelegramEnvironment.cs:171` `.env` bridge + `.env.example`, `PollJobService.cs:112-152` + Null Object controllers (zero fail-open), `CommandMenuRegistrar.cs:35-37` + `BotCommandService.cs:89-95` (`/filter` + `PendingInputKind.Query`), `AdminIngestionStore.cs:72,1700-1713` (DI + `CoreBidHistory` parity), `SettingsViewModel.cs:560` double-publish + `NotificationDispatcher` grouper purge + Desktop `IAuthorityBus` subscriptions, dead plumbing cleanup.
- **Phase 5 — Wire Live `/fc`, Domain Facades & `LexiconResolver` Across All 5 Surfaces:** MAUI (`DetailSchemaRenderer`, `ProjectDetailsViewModel`, `ProjectCardViewModel`, `SettingsCatalog`, reactive `LexiconExtension` w/ plurals); Admin Blazor (generic `PlatformContracts`, unconditional `PlatformEnablement`, `/parity` page, `GateNoticesFor` + `DashboardPageReader` banners, `LexiconResolver`); Platform API v1 (`SourcesApiModule` via `EffectiveSourceCatalog`/`CapabilityEvaluator`/`LexiconResolver` w/ plurals+neutral+`Accept-Language`+`TryReadMask`, `CategoriesApiModule` `"en"` fix, `SavedQueriesApiModule` enablement check); Telegram (remove direct `MostaqlK.Sources.*` refs & hardcoded `RegisteredSources`, preserve `capabilities`/`lexicon`/`DisplayName`/`CurrencyPlacement`/`ProposalCountText` from API, leaf-level `TelegramProjectField` bindings, canonical `Exclusive` parity); `apps/web` parity + stale marketing copy fix.
- **Phase 6 — Multi-Platform Flag Dossiers & OCP Reference Walkthrough (`upwork` on Desktop Canary Only):** Author full dossiers for `ops.personalization.module.enabled`, `ops.analytics.bid_history.enabled`, `ops.mobile.background_polling.enabled`, `ops.platform_api.v1.enabled`, `ops.sources.module.enabled`, `rel.sources.upwork.enabled`. Document `sources/MostaqlK.Sources.Upwork/` + `AllowWhen(MauiDesktop, Canary, upwork)` + `DenyAllRemaining()` (Option A Desktop-only mount vs Option B universal mount — recommended for zero-rewire promotion), proving 0 shared-code edits.
- **Phase 7 — Locked-Oracle 4-Ring Test Matrix & Mechanical Gates (`G1`–`G10`):**
  - **Ring 1 (Mock-Free Pure Core):** `FlagRuleEngine`, parent cascade, cycle throw, `StickyBucketHash` **shared C#/TS golden vectors**, `FlagBooleanParser`, `CoverageRollup`, `CapabilityDegradationProfile`, arbitrary-depth `CapabilityId` (1/2/4/6 segments, boundary check `"order"` ≠ `"order_fulfillment"`), `LexiconResolver`.
  - **Ring 2 (Contract-Verified Fakes + Real SQLite):** `IFeatureFlagSourceContractTests` run identically against `FakeFeatureFlagSource` AND `SqliteFeatureFlagRepository` (`AdminFeatureFlagSchemaModule`, `PRAGMA foreign_key_check == 0`, 3NF FK cascades on `ff_targeting_rules`/`ff_rule_capabilities`/`ff_overrides`).
  - **Ring 3 (Hostile API & E2E):** Byte-identical `404` leak test (`GET /api/v1/projects` unauth + auth vs unknown route); `GET /api/v1/flags/evaluate` zero-delivery-leak test (OFF unreleased flags absent); `PATCH /api/v1/admin/flags/{key}` `ETag`/`If-Match` `412` + `Idempotency-Key` 20x race + `validateOnly: true` zero-write blast-radius preview; `IAuthorityBus` live reload + child cascade; offline stale-cache & corrupt-file preservation; `TelegramEnvironment` `.env` override test; 4-state zero-fake-zero suite across all 5 surfaces; `upwork` Desktop-Canary E2E proof.
  - **Ring 4 (`ParserTests` Gates `G1`–`G10`, all with `scanned >= N` floors):**
    - `G1` Zero provider-ID literals/static refs (`MostaqlSource.Instance`, `SourceId.Mostaql`, `MostaqlPlatformDescriptor`, `.cs`/`.razor`/`.xaml`, **including `apps/telegram`**)
    - `G2` Multi-artifact binding verification (`SchemaColumn`, `ApiDtoField`, `UiWidget`, `TelegramCardField`, `FilterFacet`)
    - `G3` Mandatory `Reason` on `Unsupported`, `Partial`, AND `AuthenticatedOnly`
    - `G4` Complete bilingual `LabelKey` + `Singular`/`Plural` + source `LanguagePacks`
    - `G5` Zero inline locale literals (dynamic across ALL registered sources)
    - `G6` Arbitrary-depth & ancestor-ceiling proof (bans `CapabilityGranularity` switches)
    - `G7` Pure manifest check (bans flags/`ChannelIdentity` in `sources/**`) + `FeatureFlagGate` scanning `apps/telegram` & `apps/web` + `README.md`/dossier/expiry/cleanup-ticket parity
    - `G8` Zero fake-zero behavioral matrix tests
    - **`G9` (`FoundationPurityGate`):** Fails if `packages/MostaqlK.Foundation` references product flag names (`Mostaql`, `Nafezly`, `Upwork`, `Telegram`, `Personalization`, `BidHistory`) or domain facades!
    - **`G10` (`FacadeBoundaryGate`):** Fails if UI Views/ViewModels/Razor/Telegram Handlers call `IFeatureFlagEvaluator.IsEnabled` directly instead of their Domain Facade!
    - Plus `EnvironmentHygieneGate` (`code → EnvironmentRegistry` + exact `MOSTAQLK_FF_*` names) and `MobileContractsGate` (`PollJobService.cs`).
- **Phase 8 — Operational Governance & Two-Step Retirement:** Remove `LegacyAliases` after 1 release cycle; enforce installed-client hold rule (keep flag config until min supported app version ≥ N); monthly `ff_audit.py --age` + `ff_check.py --drift --strict`; post-incident kill-switch drills; park closed `hard-off` tests (`[Trait("Category", "DormantFF")]`) + keep tombstone `404` tests.

---

## 7. Verification Commands (PowerShell 5.1)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1 -Quick
python "$env:USERPROFILE\.gemini\config\skills\ff\scripts\ff_check.py" --dir docs/feature-flags --root . --drift --strict
python "$env:USERPROFILE\.gemini\config\skills\ff\scripts\ff_audit.py" --root . --dir docs/feature-flags --age
dotnet test apps/admin/tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj
dotnet test apps/admin/tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj
dotnet test apps/telegram/tests/MostaqlK.Telegram.Tests/MostaqlK.Telegram.Tests.csproj
Push-Location apps/web; bun test; Pop-Location
```

---

## 8. Master Execution Checklist
- [ ] **Phase 0:** ADR, `ff.config.json` (`scale`), `README.md` (11-column markers), `index.md` map fix, PR checklist, pillar docs, `TYPES_CATALOG.md`, `AGENTS.md`.
- [ ] **Phase 1:** Unified axes, `LayerAxis.Environment`, `SettingsCatalog.cs:91`, Sentry SSOT, Channel isolation (`admin`, `telegram`, `web`), `mode.ts`, `EnvironmentRegistry`.
- [ ] **Phase 2:** Domain-pure `Foundation` `/ff` core + Bugfree helpers + C#/TS golden vectors + `FF-001`..`FF-008`; `Runtime` shell + `LocalFlagSnapshotCache` + `IAuthorityBus` live reload; `Admin` 3NF `AdminFeatureFlagSchemaModule` + `FlagsApiModule`; tier-owned flags & 6 Domain Facades; `LegacyAliases`; `PublicAPI.Unshipped.txt`.
- [ ] **Phase 3:** `Partial` state, ancestor walk, `ArtifactBindings`, `CapabilityFlagBindings`, `CapabilityDegradationProfile`, `FC-001`..`FC-006`, `EffectiveSourceCatalog`, `Mostaql`/`Nafezly` `Attachments` fixes, remove `LegacyDefaultSource` crashes.
- [ ] **Phase 4:** Close `PlatformApiEndpoints` `401`/`404` leaks, `TelegramEnvironment` `.env` bridge, `PollJobService` + Null Objects, `/filter` gate, `AdminIngestionStore`, `SettingsViewModel` double-publish + `NotificationDispatcher` purge, dead plumbing cleanup.
- [ ] **Phase 5:** Wire live `/fc`, Domain Facades & `LexiconResolver` across Desktop, Mobile, Admin Blazor (`/parity`), Platform API v1, Telegram (drop direct `MostaqlK.Sources.*` refs!), and `apps/web`.
- [ ] **Phase 6:** Multi-platform dossiers + `rel.sources.upwork.enabled` Desktop-Canary OCP walkthrough.
- [ ] **Phase 7:** Ring 1–4 tests, golden vectors, Contract-Verified Fakes, hostile API/leak/concurrency tests, `G1`–`G10` gates, CI `ff_check.py`/`ff_audit.py`.
- [ ] **Phase 8:** Two-step `LegacyAliases` removal, monthly audits, kill-switch drills.
