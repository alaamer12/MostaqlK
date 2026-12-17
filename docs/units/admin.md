# Units — Admin (`apps/admin`)

Catalog of the reusable units that make up the Blazor Admin surface — components under
`apps/admin/src/MostaqlK.Admin/Components/` and pages under `Pages/`. The MAUI client,
shared libraries, and Astro Web catalogs are [`maui.md`](maui.md), [`shared.md`](shared.md),
and [`web.md`](web.md); the router is [`../UNITS.md`](../UNITS.md).

Status legend: `Scaffold` = stub only, no real logic yet. `Implemented` = real logic in place.

## Blazor Admin units

Location: `apps/admin/src/MostaqlK.Admin/Components/` and `apps/admin/src/MostaqlK.Admin/Pages/`.

| Unit | Type | Purpose | Status |
| --- | --- | --- | --- |
| `AdminProviders` / `AdminDialog` / `AdminAlert` / `AdminButton` / `AdminTextField` / `AdminNumericInput` | vendor-sealing Razor wrappers (`Components/UI/`) | MudBlazor ACL wrappers (`MarkupWallGate`-enforced): isolate `<Mud*>` tags out of feature/layout/page `.razor` files behind thin app-owned contracts (`AdminProviders` bundles theme/dialog/popover/snackbar providers; `AdminTextField` & `AdminNumericInput` forward `For="@ValueExpression"` cleanly for Blazor `EditForm`). | Implemented |
| `AdminRoutes` / `AdminTheme` / `LoginLayout` | interactive route root + theme + static layout | Interactive Admin routing/shell composition and deterministic static-SSR administrator sign-in, sharing the Calm Sea Mud theme. | Implemented |
| `AdminShell` / `AdminNavigation` / `AdminShellState` | Razor components + state | Responsive Calm Sea shell, route metadata navigation, source/refresh/toast orchestration, mobile drawer and accessibility behavior, Blazor circuit-state banner (reconnecting/disconnected with a reload action and screen-reader announcement), 15-second status tick published to cascading consumers, and JS listener teardown on dispose. | Implemented |
| `AdminInterop` | JS interop bridge | Fetch-verified bounded export download (status and problem title surface instead of an assumed success), URL replacement, drawer focus/inert/Escape, connection-state registration, visibility and reduced-motion integration, with explicit drawer/connection disposal. | Implemented |
| `DashboardPage` | Razor view/controller | Query/filter/export lifecycle, cancellation, stale-while-refresh, retry, permission/unavailable states, scoring Inspect, `aria-busy` on background refresh, and URL enhancement deferred to the first interactive render so static prerendering cannot fake a failure. | Implemented |
| `OpportunityInspectDialog` | Razor dialog content | Service-hosted scoring-row breakdown with exact service values and `IMudDialogInstance` close semantics. | Implemented |
| `AdminPageHeader`, `AdminMetricCard`, `AdminQueryStatus`, `AdminStatePanel`, `AdminLoadingState` | Razor renditions | Shared page decoration, metric/freshness presentation, honest empty/error states, staleness re-evaluated against the shell status tick rather than frozen at fetch time, and skeleton loading. | Implemented |
| `AdminFilterBar` / `AdminPageFilters` | Razor components | Real source/date/cohort/page filter controls bound to backend allowlists; on the shell's compact layout both collapse into a `filter-disclosure` that opens only while a scope is actually in effect, so the controls cannot push the metric grid past the phone fold. | Implemented |
| `AdminDataTable`, `AdminChartPanel`, `AdminChartDataTable` | Razor components | Semantic sortable/paged tables that state when the query capped their rows, chart rendition/error boundary, and accessible chart data alternatives. | Implemented |
| `AdminToastHost` / `AdminIcon` | Razor components | Polite/alert notification semantics and Lucide icon mapping. | Implemented |
| `TelemetryControls` | Razor component | Real pipeline status, Run Now, pause/resume, and per-source enable/disable commands. | Implemented |
| `SettingsEditor`, `CookieVault`, `MaintenanceJobs`, `StorageHealth`, `SettingsStorageChart` | Razor components | Validated settings persistence, secret-safe session operations, maintenance commands, health/storage views. | Implemented |
| `AdminRuntimeSettings` / `AdminRuntimeSettingsState` / `AdminPageCatalog` | validated model + process state service + metadata | Persisted runtime configuration with cross-field validation, typed repository-backed state, save publication, and consumers in source rate control, DWRR backoff, lifecycle scheduling, and startup worker selection. Worker-count changes remain restart-required; rate/lifecycle changes apply to subsequent work. `AdminPageCatalog` remains the canonical 11-route/20-chart catalog. | Implemented |
| `IAdminAuditService` / `AdminAuditService` | security service (`apps/admin/src/MostaqlK.Admin/Security/AdminAuditService.cs`) | Durable actor/action/target/outcome/correlation audit records for privileged commands and exports. Interactive writes fail closed; system writes log critical failures without rolling back committed work. | Implemented |
| `LoginThrottle` | security service (`apps/admin/src/MostaqlK.Admin/Security/LoginThrottle.cs`) | Bounded, thread-safe per-IP-and-account sign-in throttle with hashed keys, fixed windows, retry-after, and fail-closed capacity behavior. Complements Identity lockout. | Implemented |
| `AnalyticsReadLease` | projection concurrency unit (`apps/admin/src/MostaqlK.Admin/Analytics/AnalyticsModels.cs`) | Holds a consistent DuckDB projection snapshot for one dashboard/export operation and blocks refresh/rebuild/archive maintenance until disposal. | Implemented |
| `SingleReplicaSQLiteStorage` / `HangfireStorageFactory` | Hangfire storage adapter (`apps/admin/src/MostaqlK.Admin/Hangfire/HangfireStorageFactory.cs`) | Uses FullMutex SQLite connections and bypasses only the provider's unreliable distributed-lock heartbeat for the explicitly single-replica deployment; durable queues and recurring schedules remain Hangfire-owned. | Implemented |
| `IMemoryGovernor` / `MemoryGovernor` / `AnalyticsResourceProbe` | resource policy service (`apps/admin/src/MostaqlK.Admin/Infrastructure/Memory/`, `Analytics/AnalyticsResourceProbe.cs`) | Shared 75% soft / 88% hard memory-pressure policy with 70%/80% recovery hysteresis, wired into analytics and ingestion. | Implemented |
