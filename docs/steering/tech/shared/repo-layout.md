# Repository Layout & 5-Tier Boundaries

> Annotated repository map across the 5 `.NET 11` tiers, `apps/web`, `docs/`,
> `design/`, and `tools/`.
> Constitutional DAG and `IAuthorityBus` ADR:
> [`../../../decisions/repository-topology.md`](../../../decisions/repository-topology.md).

```text
MostaqlK/
├── apps/
│   ├── maui/                   # .NET MAUI client (Desktop + Mobile TFMs, independent version blocks)
│   ├── admin/                  # Blazor Server Admin (DuckDB + Hangfire + ASP.NET Identity + tests + ParserTests)
│   └── web/                    # Isolated Astro SSR + Bun + PocketBase web app (zero .NET deps)
├── capabilities/
│   └── MostaqlK.Capabilities/  # Pure zero-I/O, zero-NuGet domain intelligence & contracts
├── sources/
│   ├── MostaqlK.Sources.Mostaql/ # Isolated mostaql.com adapter, parsers, WAF/session probe, manifest & lexicon
│   └── MostaqlK.Sources.Nafezly/ # Isolated nafezly.com adapter, parsers, session probe, manifest & lexicon
├── runtime/
│   └── MostaqlK.Runtime/       # Stateful kernel: SQLite SchemaModules, InProcessAuthorityBus, HTTP, Pipelines
├── packages/
│   ├── MostaqlK.Types/         # 3-tier /typing Primitives/, Brands/, Shapes/ (zero outbound deps)
│   └── MostaqlK.Foundation/    # IAuthorityBus contracts, Bugfree Core layers, Languages, FeatureFlags, ChannelIdentity
├── docs/                       # Unified map-first documentation tree (index.md in every directory)
├── design/                     # Unified interactive multi-surface HTML prototype studio (index.html + serve.mjs)
├── tools/                      # quality-gate.ps1 and repo parity automation
├── MostaqlK.slnx               # Root solution (5-tier libs + Admin + tests + headless tools)
├── Directory.Build.props       # Central Package Management + Roslyn analyzer stack
├── Directory.Packages.props    # Single source of NuGet package versions
└── start.ps1                   # Universal dev launcher (web / db / desktop / admin / gate)
```

## Non-Negotiable Placement Rules

1. **No retired Engine monolith or junk drawers:** Never re-create
   `MostaqlK.Engine`, `common/`, `utils/`, `helpers/`, or `shared/` at repo
   root.
2. **Per-source modules:** Everything website-specific (selectors, URLs, rate
   ceilings, `CurrencyPlacement`, `CapabilityManifest`, `SourceLexicon`) lives
   inside `sources/MostaqlK.Sources.<Site>/`.
3. **Host composition roots:** `apps/desktop/MauiProgram.cs`,
   `apps/mobile/MauiProgram.cs`, and `apps/admin/src/MostaqlK.Admin/Program.cs`
   wire sources, `InProcessAuthorityBus`, `ISchemaModule`s, and platform
   providers at startup.
