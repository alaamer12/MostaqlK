# MostaqlK Project Structure

This document describes the intended source structure for MostaqlK. It is a living design reference: the folders are introduced as their responsibilities become necessary, rather than creating empty folders in advance.

## Current application layout

MostaqlK is a single .NET MAUI project. The Windows desktop experience is the MVP priority, while the shared code and platform boundaries remain compatible with the planned Android phase.

```text
MostaqlK/
├── App.xaml                         # Application resources and startup shell
├── App.xaml.cs
├── AppShell.xaml                    # Navigation shell
├── AppShell.xaml.cs
├── MainPage.xaml                    # Initial application page
├── MainPage.xaml.cs
├── MauiProgram.cs                   # Dependency injection and MAUI setup
├── MostaqlK.csproj
│
├── Core/                            # Shared application kernel and platform infrastructure
│   ├── Platform/                    # Platform-neutral abstractions (CurrentPlatform, PlatformCapability)
│   ├── Sources/                     # Multi-source contracts ONLY: SourceId, SourceProjectId, ISourceDescriptor, SourceRegistry, capabilities, settings/strategy interfaces — zero website logic here
│   ├── Formatting/                  # Culture/format helpers (budget, relative time, Arabic names)
│   └── Navigation/                  # Typed shell routes (AppRoutes)
│
├── Sources/                         # One vertical module per monitored website — the ONLY place a site's facts may live
│   └── Mostaql/                     # Descriptor, fetcher, discovery/enrichment services, Parsing/ (listing/detail parsers)
│
├── Features/                        # User-facing features, organized by vertical slice
│   ├── Projects/                    # Project list, details, and related view models
│   ├── Notifications/               # Notification presentation and unread state
│   ├── Settings/                    # User-facing configuration
│   └── Onboarding/                  # First-run query presets
│
├── UI/                              # Cross-feature UI system, not tied to one Features/ slice
│   ├── PlatformComponents/          # Same-shape widgets with per-OS partial-class tweaks (AppButton, AppCard, SourceLinkButton, ...)
│   ├── PlatformConcepts/            # Same-concept, different-shape-per-platform mappings (NavigationControl, ModalPresenter, ...)
│   ├── TrayIcon/                    # Tray icon states and menu
│   └── DesignSystem/                # Shared visual language and component primitives (incl. BrandTokens/)
│
├── Models/                          # Shared domain and persistence models
├── Services/                        # Application use cases and service interfaces
│   └── Pipeline/                    # Per-source engine: SourcePipeline(+Factory/Orchestrator), PollService, EnrichmentService, DiscoveryQueue, InFlightTracker, rate limiter, DiffEngine/, WorkerPool/
├── Infrastructure/                  # External I/O and technical implementations
│   ├── Database/                    # SQLite access, repositories, Migrations/ (user_version-stepwise)
│   ├── Http/                        # Cookie jar, asset downloads, HTTP errors, request policy plumbing
│   ├── SearchIndex/                 # FTS5 query service
│   ├── Security/                    # Secret protection (DPAPI etc.)
│   └── Notifications/               # Notification delivery implementation (Windows toast variations, activator)
│
├── Platforms/
│   ├── Windows/                     # Windows tray, lifecycle, and desktop behavior
│   └── Android/                     # Android-specific behavior added in the mobile phase
│
├── Resources/                       # MAUI images, fonts, raw assets, and styles
└── Properties/                      # Launch and build properties
```

The project root remains the home for the MAUI entry points and project file. Since the Blazor Admin
was added, the shared, host-neutral code lives under `src/`: `src/MostaqlK.Engine/` holds the domain,
parsing, persistence and pipeline layers that both hosts compile against, and `src/MostaqlK.Admin/`
holds the Blazor Server product. The root project stays the MAUI desktop app. The conceptual layers
below are unchanged; only their file locations moved.

## Architectural rules

- Keep domain models, pipeline logic, storage contracts, and service interfaces platform-neutral.
- Put Windows- or Android-only code behind interfaces and implementations under `Platforms/` or the appropriate infrastructure area.
- Organize `Features/` by user capability rather than by one global folder for every page and view model.
- Keep scraping, rate limiting, concurrency, persistence, and notification orchestration out of UI code.
- Use dependency injection from `MauiProgram.cs` to connect interfaces to implementations.
- Keep Arabic-first data handling and bilingual search behavior in shared layers, not in Windows-only code.
- Treat `Resources/` and `Platforms/` as MAUI convention directories; change their project configuration only when the default conventions are insufficient.
- **Per-source module rule:** everything a specific website knows — URL shapes, display name, cadence/rate defaults and their ceilings, currency suffix, cookie secret key, settings container, internal-id band and window, parsing logic, request-policy literals — lives in `Sources/<Name>/` behind `Core/Sources/` contracts. Adding a monitored website means: one new `Sources/<Name>/` module folder, its registration line in each host (`MauiProgram.cs` for the desktop, `src/MostaqlK.Admin/Program.cs` for the Admin), and its rail/banner artwork; the brand-icon contract enumerates registered sources rather than a hardcoded list, and `SourceRegistry` refuses a module whose internal-id window overlaps a source already registered. Shared code (`Services/`, `Core/`, `Features/`, `UI/`, `Infrastructure/`) never hardcodes a site (`mostaql.com`, site display names, site-shaped budgets) — it reads `ISourceDescriptor` through `SourceRegistry`/`SourceRegistryProvider`.
- Name every `UI/PlatformConcepts/` entry after its conceptual role (e.g. `NavigationControl`, `ModalPresenter`), never after a single platform's native widget name; see [`cross-platform-ui-conventions.md`](../v1/tech/cross-platform-ui-conventions.md) for the full convention and the `PlatformComponents/` vs `PlatformConcepts/` decision guide.
- Express platform variance only via `X.cs`/`X.Windows.cs`/`X.Android.cs`/`X.iOS.cs`/`X.MaciOS.cs`/`_X.{Family}.cs` per-platform files, never via in-body `#if PLATFORM` outside the two canonical exempt files (`Core/Platform/CurrentPlatform.cs` and `UI/PlatformComponents/PlatformSelect.cs`); see [`cross-platform-ui-conventions.md`](../v1/tech/cross-platform-ui-conventions.md) for the full rule and examples.

## Delivery phases

### MVP — Windows desktop

Implement the first vertical slice with these responsibilities:

```text
Services/              polling and pipeline orchestration (per-source SourcePipeline instances)
Sources/Mostaql/       discover and enrich projects for that site
Infrastructure/Database/   persist projects in the embedded database
Infrastructure/Notifications/  notify the user
Platforms/Windows/     tray-resident desktop behavior
Features/Projects/     project list and details window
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
Platforms/Android/     notifications, lifecycle, background integration
Infrastructure/Sync/   LAN pairing and peer synchronization
Services/Sync/         synchronization use cases and contracts
```

The existing shared models and service interfaces should support the later mobile companion, LAN peer sync, and push-notification work. Device identity remains a shared contract with platform SecureStorage implementations; full signed peer identity is introduced only when synchronization is implemented.

## Naming and placement guidance

Use conventional PascalCase names for C# types and folders. Prefer a feature folder for code that changes together, and a shared layer only when the code is genuinely reused. Avoid adding empty folders or prematurely splitting the project into multiple assemblies.

The current MAUI template files may remain at the root. As implementation begins, new code should be placed in the responsibility-based folders above, with namespaces matching the folder and project root namespace where practical.

## Source-of-truth documentation

Product scope and behavior are defined under `.repertoire/.steering/product/`; technical constraints are under `.repertoire/.steering/tech/`. The MVP visual references are in `.repertoire/design/mvp/`. Post-MVP designs belong in `.repertoire/design/post-mvp/` and should not be treated as MVP requirements.
