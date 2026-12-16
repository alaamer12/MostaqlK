# Seams & Boundaries Architecture

> Structural boundaries across the 5-tier `.NET 10` DAG, intra-app `IAuthorityBus`, per-source Open/Closed isolation, and vendor containment.
> Binding Topology ADR: [`../decisions/repository-topology.md`](../decisions/repository-topology.md).

## 1. Five-Tier Acyclic Dependency Graph

| Tier | Projects | Allowed Outbound Deps | Defining Question |
|---|---|---|---|
| `packages/` | `MostaqlK.Types`, `MostaqlK.Foundation` | `Foundation` -> `Types`; `Types` -> none | Is this a foundational `/typing` contract or neutral substrate? |
| `capabilities/` | `MostaqlK.Capabilities` | `packages/` only (zero NuGet, zero I/O) | Is this a pure, host-agnostic domain decision, model, or capability? |
| `runtime/` | `MostaqlK.Runtime` | `packages/`, `capabilities/` | Does this execute stateful I/O, SQLite, pipelines, or authority dispatch? |
| `sources/` | `MostaqlK.Sources.{Mostaql,Nafezly}` | `packages/`, `capabilities/`, `runtime/` | Does this translate one external site's wire/HTML/WAF protocol? |
| `apps/` | `apps/maui`, `apps/admin`, `apps/web` | `capabilities/`, `sources/`, `runtime/`, `packages/` (no `.NET` in `apps/web`) | Is this a runnable host or composition root? |

`TopologyBoundaryGate` parses all `.csproj` files in `ParserTests` and fails CI on any cross-tier violation or sibling `MostaqlK.Sources.*` edge.

## 2. Intra-App Live Authority (`IAuthorityBus`)

- **Cross-app independence:** Zero runtime sync exists between `apps/admin` and `apps/maui`. Cross-app parity is achieved structurally by compiling `MostaqlK.Capabilities` in both hosts.
- **Intra-app static-to-live seam:** Static UI/Settings screens never reach directly into `SourcePipeline` or `WorkerPool`. Writers publish immutable typed signals (`SourceEnablementChanged`, `NotificationPolicyChanged`, `SessionCookiesInvalidated`, `FeatureFlagOverridden`) defined in `packages/MostaqlK.Foundation/Authority/` onto [`InProcessAuthorityBus`](../../runtime/MostaqlK.Runtime/Authority/InProcessAuthorityBus.cs). Subscribers isolate exceptions and re-check snapshot state at cycle boundaries.

## 3. Third-Party & Per-Source Containment (OCP)

- **Site adapters (`sources/MostaqlK.Sources.*`):** Seal `HtmlAgilityPack`, CSS/XPath selectors, `ParseProfile`, `SourceCapabilityManifest`, `SourceLexicon`, `MostaqlWafTokenProvider`, and session probes inside each site's assembly behind `ISourceModule` and `ISourceDescriptor`. Shared code never contains site IDs or site names (`TestNoSourceIdStringLiteralsInSharedCode`).
- **Admin storage/jobs:** `DuckDB.NET` and `Hangfire` remain confined inside `apps/admin`.
- **Desktop OS APIs:** Win32 splash, DPAPI, Registry startup, Windows App SDK notifications, and WebView2 stay isolated behind MAUI interfaces in `apps/maui/Platforms/Windows/`.
