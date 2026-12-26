# MostaqlK Documentation Index

> Single map-first entry point for all MostaqlK documentation. Every directory
> in `docs/` carries an `index.md` router. Keep prose in its one owning file
> and link here.

## Surface × Version × Channel Matrix

| Surface                               | Path                                                 | Stable (`main`)          | Integration (`canary`)         | Status Summary                                                                                                         |
| ------------------------------------- | ---------------------------------------------------- | ------------------------ | ------------------------------ | ---------------------------------------------------------------------------------------------------------------------- |
| **Shared `.NET 11` Tiers**            | `packages/`, `capabilities/`, `runtime/`, `sources/` | `1.0.x`                  | `1.0.11` (implicit with Admin) | **canary** — 5-tier Topology ADR, `/typing` Tiers, Bugfree, `IAuthorityBus`, Capabilities, WAF mint                    |
| **Desktop (`Windows MAUI`)**          | `apps/desktop/` (`DesktopVersion`)                   | `1.0.3` (`mvp` baseline) | `1.0.4.dev124` (build `129`)   | **canary** — Multi-source morph (`Mostaql` + `Nafezly`), v4 Profile + D41 chrome reversal                              |
| **Mobile (`Android / iOS MAUI`)**     | `apps/mobile/` (`MobileVersion`)                     | — (unshipped on `main`)  | `0.1.0.dev6` (build `6`)       | **canary** — Touch layouts (`Dashboard`, `Projects`, `Search`, `More`, `Details`, `Profile`)                           |
| **Admin (`Blazor Server`)**           | `apps/admin/`                                        | — (unshipped on `main`)  | `1.0.12`                       | **canary** — 11 analytics/ops routes, DuckDB projection, Hangfire, Identity (`/admin/parity`, `/admin/abuse` deferred) |
| **Web & Academy (`Astro`)**           | `apps/web/`                                          | `1.0.0`                  | `1.0.0`                        | **canary** — Arabic SSR academy, PocketBase, download bridge, editor studio                                            |
| **Telegram Bot (`.NET 11` headless)** | `apps/telegram/`                                     | — (unshipped on `main`)  | `0.1.0` (`feat/telegram`)      | **canary** — Consumer #1 of Platform API v1: onboarding, per-project alerts, delivery ledger                           |

> Full branch, channel, and lifecycle rules: [`releases.md`](releases.md). The
> matrix above is the **single documentation home for current per-surface
> versions** — every other doc links here instead of restating numbers (tracked
> in [`reference/sync-blocks.md`](reference/sync-blocks.md)). Visual mockups &
> interactive preview: [`../design/index.md`](../design/index.md).

## Root Files & Entry Catalogs

| Document                               | Scope                                                                                                          |
| -------------------------------------- | -------------------------------------------------------------------------------------------------------------- |
| [`releases.md`](releases.md)           | Branching (`main` vs `canary`), channel isolation, independent Desktop/Mobile/Admin/Web versions, release flow |
| [`toc.yml`](toc.yml)                   | DocFX table of contents across unified architecture, ADRs, postmortems, references, and playbooks              |
| [`TYPES_CATALOG.md`](TYPES_CATALOG.md) | Authoritative `/typing` Tier-1/2/3 registry (`Primitives`, `Brands`, `Shapes`) enforced by `TypingTiersGate`   |
| [`UNITS.md`](UNITS.md)                 | Router for the per-app unit catalogs under [`units/`](units/index.md)                                          |

## Major Documentation Trees

| Directory                 | Index                                              | What Lives There                                                                                                                            |
| ------------------------- | -------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------- |
| **Architecture**          | [`architecture/index.md`](architecture/index.md)   | 12 evergreen cross-cutting pillars, testing suite (`testing/`), architectural journey, and Single Ground blueprint                          |
| **Contracts**             | [`contract/index.md`](contract/index.md)           | 25 micro-decision ownership contracts (`OoU` / `AoU`) across Storage, Pure Domain, Runtime/Sources, and App Hosts                           |
| **Steering**              | [`steering/index.md`](steering/index.md)           | Product vision (`perception/idea.md`), domain specs (`perception/`), and stack/playbooks (`tech/`) per surface                              |
| **Pages & Screens**       | [`pages/index.md`](pages/index.md)                 | Complete route & screen universe across Desktop, Mobile, Admin, and Web with `main`/`canary` lifecycle status                               |
| **Features**              | [`features/index.md`](features/index.md)           | Deep product feature specifications (multi-source monitoring, v4 personalization/competitor analysis, notifications, AASE, planned roadmap) |
| **Feature Flags**         | [`feature-flags/index.md`](feature-flags/index.md) | `lite`-tier `/ff` registry (`ff.config.json`), override precedence, and data-safety rule                                                    |
| **Decisions & ADRs**      | [`decisions/index.md`](decisions/index.md)         | Unified ADRs (`core/`, `maui/`, `admin/`, `web/`), `/dtb` records (`repository-topology.md`, etc.), and execution ledger (`states.md`)      |
| **Postmortems**           | [`postmortems/index.md`](postmortems/index.md)     | Root-cause analyses for WinUI fail-fasts, single-file extraction eviction, feed ranking, and publish crashes                                |
| **Reference & Catalogs**  | [`reference/index.md`](reference/index.md)         | Settings catalog mirror (`configuration-reference.md`), sync invariants (`sync-blocks.md`), SQL tables, and tools                           |
| **Unit Catalogs**         | [`units/index.md`](units/index.md)                 | Per-app reusable-unit catalogs (MAUI client, shared tiers, Admin, Web, Telegram) routed from `UNITS.md`                                     |
| **Platform API**          | [`api/index.md`](api/index.md)                     | Platform API v1 contract (`API-CONTRACT.md`) + OpenAPI 3.1 SSOT for machine consumers (Telegram bot first)                                  |
| **Admin Analytics Specs** | [`analysis/index.md`](analysis/index.md)           | DuckDB analytics surfaces, `_algorithms/`, `_inputs/`, and `_metrics/`                                                                      |

## Maintenance Rule

*You must update this file (and the owning directory's `index.md`) whenever a
document in `docs/` is added, removed, or moved. `DocsIntegrityGate` in
`ParserTests` verifies directory indexes and relative links on every run.*
