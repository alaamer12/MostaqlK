# MostaqlK Project Structure

This document describes the intended source structure for MostaqlK. It is a living design reference: the folders are introduced as their responsibilities become necessary, rather than creating empty folders in advance.

## Current application layout

The repository is a multi-app workspace organized in a 5-tier root topology (`apps/`, `capabilities/`, `sources/`, `runtime/`, `packages/`). The Windows desktop MAUI client is the shipped product;
the Blazor admin and the Astro web app are separate hosts. Host-neutral domain, parsing, persistence,
and pipeline code lives across the shared `net10.0` tier libraries (`packages/MostaqlK.Types`,
`packages/MostaqlK.Foundation`, `capabilities/MostaqlK.Capabilities`, `runtime/MostaqlK.Runtime`, and
`sources/MostaqlK.Sources.*`), which both .NET hosts compile.

```text
MostaqlK/
├── apps/
│   ├── maui/                            # .NET MAUI client (Windows shipped; Android/iOS/MacCatalyst TFMs)
│   │   ├── App.xaml / AppShell.xaml / MauiProgram.cs / MostaqlK.csproj
│   │   ├── Core/                        # Host-side kernel only: Platform/ (AppPaths, FilePreferences),
│   │   │                                #   Navigation/ (AppRoutes), Sources/ (SourceRegistryProvider)
│   │   ├── Features/                    # User-facing vertical slices: Projects, Notifications,
│   │   │                                #   Settings, Onboarding, Profile
│   │   ├── UI/                          # Cross-feature UI system, not tied to one Features/ slice
│   │   │   ├── PlatformComponents/      # Same-shape widgets with per-OS partial-class tweaks
│   │   │   ├── PlatformConcepts/        # Same-concept, different-shape-per-platform mappings
│   │   │   ├── TrayIcon/                # Tray icon states and menu
│   │   │   └── DesignSystem/            # Shared visual language and component primitives
│   │   ├── Services/                    # Desktop use cases: Pipeline/ (SourcePipelineOrchestrator,
│   │   │                                #   ActivePipeline), Diagnostics/, Onboarding/, plus
│   │   │   │                            #   NotificationDispatcher, StartupService, SourceMorph, ...
│   │   ├── Infrastructure/              # Desktop I/O: Database/, Notifications/, Security/
│   │   ├── Platforms/                   # Windows/ and Android/ per-OS partials
│   │   ├── Resources/                   # MAUI images, fonts, raw assets, and styles
│   │   ├── Properties/                  # Launch and build properties
│   │   ├── tools/                       # Headless harnesses (CrashPathTests, DbMigrationTests,
│   │   │                                #   ErrorHandlingAudit, ToastLab, MockupBaselines) and the
│   │   │                                #   Python capture/parity helpers
│   │   ├── scripts/                     # build/run/release PowerShell
│   │   └── docs/                        # PRODUCT.md, table-reference.md, adr/, postmoterm/,
│   │                                    #   skill/, docfx/
│   │
│   ├── admin/                           # Blazor Server admin
│   │   ├── MostaqlK.Web.slnx            # Non-MAUI solution (5-tier shared libraries + Admin + tests + headless tools)
│   │   ├── Dockerfile                   # Copies packages/, capabilities/, runtime/, sources/ + apps/admin for Linux container
│   │   ├── src/MostaqlK.Admin/          # Blazor Server product: Pages/, Components/, Analytics/
│   │   │                                #   (DuckDB projection), Ingestion/, Hangfire/, Persistence/
│   │   │                                #   (AdminIngestionSchemaModule, AdminAnalyticsSchemaModule), Security/
│   │   ├── tests/                       # MostaqlK.Engine.Tests, MostaqlK.Admin.Tests,
│   │   │                                #   MostaqlK.E2E, Fixtures/
│   │   ├── tools/                       # ParserTests, StressTest, admin-e2e.ps1
│   │   └── docs/                        # adr/, decisions/, deployment/
│   │
│   └── web/                             # Astro SSR site + academy; PocketBase runtime, bun toolchain
│
├── capabilities/                        # PURE host-neutral domain capabilities (zero I/O, zero NuGet)
│   └── MostaqlK.Capabilities/           # Core/{Analysis,Business,Canonical,Capabilities,Domain,Formatting,
│                                        #   Notifications,Parsing/{ParseProfile,SelectorMap},Sources,Terminology},
│                                        #   Models/
├── sources/                             # One isolated .csproj per monitored website (acyclic over runtime/)
│   ├── MostaqlK.Sources.Mostaql/        # MostaqlModule, MostaqlSource, MostaqlFetcher, Parsing/, Contributions/
│   └── MostaqlK.Sources.Nafezly/        # NafezlyModule, NafezlySource, NafezlyFetcher, Parsing/, Contributions/
├── runtime/                             # Stateful local execution kernel (net10.0; persistence, HTTP, pipelines)
│   └── MostaqlK.Runtime/                # Authority/InProcessAuthorityBus, Core/{Parsing/{FieldInferenceEngine,
│                                        #   HtmlStructureEngine},Sources/ISourceModule}, Features/{Projects,Settings},
│                                        #   Infrastructure/{Database,Http,Security}, Services/ (Pipeline/,
│                                        #   CookieStore*, NotificationGrouper, SourceFeedStore, Diagnostics/)
├── packages/                            # Foundational contracts & neutral utilities (net10.0)
│   ├── MostaqlK.Types/                  # Three-tier /typing Primitives/, Brands/, Shapes/ (zero deps)
│   └── MostaqlK.Foundation/             # Authority/ (IAuthorityBus contracts), Core/{Conventions,Primitives,
│                                        #   Shorthands,Languages,FeatureFlags,Platform,Layers,Diagnostics,
│                                        #   Navigation,Utilities/StringNormalization,Sources/{ISettingsRepository,
│                                        #   SettingsScope},Result,DomainError}, Infrastructure/Http/HttpErrors.cs
│
├── MostaqlK.slnx                        # Root solution (5-tier libs + admin + tests + headless tools)
├── docs/                                # Repo-level docs: CONTRACTS.md, UNITS.md, decisions/,
│                                        #   feature-flags/, adr/, sync-blocks.md, toc.yml
├── tools/quality-gate.ps1               # The one quality-gate entry point
├── .repertoire/                         # Steering docs (.steering/), design mockups (design/),
│                                        #   agent reports (agents/)
├── start.ps1                            # Universal launcher (web/db/desktop/admin/gate)
└── global.json                          # .NET SDK pin
```

The MAUI entry points and project file live in `apps/maui/`; the shared, host-neutral `.NET 10` libraries live in
`packages/` (`MostaqlK.Types`, `MostaqlK.Foundation`), `capabilities/` (`MostaqlK.Capabilities`),
`runtime/` (`MostaqlK.Runtime`), and `sources/` (`MostaqlK.Sources.*`), and the Blazor Server product lives in `apps/admin/src/MostaqlK.Admin/`,
so both .NET hosts compile the same domain, parsing and persistence code. `apps/web/` is a separate
JavaScript surface (Astro + bun + PocketBase) with no shared C# code. The conceptual layers below are
unchanged; only their file locations moved.

## Architectural rules

- Keep domain models, pipeline logic, storage contracts, and service interfaces platform-neutral.
- Put Windows- or Android-only code behind interfaces and implementations under `Platforms/` or the appropriate infrastructure area.
- Organize `Features/` by user capability rather than by one global folder for every page and view model.
- Keep scraping, rate limiting, concurrency, persistence, and notification orchestration out of UI code.
- Use dependency injection from `MauiProgram.cs` to connect interfaces to implementations.
- Keep Arabic-first data handling and bilingual search behavior in shared layers, not in Windows-only code.
- Treat `Resources/` and `Platforms/` as MAUI convention directories; change their project configuration only when the default conventions are insufficient.
- **Per-source module rule:** everything a specific website knows — URL shapes, display name, cadence/rate defaults and their ceilings, currency suffix, cookie secret key, settings container, internal-id band and window, parsing logic, request-policy literals — lives in `sources/MostaqlK.Sources.<Name>/` behind `capabilities/MostaqlK.Capabilities/Core/Sources/` and `runtime/MostaqlK.Runtime/Core/Sources/ISourceModule.cs` contracts. Adding a monitored website means: one new `sources/MostaqlK.Sources.<Name>/` `.csproj` project, its registration line in each host (`apps/maui/MauiProgram.cs` for the desktop, `apps/admin/src/MostaqlK.Admin/Program.cs` for the Admin), and its rail/banner artwork; the brand-icon contract enumerates registered sources rather than a hardcoded list, and `SourceRegistry` refuses a module whose internal-id window overlaps a source already registered. Shared code (`capabilities/`, `runtime/`, `packages/`, `apps/maui/{Services,Core,Features,UI,Infrastructure}`, `apps/admin`) never hardcodes a site (`mostaql.com`, site display names, site-shaped budgets) — it reads `ISourceDescriptor` through `SourceRegistry`/`SourceRegistryProvider`.
- Name every `UI/PlatformConcepts/` entry after its conceptual role (e.g. `NavigationControl`, `ModalPresenter`), never after a single platform's native widget name; see [`cross-platform-ui-conventions.md`](../v1/tech/cross-platform-ui-conventions.md) for the full convention and the `PlatformComponents/` vs `PlatformConcepts/` decision guide.
- Express platform variance only via `X.cs`/`X.Windows.cs`/`X.Android.cs`/`X.iOS.cs`/`X.MaciOS.cs`/`_X.{Family}.cs` per-platform files, never via in-body `#if PLATFORM` outside the two canonical exempt files (`Core/Platform/CurrentPlatform.cs` and `UI/PlatformComponents/PlatformSelect.cs`); see [`cross-platform-ui-conventions.md`](../v1/tech/cross-platform-ui-conventions.md) for the full rule and examples.

## Delivery phases

### MVP — Windows desktop

Implement the first vertical slice with these responsibilities:

```text
runtime/MostaqlK.Runtime/Services/Pipeline/        polling and pipeline orchestration (per-source pipelines)
sources/MostaqlK.Sources.Mostaql/                  discover and enrich projects for that site
runtime/MostaqlK.Runtime/Infrastructure/Database/  persist projects in the embedded database
apps/maui/Infrastructure/Notifications/                  notify the user (desktop delivery)
apps/maui/Platforms/Windows/                             tray-resident desktop behavior
apps/maui/Features/Projects/                             project list and details window
```

The MVP flow is `poll → discover → enrich → store → notify → display`. Projects follow the store-and-forget policy: once stored, they are not re-fetched or updated.

### V2 — richer Windows experience

Extend the existing feature and service boundaries with:

- configurable `query_params` and `include_assets` behavior;
- notification grouping and unread highlighting;
- the full project search and filtering experience;
- additional settings and query-builder UI under `Features/Settings` and `Features/Projects`.

### V3 — Android companion and synchronization

Add Android implementations without moving shared business logic:

```text
apps/maui/Platforms/Android/     notifications, lifecycle, background integration
apps/maui/Infrastructure/Sync/   LAN pairing and peer synchronization
apps/maui/Services/Sync/         synchronization use cases and contracts
```

The existing shared models and service interfaces should support the later mobile companion, LAN peer sync, and push-notification work. Device identity remains a shared contract with platform SecureStorage implementations; full signed peer identity is introduced only when synchronization is implemented.

## Naming and placement guidance

Use conventional PascalCase names for C# types and folders. Prefer a feature folder for code that changes together, and a shared layer only when the code is genuinely reused. Avoid adding empty folders or prematurely splitting the project into multiple assemblies.

The current MAUI template files may remain at the root. As implementation begins, new code should be placed in the responsibility-based folders above, with namespaces matching the folder and project root namespace where practical.

## Source-of-truth documentation

Product scope and behavior are defined under `.repertoire/.steering/` (`base/`, `v1/`, `v3/` shipped; `v4/` active; `v2/` future). The MVP visual references are in `.repertoire/design/mvp/`; the shipped multi-source spec is `.repertoire/design/postmvp/v3-multisource/` and the active wave's mockups are `.repertoire/design/postmvp/v4-analysis/`. Other `postmvp/` content is planned scope, not requirements.
