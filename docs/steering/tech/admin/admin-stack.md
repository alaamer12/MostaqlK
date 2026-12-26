# Admin Workbench Technical Architecture (`apps/admin`)

> Runtime architecture of `MostaqlK.Admin` (versions & channels:
> [`../../../releases.md`](../../../releases.md)), composing the shared
> `.NET 11` 5-tier libraries with Blazor Server, DuckDB, Hangfire, and ASP.NET
> Identity.
> Admin ADRs:
> [`../../../decisions/adr/admin/index.md`](../../../decisions/adr/admin/index.md)
> · Analytics specs: [`../../../analysis/index.md`](../../../analysis/index.md).

## Stack & Storage Separation

- **UI Framework:** Blazor Server (`.NET 11`) + MudBlazor styled to match Calm
  Sea mockup tokens (`ADR-0009`) + Blazor-ApexCharts.
- **Databases (under `Admin__DataRoot`, default `/data`):**
  - `admin_live.db` — Authoritative SQLite store managed by `ISchemaModule`
    (`CoreSchemaModule`, `AdminIngestionSchemaModule`,
    `AdminAnalyticsSchemaModule`).
  - `identity.db` — ASP.NET Core Identity store (`AdminSecurity` lockout +
    per-IP throttling + `IAdminAuditService`).
  - `hangfire.db` — Durable Hangfire background jobs using
    `SingleReplicaSQLiteStorage` with `FullMutex`.
  - `analytics.duckdb` + `archive/*.parquet` — Rebuildable analytical
    projection; export endpoints return HTTP `503`
    (`analytics.projection_stale`) during rebuilds (`ADR-0019`).
- **Scheduling & Ingestion:** Hangfire executes `JobRegistry` and DWRR
  scheduling (`DwrrScheduler`), clamping source cadences and rates via
  `ISourceDescriptor`.
- **Verification:** `MostaqlK.Engine.Tests` (>= 40% Cobertura line coverage),
  `MostaqlK.Admin.Tests`, `ParserTests`, and Playwright offline browser E2E
  (`apps/admin/tools/admin-e2e.ps1` + `MostaqlK.E2E`).
