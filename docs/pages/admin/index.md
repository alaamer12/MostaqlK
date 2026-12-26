# Admin Workbench Pages (`apps/admin`)

> **Parent index:** [`../index.md`](../index.md) · UI contract:
> [`../../decisions/adr/admin/ADR-0009-admin-ui-and-state-contract.md`](../../decisions/adr/admin/ADR-0009-admin-ui-and-state-contract.md) · Mockup: [`../../../design/surfaces/admin/index.md`](../../../design/surfaces/admin/index.md). <!-- markdownlint-disable-line MD013 -->

## Account & Operations

- [Admin Login](account/index.md) — `/admin/account/login` · operator Identity
  sign-in
- [Admin Overview](overview.md) — `/admin/overview` · market pulse KPIs and
  ingestion summary
- [Admin Telemetry](telemetry.md) — `/admin/telemetry` · parser DOM drift,
  Hangfire runs, source health
- [Admin Settings](settings.md) — `/admin/settings` · runtime budgets,
  CookieVault, Parquet exports, DuckDB rebuild

## Market Analytics

- [Admin Lifecycle](lifecycle.md) — `/admin/lifecycle` · status funnel,
  survival curves, latent hire audit
- [Admin Economics](economics.md) — `/admin/economics` · posted GMV, budget
  bands, fair rate estimator
- [Admin Skills](skills.md) — `/admin/skills` · skill opportunity matrix,
  momentum, bundle lift
- [Admin Clients](clients.md) — `/admin/clients` · hiring cohorts, segment mix,
  supervised lift
- [Admin Freelancers](freelancers.md) — `/admin/freelancers` · bidder quality
  mix and response speed
- [Admin Timing](timing.md) — `/admin/timing` · intraday/weekday heatmap and
  payday cycle
- [Admin Content](content.md) — `/admin/content` · attachment lift, length
  premium, keyword signals
- [Admin Scoring](scoring.md) — `/admin/scoring` · opportunity sniper queue and
  fill calibration
