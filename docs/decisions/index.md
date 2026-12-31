# Decisions & ADRs Index

> Unified index of Architectural Decision Records (`adr/`), `/dtb` structural
> decision files, and the active execution ledger (`states.md`).

## Architectural Decision Records (`adr/`)

- [`adr/index.md`](adr/index.md) — Master ADR index across
  [`core/`](adr/core/index.md), [`maui/`](adr/maui/index.md),
  [`admin/`](adr/admin/index.md), and [`web/`](adr/web/index.md)

## `/dtb` Design & Topology Records

| Record                                                                                           | Scope                                                                                                                                                                         |
| ------------------------------------------------------------------------------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| [`repository-topology.md`](repository-topology.md)                                               | **Active 5-tier Topology ADR:** binary tier placement, `.csproj` DAG, `IAuthorityBus` seam, `TopologyBoundaryGate`                                                            |
| [`desktop-mobile-host-split.md`](desktop-mobile-host-split.md)                                   | **Accepted Host-Split ADR (Wave 2):** splits `apps/maui` into `apps/desktop`, `apps/mobile`, and `packages/MostaqlK.Maui.Shared` with Mobile channel isolation                |
| [`engine-package-relocation.md`](engine-package-relocation.md)                                   | Historical Engine extraction superseded by the 5-tier topology                                                                                                                |
| [`full-typing-tiers-adoption.md`](full-typing-tiers-adoption.md)                                 | Three-tier `/typing` (`Primitives`, `Brands`, `Shapes`) adoption across `.NET 10` tiers                                                                                       |
| [`language-tree-and-type-hardening.md`](language-tree-and-type-hardening.md)                     | OCP `Core/Languages/` dictionary tree & type hardening decisions                                                                                                              |
| [`capability-orchestrator-and-lineage.md`](capability-orchestrator-and-lineage.md)               | Hierarchical capability evaluation, bilingual lexicon, and T->T+1 lineage                                                                                                     |
| [`core-feature-flags-and-personalization.md`](core-feature-flags-and-personalization.md)         | `lite`-tier `/ff` feature flags (`FeatureFlags`) & personalization gates (superseded scope — see next row)                                                        |
| [`ff-scale-and-fc-matrix-architecture.md`](ff-scale-and-fc-matrix-architecture.md)               | **Active `/ff` scale × `/fc` full ADR:** domain-pure flag core, 3NF admin authority + flags API, offline snapshot cache, two-step legacy migration, G1–G10 gates      |
| [`enrichment-request-seam.md`](enrichment-request-seam.md)                                       | HTTP request seam and error isolation for site fetchers                                                                                                                       |
| [`modular-sqlite-schema-contract.md`](modular-sqlite-schema-contract.md)                         | `ISchemaModule`, `SchemaMigrationRunner`, and `DbWriteContext` ownership                                                                                                      |
| [`maui-split-leftover-cleanup.md`](maui-split-leftover-cleanup.md)                               | Post-split leftover decisions (2026-12-18): orphan `apps/maui` csproj deletion, stale doc-claim corrections                                                                   |
| [`platform-api-and-telegram-bot-architecture.md`](platform-api-and-telegram-bot-architecture.md) | Platform API v1 in `apps/admin` + `apps/telegram` consumer #1: `api_enriched_feed`, autonomous `telegram.sv{N}.db`, `Telegram.Bot` import wall, auth tiers                    |
| [`environment-ssot.md`](environment-ssot.md)                                                     | **Environment SSOT:** canonical `MOSTAQLK_ENV` mode, capability matrix, per-surface seams, strict boot validation, `EnvironmentSeamGate`/`EnvironmentHygieneGate` enforcement |
| [`saved-search-queries.md`](saved-search-queries.md)                                             | Consumer-pasted listing queries as alert channels: verbatim-query saved search, dedup+live-validation, hits attribution, per-query feed, query alerts bypass prefs            |
| [`transport-tiers-plugin-architecture.md`](transport-tiers-plugin-architecture.md)               | **Accepted Transport ADR:** 4-tier `Requests`/`Cffi`/`Custom`/`Auto` plugin ladder, Ladder A guards + Ladder B Auto escalation, `ICffiHttpEngine` host matrix, `TR-001..008` |
| [`adr/core/ADR-0021-multi-soul-access-vessel-and-config-bounds.md`](adr/core/ADR-0021-multi-soul-access-vessel-and-config-bounds.md) | **Accepted Access ADR:** fixed-tier soul ladder (`/ff`→`/fc`→entitlement→quota) returning typed `AccessVerdict`, plus 6-layer `EffectiveConfigResolver` bounds intersection with clamping provenance |
| [`adr/core/ADR-0022-lossless-full-parse-3nf-and-live-probes.md`](adr/core/ADR-0022-lossless-full-parse-3nf-and-live-probes.md) | **Accepted ADR:** Lossless Full-Parse 3NF Persistence & Live-Probe Onboarding (core schema v15, `tools/live-probes/`, Upwork/Elharefa sources) | 2026-12-26 |
| [`adr/core/ADR-0023-medallion-bronze-silver-source-schemas.md`](adr/core/ADR-0023-medallion-bronze-silver-source-schemas.md) | **Accepted ADR:** Medallion Bronze/Silver — source-owned 3NF Bronze schemas + polymorphic Silver projection (core schema v16, `budget_shape`/`duration_shape`/`client_identity_state`, retires fabricated labels) | 2026-12-27 |
| [`adr/core/ADR-0024-unified-staged-flow-control.md`](adr/core/ADR-0024-unified-staged-flow-control.md) | **Accepted ADR:** Unified Staged Flow Control (`FlowExecutionKernel`), `SqliteWriteBarrier` (`BEGIN IMMEDIATE`), Mobile Dual-Mode (`LocalStandalone` vs. `CloudPush` 24/7), decoupled Admin I/O concurrency (`1..16`), and sealed Q4 HTTP library trio (`RecyclableMemoryStream`, `Microsoft.Extensions.Http.Resilience`, `Meziantou.Framework.Http.Caching`; `Refit` rejected) | 2026-12-30 |

## Execution Ledger

- [`states.md`](states.md) — Active Admin/Engine run state, closed remediation
  items, and verified limitations
