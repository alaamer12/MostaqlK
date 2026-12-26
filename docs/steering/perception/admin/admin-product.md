# Admin Workbench Product Scope

> Purpose, analytical lenses, and operational controls of `MostaqlK.Admin`
> (versions & channels: [`../../../releases.md`](../../../releases.md)).

## Role in the Ecosystem

Admin is an independent single-replica operator workbench that continuously
ingests projects across `Mostaql` and `Nafezly` into `admin_live.db`, projects
analytical datasets into `analytics.duckdb` + Parquet archives, and surfaces
market intelligence through Calm Sea visual dashboards
([`../../../decisions/adr/admin/ADR-0009-admin-ui-and-state-contract.md`](../../../decisions/adr/admin/ADR-0009-admin-ui-and-state-contract.md)).

## Operational & Analytical Coverage

- **Live Monitoring & Telemetry:** Overview pulse, pipeline health, parser DOM
  drift telemetry, Hangfire DWRR job scheduling, and cookie vault diagnostics
  (`Settings`, `Telemetry`).
- **Market Intelligence Lenses (`canary`):** Project `Lifecycle` (survival &
  fill funnels), `Economics` (posted GMV & budget tiers), `Skills` (bundle lift
  & momentum), `Clients` (hiring cohorts), `Freelancers` (response speed &
  bidder mix), `Timing` (payday & activity heatmaps), `Content`
  (attachment/keyword lift), and `Scoring` (sniper queue calibration).
- **Deferred Admin Routes (`deferred`):** `/admin/parity` (live capability
  parity UI) and `/admin/abuse` (AASE abuse dashboard UI) remain deferred while
  their backend models and analytics specs exist.
