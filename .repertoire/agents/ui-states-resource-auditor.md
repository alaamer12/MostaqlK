# UI States & Resource Auditor

- **Role:** read-only audit of lifecycle-state coverage, resource cleanup, a11y, console-error risk and mockup parity for the Blazor Admin.
- **Worktree:** `D:\.Private\MostaqlK-Canary-Blazor` (branch `feat/blazor-mostaql-scraper`)
- **Scope audited:** `src/MostaqlK.Admin/**` (11 routes, 26 components), `tests/MostaqlK.Admin.Tests/**`, `tests/MostaqlK.E2E/**`, mockup `docs/requirements/mostaql-scraper/mostaqlk_admin_production_dashboard_mockup-v2.html`, `docs/UNITS.md` (§"Blazor Admin units", l.474+).
- **Mode:** no source file modified; no build/test executed. Evidence is file:line from full reads and targeted greps.
- **Skill used:** `code-review-and-quality` workflow shape (evidence-first, severity-ranked), plus the repo's `UNITS.md`/steering context per `AGENTS.md`.

## 1. Context read

| Doc | Use |
|---|---|
| `docs/UNITS.md` §Blazor Admin units (l.474–496) | Confirms all Admin components are catalogued units; `DashboardPage` claims "query/filter/export lifecycle, cancellation, stale-while-refresh, retry, permission/unavailable states" (§4 tests that claim). |
| `.repertoire/.steering/base/tech/ui-component-rules.md` l.85–137, 241–252 | Skeleton rule: every content container has a shape-matched skeleton sibling **with a shimmer animation**. |
| `.repertoire/.steering/v1/tech/cross-platform-ui-conventions.md` | Desktop/MAUI-oriented; the Admin has no dedicated steering doc — its spec lives in `docs/requirements/mostaql-scraper/` (outside `.repertoire/design/mvp`). |
| Mockup `...dashboard_mockup-v2.html` | Declares exactly three demo states: production / empty / loading (l.1041–1043, 3837–3845); loading skeleton l.1747–1771; empty copy l.1068–1189; `:active` states l.240/318/651; `toastIn` keyframes l.937–945; `.cell-truncate*` l.745–775. |

Architecture note that drives everything below: 10 of the 11 routes are 3-line wrappers around one engine (`Pages/Overview.razor:3` … `Pages/Scoring.razor:3` → `Components/DashboardPage.razor` configured by `Components/AdminPageCatalog.cs`). `/admin/settings` is the exception (`Pages/Settings.razor:5–13` composes five bespoke components). So state behaviour is *shared*, and a single defect in `DashboardPage` is an 10-route defect.

## 2. Route × state matrix

Legend: **✔ rendered & reachable** · **△ nominal** (code exists but the deciding condition can't be true with the real service) · **—** absent.
State decision path: `DashboardPage.razor:53–201` (query status → branch) fed by `Services/DashboardQueryService.cs:87–96` (`statusText`) and `AdminPageCatalog.HasData/IsStale/IsPartial` (`AdminPageCatalog.cs:137–156`).

| Route | Skeleton (initial) | Skeleton (bg refresh) | Empty | Partial | Stale | Unavailable | Error+retry | Error w/ stale data kept | Permission | Disconnected circuit | Long-text/overflow | Pagination | Cap disclosure |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| overview | ✔ `:53-56` | — | ✔ `:97-119` | ✔ `AdminQueryStatus:21-27` (status is literally `partial`, service l.94) | ✔ `:14-20` | — | ✔ `:64-70` | ✔ `:123-130` | ✔ `:57-63,74-80` | **—** | ✔ `AdminDataTable:198-201` | ✔ 25/page | △ (`TableDescription` cap `null`, `DashboardPage:636-638`; SQL `LIMIT 512` `DashboardPageReader:151`) |
| lifecycle | ✔ | — | ✔ | ✔ (constant `partial` l.94) | ✔ | — | ✔ | ✔ | ✔ | — | ✔ | ✔ | ✔ "Top 100 loaded records" |
| economics | ✔ | — | ✔ | ✔ (`ok`/`partial`) | ✔ | — | ✔ | ✔ | ✔ | — | ✔ | ✔ | △ cap `null`, SQL `LIMIT 512` l.299 |
| skills | ✔ | — | ✔ | ✔ | ✔ | — | ✔ | ✔ | ✔ | — | ✔ | ✔ | ✔ cap 100 (l.348) |
| clients | ✔ | — | ✔ | ✔ | ✔ | — | ✔ | ✔ | ✔ | — | ✔ | ✔ | ✔ cap 100 (l.405) |
| freelancers | ✔ | — | △ branch unreachable (status hard-coded `unavailable`, service l.89 wins at `:81`) | △ | ✔ | ✔ but unconditional | ✔ | ✔ | ✔ | — | ✔ (empty table) | ✔ (0 rows) | ✗ (unavailable branch has no `TableDescription`, `:92-95`) |
| timing | ✔ | — | ✔ | ✔ | ✔ | — | ✔ | ✔ | ✔ | — | ✔ | ✔ | ✔ cap 512 |
| content | ✔ | — | ✔ | ✔ | ✔ | — | ✔ | ✔ | ✔ | — | ✔ | ✔ | △ cap `null`, SQL `LIMIT 20` l.531 |
| scoring | ✔ | — | ✔ | ✔ (constant `partial` l.94) | ✔ | — | ✔ | ✔ | ✔ | — | ✔ | ✔ | ✔ cap 100 + `AdminDataTable:49-52` |
| telemetry | ✔ | — | ✔ | ✔ | ✔ | — | ✔ | ✔ | ✔ | — | ✔ | ✔ | △ (`_status` panel has no as-of/staleness at all, `TelemetryControls.razor:59-89`) |
| settings | **—** (no loading UI in `SettingsEditor`/`MaintenanceJobs`/`StorageHealth`/`CookieVault`) | — | ✔ `AdminPageCatalog:68` (not rendered — settings isn't a `DashboardPage`) | ✔ inside `SettingsStorageChart:27` only | ✔ same | — | △ per-component only (`SettingsStorageChart:17-20`, `StorageHealth:23-26`, `CookieVault:35-45`) | △ (`SettingsStorageChart:23-26` only) | — | — | ✔ `AdminDataTable:198` | ✔ | △ |

Additional per-route notes with evidence:

- **Skeleton is page-agnostic.** `AdminLoadingState.razor` takes `PageKey` (l.23) and never uses it; markup is hard-coded 4 metric cards + 2 zones (l.4–19) while real pages render `envelope.Data.Cards.Count` (`DashboardPage.razor:143`; overview = 7 per `VisualBaselines/manifest.json`) and 1–4 charts → guaranteed layout shift on first data arrival. The static (non-shimmer) skeleton itself *does* match the mockup (mockup l.1747–1771 has no animation), but conflicts with the project rule in `ui-component-rules.md:137/241`.
- **Freelancers never reaches a success state.** `statusText` for `freelancers` is a constant `"unavailable"` (`DashboardQueryService.cs:89`) regardless of payload, and the unavailable branch still renders every chart and the table (`DashboardPage.razor:81–95`). If bidder facts ever land, the page will show a populated chart under the heading "This analytics capability is unavailable".
- **Settings route is a second, weaker state machine.** No `AdminQueryStatus`, no page-level retry, no skeleton, and 4 of its 5 panels do not subscribe to `Shell.RefreshRequested` (only `SettingsStorageChart.razor:43`), so the topbar's "Refresh dashboard and pipeline status" (`AdminShell.razor:62`) silently refreshes 1 of 5 panels on that page.

## 3. Stale / partial / disconnected / retry / concurrency

**Surfaced correctly**
- Stale: `AdminQueryStatus.razor:10–20` renders As-of, projection lag and a stale notice; `AdminPageCatalog.IsStale` (l.137–143) fires on status text, >15 min lag, or a "stale" warning; the service emits both (`DashboardQueryService.cs:76–79`, l.93).
- Partial: `IsPartial` (l.145–150) + `Limitations` accordion (`AdminQueryStatus.razor:28–39`), fed by real per-page warnings (`DashboardPageReader.cs:42–46,66,102` etc.).
- Retry genuinely re-runs the query: `DashboardPage.razor:68` → `LoadAsync` (l.369–427) → `IDashboardQueryService.QueryAsync`; same for `SettingsStorageChart:19`, `TelemetryControls:45`.
- Failure with data retained: `DashboardPage.razor:123–130` keeps `_envelope` and says so.
- Duplicate queued jobs are guarded server-side: `AnalyticsMaintenanceDispatcher.cs:40–48` (`SemaphoreSlim` + `AdminIngestionStore.cs:932–949` reuses an existing `queued/running` run), and `PipelineCoordinator.cs:39` has `_manualRunGate`.
- Double-click guards exist: page Refresh `disabled="@(_loading || _exporting)"` (`DashboardPage.razor:17–22`), `MaintenanceJobs.razor:16` + l.44–49, `TelemetryControls.razor:110–111` + `_busyCommand`, `StorageHealth.razor:12`.

**Gaps**
1. **Circuit disconnection is not detected.** `#connection-banner` (`AdminShell.razor:18–20`) is toggled only by `navigator.onLine` (`admin-interop.js:212–219`); no `CircuitStateChangeListener`, no reconnection handler, no `Blazor.start` config anywhere (grep over `src/MostaqlK.Admin` returns only the banner text). Server-side circuit loss (host restart, WebSocket drop, idle timeout) therefore shows **nothing** while the last data stays on screen as if live. `admin-interop.js:145–163` `disposeDrawer` is never called from C# (`AdminInterop.cs` exposes no counterpart) — evidence the intended teardown path was never wired.
2. **Staleness is a fetch-time snapshot.** `IsStale` reads `Envelope.ProjectionLag` computed when the query ran (`DashboardQueryService.cs:75,108`); an open page never re-evaluates it against wall-clock. A page open 3 h reports "Projection lag: 2 minutes · ok".
3. **No background data refresh.** The only timer loop is `AdminShell.PollPipelineStatusAsync` (l.202–228, 15 s, visibility-gated) and it updates the topbar pill only; no component re-runs `QueryAsync`. `FusionCache` is referenced (`MostaqlK.Admin.csproj:33`) but never used in Admin code.
4. **Refreshing with existing data is invisible.** Skeleton requires `_envelope is null` (`DashboardPage.razor:53`); during a filter-driven reload the old numbers sit there with no `aria-busy`, no progress, no dimming (grep: `aria-busy`/`is-refreshing` absent from both `.razor` and `app.css`).
5. **Out-of-order responses are only guarded in one place.** `DashboardPage` uses a per-call CTS + `ReferenceEquals` guard (l.371–426); `SettingsStorageChart.LoadAsync` (l.59–84) and `TelemetryControls.LoadStatusAsync` (l.149–182) pass no token and have no ordering guard, so a slow earlier response can overwrite a newer one (last-to-finish wins).
6. **Prerender × JS interop = false error on deep links.** `AdminRoutes.razor:1` uses `new InteractiveServerRenderMode()`, whose `prerender` defaults to `true` (verified in `Microsoft.AspNetCore.Components.Web.xml`, `InteractiveServerRenderMode.#ctor(Boolean)`). In `LoadAsync`, `_envelope` is assigned (`DashboardPage.razor:400`) and then `await UpdateUrlAsync()` (l.402) calls `JS.ReplaceUrlAsync` (l.609), which during static rendering throws `InvalidOperationException` ("JavaScript interop calls cannot be issued during server-side static rendering…" — string verified inside `Microsoft.AspNetCore.Components.Endpoints.dll`). It is **not** caught by the `catch (JSException)` at l.611 (the author's comment at l.613 shows the prerender case was anticipated but only half-handled), so it falls into `catch (Exception)` at l.409 → `_error` set while `_envelope` holds data → the page paints the red "The dashboard request failed unexpectedly" banner (l.123–130) plus an `InteractionLogger.Fault` entry. Trigger condition: the canonical URL computed by `GetUriWithQueryParameters` differs from the incoming URL — i.e. any deep link with redundant or unknown parameters (`?source=all`, `?cohort=all`, tracker params) or a trailing-slash mismatch; a plain `/admin/overview` returns early at l.602–605 and is unaffected. The interactive pass then clears it, so no test sees it: bUnit runs `JSRuntimeMode.Loose` (`ComponentTests.cs:317`) and the E2E waits for the terminal badge.
7. **Concurrency on persisted settings is unguarded.** `SettingsEditor` (l.102–154) writes the whole blob with no version/etag; two tabs or two admins → silent last-write-wins. `IsDirty` is a `JsonSerializer.Serialize` comparison (l.67) executed on every render.
8. **CookieVault action guards are incomplete.** `UploadAsync` (l.131–192) has no `if (_busy) return;` and the `InputFile` (l.28) stays enabled during a busy upload; the dialog's "Clear session" button (l.61) has no `disabled="@(_busy)"`, so a double click fires two clears.
9. **Two admin queries per cold navigation** (prerender + interactive) — doubles DuckDB work and doubles the blocking audit write (`AnalyticsOperationLog.cs:26–40`, sync `File.AppendAllText` under a process-wide lock, called from `DashboardQueryService.cs:114`).

## 4. Long text, overflow, large datasets, caps

- **Arabic titles.** Real titles reach the grid: `DashboardPageReader.cs:585–587` selects `p.title` into a `Title` column (l.597). Rendering: `AdminDataTable.razor:32` `<td dir="auto">` with CSS `unicode-bidi: isolate` (`app.css:85–86`) — correct bidi, but **no cell truncation/`max-width`**, unlike the mockup's `.cell-truncate-title/-meta` (mockup l.741–775). Only strings **>220 chars** get the `<details>` treatment (`AdminDataTable.razor:193–201`); a 60–200 char Arabic title wraps and stretches row height, and `.long-value` caps width at 520 px (l.232) only on that branch.
- **Row caps.** `AnalyticsLimits.MaxDashboardRows = 512`; per-page SQL caps at 512/100/20 (see §2). `DuckDbAnalyticsProjection.cs:252–268` stops *collecting* at the cap but `StreamRowsAsync` (l.297) keeps draining the reader, so oversized results are streamed and discarded rather than short-circuited.
- **The honest "showing X of Y" is effectively dead code.** `AdminDataTable.razor:49–52` needs `Table.TotalCount > Table.Rows.Count`; every production construction passes `rows.Count` as `TotalCount` (`DashboardPageReader.cs:168–188`, `:240–260` `latest.Count`, `:696` `rows.Length`). The only test that proves the copy (`ComponentTests.cs:174–192`) feeds a hand-built `DataTable(..., 500)`, and `UiDisplayTests.cs:151-152` asserts `TotalCount == Rows.Count == 100` — the tests therefore enshrine the dead path. The live disclosure is `DashboardPage.TableDescription` (l.632–643), which omits overview/economics/content/telemetry (cap `null`) although their SQL truncates.
- **Pagination is client-side only** (`AdminDataTable.razor:74,102`) — 25 rows/page, no `Virtualize` anywhere in the project (grep). Footer shows "Page N" but **not** the page total (l.66), so with a 512-row load a user cannot tell whether they are at 1/3 or 1/21. `_pageIndex` survives a new query result (only clamped when out of range, l.113–116) → a filter change silently lands mid-result.
- **Chart payloads are capped by the same table load**: the timing heatmap is rebuilt from the loaded rows in the component (`AdminChartPanel.razor:399–425`), so a 512-row cap silently shrinks the heatmap with no cap note on the chart itself (only the `N =` badge, l.163).

## 5. Leaks & cleanup inventory

| Owner | Resource | Disposed? | Evidence |
|---|---|---|---|
| `AdminShell` | `Navigation.LocationChanged`, `Shell.ToastRequested`, `_statusCts`, toast CTS × N, `DotNetObjectReference` | ✔ all | `AdminShell.razor:392–404`; toasts bounded to 5 (l.351–360) |
| `AdminShell` | JS drawer listeners + matchMedia + `dotNet` ref | **✗** | `admin-interop.js:101–143` registers `keydown`×2, `.rail-nav keydown`, `matchMedia change`; `disposeDrawer` (l.145–163) is never invoked; no `DisposeDrawerAsync` in `AdminInterop.cs:14–21` |
| `AdminShell` | `window` `online`/`offline` listeners | **✗ per render/reconnect** | `admin-interop.js:212–219` — anonymous `update` closures, no removal path; each prerender→interactive→reconnect cycle adds a pair and retains the detached banner |
| `AdminShell` | poll loop | ✔ with caveat | `:202–228`; the CTS is created *inside* the un-awaited task (l.204) and the loop also starts during prerender, where `Dispose` may not run → orphan loop whose first JS call faults the task unobserved |
| `DashboardPage` | `_queryCts`, `Debouncer`, `Shell.RefreshRequested` | ✔ | `:680–686`; `Debouncer` (`src/MostaqlK.Engine/Core/Debouncer.cs:74–85`) cancels+disposes its pending CTS |
| `SettingsStorageChart` / `TelemetryControls` / `CookieVault` | `Shell.*` events | ✔ | `:86` / `:279–283` / `:230` |
| `AdminChartPanel` | ApexCharts instance, `DotNetObjectReference` (library-managed) | ✔ by package; **risk on retry** | `@key="_chartAttempt"` (`:40`, `:191–195`) re-creates a chart with the *same* `Chart.Id` (`:213`); the package keys `dotNetRefs` by chart id (`blazor-apexcharts.js`: `dotNetRefs.set(options.chart.id, …)` / `.delete(id)`) → the outgoing instance's dispose can delete the incoming registration |
| `OpportunityInspectDialog` | Mud dialog | ✔ library | `DashboardPage.razor:573–578` awaits `ShowAsync` |
| Components with no cleanup duty | `AdminDataTable`, `AdminStatePanel`, `AdminQueryStatus`, `AdminToastHost`, `AdminPageFilters`, `AdminFilterBar`, `AdminNavigation`, `AdminPageHeader`, `AdminLoadingState`, `AdminIcon`, `AdminChartDataTable`, `MaintenanceJobs`, `StorageHealth`, `SettingsEditor`, `Login`, `Routes`, `App` | n/a (no timers/events/refs) | greps for `Timer`/`CancellationTokenSource`/`DotNetObjectReference`/`+=` return nothing in these files |
| Singletons (per-circuit safe) | `AnalyticsReadLease` `using` (l.41), `PreparedExport` (`ExportService.cs:53–73`, disposed in `DashboardEndpoints.cs:313–316` even on abort), `AnalyticsTemporaryFiles` static map (`DuckDbAnalyticsProjection.cs:11–27`), `AdminRuntimeSettingsState.Changed` (subscribed only by `SourceRuntime.cs:556/592`) | ✔ | — |

**No component subscribes to a static/singleton event** — all subscriptions are to `AdminShellState`, which is created per circuit (`AdminShell.razor:101`, cascaded l.15) and unsubscribed in each consumer's `Dispose`. The per-circuit leak surface is therefore entirely in `wwwroot/admin-interop.js`.

## 6. Accessibility & console-error risk

**Good already:** skip link + `#main-content tabindex="-1"` (`AdminShell.razor:16,82`), `#sr-announcer` polite live region (l.17), `FocusOnNavigate Selector="h1"` (`AdminRoutes.razor:18`), `aria-current` on nav (`AdminNavigation.razor:14`), grouped nav with `aria-labelledby` (l.7–8), drawer focus trap + Escape + focus restore + `inert` (`admin-interop.js:43–99`), roving arrow-key nav (l.175–199), `aria-sort` + `scope` + `sr-only` caption (`AdminDataTable.razor:7,12,21`), table scroll region `tabindex=0` (l.5), `role="alert"/"status"` split (`AdminStatePanel.razor:1`, `AdminToastHost.razor:4`, `AdminChartPanel.razor:60`), metric definition tooltip with `aria-expanded`/`controls`/`describedby` (`AdminMetricCard.razor:7–12`), `dir="auto"` + bidi isolation for data values, `prefers-reduced-motion` and `forced-colors` blocks (`app.css:355–364`), chart series `aria-hidden` with a full data table alternative (`AdminChartPanel.razor:39–79`, `AdminChartDataTable.razor`), contrast test (`UiDisplayTests.cs:31`).

**Findings**

1. **Desktop first paint: the sidebar is `inert` + `aria-hidden`.** `DrawerHidden => _isMobile != false && !_drawerOpen` (`AdminShell.razor:128`) is `true` while `_isMobile` is still `null` (l.110) — i.e. for the whole prerendered HTML and until `SetMobileLayout` arrives from the browser (l.300–310). Keyboard/SR users get an invisible-to-AT nav rail; the JS-exception fallback (l.165–170) only helps after interop runs.
2. **No `#blazor-error-ui` markup.** `app.css:311–313` styles it, but `App.razor:18–24` and `AdminRoutes.razor` never emit it, and there is no page-level `ErrorBoundary` (the only one wraps a chart, `AdminChartPanel.razor:40`). Any render exception outside a chart faults the circuit with no in-app affordance (console error only).
3. **Notification region has no role.** `<div class="toast-region" aria-label="Notifications">` (`AdminToastHost.razor:1`) — `aria-label` on a generic div is ignored; needs `role="region"` (or `log`).
4. **`.page-heading h1:focus { outline: none }`** (`app.css:150`) erases the visible cue that `FocusOnNavigate` just moved focus, so SPA navigation gives keyboard users no orientation.
5. **`aria-label` on a generic span** for missing values (`AdminDataTable.razor:190`) — most AT ignore it; use the existing `.sr-only` unit.
6. **Focusable markers inside `role="img"`** (`AdminChartPanel.razor:309–322`): `tabindex="0"` children inside an `img` role, with the only per-point name in a `title` attribute.
7. **Pagination changes are silent** (`AdminDataTable.razor:64–68`): no live region, no total page count.
8. **Dialog default focus** is `DefaultFocus.FirstChild` (`AdminRoutes.razor:4`) and the first child of `OpportunityInspectDialog` is a non-focusable `<p>` (l.4) → verify Escape/backdrop handling actually receives focus.
9. **Login label association**: `MudTextField` with `UserAttributes { ["id"] = "admin-email" }` (`Login.razor:43,45`) overrides the generated input id while MudBlazor's `<label for>` still points at its internal identifier — verify with an AX snapshot.
10. **Info hidden behind `title`**: pipeline pill/brand dot (`AdminShell.razor:29,59`) and the drill-free privacy note rely on tooltips.
11. **Bidi gap in charts/labels**: no `Rtl`/locale option for ApexCharts (`AdminChartPanel.razor:210–244`, despite the package shipping `locales/ar.json`), and `.matrix-label`/`bridge-value` lack `dir="auto"` (l.321, 370).
12. `.sync-pill { display: none }` under 960 px (`app.css:335`) removes the only live pipeline indicator on mobile.

**Console-error candidates** (ranked): (a) export via anchor click (`DashboardPage.razor:544–546` + `admin-interop.js:201–210`) — a 401/413/429/500 from `/api/v1/exports/{page}` is a browser network error entry the app cannot see, while the toast claims "Export request sent…"; (b) ApexCharts "chart id already registered" on the `@key` retry path (same `Chart.Id` twice); (c) unobserved task exceptions from `async void` refresh handlers (`DashboardPage.razor:356`, `SettingsStorageChart.razor:47`, `TelemetryControls.razor:130`) and from `Debouncer`'s discarded task (`Debouncer.cs:42`) when `InvokeAsync` throws after disposal; (d) the prerender interop `InvalidOperationException` (server log, not console). The E2E suite does assert zero console errors on all 11 routes with a populated fixture (`AdminBrowserTests.cs:40–67,85–171,189–218,369–439`), so none of these fire in that path — they need fault/disconnect/401 scenarios added.

## 7. Animation / design parity vs the mockup

| Concern | Mockup | Admin | Verdict |
|---|---|---|---|
| Loading skeleton geometry | 4 cards + 2 zones, 34 %/58 % lines (l.1752–1768) | identical (`AdminLoadingState.razor:4–19`) | ✔ (but page-agnostic; no route-specific shape) |
| Skeleton shimmer | none | none (`app.css` has **zero** `@keyframes`) | ✔ vs mockup, ✗ vs `ui-component-rules.md:137/241` |
| Toast entrance | `@keyframes toastIn` + 200 ms (l.937–945) | none (`.toast` l.295) | ✗ divergence |
| Pressed/active states | `.btn-primary:active` (l.651), `.nav-btn:active` (318), `.rail-icon-btn:active` (240) | **no `:active` rule anywhere**; `--accent-pressed` defined (l.34) and never referenced | ✗ divergence |
| Motion tokens | `--t-ui`, `--ease-out` | same values (`app.css:51–52`) | ✔ |
| Tooltip timing | 140 ms (l.802) | `--t-ui` 160 ms (l.206) | nit |
| Table cell truncation | `.cell-truncate*` ellipsis (l.745–775) | wrap + 220-char `<details>` | ✗ divergence |
| Empty panel | 56/32 padding, 54 px icon, `max-width: 52ch` (l.828–861) | `.state-panel` matches except `58ch` (l.240–244) | nit |
| Reduced motion | not defined | `@media (prefers-reduced-motion)` (l.355–357) + `Animations.Enabled` (`AdminChartPanel.razor:222`) | ✔ (app exceeds) |
| Forced colors / contrast | not defined | l.361–364 + `UiDisplayTests.cs:31` | ✔ |
| Chart surface height | fixed blocks | `min-height:120px` vs 300–340 px charts (l.215; `AdminPageCatalog.cs:76–125`) | ✗ CLS on first paint |
| Design source location | `docs/requirements/mostaql-scraper/…mockup-v2.html` | referenced by `VisualBaselines/manifest.json:3` | note: outside `.repertoire/design/mvp` that `AGENTS.md` declares authoritative |

## 8. Prioritized findings

### Critical
1. **Prerender makes every page falsely report failure.** `AdminRoutes.razor:1` (prerender default `true`) → `DashboardPage.razor:400–415,609–618`. Fix: `new InteractiveServerRenderMode(prerender: false)`, or gate the URL write (`if (JSRuntime.IsPrerendering) return;` / catch `InvalidOperationException`), and treat "data present + JS unavailable" as non-error.
2. **Disconnected circuit is invisible and the banner lies.** `AdminShell.razor:18–20` + `admin-interop.js:212–219` (navigator-only), plus the never-called `disposeDrawer` (l.145–163) and missing `#blazor-error-ui`. Fix: register a `CircuitStateChangeListener` (or `Blazor.start({reconnectionHandler})` + `#components-reconnect-*` markup) that shows/hides the banner from real circuit state; call `disposeDrawer` from `AdminShell.Dispose`; add the error-ui block.
3. **Export success is claimed without evidence.** `DashboardPage.razor:544–546` + `admin-interop.js:201–210`; failures only appear as browser console noise. Fix: fetch the export status via an endpoint (or a HEAD/`fetch` + `Result-Code` header) before toasting success; surface the `X-Operation-Id`/error code.
4. **Staleness freezes at fetch time / no background refresh.** `DashboardQueryService.cs:75,108`, `AdminPageCatalog.cs:137–143`, `AdminShell.razor:202–228`. Fix: a disposed-with-the-component timer that re-ages `AsOfUtc` and flips the stale notice (ideally re-running `LoadAsync` gated on `IsDocumentVisibleAsync`, mirroring `AdminShell`).

### Required
5. Per-circuit JS listener leak (item 2 above, `admin-interop.js:106–142,212–219`) — expose `disposeDrawer`/`disposeConnectionStatus` and call them from `AdminShell.Dispose`.
6. Freelancers status constant + unavailable branch still renders charts/table (`DashboardQueryService.cs:89`; `DashboardPage.razor:81–95`).
7. Dead "showing X of Y (loaded cap)" path + cap copy missing for overview/economics/content/telemetry (`AdminDataTable.razor:49–56`; `DashboardPage.razor:632–643`; `DashboardPageReader.cs:168–188,240–260,696`); return a real `TotalCount` (or a `Truncated` flag) from the reader.
8. No background-refresh affordance / `aria-busy` while reloading with data (`DashboardPage.razor:53`).
9. Response-ordering guards missing in `SettingsStorageChart.razor:59–84` and `TelemetryControls.razor:149–182`.
10. `AdminChartPanel` recomputes `ChartSeries`/`MatchingCategories` per access (~20+ times per render, incl. `SeriesTypeFor` at l.285 and the heatmap rebuild at l.399–425) → memoize in `OnParametersSet`.
11. No page-level `ErrorBoundary` around `PageContent` (`AdminRoutes.razor:13–17`).
12. Skeleton ignores `PageKey` → layout shift (`AdminLoadingState.razor:23` vs `DashboardPage.razor:143`).
13. Desktop first-paint inert nav (`AdminShell.razor:110,123,128`) — initialize `_isMobile = false` (or `DrawerHidden => _isMobile == true && !_drawerOpen`).
14. Missing `role` on toast region; `aria-label` on a span for "—"; live announcement for pagination and page-data changes (`AdminToastHost.razor:1`, `AdminDataTable.razor:190,66`).
15. Settings route: no loading/skeleton state, and the shell refresh reaches only 1 of 5 panels (`Pages/Settings.razor:5–13`; `SettingsStorageChart.razor:43`).
16. Mockup divergences: no `:active` states (token `--accent-pressed` unused), no `toastIn`, no cell ellipsis classes (mockup l.240/318/651, 937–945, 745–775).
17. `SettingsEditor` last-write-wins with no version check (`SettingsEditor.razor:102–154`); `IsDirty` serializes per render (l.67).
18. `CookieVault` upload/double-clear guards (`CookieVault.razor:28,61,131–192`).
19. `StorageHealth` blocks a circuit thread on a recursive directory scan during `OnInitialized` (`StorageHealth.razor:43,107–132`).
20. Blocking audit write per query ×2 (prerender) (`AnalyticsOperationLog.cs:26–40`; `DashboardQueryService.cs:114`).
21. No chart RTL/locale for Arabic categories (`AdminChartPanel.razor:210–244`; package ships `locales/ar.json`).

### Nits
22. `_statusCts` created inside the fire-and-forget loop (`AdminShell.razor:202–207`) and the loop starting during prerender.
23. Invalid backend numbers silently become `0` in charts (`AdminChartPanel.razor:501`); `AsOfUtc == default` renders "1/1/0001" (`AdminQueryStatus.razor:10`).
24. `IsPermissionError` matches free text ("access", "permission", "sign in") (`DashboardPage.razor:254–259`) — code-based check would be safer.
25. `.search-field` (`AdminPageFilters.razor:46`), `data-nav-index` (`AdminNavigation.razor:15`), `focusNavigation`/`focusMain` (`admin-interop.js:190–199,233–236`), `DuckDbAnalyticsProjection.Register` (l.15), `#blazor-error-ui` CSS, FusionCache package (`csproj:33`) are unreferenced.
26. `MaintenanceJobs.razor:63` prints "Queued: … (running)" for a reused in-flight run.
27. No `@key` on row/point loops (`AdminDataTable.razor:26–43`, `AdminChartPanel.razor:312–323`) → `<details>` open-state and focus can migrate between rows.
28. `SortAsync` is `async` with `await Task.CompletedTask` (`AdminDataTable.razor:119–133`).
29. `AdminPageCatalog.cs:56–69` empty copy is never used by the settings route; `.state-panel` `58ch` vs mockup `52ch`.
30. Test oracles that cannot fail: `PopulatedAdminFixture.cs:184–188` asserts `.table-zone tbody tr == 0` while the unavailable branch renders the table outside `.table-zone` (`DashboardPage.razor:92–95`).

## 9. Verification performed

- Full reads: `DashboardPage`, `AdminShell`, `AdminRoutes`/`Routes`/`App`, all 13 page files, all 26 components, `AdminPageCatalog.cs`, `AdminShellState.cs`, `AdminInterop.cs`, `AdminRuntimeSettings.cs`, `admin-interop.js`, `app.css`, `DashboardQueryService.cs`, `AnalyticsOperationLog.cs`, `AnalyticsLimits.cs`, `DashboardContracts.cs`, `AdminPages.cs`, `Program.cs`, `.csproj`, `AnalyticsMaintenanceDispatcher.cs`, `ExportService.cs`/`DashboardEndpoints.cs` (export lifecycle), `DuckDbAnalyticsProjection.cs` (row cap), `DashboardPageReader.cs` (table construction sites), mockup sections for states/animation/truncation, `tests/MostaqlK.Admin.Tests/{ComponentTests,PopulatedDashboardComponentTests,UiDisplayTests}.cs`, `tests/MostaqlK.E2E/{AdminBrowserTests,PopulatedAdminFixture}.cs`, `tests/Fixtures/populated-dashboard.json` (per-route status/series/rows), `VisualBaselines/manifest.json`.
- Targeted greps: `Timer`/`PeriodicTimer`/`CancellationTokenSource`/`DotNetObjectReference`/`IDisposable`/`IAsyncDisposable`/`static event`/`+=` across `src/MostaqlK.Admin`; `reconnect|blazor-error-ui|Blazor.start`; `aria-busy|@keyframes|:active|prefers-reduced-motion|dir="auto"|Virtualize|@key|_content`; `_content|apexcharts` in markup; FusionCache usage.
- Framework/package facts checked locally: `InteractiveServerRenderMode.#ctor(Boolean)` XML doc ("The default value is true") in `Microsoft.AspNetCore.App.Ref/10.0.15`; static-rendering interop exception string in `Microsoft.AspNetCore.Components.Endpoints.dll`; `Blazor-ApexCharts 8.0.0` loads `_content/Blazor-ApexCharts/js/blazor-apexcharts.js` as an ES module (so no `<script>` tag is required, and none is present in `App.razor`), with `dotNetRefs` keyed by `options.chart.id`.
- Not executed (per instructions): builds, `dotnet test`, Playwright, live browser AX snapshots. Items flagged "verify" are the only conclusions not fully settled by static evidence: MudBlazor label/`for` override, dialog first-child focus, ApexCharts duplicate-id console error on the retry path, whether prerendered components receive `Dispose`.
