# Mobile: Dashboard (`dashboard`)

> Primary landing tab (`الرئيسية`) with central power control, live daily stat counters, matched highlights, and scan history.
> Visual mockups: [`dashboard.html`](../../../design/surfaces/mobile/pages/dashboard.html) · [`app.html`](../../../design/surfaces/mobile/pages/app.html).

- **Route / Flag:** `--default-page=dashboard` · **Status:** `canary`
- **Key Units (`../../UNITS.md`):** `ScraperPowerButton` (148px circular pulse control), `DashboardDailyStats` (4-col metric grid), `DashboardProjectCard` (compact new card), `RecentScanRow` (38px avatar scan row).
- **Behavior:** Queries `IProjectRepository.GetRecentAsync(4)` dynamically and navigates directly to `AppRoutes.ProjectDetails(source, id)`.
