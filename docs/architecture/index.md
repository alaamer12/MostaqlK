# Architecture Pillars — MostaqlK

> Twelve evergreen cross-cutting technical pillars governing all `.NET 10` tiers and isolated web surfaces.
> This index is a router only: layer ownership rules live in [`../contract/index.md`](../contract/index.md), surface steering in [`../steering/index.md`](../steering/index.md), and ADRs in [`../decisions/index.md`](../decisions/index.md).

## Pillars

| Document | Scope |
|---|---|
| [`language-conventions.md`](language-conventions.md) | `.NET 10` / C# 14 standards, Astro/TS 7 strict mode, Python tooling, PowerShell 5.1 ASCII rule |
| [`typing-and-contracts.md`](typing-and-contracts.md) | 3-tier `/typing` discipline (`Primitives`, `Brands`, `Shapes`) and 4-layer Bugfree design |
| [`error-architecture.md`](error-architecture.md) | `Throw` / `Result<T>` / `Neither` contracts, `{DOMAIN}-{NNN}` codes, WinUI crash paths, audit rules |
| [`ui-architecture.md`](ui-architecture.md) | Animation safety rules 1–7 (`TickerGuard`, `TransformReuseMapping`), MAUI component rules, `UNITS.md` link |
| [`db-architecture.md`](db-architecture.md) | Dumb-store SQLite law, modular `ISchemaModule`, `sv{N}` isolation, Admin DuckDB, Web PocketBase |
| [`settings-architecture.md`](settings-architecture.md) | Two-band settings (`system` vs `per-platform`), `ScopedSettings`, `FilePreferences`, `DeferredPreferences` |
| [`cross-platform-architecture.md`](cross-platform-architecture.md) | `CurrentPlatform`, `PlatformCapability<T>`, per-platform/per-channel file splits, Desktop vs Mobile MAUI |
| [`seams-architecture.md`](seams-architecture.md) | 5-tier Topology DAG, `IAuthorityBus`, per-source OCP sealing, third-party vendor containment |
| [`styling-architecture.md`](styling-architecture.md) | Two-axis identity (`data-source` hue × theme), `DesignTokens`, `BrandTokens`, morph & settle mechanics |
| [`display-architecture.md`](display-architecture.md) | Arabic RTL-first layout, BiDi `$` isolation, `CurrencyPlacement`, OCP `Core/Languages/`, `LexiconResolver` |
| [`media-architecture.md`](media-architecture.md) | Tajawal/El Messiri typography, pre-baked fill-only icons (`SourceGlyphImage`), banners, tray/splash, WebP |
| [`testing/index.md`](testing/index.md) | 4-ring test ladder (`testing-architecture.md`), phased rollout (`test-architecture-program.md`), `ParserTests` gates, coverage floor |

## Historical & Foundational Monographs

- [`mostaqlk-evolution-and-architecture-journey.md`](mostaqlk-evolution-and-architecture-journey.md) — Historical cross-platform evolution and abstraction engineering record
- [`single-ground-architecture-blueprint.md`](single-ground-architecture-blueprint.md) — Foundational Single Ground blueprint enforcing authority boundaries

## Authoritative Single Homes

- Topology & `.csproj` DAG rules: [`../decisions/repository-topology.md`](../decisions/repository-topology.md)
- `/typing` type inventory: [`../TYPES_CATALOG.md`](../TYPES_CATALOG.md)
- Cross-layer ownership contracts (`/contract`): [`../contract/index.md`](../contract/index.md)
- Settings table & scope rulings: [`../reference/configuration-reference.md`](../reference/configuration-reference.md)
- Reusable UI blocks inventory: [`../UNITS.md`](../UNITS.md)
