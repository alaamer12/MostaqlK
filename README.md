# MostaqlK

MostaqlK monitors freelance-project marketplaces — `mostaql.com` and `nafezly.com` — polls them on a per-source cadence, enriches listings into a local SQLite archive with full-text search, and notifies the user about new matching work. The same repository also ships the operations surface for that pipeline (a Blazor admin with analytics and scheduled ingestion) and the public academy/download website.

## The four surfaces

| Surface | Path | Stack | What it is |
|---------|------|-------|------------|
| Desktop & mobile client | [`apps/maui`](apps/maui) | .NET 10 MAUI (Windows primary; Android, iOS, MacCatalyst targets) | Tray-resident watcher: poll → discover → enrich → store → toast. Composes shared `packages/`, `capabilities/`, `runtime/`, and `sources/`. |
| Admin workbench | [`apps/admin`](apps/admin) | .NET 10 Blazor Server + DuckDB + Hangfire | Scraper dashboard, DuckDB analytics projection, Hangfire jobs, ASP.NET Identity; Docker/Railway deploy. |
| Website & academy | [`apps/web`](apps/web) | Astro SSR + PocketBase, bun toolchain | Arabic-first public site, academy content, authenticated editor studio. |
| Repo docs, design & gates | [`docs`](docs), [`design`](design), [`tools`](tools) | Markdown, PowerShell, Python | Map-first docs (`docs/index.md`), interactive Design Studio (`design/index.html`), ADRs, DocFX toc, `quality-gate.ps1` |

The shared `.NET 10` layers follow the 5-tier topology (`packages/MostaqlK.Types`, `packages/MostaqlK.Foundation`, `capabilities/MostaqlK.Capabilities`, `runtime/MostaqlK.Runtime`, and isolated per-platform `sources/MostaqlK.Sources.*`) compiled by both the MAUI app and the Admin. Shared code never names a platform; `ParserTests` (`TopologyBoundaryGate`) enforces the boundary DAG.

## Quick start

```powershell
.\start.ps1 web      # Astro dev server + PocketBase (apps/web)
.\start.ps1 desktop  # MAUI app (apps/maui)
.\start.ps1 admin    # Blazor admin (apps/admin, needs ADMIN_EMAIL/ADMIN_PASSWORD)
.\start.ps1 gate     # quick .NET quality gate
```

Per-app guides: [`apps/maui/README.md`](apps/maui/README.md) · [`apps/admin/README.md`](apps/admin/README.md) · [`apps/web/README.md`](apps/web/README.md)

## Versioning & changelogs

Each app versions and documents itself:

- **`apps/maui`** — independent **Desktop** (`1.0.4.devN` via `Label="DesktopVersion"`) and **Mobile** (`0.1.0.devN` via `Label="MobileVersion"`) versions conditioned by TFM in `apps/maui/MostaqlK.csproj`; canary/stable release channels via CI. History: [`apps/maui/CHANGELOG.md`](apps/maui/CHANGELOG.md) · Branch matrix: [`docs/releases.md`](docs/releases.md)
- **`apps/admin` + shared `.NET` tiers** — `<Version>` in `apps/admin/src/MostaqlK.Admin/MostaqlK.Admin.csproj`. History: [`apps/admin/CHANGELOG.md`](apps/admin/CHANGELOG.md)
- **`apps/web`** — `package.json` semver. History: [`apps/web/CHANGELOG.md`](apps/web/CHANGELOG.md)
- Repo-level [`CHANGELOG.md`](CHANGELOG.md) is only an index — new entries always go to the app they ship in.

## Quality gates

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1 -Quick
```

Runs the headless suites (ParserTests, CrashPathTests, DbMigrationTests) and a repo-wide `dotnet format --verify-no-changes`. Flags: `-Build` (Windows canary + stable), `-Android`, `-Smoke` (canary/stable coexistence), `-AdminE2E` (published-admin Playwright), `-FormatChanged`.

## Where the truth lives

- [`AGENTS.md`](AGENTS.md) — the agent rulebook: mandatory context, how-to routing, version control, golden rules.
- [`docs/index.md`](docs/index.md) — unified map-first documentation hub (`index.md` per directory across `architecture/`, `contract/`, `steering/`, `pages/`, `features/`, `decisions/`, `postmortems/`, `reference/`, `analysis/`).
- [`design/index.md`](design/index.md) — unified multi-surface interactive Design Studio (`node design/serve.mjs`, [`design/index.html`](design/index.html)).
- [`docs/UNITS.md`](docs/UNITS.md) — catalog of every reusable UI unit; read before implementing.
- [`docs/toc.yml`](docs/toc.yml) — DocFX table of contents across all unified doc trees.
