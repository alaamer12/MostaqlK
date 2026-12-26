# Project Topology ADR: MostaqlK

- **Status:** Active (Enforced via `.csproj` DAG and `TopologyBoundaryGate`)
- **Date:** 2026-12-10 · **Commit:** `4036a5c` · **App-Version:**
  `maui 1.0.4.dev122 / admin 1.0.3`
- **Mode:** Brownfield Migration (Clean Top-Level Restructure)
- **Primary Stack:** `.NET 10` (C# — MAUI Desktop `apps/desktop` & Mobile
  `apps/mobile` sharing `packages/MostaqlK.Maui.Shared`, Blazor Server Admin
  `apps/admin`, Shared Core Class Libraries) + Astro/Bun/PocketBase
  (`apps/web`, isolated)
- **Supersedes / Builds on:**
  [`engine-package-relocation.md`](engine-package-relocation.md),
  [`full-typing-tiers-adoption.md`](full-typing-tiers-adoption.md),
  [`desktop-mobile-host-split.md`](desktop-mobile-host-split.md)

---

## 1. Product Ontology Card

- **What MostaqlK fundamentally is:** A multi-platform freelance market
  intelligence and opportunity-monitoring system composed of independent local
  runtimes — a MAUI desktop/mobile client (`apps/desktop` + `apps/mobile`,
  sharing `packages/MostaqlK.Maui.Shared`) for real-time project discovery,
  smart notifications, and personal bidding intelligence, and a Blazor Server
  admin workbench (`apps/admin`) for large-scale ingestion, DuckDB analytics,
  and market health diagnostics — consuming volatile external freelance
  platforms through uniform canonical contracts.
- **Dominant structural tensions:**
  1. **Ownership Uncertainty ("We Don't Know"-Driven):** Intelligence and
     decision capabilities (such as `WinnabilityEngine`,
     `ProfileCompletenessEngine`, `CanonicalValueNormalizer`,
     `CapabilityEvaluator`, `LexiconResolver`, `BudgetBandProfile`,
     `HttpFailurePolicy`, and future cross-surface classifiers) may originate
     inside one surface (e.g., `apps/admin` diagnostics charts and filters) and
     later become required inside another surface in an entirely different UX
     shape (e.g., the MAUI clients' (`apps/desktop`/`apps/mobile`) Smart
     Notification suppression or project-card badges), using the exact same
     pure analysis logic.
  2. **Blast-Radius & Churn Asymmetry:** External site adapters (`Mostaql`,
     `Nafezly`, and future platforms) break whenever upstream HTML/DOM markup
     or anti-bot gates drift (`T -> T+1`). Meanwhile, pure analytical
     capabilities and core runtime persistence/pipelines must remain
     compile-time insulated from HTML scraper churn and isolated per platform
     under Open/Closed Principle (OCP) seams.
  3. **Inversion of Control (Intra-App Static vs. Live):** Within each
     independent host (the MAUI hosts `apps/desktop`/`apps/mobile` and
     `apps/admin`), static configuration/settings/cookie-vault views coexist
     with long-lived autonomous background loops (`SourcePipeline`,
     `WorkerPool`, `NotificationGrouper`, `IngestionBackgroundService`).
     Configuration mutations (disabling a source, toggling fake-project
     notification suppression, invalidating session cookies, or overriding
     feature flags) must take effect in active pipelines without letting static
     UI/Settings code import pipeline internals or letting navigation unmount
     background workers.
  4. **Purpose vs. Substrate Inversion (Gate 4):** Historically, the retired
     `packages/MostaqlK.Engine` assembly conflated five incompatible lifecycles
     into one `.csproj` (`Core/Analysis` + `Core/Capabilities` pure domain,
     `Sources/*` volatile scrapers, `Infrastructure/*` SQLite/HTTP,
     `Services/Pipeline` live background orchestration, and `Features/*` glue),
     while hiding `capabilities/` and `sources/` beneath a generic engine
     label. Elevating `capabilities/`, `sources/`, and `runtime/` to depth-1
     tiers makes the root layout directly communicate what MostaqlK is and
     does.
- **Rejected stereotypes and why they fail here:**
  - **Monolithic `packages/MostaqlK.Engine` (historical, retired):** Fused
    volatile HTML parsers (`Sources/`), SQLite repositories
    (`Infrastructure/Database/`), live background workers
    (`Services/Pipeline/`), and pure decision logic (`Core/Analysis/`) in a
    single `.csproj`, allowing analysis helpers to drift toward I/O
    dependencies and forcing cross-cutting rebuilds on scraper markup tweaks.
  - **Generic 2-tier monorepo (`apps/` + `packages/`):** Keeping reusable
    intelligence inside `apps/admin` locks the MAUI clients
    (`apps/desktop`/`apps/mobile`) out of sharing cross-surface classification
    or analytics rules without code duplication, while placing rich product
    intelligence inside neutral `packages/` destroys Zero-Domain Purity and
    turns `packages/` into an unmaintainable junk drawer.
  - **Clean / Hexagonal Root (`domain/`, `application/`, `infrastructure/`,
    `presentation/`):** Splits every cohesive capability horizontally across
    four top-level folders, obscuring the product's primary architectural seams
    (multi-target pure capabilities, per-platform isolated volatile connectors,
    and intra-app static-to-live authority).

---

## 2. Evidence & Assumption Ledger

Every structural premise below is directly verified from repository inspection
or explicitly confirmed by the user; zero unresolved `[UNVERIFIED]` items
remain.

| Dimension                                  | Fact / Decision                                                                                                                                                                                                                                            | Status                            | Source / Evidence                                                                                                                                    |
| ------------------------------------------ | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------- |
| Runnable targets / binaries                | Four .NET apps (`apps/desktop`, `apps/mobile`, `apps/admin`, `apps/telegram`) share capabilities in-process (plus any future `.NET` worker/CLI); `apps/web` (Astro/Bun/PocketBase) stays isolated                                                          | `[OBSERVED]` + `[USER-CONFIRMED]` | [`MostaqlK.slnx`](../../MostaqlK.slnx), [`apps/web/package.json`](../../apps/web/package.json), User Q1 confirmation                                 |
| Cross-app data & execution authority       | The MAUI apps (`apps/desktop`, `apps/mobile`) and `apps/admin` run fully locally and independently in their own memory/storage; zero shared live runtime server or cross-app state dependency                                                              | `[USER-CONFIRMED]`                | User Q2 confirmation (Admin in Blazor memory/SQLite/DuckDB; Desktop in MAUI SQLite/pipeline)                                                         |
| Rule / threshold updates                   | Identical pure capability functions execute in both Admin and Desktop as code-versioned releases; zero Admin-to-Desktop live rule sync                                                                                                                     | `[USER-CONFIRMED]`                | User Q4 confirmation ("same function runs in both blazor and desktop app... no sync")                                                                |
| Top-level root tiers                       | 5-tier root: `apps/`, `capabilities/`, `sources/`, `runtime/`, `packages/`                                                                                                                                                                                 | `[USER-CONFIRMED]`                | User Q5 confirmation                                                                                                                                 |
| `capabilities/` granularity                | Single `capabilities/MostaqlK.Capabilities` assembly with subfolder-per-capability isolation + `ParserTests` cross-capability gate (extract standalone `.csproj` only if heavy deps like ML.NET/ONNX arrive)                                               | `[USER-CONFIRMED]`                | User Q6 confirmation                                                                                                                                 |
| `sources/` granularity                     | One `.csproj` per external platform (`sources/MostaqlK.Sources.Mostaql`, `sources/MostaqlK.Sources.Nafezly`, etc.) for compile-time OCP isolation                                                                                                          | `[USER-CONFIRMED]`                | User Q9 confirmation                                                                                                                                 |
| `packages/` type contract scope            | Keep `packages/MostaqlK.Types` unified as the `/typing` Tier-1/2/3 shared type contract assembly, alongside `packages/MostaqlK.Foundation` for neutral primitives/Bugfree/contracts                                                                        | `[OBSERVED]` + `[USER-CONFIRMED]` | [`docs/TYPES_CATALOG.md`](../TYPES_CATALOG.md), [`MostaqlK.Types.csproj`](../../packages/MostaqlK.Types/MostaqlK.Types.csproj), User Q7 confirmation |
| Intra-app live authority                   | Explicit typed in-process Authority Event Bus (`IAuthorityBus`) inside `packages/MostaqlK.Foundation` (contract) and `runtime/MostaqlK.Runtime` (implementation), with Settings/Enablement/CookieVault as Writers and Pipelines/Notifications as Enforcers | `[USER-CONFIRMED]`                | User Q8 confirmation                                                                                                                                 |
| Legacy mixed Engine footprint (superseded) | Historical `packages/MostaqlK.Engine` (now deleted) previously housed `Core/`, `Features/`, `Infrastructure/`, `Models/`, `Services/`, and `Sources/` in one `.csproj`                                                                                     | `[HISTORICAL — Retired]`          | Pre-migration baseline superseded by the 5-tier `.csproj` split                                                                                      |
| Migration execution                        | Clean top-level restructure into 5 tiers (`packages/`, `capabilities/`, `runtime/`, `sources/`, `apps/`) executed in Wave 1                                                                                                                                | `[OBSERVED]` + `[USER-CONFIRMED]` | [`MostaqlK.slnx`](../../MostaqlK.slnx), 5-tier `.csproj` files, User Q3 & Q10 confirmations                                                          |

---

## 3. Tier Contract Matrix

Every depth-1 directory answers **one sharp binary Yes/No question** (the
5-Second Placement Test). If a module answers "Yes" to two tiers or zero tiers,
split its boundary before merging.

| Tier                | Single Defining Question (Binary Yes/No)                                                                                                  | Allowed Knowledge                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                    | Constitutional Prohibitions (Forbidden Knowledge / Actions)                                                                                                                                                                                                                         | Allowed Outbound Dependencies                                                                                                                                              |
| ------------------- | ----------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **`apps/`**         | *Is this an executable delivery host or composition root (`maui`, `admin`, `telegram`, `web`)?*                                           | Host UI/UX frameworks (WinUI/MAUI, Blazor/MudBlazor, Astro), host-specific analytics projections (DuckDB/Hangfire in Admin), local OS integrations (tray/toast/startup), DI composition, page/route shells                                                                                                                                                                                                                                                                                                           | Never implement reusable cross-target domain scoring/classification logic (`WinnabilityEngine`, `ProfileCompletenessEngine`, canonical normalizers) exclusively inside one `.NET` app host; never share state across `apps/*` directly                                              | `capabilities/`, `sources/`, `runtime/`, `packages/` (`apps/web` stays zero-.NET-deps)                                                                                     |
| **`capabilities/`** | *Is this a pure, host-agnostic domain decision, analysis, classification, normalization, or capability model?*                            | Pure functions & deterministic domain models built on Tier 1–3 types (`Core/{Analysis,Business,Canonical,Capabilities,Domain,Formatting,Notifications,Parsing/{ParseProfile,SelectorMap},Sources,Terminology}`, `Models/`)                                                                                                                                                                                                                                                                                           | **Zero I/O, zero NuGet deps:** forbidden from importing SQLite, Dapper, DuckDB, `HttpClient`, `HtmlAgilityPack`, Hangfire, MAUI, Blazor, OS APIs, or scraping selectors; zero awareness of which `app/` invokes it                                                                  | `packages/` only (`MostaqlK.Types`, `MostaqlK.Foundation`)                                                                                                                 |
| **`sources/`**      | *Does this translate a specific external platform's HTML/API/WAF wire protocol into canonical domain inputs?*                             | One `.csproj` per platform (`MostaqlK.Sources.Mostaql`, `MostaqlK.Sources.Nafezly`, ...): `ISourceModule`, source descriptor, HTML/JSON parsers, `CapabilityManifest`, `SourceLexicon`, `ISourceNormalizer`, site-specific HTTP/WAF session probes                                                                                                                                                                                                                                                                   | Forbidden from referencing sibling `sources/*` projects, directly writing to UI/Notifications/Analytics DBs, or putting general cross-platform decision formulas inside site adapters                                                                                               | `packages/`, `capabilities/`, `runtime/` (acyclic; consumes `ISourceModule`, `Infrastructure.Http.SourceHttpRequestExecutor`, `Services.Pipeline`, `Services.Diagnostics`) |
| **`runtime/`**      | *Does this execute stateful local I/O, persistence, background polling, notification orchestration, or intra-app authority dispatch?*     | `Authority/InProcessAuthorityBus.cs`, SQLite repositories & `SchemaMigrationRunner`, `DbWriteContext`, `CookieStore`, `HttpClientPolicyFactory`/`SourceHttpRequestExecutor`, `Core/Parsing/{FieldInferenceEngine,HtmlStructureEngine}`, `Core/Sources/ISourceModule`, `Features/{Projects,Settings}`, `WorkerPool`, `SourcePipeline`, `NotificationGrouper`, `SourceFeedStore`                                                                                                                                       | Forbidden from referencing `sources/*` or `apps/*`, embedding UI view frameworks (MAUI XAML / Blazor Razor), or hardcoding platform-specific HTML parsing or site literals (uses `ISourceModule` / `ISourceDescriptor` / registry abstractions); forbidden from calling across apps | `packages/`, `capabilities/`                                                                                                                                               |
| **`packages/`**     | *Is this a foundational contract, `/typing` wrapper, Bugfree utility, or domain-agnostic infrastructure substrate consumed across tiers?* | `MostaqlK.Types` (Tier 1 `Primitives/`, Tier 2 `Brands/`, Tier 3 `Shapes/`) + `MostaqlK.Foundation` (`Authority/{IAuthorityBus,IAuthoritySignal,AuthorityEnvelope,AuthoritySignals}`, Bugfree `Core/{Conventions,Primitives,Shorthands}`, `Core/{Languages,FeatureFlags,Platform,Layers,Diagnostics,Navigation}`, `Core/Utilities/StringNormalization.cs` using BCL `WebUtility.HtmlDecode`, `Core/Sources/{ISettingsRepository,SettingsScope}`, `Infrastructure/Http/HttpErrors.cs`, `Result.cs`, `DomainError.cs`) | Strictly forbidden from importing `apps/`, `capabilities/`, `sources/`, or `runtime/`, doing SQLite/HTTP I/O directly, or holding host-specific UI/lifecycle engines                                                                                                                | Internal acyclic DAG (`MostaqlK.Foundation` -> `MostaqlK.Types`; `MostaqlK.Types` has zero deps)                                                                           |

---

## 4. Annotated Root ASCII Tree (Depth 1–2 Only)

```text
MostaqlK/
├── apps/                                # Runnable hosts & composition roots (no cross-app imports)
│   ├── desktop/                         # 100% .NET 10 MAUI Desktop host (Windows/MacCatalyst UI, tray, local SQLite DB)
│   ├── mobile/                          # 100% .NET 10 MAUI Mobile host (Android/iOS RTL TabBar UI, channel-isolated app IDs, local SQLite DB)
│   ├── admin/                           # Blazor Server analytics/ingestion workbench (DuckDB, Hangfire, Admin UI)
│   ├── telegram/                        # Headless Telegram bot consumer of Platform API v1 (long polling, telegram.sv{N}.db)
│   └── web/                             # Isolated Astro + Bun + PocketBase web surface (zero .NET dependency)
├── capabilities/                        # Pure, host-agnostic domain intelligence, normalization & contracts (zero I/O, zero NuGet)
│   └── MostaqlK.Capabilities/           # Core/{Analysis,Business,Canonical,Capabilities,Domain,Formatting,Notifications,Parsing/{ParseProfile,SelectorMap},Sources,Terminology}, Models/
├── sources/                             # Isolated external-platform wire/HTML/WAF adapters (1 .csproj per site, OCP)
│   ├── MostaqlK.Sources.Mostaql/        # Mostaql module, parsers, session probes, WAF tokens, manifest & lexicon
│   └── MostaqlK.Sources.Nafezly/        # Nafezly module, parsers, session probes, manifest & lexicon
├── runtime/                             # Stateful local execution kernel (persistence, pipelines, InProcessAuthorityBus)
│   └── MostaqlK.Runtime/                # Authority/InProcessAuthorityBus, Core/Parsing/{FieldInferenceEngine,HtmlStructureEngine}, Core/Sources/ISourceModule, Features/, Infrastructure/, Services/
├── packages/                            # Foundational contracts, /typing primitives/brands/shapes, neutral helpers & shared MAUI UI library
│   ├── MostaqlK.Types/                  # Documented /typing Tier-1 Primitives, Tier-2 Brands, Tier-3 Shapes (zero deps)
│   ├── MostaqlK.Foundation/             # Authority/ contracts, Bugfree Core/{Conventions,Primitives,Shorthands}, Languages, FeatureFlags, Platform, Layers, Diagnostics, Navigation, StringNormalization, HttpErrors, Result/DomainError
│   └── MostaqlK.Maui.Shared/            # Shared .NET 10 MAUI class library (ViewModels, DesignTokens, shared PlatformComponents, AppPaths, shared Resources/Styles)
├── docs/                                # Map-first subtrees (architecture/, contract/, steering/, pages/, decisions/, reference/) + root UNITS.md, TYPES_CATALOG.md, releases.md, toc.yml, index.md
└── tools/                               # Quality gate scripts, repo verification & solution-wide automation
```

---

## 5. Hidden Seams, Live Authority Sync & Lifecycle Handoff

### 5.1 Cross-App Independence (Admin vs. Desktop)

- **Decision (`[USER-CONFIRMED]` A2 & A4):** **Zero live sync or network
  authority channel exists between `apps/admin` and the MAUI apps
  (`apps/desktop`/`apps/mobile`).**
- Both hosts operate as autonomous local processes over their own local SQLite
  databases and in-memory state.
- Feature parity (such as `WinnabilityEngine`, `ProfileCompletenessEngine`, or
  future cross-surface classification rules) is achieved structurally: both
  hosts compile `capabilities/MostaqlK.Capabilities` in-process and invoke the
  exact same versioned function on their own inputs.

### 5.2 Intra-App Live Authority & Sync Channel (`IAuthorityBus`)

While Admin and Desktop never synchronize with each other, **within each
running host**, static configuration screens (`Settings`, `Onboarding`,
`PlatformEnablement`, `CookieVault`, feature-flag overrides) coexist with
autonomous background pipelines (`SourcePipeline`, `WorkerPool`,
`NotificationGrouper`, `IngestionBackgroundService`). Database polling or
direct Settings -> Pipeline references break tier isolation.

- **Contract Location:** `packages/MostaqlK.Foundation/Authority/`
  (`IAuthorityBus`, `IAuthoritySignal`, `AuthorityEnvelope<TSignal>`).
- **In-Process Engine Location:** `runtime/MostaqlK.Runtime/Authority/`
  (`InProcessAuthorityBus`).
- **Degraded / Dispatch Semantics:**
  - In-process synchronous/async fan-out with immutable signal snapshots and
    monotonic sequence numbers (`NonNegativeLong Sequence`).
  - Fault-isolated subscriber invocation (a failing enforcer logs via
    `InteractionLogger.Failure` / `TickerGuard` without crashing the Writer or
    sibling subscribers).
  - Re-conciliation invariant: every long-running pipeline also checks current
    snapshot state at loop/cycle start so events fired before a worker mounted
    are never missed.

| Intra-App Authority Signal                                                             | Authoritative Writer                                               | Local Enforcer(s)                                                                               | In-Flight Guarantee                                                                               |
| -------------------------------------------------------------------------------------- | ------------------------------------------------------------------ | ----------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------- |
| `SourceEnablementChanged` (source enabled/disabled)                                    | `PlatformEnablement` / Settings UI (`apps/*`)                      | `SourcePipeline` (`runtime/`), `IngestionBackgroundService` (`apps/admin`)                      | Immediately halts/skips scheduled ticks for disabled sources without tearing down the worker host |
| `NotificationPolicyChanged` (e.g., suppress fake projects / mute source notifications) | Settings / Preference Actions (`apps/desktop`/`apps/mobile`)       | `NotificationGrouper` / `NotificationDispatcher` (`runtime/` + `packages/MostaqlK.Maui.Shared`) | Suppresses or un-suppresses toast delivery on the next queued item immediately                    |
| `SessionCookiesInvalidated` (manual clear or 401/WAF reset)                            | `CookieStore` / `CookieVault` (`runtime/` / `apps/admin`)          | `SourceAccessPolicy` / `CookieJarProvider` / active crawl token                                 | Evicts cached HTTP cookies and triggers re-probe / pause instead of retrying stale credentials    |
| `FeatureFlagOverridden` (runtime flag toggle)                                          | `IFeatureFlagEvaluator` overrides (`packages/MostaqlK.Foundation`) | `CapabilityEvaluator` / `NotificationDispatcher` / UI ViewModels                                | Evaluators read updated override state immediately on next decision without restart               |

### 5.3 Static-to-Live Lifecycle & Navigation Handoff

- **Static Surfaces (`packages/MostaqlK.Maui.Shared/Features/Settings`,
  `apps/admin/Components/CookieVault.razor`, etc.):** Never directly
  instantiate, own, or dispose `WorkerPool`, `SourcePipeline`, or
  `IngestionBackgroundService`. Static views read immutable projection
  snapshots (`SourceFeedStore`, `DashboardPageReader`) and publish typed
  intents/signals via `IAuthorityBus` or `PlatformEnablement` /
  `ISettingsRepository`.
- **Host Process Lifetime:** Background runtimes are registered at app
  composition root (`MauiProgram.cs`, `apps/admin/Program.cs`) outside UI route
  navigation scopes. Switching pages in MAUI or Blazor detaches visual bindings
  only; background ingestion, drift logging (`FieldDriftLogger`), and
  `NotificationGrouper` timers keep running cleanly until host shutdown.

### 5.4 Third-Party Vendor & Site Seam Containment

- **External Platforms (`sources/MostaqlK.Sources.*`):** All CSS/XPath/DOM
  selectors (`HtmlAgilityPack`), anti-bot/WAF challenge handlers
  (`MostaqlWafTokenProvider`), session response probes, and source-specific
  string lexicons stay sealed inside each site's `.csproj`. External HTML types
  never cross into `capabilities/` or `runtime/`.
- **Admin Storage/Job Engines (`apps/admin/`):** DuckDB
  (`DuckDbAnalyticsProjection`) and Hangfire (`JobRegistry`, `DwrrScheduler`)
  stay scoped inside `apps/admin/` rather than leaking into `capabilities/` or
  `runtime/`.
- **Client Platform APIs (`apps/desktop/Platforms/`,
  `apps/mobile/Platforms/`):** WinUI notification COM activators, Windows
  Registry startup (`StartupService`), and Android platform services stay
  isolated behind interfaces defined cleanly for the MAUI host.

---

## 6. Concurrency & Authority Model

Confirmed `[USER-CONFIRMED]` (`Q2`, `Q4`) as **Single-Actor Local Runtimes with
Autonomous Background Workers** (no multi-human concurrent session editing or
CRDT conflict resolution applies):

- **Layer 1 — Pure Observation (Broadcast):** Worker heartbeats,
  `SourceFeedStore` snapshots, `FieldDriftLogger` NDJSON diagnostics, and
  DuckDB read projections fan out read-only with zero write conflicts.
- **Layer 2 — Commutative Data Edits (CRDT/OT):** *Not applicable* — neither
  MAUI nor Admin provides multi-user simultaneous editing over a shared live
  document.
- **Layer 3 — Non-Commutative Local Intents (Serialized Local Arbitration):**
  - **SQLite Writes (`DbWriteContext` + `WritePolicies` in `runtime/`):**
    Mutating database operations serialize cleanly through guarded write
    contexts so UI edits (preferences/profile tags) and background pipeline
    persistence never corrupt transactions.
  - **Enablement Lock (`PlatformEnablement`):** Prevents disabling the last
    enabled source atomically before publishing `SourceEnablementChanged` on
    `IAuthorityBus`.
  - **Cancellation & Cookie Races:** Invalidating session cookies emits
    `SessionCookiesInvalidated` and rotates/cancels in-flight scrape attempts
    through per-source locks in `CookieJarProvider` / `SourceAccessPolicy`.

---

## 7. Adversarial Stress-Test Report

| # | Adversarial Test (Stress-Test Bank)                                                | Probe & Impact on This Topology                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                           | Structural Adjustment Made (If Any)                                                                                                                                                                                                                                                                                                                                                                                  | Verdict  |
| - | ---------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------- |
| 1 | **Second Consumer / Cross-App Feature Reuse (Hypothetical `IsFakeProject` Probe)** | Suppose a pure classification rule (e.g., a future `IsFakeProject` detector) is built first for `apps/admin` analytics charts, then needed inside the MAUI clients (`apps/desktop`/`apps/mobile`) to power Smart Notification filtering ("notify only on real projects"). Under the 5-tier topology, the pure capability lives in `capabilities/MostaqlK.Capabilities` using only `MostaqlK.Types` + `MostaqlK.Foundation`. Both `apps/admin` and the MAUI clients invoke the identical function locally with zero code duplication and zero Admin <-> MAUI coupling.                     | Validated moving `Core/Analysis/*`, `Core/Business/*`, `Core/Canonical/*`, `Core/Capabilities/*`, `Core/Domain/*`, `Core/Formatting/*`, pure `Core/Notifications/*`, `Core/Parsing/{ParseProfile,SelectorMap}.cs`, `Core/Sources/*` (except `ISourceModule`/`ISettingsRepository`/`SettingsScope`), `Core/Terminology/*`, and `Models/*` out of retired `MostaqlK.Engine` into `capabilities/MostaqlK.Capabilities`. | **Pass** |
| 2 | **Mid-Flight Intra-App Authority Mutation**                                        | While `SourcePipeline` in the MAUI hosts finishes fetching a batch and queues toasts, the user opens Settings and changes notification suppression or disables `Nafezly`. Settings acts purely as a Writer onto `IAuthorityBus` (`packages/MostaqlK.Foundation/Authority/`), publishing `NotificationPolicyChanged` / `SourceEnablementChanged`. `NotificationDispatcher` and `SourcePipeline` (`runtime/` Enforcers) enforce the rule immediately without Settings importing `Pipeline` or `WorkerPool`.                                                                                 | Upgraded from silent direct polling inside runtime loops to explicit `IAuthorityBus` contract in `packages/MostaqlK.Foundation/Authority/` + `InProcessAuthorityBus` in `runtime/MostaqlK.Runtime/Authority/`.                                                                                                                                                                                                       | **Pass** |
| 5 | **Hidden First-Class Citizen Inversion**                                           | Inspecting depth-2 folders inside the retired `packages/MostaqlK.Engine` (`Core/Analysis`, `Core/Capabilities`, `Sources/`, `Infrastructure/Database`) using the Identity Removal Test showed that deleting `Capabilities` + `Sources` left only generic SQLite/HTTP plumbing, proving intelligence capabilities and platform adapters were hidden inside an engine monolith. Promoting `capabilities/` and `sources/` to depth-1 makes depth-1 readability immediately clear (`apps/`, `capabilities/`, `sources/`, `runtime/`, `packages/`).                                            | Dissolved retired `MostaqlK.Engine` monolith into distinct `capabilities/`, `sources/`, `runtime/`, and `packages/MostaqlK.Foundation/` tiers.                                                                                                                                                                                                                                                                       | **Pass** |
| 8 | **Volatile Platform Churn / Onboarding a 3rd Source (`T -> T+1`)**                 | Suppose a site redesign breaks `Nafezly` HTML selectors, or we add `sources/MostaqlK.Sources.Upwork`. Because each platform is its own `.csproj` in `sources/`, `capabilities/` and `runtime/` do not reference `sources/`, and sibling `sources/MostaqlK.Sources.Mostaql` cannot be referenced by `Nafezly`, the HTML blast radius is 100% localized to one `.csproj`.                                                                                                                                                                                                                   | Enforced 1-`.csproj`-per-site in `sources/` per User Q9 instead of a single combined `Sources` assembly.                                                                                                                                                                                                                                                                                                             | **Pass** |
| 9 | **5-Second Ambiguous File Placement Test**                                         | Trace 5 concrete files: (1) `WinnabilityEngine.cs` -> `capabilities/MostaqlK.Capabilities/Core/Analysis/Winnability/`; (2) `ProfileCrawlRunner.cs` -> `runtime/MostaqlK.Runtime/Services/Pipeline/`; (3) `StringNormalization.cs` (using BCL `WebUtility.HtmlDecode`) -> `packages/MostaqlK.Foundation/Core/Utilities/`; (4) `DetailParser.cs` -> `sources/MostaqlK.Sources.Mostaql/Parsing/`; (5) `IAuthorityBus.cs` -> `packages/MostaqlK.Foundation/Authority/` (`InProcessAuthorityBus.cs` -> `runtime/MostaqlK.Runtime/Authority/`). Every file lands deterministically in one tier. | Verified exact placement boundaries across `Foundation`, `Capabilities`, `Runtime`, and `Sources`.                                                                                                                                                                                                                                                                                                                   | **Pass** |

---

## 8. Enforcement Blueprint

### 8.1 Dependency Direction Matrix

| From \ To           | `apps/`                                                | `capabilities/`                                                                                            | `sources/`                                                                                                           | `runtime/`                                                                                                                                | `packages/`                                                         |
| ------------------- | ------------------------------------------------------ | ---------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------- |
| **`apps/`**         | App Isolated (no `admin` <-> `maui` <-> `web` imports) | **Allowed**                                                                                                | **Allowed** (DI composition registration only)                                                                       | **Allowed**                                                                                                                               | **Allowed**                                                         |
| **`capabilities/`** | **Forbidden**                                          | **Subfolder Isolated** (`ParserTests` blocks tangled cross-capability coupling unless explicitly declared) | **Forbidden**                                                                                                        | **Forbidden**                                                                                                                             | **Allowed**                                                         |
| **`sources/`**      | **Forbidden**                                          | **Allowed** (manifests, canonical contracts, terminology, domain models)                                   | **Sibling Isolated** (1 `.csproj` per site; `Mostaql` must not ref `Nafezly`)                                        | **Allowed** (acyclic; uses `ISourceModule`, `Infrastructure.Http.SourceHttpRequestExecutor`, `Services.Pipeline`, `Services.Diagnostics`) | **Allowed**                                                         |
| **`runtime/`**      | **Forbidden**                                          | **Allowed**                                                                                                | **Forbidden** (interacts via `ISourceModule` / `ISourceDescriptor` / registry interfaces registered at `apps/` root) | **Internal Only** (`Via IAuthorityBus Only` between Settings Writers & Pipeline/Notification Enforcers)                                   | **Allowed**                                                         |
| **`packages/`**     | **Forbidden**                                          | **Forbidden**                                                                                              | **Forbidden**                                                                                                        | **Forbidden**                                                                                                                             | **Internal Acyclic DAG** (`Foundation` -> `Types`; `Types` -> none) |

### 8.2 Ready-to-Paste `AGENTS.md` Governance Snippet

```markdown
## Repository Topology & Tier Contracts (5-Tier Architecture)

Top-level C# structure follows [`docs/decisions/repository-topology.md`](docs/decisions/repository-topology.md). Every new module or cross-project dependency must satisfy its tier's defining question:

### Tier Placement Rules (One Defining Question per Tier)

- `apps/`: **Question:** Is this an executable delivery host (`maui`, `admin`, `web`) or host-specific UI/DI wiring? **Prohibited:** Authoring reusable cross-target domain classification/scoring formulas solely inside an app, or cross-app imports (`maui` <-> `admin`).
- `capabilities/`: **Question:** Is this a pure, host-agnostic domain decision, analysis, normalization, or capability model? **Prohibited:** Zero I/O, zero NuGet deps — never import SQLite, DuckDB, `HttpClient`, `HtmlAgilityPack`, Hangfire, MAUI, Blazor, or OS APIs.
- `sources/`: **Question:** Does this translate a specific external platform's HTML/API/WAF wire protocol into canonical inputs? **Prohibited:** Never reference a sibling `MostaqlK.Sources.*` project, UI/notification layer, or analytics DB (may depend acyclically on `runtime/`, `capabilities/`, and `packages/`).
- `runtime/`: **Question:** Does this execute stateful local I/O, persistence, background polling, notifications, or `InProcessAuthorityBus` dispatch? **Prohibited:** Never import MAUI/Blazor UI or site-specific HTML scrapers (`sources/*`).
- `packages/`: **Question:** Is this a foundational `/typing` contract (`MostaqlK.Types`) or neutral framework/port (`MostaqlK.Foundation`)? **Prohibited:** Never import `apps/`, `capabilities/`, `sources/`, or `runtime/`.

### Hard Topology Invariants

1. **Enforced `.csproj` DAG:** Compile-time `<ProjectReference>` edges must obey the Dependency Direction Matrix (`TopologyBoundaryGate` in `ParserTests` fails CI on any violation).
2. **Cross-app parity lives in `capabilities/`:** When both Admin analytics and Desktop/Mobile smart notifications need the same domain verdict, implement the pure predicate once in `capabilities/MostaqlK.Capabilities` and compose host behavior differently in each app.
3. **Intra-app live mutations flow through `IAuthorityBus`:** UI/Settings Writers never reach directly into running background pipelines (`WorkerPool`, `SourcePipeline`, `NotificationDispatcher`); they publish typed authority signals onto `IAuthorityBus` (`InProcessAuthorityBus`).
4. **No junk drawers:** Never re-create the retired `MostaqlK.Engine`, root `common/`, `utils/`, `helpers/`, or `shared/` folders.
```

### 8.3 C# / .NET Static Boundary Check (`TopologyBoundaryGate`)

In addition to compile-time enforcement via separated `.csproj`
`<ProjectReference>` edges, extend `apps/admin/tools/ParserTests/` with a
dedicated `TopologyBoundaryGate.cs` (alongside `TypingTiersGate`,
`BugfreeLayerAndGuardGate`, `RepositoryOwnershipGate`, and
`CapabilityAndLexiconGate`) enforcing:

1. **`.csproj` Reference Graph Check (Parse all `*/*.csproj`):**
   - `packages/MostaqlK.Types.csproj` has **0** `<ProjectReference>` items.
   - `packages/MostaqlK.Foundation.csproj` may reference only
     `MostaqlK.Types.csproj`.
   - `capabilities/MostaqlK.Capabilities.csproj` may reference only
     `packages/*` (`MostaqlK.Types`, `MostaqlK.Foundation`) and **zero**
     I/O/scraper NuGet packages (`Microsoft.Data.Sqlite`, `DuckDB.NET`,
     `HtmlAgilityPack`, `Hangfire`, `Microsoft.Maui.*`,
     `Microsoft.AspNetCore.*`).
   - `sources/MostaqlK.Sources.*.csproj` may reference `packages/*`,
     `capabilities/*`, and `runtime/MostaqlK.Runtime.csproj` (acyclic), and
     must **never** reference any sibling `MostaqlK.Sources.*` or `apps/*`.
   - `runtime/MostaqlK.Runtime.csproj` must **never** reference `sources/*` or
     `apps/*`.
   - `apps/desktop/MostaqlK.Desktop.csproj`,
     `apps/mobile/MostaqlK.Mobile.csproj`, and `MostaqlK.Admin.csproj` must
     never reference each other (`desktop <-> mobile <-> admin` isolated),
     `packages/MostaqlK.Maui.Shared.csproj` must never reference `apps/*`,
     legacy `apps/maui/MostaqlK.csproj` must not exist, and
     `apps/mobile/MostaqlK.Mobile.csproj` must never reference Windows-only
     packages (`Microsoft.WindowsAppSDK`, `Microsoft.Web.WebView2`,
     `System.Security.Cryptography.ProtectedData`).
2. **Subfolder-Per-Capability Isolation Check
   (`capabilities/MostaqlK.Capabilities/`):**
   - Assert every capability directory maps to an explicit capability domain
     and forbid accidental circular `using` directives or I/O imports
     (`System.Net.Http`, `Microsoft.Data.Sqlite`, `HtmlAgilityPack`) with a
     `scanned >= N` file floor so silent skips fail.
3. **Cross-Source Literal & Namespace Scan:**
   - Extend `TestNoSourceIdStringLiteralsInSharedCode` across `capabilities/`,
     `runtime/`, `packages/`, and `apps/*` (excluding isolated
     `sources/MostaqlK.Sources.<Site>/`).

---

## 9. Clean Top-Level Restructure Plan (Migration Status)

Wave 1 completed the structural 5-tier `.csproj` split and retired the
historical `packages/MostaqlK.Engine` monolith:

1. **Phase 1 — Foundation & Projects Skeleton (Done — Wave 1):** Created
   `packages/MostaqlK.Foundation/MostaqlK.Foundation.csproj`,
   `capabilities/MostaqlK.Capabilities/MostaqlK.Capabilities.csproj`,
   `sources/MostaqlK.Sources.Mostaql/MostaqlK.Sources.Mostaql.csproj`,
   `sources/MostaqlK.Sources.Nafezly/MostaqlK.Sources.Nafezly.csproj`, and
   `runtime/MostaqlK.Runtime/MostaqlK.Runtime.csproj`, and wired them into
   [`MostaqlK.slnx`](../../MostaqlK.slnx) and
   [`apps/admin/MostaqlK.Web.slnx`](../../apps/admin/MostaqlK.Web.slnx).
2. **Phase 2 — Extract `packages/MostaqlK.Foundation` (Done — Wave 1):** Moved
   `Authority/` contracts (`IAuthorityBus`, `IAuthoritySignal`,
   `AuthorityEnvelope`, `AuthoritySignals`), Bugfree
   `Core/{Conventions,Primitives,Shorthands}`, `Core/Languages/`,
   `Core/FeatureFlags/`, `Core/Platform/`, `Core/Layers/`, `Core/Diagnostics/`,
   `Core/Navigation/`, `Core/Utilities/StringNormalization.cs` (using BCL
   `WebUtility.HtmlDecode`),
   `Core/Sources/{ISettingsRepository,SettingsScope}`,
   `Infrastructure/Http/HttpErrors.cs`, `Core/Result.cs`, and
   `Core/DomainError.cs`.
3. **Phase 3 — Extract `capabilities/MostaqlK.Capabilities` (Done — Wave 1):**
   Moved pure zero-I/O, zero-NuGet modules:
   `Core/{Analysis,Business,Canonical,Capabilities,Domain,Formatting,Notifications,Parsing/{ParseProfile,SelectorMap}.cs,Sources/*,Terminology}` and `Models/`. <!-- markdownlint-disable-line MD013 -->
4. **Phase 4 — Extract `sources/MostaqlK.Sources.{Mostaql,Nafezly}` (Done —
   Wave 1):** Split `Sources/Mostaql/*` and `Sources/Nafezly/*` into isolated
   per-platform `.csproj` projects referencing `packages/`, `capabilities/`,
   and `runtime/` (using `ISourceModule`,
   `Infrastructure.Http.SourceHttpRequestExecutor`, `Services.Pipeline`, and
   `Services.Diagnostics`), with `Mostaql` compile-time isolated from
   `Nafezly`.
5. **Phase 5 — Extract `runtime/MostaqlK.Runtime` & `InProcessAuthorityBus`
   (Done — Wave 1):** Moved `Authority/InProcessAuthorityBus.cs`,
   `Infrastructure/{Database,Http,Security}`, `Services/**`,
   `Core/Parsing/{FieldInferenceEngine,HtmlStructureEngine}.cs`,
   `Core/Sources/ISourceModule.cs`, and `Features/{Projects,Settings}`.
6. **Phase 6 — Rewire Hosts, Retire Legacy Engine, Add `TopologyBoundaryGate` &
   Verify (Complete):** Deleted legacy `packages/MostaqlK.Engine`; rewired
   `apps/maui`, `apps/admin`, test suites, headless tools, `Dockerfile`, and
   `tools/quality-gate.ps1` to the 5 tiers; registered `IAuthorityBus`
   (`InProcessAuthorityBus`) in both hosts with `AuthorityBusTests`; updated
   `RepoPaths` and all `ParserTests` gates and added `TopologyBoundaryGate`;
   synchronized `AGENTS.md`, `docs/decisions/repository-topology.md`,
   `docs/UNITS.md`, `docs/CONTRACTS.md`, `docs/TYPES_CATALOG.md`,
   `docs/sync-blocks.md`, `README.md` files, and
   `.repertoire/.steering/base/structure.md`.
