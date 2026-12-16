# Admin Workbench Routes (`apps/admin`)

> Blazor Server route inventory (`MostaqlK.Admin` `1.0.11`, all routes `canary` except two explicitly `deferred`).
> UI contract: [`../../decisions/adr/admin/ADR-0009-admin-ui-and-state-contract.md`](../../decisions/adr/admin/ADR-0009-admin-ui-and-state-contract.md) · Mockup: [`../../../design/surfaces/admin/index.md`](../../../design/surfaces/admin/index.md).

## Route Inventory

| Route | Component | Status | Purpose | Reference Spec |
|---|---|---|---|---|
| `/` | `Pages/Index.razor` | `canary` | Authenticated landing redirect -> `/admin/overview` | — |
| `/admin/account/login` | `Pages/Account/Login.razor` | `canary` | ASP.NET Identity cookie login + IP/account throttle | — |
| `/admin/overview` | `Pages/Overview.razor` | `canary` | Market pulse KPIs, ingestion volume, platform shares | [`analysis/overview/`](../../analysis/overview/index.md) |
| `/admin/lifecycle` | `Pages/Lifecycle.razor` | `canary` | Status funnel, proposal velocity, Kaplan-Meier survival curves, latent hire audit | [`analysis/lifecycle/`](../../analysis/lifecycle/index.md) |
| `/admin/economics` | `Pages/Economics.razor` | `canary` | Posted GMV, budget tier migration, fair rate estimator, connects spend | [`analysis/economics/`](../../analysis/economics/index.md) |
| `/admin/skills` | `Pages/Skills.razor` | `canary` | Skill opportunity matrix, momentum, bundle price lift | [`analysis/skills/`](../../analysis/skills/index.md) |
| `/admin/clients` | `Pages/Clients.razor` | `canary` | Hiring cohorts, segment composition, supervised/escrow lift | [`analysis/clients/`](../../analysis/clients/index.md) |
| `/admin/freelancers` | `Pages/Freelancers.razor` | `canary` | Bidder quality mix, specialist response speed | [`analysis/freelancers/`](../../analysis/freelancers/index.md) |
| `/admin/timing` | `Pages/Timing.razor` | `canary` | Intraday/weekday activity heatmap, payday cycle | [`analysis/timing/`](../../analysis/timing/index.md) |
| `/admin/content` | `Pages/Content.razor` | `canary` | Attachment lift, description length premium, keyword signals | [`analysis/content/`](../../analysis/content/index.md) |
| `/admin/scoring` | `Pages/Scoring.razor` | `canary` | Opportunity sniper queue, fill calibration, seriousness distribution | [`analysis/scoring/`](../../analysis/scoring/index.md) |
| `/admin/telemetry` | `Pages/Telemetry.razor` | `canary` | Parser DOM drift telemetry, Hangfire job runs, source health | [`analysis/telemetry/`](../../analysis/telemetry/index.md) |
| `/admin/settings` | `Pages/Settings.razor` | `canary` | Runtime worker/rate controls, CookieVault, Parquet exports, DuckDB rebuild | [`analysis/settings/`](../../analysis/settings/index.md) |
| `/admin/parity` | *(No Razor page yet)* | **`deferred`** | Live cross-source parity UI over `CapabilityEvaluator.BuildParityReport` | [`analysis/parity/`](../../analysis/parity/index.md) |
| `/admin/abuse` | *(No Razor page yet)* | **`deferred`** | Dedicated AASE abuse UI over `aase-abuse-scoring` & shock curves | [`analysis/abuse/`](../../analysis/abuse/index.md) |
