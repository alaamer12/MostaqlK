# Architecture Pillars — MostaqlK

> Twelve evergreen cross-cutting technical pillars governing all `.NET 11`
> tiers and isolated web surfaces.
> This index is a router only: layer ownership rules live in
> [`../contract/index.md`](../contract/index.md), surface steering in
> [`../steering/index.md`](../steering/index.md), and ADRs in
> [`../decisions/index.md`](../decisions/index.md).

## The 12 Core Pillars

| #  | Pillar                | Document                                                           | Scope                                                                                                                                                                                        |
| -- | --------------------- | ------------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 1  | **Language**          | [`language-conventions.md`](language-conventions.md)               | `.NET 11` / C# 14 standards, central packages, 8-analyzer ratchet, `BannedSymbols.txt`, Astro/TS 7 strict mode, Python, PowerShell 5.1 ASCII rule                                            |
| 2  | **Error**             | [`error-architecture.md`](error-architecture.md)                   | `Throw` / `Result<T>` / `Neither` contracts, `DomainError` (`{DOMAIN}-{NNN}`), WinUI `TickerGuard` fail-fasts, `ErrorHandlingAudit` rules A–D                                                |
| 3  | **UI**                | [`ui-architecture.md`](ui-architecture.md)                         | Animation safety rules 1–7 (`TickerGuard`, `TransformReuseMapping`), zero-CLS skeletons, fluid sizing, `SourceFeedStore`, `{DynamicResource}` color authority                                |
| 4  | **Accessibility**     | [`accessibility-architecture.md`](accessibility-architecture.md)   | Contrast & AA brand-ink guard, 200% scaling, touch/desktop cognitive density, permission hygiene, `MotionPreferences` / `prefers-reduced-motion`, RTL focus & `@axe-core`                    |
| 5  | **Display**           | [`display-architecture.md`](display-architecture.md)               | Arabic RTL-first layout, BiDi `$` isolation, surface notation budgets, `CurrencyPlacement`, OCP `Core/Languages/`, `LexiconResolver`                                                         |
| 6  | **Database**          | [`db-architecture.md`](db-architecture.md)                         | Dumb-store SQLite law, independent per-host DBs (`desktop`, `mobile`, `admin`), `ISchemaModule` / `sv{N}`, `InternalIdBand`, `DbWriteContext`, DuckDB, PocketBase                            |
| 7  | **Plugin & Settings** | [`settings-architecture.md`](settings-architecture.md)             | OCP 4-extension gate, `System` vs. `Per-Platform` vs. host-surface scoping, `ScopedSettings`, `FilePreferences`, `DeferredPreferences`, `FeatureFlags`                                       |
| 8  | **Cross-Platform**    | [`cross-platform-architecture.md`](cross-platform-architecture.md) | Orthogonal axes, target 3-project MAUI split (`apps/desktop`, `apps/mobile`, `MostaqlK.Maui.Shared`), zero-`#if` / zero-`DeviceInfo` laws, `PlatformCapability<T>`, Mobile channel isolation |
| 9  | **Seams**             | [`seams-architecture.md`](seams-architecture.md)                   | Date-don't-marry doctrine, 5-tier `.NET 11` DAG, vendor seam register & composition ladders, import/markup walls, `IAuthorityBus` wiring, Baseline + Ratchet debt burn-down                  |
| 10 | **Media**             | [`media-architecture.md`](media-architecture.md)                   | Tajawal / El Messiri / Almarai typography, fill-only icon pipelines (`AppIcon`, `SourceGlyphImage`), host-scoped assets, `BundleExtractionGuard`, WebP pipeline                              |
| 11 | **Testing**           | [`testing/index.md`](testing/index.md)                             | 4-ring test portfolio (`testing-architecture.md`), phased rollout (`test-architecture-program.md`), ring manifest, coverage floor                                                            |
| 12 | **Gates**             | [`gates-architecture.md`](gates-architecture.md)                   | 6-rung enforcement ladder, T0–T4 tier budgets, master gate register (active + Wave-2 closure), fail-closed / baseline-ratchet / agent completion contracts                                   |

## Companion Specifications

| Document                                             | Scope                                                                                                                                               |
| ---------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------- |
| [`plugin-architecture.md`](plugin-architecture.md)   | 4-tier transport plugin system (`Requests`/`Cffi`/`Custom`/`Auto`), OCP 4-extension gate, seam inventory, two-ladder execution model                |
| [`transport-ladder-rules.json`](transport-ladder-rules.json) | Machine-auditable declarative spec of the transport ladder (31 rules; `ladder_audit.py` clean)                                                  |
| [`access-and-configuration-bounds.md`](access-and-configuration-bounds.md) | Multi-soul Access Vessel (fixed-tier `/ff`→`/fc`→entitlement→quota ladder → typed `AccessVerdict`) + 6-layer `EffectiveConfigResolver` bounds with clamping provenance (ADR-0021) |
| [`flow-control-architecture.md`](flow-control-architecture.md) | Unified 4-stage SEDA `FlowExecutionKernel`, Dual-Loop GCRA/HTB/CoDel math, Source/Surface matrices, `SqliteWriteBarrier`, Mobile Dual-Mode (`LocalStandalone`/`CloudPush`), and Q4 HTTP library trio isolation (ADR-0024) |
| [`flow-algorithm-spec.md`](flow-algorithm-spec.md) | Quantitative `/design-algorithm` simulation spec: 75/125/200/day Mostaql + 5 RPM Nafezly/Upwork load tests, budget-aware curve + 6× elastic stretch derivation, 90-day retention & memory bounds, telemetry tripwires, and [`tools/flow_algorithm_sim.py`](../../tools/flow_algorithm_sim.py) |
| [`typing-and-contracts.md`](typing-and-contracts.md) | 3-tier `/typing` discipline (`Primitives`, `Brands`, `Shapes`) in `MostaqlK.Types` and 4-layer Bugfree design                                       |
| [`styling-architecture.md`](styling-architecture.md) | Two-axis identity (`data-source` hue × theme), state-color separation, `SourceMorphTransition` / `ContentSettle` mechanics, `apps/web` SCSS cascade |

## Historical & Foundational Monographs

- [`mostaqlk-evolution-and-architecture-journey.md`](mostaqlk-evolution-and-architecture-journey.md)
  — Historical cross-platform evolution and abstraction engineering record
- [`single-ground-architecture-blueprint.md`](single-ground-architecture-blueprint.md)
  — Foundational Single Ground blueprint enforcing authority boundaries

## Authoritative Single Homes

- Topology & `.csproj` DAG rules:
  [`../decisions/repository-topology.md`](../decisions/repository-topology.md)
  ·
  [`../decisions/desktop-mobile-host-split.md`](../decisions/desktop-mobile-host-split.md)
- `/typing` type inventory: [`../TYPES_CATALOG.md`](../TYPES_CATALOG.md)
- Cross-layer ownership contracts (`/contract`):
  [`../contract/index.md`](../contract/index.md)
- Settings table & scope rulings:
  [`../reference/configuration-reference.md`](../reference/configuration-reference.md)
- Reusable UI blocks inventory: [`../UNITS.md`](../UNITS.md)
