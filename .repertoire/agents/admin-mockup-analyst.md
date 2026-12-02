# Admin Mockup Analyst Report

- **Role:** admin mockup analyst
- **Worktree:** `D:\.Private\MostaqlK-Canary-Blazor`
- **Primary artifact:** `D:\.Private\MostaqlK-Canary-Blazor\docs\requirements\mostaql-scraper\mostaqlk_admin_production_dashboard_mockup-v2.html`
- **Mode:** read-only discovery and specification; no implementation approved
- **Report date:** November 2026
- **Output status:** complete

## 1. Scope, Method, and Evidence Rules

This report treats the HTML file as the actual visual and interaction source of truth for the proposed admin mockup. The UI-stack document is the proposed Blazor target architecture, the analytics catalog is the desired analytical scope, `docs/UNITS.md` is the existing-unit reuse reference, and the current product/backend documents are constraints on what data and mechanisms exist today.

No source or configuration was changed. No build, server, browser automation, network request, installation, deployment, or live-data inspection was performed. Findings are based on complete file reads and targeted full-file searches.

### Evidence aliases

| Alias | Absolute path |
|---|---|
| `HTML` | `D:\.Private\MostaqlK-Canary-Blazor\docs\requirements\mostaql-scraper\mostaqlk_admin_production_dashboard_mockup-v2.html` |
| `ARCH` | `D:\.Private\MostaqlK-Canary-Blazor\docs\requirements\mostaql-scraper\mostaqlk_admin_ui_stack_charting_architecture.md` |
| `CAT` | `D:\.Private\MostaqlK-Canary-Blazor\docs\requirements\mostaql-scraper\mostaqlk_complete_market_intelligence_analytics_catalog.md` |
| `UNITS` | `D:\.Private\MostaqlK-Canary-Blazor\docs\UNITS.md` |
| `CONTRACT` | `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\.steering\v3\backend-ui-contract.md` |
| `CONFIG` | `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\.steering\v1\product\configuration-reference.md` |
| `SCHEMA` | `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\.steering\base\product\data-model-schema.md` |
| `DESIGN` | `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\.steering\base\product\DESIGN.md` |

Line references below are 1-based and refer to the listed file version.

### Complete input ledger

| File | Lines read | Purpose |
|---|---:|---|
| `D:\.Private\MostaqlK-Canary-Blazor\agents.md` | 1–283 | Worktree-specific authority, read-only exemption, version context, report contract |
| `.repertoire/.steering/base/structure.md` | 1–121 | Current architecture and directory boundaries |
| `.repertoire/.steering/base/product/README.md` | 1–39 | Shipped product index |
| `.repertoire/.steering/base/tech/README.md` | 1–41 | Shipped technical index |
| `.repertoire/.steering/v1/product/README.md` | 1–9 | V1 product index |
| `.repertoire/.steering/v1/tech/README.md` | 1–13 | V1 technical index |
| `.repertoire/.steering/v3/backend-ui-contract.md` | 1–106 | Current source, settings, storage, pipeline, identity, and presentation contracts |
| `.repertoire/.steering/v3/animation-safety.md` | 1–69 | Binding MAUI animation/timer safety constraints |
| `.repertoire/.steering/v1/product/configuration-reference.md` | 1–155 | Existing settings keys, defaults, scope, bounds authority |
| `.repertoire/.steering/base/product/DESIGN.md` | 1–91 | Existing Arabic-first, light/dark, logical-RTL design system |
| `.repertoire/.steering/base/product/data-model-schema.md` | 1–94 | Existing write-once projects/owners/skills/assets schema |
| `docs/UNITS.md` | 1–537 | Complete existing-unit inventory and mechanism boundaries |
| `ARCH` | 1–241 | Proposed Blazor/MudBlazor/ApexCharts architecture and styling layers |
| `CAT` | 1–274 | Full market-intelligence catalog, schemas, guardrails, phases |
| `HTML` | 1–4031 | Complete HTML, CSS, JavaScript, all pages, charts, controls, and states |

Additional targeted re-reads were used to verify exact route copy, chart series, state fields, and handler behavior. No `v2/` steering documentation was used.

### Skill usage

No skill was invoked. The delegated task was pure read-only analysis, and the worktree instructions explicitly exempt pure read-only work from mandatory skill usage (`agents.md:L98–109`). No implementation or quality gate was run.

## 2. Executive Inventory

- The mockup is **not a Blazor application**. It is one standalone, hash-routed HTML/CSS/JavaScript SPA using CDN Tailwind, ApexCharts, Lucide, and Google Fonts (`HTML:L1–21, L1051–4029`).
- It contains **11 routes in four navigation groups** and **20 chart instances** (`HTML:L1055–1202, L1888–3750`).
- It has a coherent Calm Sea visual system, responsive shell, preview-state switcher, modal, tooltip, toast, CSV export, and several accessibility affordances.
- It contains **no API, database, WebSocket, EventSource, fetch, axios, authentication, or authorization path**. A full-file search found no `fetch(`, `XMLHttpRequest`, `WebSocket`, `EventSource`, `axios`, `/api/`, `localStorage`, or `sessionStorage`; the only `.json` occurrence is mockup copy claiming persistence to `/data/settings.json`.
- All analytics are hardcoded arrays or deterministic formulas. Settings and operational actions mutate JavaScript memory only.
- Several controls are intentionally or accidentally partial: lifecycle tier does not filter survival/funnel/BoxPlot; skill filters do not filter the bubble chart; freelancer tier changes no data; timing controls affect only the heatmap; content category affects only the table; scoring threshold affects only queue/export; economics estimator controls affect only the estimator.
- The catalog’s lifecycle, bidder, scoring, anomaly, and storage capabilities require data that does not exist in the documented current app. The mockup therefore describes a future admin analytics platform, not a UI over today’s `mostaqlk.db`.
- There are material contract conflicts around cohort maturity, lifecycle expiry, RPM/defaults, DWRR scheduling, settings storage, project identity, currency, source scope, and RTL/Arabic presentation.
- MAUI units offer useful concepts and pure helpers, but their XAML, WinUI, gesture, dispatcher, tray, and partial-class mechanisms are not directly reusable in Blazor.

## 3. Shell and Route Specification

### 3.1 Application shell

The shell is present outside the route body and remains mounted while page content is replaced (`HTML:L990–1047, L3820–3878`).

| Region | Actual implementation | Evidence |
|---|---|---|
| Skip link | Fixed `Skip to main content` link to `#main-content`; slides into view on focus | `HTML:L108–133, L991` |
| Live announcer | `.sr-only`, `aria-live="polite"`, `aria-atomic="true"`; route and preview changes announce through it | `HTML:L992, L1557–1563, L3891–3910` |
| Sidebar | Fixed physical-left rail; 280px expanded, 76px collapsed; dark deep-sea background; generated from route registry | `HTML:L144–390, L1000–1017, L1704–1729` |
| Brand area | `MostaqlK Admin`, `ADMIN CONSOLE` role label, 8px pipeline status dot | `HTML:L1001–1007`; colors `HTML:L201–214` |
| Sidebar controls | Desktop collapse/expand; mobile close; collapse does not persist | `HTML:L1008–1013, L3913–3923` |
| Navigation | Four labelled groups; 11 buttons; Lucide icons; active pill; arrow-key navigation | `HTML:L1058–1193, L1711–1722, L3947–3965` |
| Collapsed labels | Labels float to the right of the rail on hover or `:focus-visible`; not semantic tooltips | `HTML:L339–373` |
| Topbar | Sticky, 68px, canvas-colored, bottom border; mobile menu, route slug, live/cache/refresh status, global preview switcher | `HTML:L392–516, L1019–1045` |
| Sync status | Hardcoded initial `Live · 11.8 RPM · DWRR`; pause changes to `Paused · 0 RPM`; no timestamp/freshness | `HTML:L1030–1033, L1565–1572` |
| Cache refresh | Shows a success toast and rerenders; no cache or database call | `HTML:L1033–1039, L3973–3977` |
| Preview switcher | `Production`, `Empty`, `Loading`; `role="group"` and `aria-pressed`; global across routes | `HTML:L1040–1043, L3906–3910` |
| Main | `#main-content`, `tabindex=-1`, max-width 1360px; entire body replaced on render | `HTML:L517–531, L1047, L3846–3855` |
| Mobile drawer | Off-canvas left drawer with backdrop, focus move to close button, Escape/backdrop close, focus restoration from explicit close actions | `HTML:L945–987, L3925–3942, L3981–3999` |
| Modal root | One global `#modal-root`; only the scoring Inspect action currently opens a modal | `HTML:L994, L1598–1614, L3426–3451` |
| Toast root | Fixed bottom-right, polite live region; success-style check icon for every message | `HTML:L995, L913–943, L1541–1555` |
| Tooltip root | Fixed floating tooltip with viewport clamping, hover and focus handling, `dir="auto"` content | `HTML:L996, L784–825, L1616–1699` |

No account/profile menu, sign-in, tenant/source selector, notification center, global search, language switch, theme switch, help link, or footer exists in the mockup.

### 3.2 Complete route registry

Each route carries title, icon, subtitle, whole-page empty title/description, and optional empty-state action (`HTML:L1058–1193`).

| Group | Route / title / icon | Subtitle | Empty state | Empty action / target | Evidence |
|---|---|---|---|---|---|
| Market Overview | `/admin/overview` — **Overview** — `layout-grid` | Daily summary of Mostaql marketplace activity, matured hiring momentum, and scraper health. | **No market data recorded yet.** Daily summaries and system alerts appear after first ingestion. | Check Scraper Status → `/admin/telemetry` | `HTML:L1064–1071` |
| Market Overview | `/admin/lifecycle` — **Lifecycle & Velocity** — `clock` | Track open duration, proposal arrival, and golden-window closure. | **Waiting for multi-snapshot history.** Curves populate after lifecycle re-polling through award or expiry. | Review Re-Poller Settings → `/admin/settings` | `HTML:L1074–1081` |
| Market Overview | `/admin/economics` — **Economics & Pricing** — `trending-up` | Compare posted budgets, realized awards, daily-rate benchmarks, and tier shifts. | **No normalized pricing records yet.** GMV and rates require enriched projects with parsed ranges. | Inspect Ingestion Pipeline → `/admin/telemetry` | `HTML:L1084–1091` |
| Supply & Demand | `/admin/skills` — **Skills & Niches** — `scatter-chart` | Spot blue-ocean skills and high-value combinations. | **Skill graph below minimum sample threshold.** Activates once enough normalized tags exist (`N >= 10`). | Back to Overview → `/admin/overview` | `HTML:L1100–1107` |
| Supply & Demand | `/admin/clients` — **Clients & Owners** — `building-2` | Separate repeat whale clients from window shoppers; track cadence and reposts. | **No client cohorts profiled yet.** Populates as owner metadata is enriched. | Check Scraper Status → `/admin/telemetry` | `HTML:L1110–1117` |
| Supply & Demand | `/admin/freelancers` — **Freelancers & Bidders** — `users` | Examine bidder quality, ratings, inter-bid intervals, and competition strength. | **Bidder pool awaiting capture.** Activates once bid cards are stored. | Configure Capture Settings → `/admin/settings` | `HTML:L1120–1127` |
| Intelligence | `/admin/timing` — **Timing & Heatmaps** — `calendar-clock` | Peak posting hours, quiet windows, payday cycles, and anomalies. | **Need multi-day timestamps for heatmaps.** Appears after several days of UTC timestamps in DuckDB 2.0. | Back to Overview → `/admin/overview` | `HTML:L1136–1143` |
| Intelligence | `/admin/content` — **Content & Briefs** — `file-text` | Attachments, brief length, urgency phrasing, and bilingual-term effects. | **No brief forensics indexed yet.** Populates as full descriptions are parsed. | Inspect Parser Telemetry → `/admin/telemetry` | `HTML:L1146–1153` |
| Intelligence | `/admin/scoring` — **Sniper & Scoring** — `crosshair` | Rank open opportunities by seriousness, budget, low competition, and fill likelihood. | **Scoring models awaiting baseline cohorts.** Activates once baseline history exists. | Review Lifecycle Data → `/admin/lifecycle` | `HTML:L1156–1163` |
| Operations | `/admin/telemetry` — **Scraper & Telemetry** — `activity` | PollService queues, workers, HTTP health, and parser DOM drift. | **Telemetry stream is currently idle.** Metrics and VARIANT mismatch logs appear after pipeline run. | Open Settings & Storage → `/admin/settings` | `HTML:L1172–1179` |
| Operations | `/admin/settings` — **Settings & Storage** — `sliders-horizontal` | RPM budgets, re-poller intervals, encrypted cookies, and DuckDB/Parquet storage. | **Using default runtime configuration.** Claims no custom overrides in `settings.json`. | Return to Production → current route | `HTML:L1182–1189` |

### 3.3 Routing and render lifecycle

- Default route: `/admin/overview` (`HTML:L1202`).
- Routing uses hash fragments such as `#/admin/overview`; unknown or absent hashes fall back to Overview (`HTML:L3883–3904`).
- `navigateTo()` sets active state, updates hash, rerenders, closes the mobile drawer, and announces the route (`HTML:L3891–3904`).
- `renderPage()` destroys all active charts, closes any modal, updates title/slug/nav/state ARIA, builds one of production/empty/loading bodies, replaces `mainContent.innerHTML`, recreates Lucide icons, and binds page handlers only for production mode (`HTML:L3803–3878`).
- Every filter/control that calls `renderPage()` therefore destroys and reconstructs the whole page. Focus, selection, scroll position, unsaved form input, and in-progress pointer interaction are not preserved automatically.
- The loading state is manually selected preview markup, not an asynchronous request state (`HTML:L1732–1764, L3836–3844`).
- Hash deep links work, but there are no query parameters for source, filters, date range, project, or table pagination.

## 4. Visual Token and Component Specification

### 4.1 Root color tokens

All values below are the actual `:root` tokens (`HTML:L25–73`).

| Role | Token | Value |
|---|---|---|
| Rail background | `--rail-bg` | `#15333E` |
| Rail border | `--rail-border` | `rgba(223, 236, 239, 0.09)` |
| Rail ink | `--rail-ink` | `#DFECEF` |
| Rail group ink | `--rail-group-ink` | `#8FAFB8` |
| Rail hover | `--rail-hover-bg` | `rgba(223, 236, 239, 0.08)` |
| Rail pressed | `--rail-pressed-bg` | `rgba(223, 236, 239, 0.14)` |
| Rail active | `--rail-active-bg` | `#234E5D` |
| Rail active ink | `--rail-active-ink` | `#F2F9FA` |
| Rail active icon | `--rail-active-icon` | `#7ED4E2` |
| Canvas | `--canvas-bg` | `#EAF1F3` |
| Surface | `--surface-bg` | `#F6FAFB` |
| Surface border | `--surface-border` | `rgba(21, 52, 62, 0.08)` |
| Surface shadow | `--surface-shadow` | `0 2px 10px rgba(21, 52, 62, 0.04)` |
| Zone background | `--zone-bg` | `#E2ECEF` |
| Zone inner | `--zone-inner` | `#EEF5F7` |
| Chart surface | `--chart-surface` | `#F9FCFD` |
| Skeleton strong | `--skel-bar` | `#D3E1E5` |
| Skeleton soft | `--skel-bar-soft` | `#DAE6EA` |
| Primary ink | `--ink-primary` | `#16323B` |
| Secondary ink | `--ink-secondary` | `#46636C` |
| Accent | `--accent` | `#1C6B7C` |
| Accent hover | `--accent-hover` | `#155766` |
| Accent pressed | `--accent-pressed` | `#104552` |
| Accent soft | `--accent-soft` | `rgba(28, 107, 124, 0.12)` |
| Focus ring | `--focus-ring` | `#56B4C4` |
| Success | `--status-ok` | `#2B7A5B` |
| Success background | `--status-ok-bg` | `rgba(43, 122, 91, 0.12)` |
| Warning | `--status-warn` | `#B76E22` |
| Warning background | `--status-warn-bg` | `rgba(183, 110, 34, 0.12)` |
| Danger | `--status-danger` | `#B54545` |
| Danger background | `--status-danger-bg` | `rgba(181, 69, 69, 0.12)` |

Additional fixed colors include live dot `#3DD6B5`, paused dot `#E5A93C`, tooltip background `#102932`, tooltip text `#F2F9FA`, and drawer/modal backdrops (`HTML:L201–214, L784–803, L892–901, L947–953`).

There is no dark-theme token set or theme toggle in the mockup.

### 4.2 Dimensions, radii, spacing, and motion

| Category | Actual value | Evidence |
|---|---|---|
| Rail width | 280px expanded / 76px collapsed | `HTML:L65–66, L144–162` |
| Topbar height | 68px | `HTML:L67, L392–400` |
| Canvas max width | 1360px | `HTML:L517–523` |
| Canvas padding | `28px 36px 52px` | `HTML:L522` |
| Page surface padding | `32px 34px 36px` | `HTML:L525–531` |
| Page header bottom gap | 26px | `HTML:L533–540` |
| Page title | `clamp(24px, 2.2vw, 28px)`, weight 800, line-height 1.2 | `HTML:L542–549` |
| Page subtitle | 14.5px, max-width 74ch | `HTML:L551–557` |
| Page stack | 1 column, 24px gap | `HTML:L560–565` |
| Zone | radius 16px, padding 28px, gap 18px | `HTML:L567–575` |
| Zone title/subtitle | 17px / 14px | `HTML:L585–600` |
| Chart surface | radius 14px, padding `20px 24px` | `HTML:L602–608` |
| Data card | radius 12px, padding `16px 18px` | `HTML:L610–615` |
| Badge | radius 99px, padding `4px 10px`, 12px, weight 700 | `HTML:L618–632` |
| Primary button | radius 10px, 13.5px, weight 700, padding `9px 16px` | `HTML:L635–651` |
| Soft button | radius 10px, 13px, weight 600, padding `7px 13px` | `HTML:L653–677` |
| Input | radius 10px, padding `8px 12px`, 13.5px | `HTML:L679–691` |
| Table wrapper | radius 14px, horizontal overflow | `HTML:L694–700` |
| Table body | 13.5px | `HTML:L702–707` |
| Table header | 12px, weight 700 | `HTML:L709–717` |
| Table cells | `12px 16px` | `HTML:L709–724` |
| Empty panel | padding `56px 32px`; icon 54px | `HTML:L828–862` |
| Modal | max-width 640px, radius 18px, padding 28px | `HTML:L903–911` |
| Toast | bottom 22px/right 24px, radius 12px, padding `12px 16px` | `HTML:L913–938` |
| Radii tokens | button 10px, pill 12px, zone 16px, surface 18px | `HTML:L68–71` |
| UI easing | `cubic-bezier(0.22, 1, 0.36, 1)` | `HTML:L72` |
| UI duration | 160ms | `HTML:L73` |
| Tooltip duration | 140ms | `HTML:L784–803` |
| Toast entrance/dismissal | 200ms entrance; 180ms fade plus 3000ms dwell | `HTML:L937–943, L1548–1554` |
| Chart animation | 320ms | `HTML:L1481–1539` |
| Collapse resize dispatch | 200ms delayed synthetic resize | `HTML:L3913–3923` |
| Scrollbars | 8px, translucent deep-sea thumb | `HTML:L113–116` |

There is no `prefers-reduced-motion` or `prefers-contrast` handling.

### 4.3 Typography and iconography

- UI font: Plus Jakarta Sans first, then IBM Plex Sans Arabic and system fonts (`HTML:L9–12, L79–90`).
- UI body: 15px, weight 500, line-height 1.6 (`HTML:L85–88`).
- Mono/slugs/metrics/JSON: JetBrains Mono (`HTML:L94–96`).
- Arabic content: IBM Plex Sans Arabic with `direction: rtl` and `unicode-bidi: isolate` (`HTML:L98–102`).
- Tabular figures: `font-variant-numeric: tabular-nums` (`HTML:L104–106`).
- Icons: Lucide 0.460.0 CDN, recreated with `lucide.createIcons()` after every render (`HTML:L18, L1455–1479`).
- The architecture target uses Plus Jakarta Sans + JetBrains Mono but sets MudBlazor body size to **15.5px**; the mockup uses **15px** (`ARCH:L177–184`; `HTML:L85–88`).

### 4.4 Shared chart defaults

`baseChartOpts()` supplies a transparent chart, hidden toolbar, 320ms animation, dashed grid, no data labels, top-left legend, and a light tooltip (`HTML:L1481–1539`). Per-page chart heights vary from 300px to 340px.

`mountChart()` handles a missing element, missing ApexCharts global, and render exception; failures render escaped fallback content rather than crashing initialization (`HTML:L1490–1539`). This is chart-local error handling, not a page/data error boundary.

## 5. Global State and Data Behavior

### 5.1 State model

State is one in-memory JavaScript object (`HTML:L1204–1249`). Nothing is persisted across reload except the active hash route.

| State field | Initial value | Actual consumers / effect |
|---|---|---|
| `activePath` | `/admin/overview` | Route selection and page rendering |
| `previewMode` | `production` | Global production/empty/loading preview |
| `isCollapsed` | `false` | Desktop rail class and width; resets on reload |
| `isMobileOpen` | `false` | Mobile drawer class/backdrop |
| `lifecycleTier` | `All Tiers` | Lifecycle table plus velocity values/annotation only |
| `econSkill` | `.NET / Blazor` | Estimator lookup only |
| `econDays` | `14` | Estimator formula only; render clamps to 1–90 although slider is 3–45 |
| `skillSearch` | empty | Skills table only; not bubble chart; not CSV export |
| `skillOceanFilter` | `All` | Skills table only; not bubble chart; not CSV export |
| `freelancerTier` | `All` | Changes selected chip only; no chart/table data changes |
| `freelancerRating` | `All Ratings` | Toggles rated/unrated series in speed chart only |
| `timingTz` | `Africa/Cairo` | Heatmap values shifted by one hour for Riyadh only |
| `timingLayer` | `volume` | Synthetic heatmap formula and color ranges only |
| `contentCategory` | `All` | Keyword table only |
| `sniperMinScore` | `75` | Opportunity queue and exported rows only |
| `scraperPaused` | `false` | Pipeline indicators and displayed RPM/KPIs only |
| `scraperRpm` | `11.8` | Displayed hardcoded RPM only |
| `pollCount` | `1440` | Trigger Poll increments by one; no backend poll |
| `pressureMultiplier` | `1.0` | Pressure badge only; never changes |
| `dueBacklog` | `7` | Pressure card only; never changes |
| `variantField` | `all` | Chooses among hardcoded JSON samples |
| `cookieRevealed` | `false` | Shows/hides hardcoded demo cookie text |
| `settings.maxRpm` | `28` | Displayed cap and memory save |
| `settings.workers` | `4` | Displayed worker count and memory save |
| `settings.minSpacingMs` | `1500` | Displayed spacing and memory save |
| `settings.backoffMin` | `10` | Memory save only |
| `settings.p1Seconds` | `60` | P1 copy and memory save |
| `settings.p2HotMin` | `2` | P2 copy and memory save |
| `settings.activeCutoffDays` | `14` | Dormant-tail copy and memory save |
| `settings.autoCloseCheckDays` | `21.5` | Auto-close copy and memory save |
| `settings.postCloseAuditDays` | `45.5` | Audit copy; no input exposed |
| `settings.jitterPct` | `10` | Telemetry copy; no input exposed |
| `jobs` | four healthy jobs | Run Now changes `lastRun` string only |

### 5.2 Hardcoded datasets

| Dataset | Lines | Contents / use |
|---|---|---|
| `SKILLS_DATA` | `HTML:L1256–1267` | Ten skills with volume, WoW, budget, bids/$100, fill, and ocean classification; powers table, bubble, and CSV |
| `BUNDLE_LIFT_DATA` | `HTML:L1269–1275` | Five skill bundles and base/bundle prices; powers dumbbell and cards |
| `ECON_ESTIMATOR_MAP` | `HTML:L1277–1284` | Six skill pricing lookup entries; powers estimator |
| `CONTENT_KEYWORDS` | `HTML:L1286–1295` | Eight Arabic keyword groups with category and signal; powers keyword table |
| `SNIPER_QUEUE` | `HTML:L1297–1382` | Six opportunities with title, client, budget, age, bids, BCQI, score, fill probability, score breakdown, and note; powers queue, export, Inspect modal |
| `VARIANT_SAMPLES` | `HTML:L1384–1439` | Static parser payloads for all/budget/hire rate/proposal count/bids |
| Inline chart arrays | Throughout `HTML:L1881–3750` | Every other chart series, KPI, cohort, alert, and storage value |

No dataset is keyed to source identity. Opportunity IDs are plain numbers. All monetary displays are USD. No actual user, cookie, secret, or database row was inspected or reproduced in this report.

### 5.3 Global preview and component states

- **Production:** full mockup content and charts.
- **Empty:** route-specific whole-page empty title, description, icon, and action (`HTML:L1732–1745`). It is not a per-table/per-chart empty state.
- **Loading:** generic zone/card/line skeleton with `role="status"` (`HTML:L1747–1764`). It does not run on navigation and has no delay or data request.
- **Error:** no global page error preview. Initialization exceptions show an escaped stack trace (`HTML:L4002–4021`); chart mount exceptions show chart-local fallback (`HTML:L1490–1539`).
- **Toast:** every message uses a success check icon; no error/warning variant, action button, or dedupe (`HTML:L1541–1555`).
- **Modal:** backdrop click, first close button, and Escape close it; no focus trap/name/restoration (`HTML:L1598–1614, L3985–3989`).
- **Tooltip:** viewport-clamped, hover/focus-driven, escaped content, automatic direction; no explicit `aria-describedby` relationship (`HTML:L1616–1699`).
- **CSV:** quotes and doubles embedded quotes, downloads a Blob, and shows a toast. The catch branch misleadingly says export was prepared even if preparation failed (`HTML:L1574–1596`).

## 6. Page-by-Page Component, State, and Data-Contract Matrix

### 6.1 `/admin/overview`

| Dimension | Specification |
|---|---|
| Components | Four KPI cards; one mixed column/line 14-day Market Pulse chart; three alert cards with navigation actions (`HTML:L1773–1879`) |
| KPI values | 124 discoveries in 24h; 41.8% matured fill; 6.4h median time-to-hire; 11.8/28 RPM with workers/DWRR (`HTML:L1773–1820`) |
| Chart | Posted Projects columns, Awards Occurring (Any Vintage) columns, Same-Day 24h Award Rate line; separate percentage axis (`HTML:L1881–1935`) |
| Controls | Alert buttons navigate to Telemetry, Timing, or Settings (`HTML:L1851–1873, L1937–1941`) |
| State interaction | Pause changes displayed RPM/status through shared state; no overview-specific filters |
| Empty/loading/error | Whole-route preview only; no per-KPI missing-data or stale state |
| Required data | Daily postings; awards by event date and publication cohort; 24h award rate; matured fill cohorts; time-to-hire distribution; pipeline/worker/RPM; anomaly/storage alerts |
| Hardcoded aspects | All KPI deltas, chart arrays, alerts, and sample dates (`Nov 13`–`Nov 26`) |
| Main gaps | No freshness timestamp, definition link, cohort size except one fill KPI, source scope, or real drill-through beyond navigation |

### 6.2 `/admin/lifecycle`

| Dimension | Specification |
|---|---|
| Components | Seven budget-tier chips; survival chart; proposal-velocity area; status-outcome horizontal bars; BoxPlot; quantile table (`HTML:L1944–2061`) |
| Survival | Stepline with three aggregated series ($25–50, $100–250, $500+), 1h→21d, auto-close/dormant annotation (`HTML:L2075–2111`) |
| Velocity | Median and P90 cumulative proposal envelope; 5m→24h; synthetic multiplier by tier; golden-window annotation (`HTML:L2113–2146`) |
| Outcome chart | Horizontal distributed bars, not Apex `funnel`; eight outcome/funnel categories and percentages of 3,420 (`HTML:L2148–2195`) |
| BoxPlot | Six tiers, five-number arrays in hours, axis says `P10–P90 · Active <=14d` (`HTML:L2197–2221`) |
| Quantile table | P25/P50/P75/P90 hours and median proposals per tier; selected-tier filtering (`HTML:L2030–2052`) |
| Controls | Tier chips update state and rerender (`HTML:L2223–2228`) |
| Actual filter scope | Table rows and velocity series/annotation only. Survival, outcome bars, and BoxPlot remain all-tier/static. |
| Required data | `project_snapshots`; published timestamps; status transitions; bid timestamps/counts; budget tiers; auto/manual close, reopen, latent-hire, award, and completion observations |
| Hardcoded aspects | Every curve, bucket, quantile, table row, and golden-window cutoff |
| Contradictions | Architecture maps Status Conversion Funnel to native `Funnel` (`ARCH:L39`), but mockup uses `bar`. BoxPlot axis is P10–P90 while table/catalog lead with P25/P50/P75/P90. Velocity golden-window values disagree with table values for several tiers. |
| Missing catalog analytics | Distinct ghost-project metric, planned-vs-actual delivery, decision-paralysis analysis (`CAT:L17–19`) |

### 6.3 `/admin/economics`

| Dimension | Specification |
|---|---|
| Components | Four GMV/realization KPI cards; six-month grouped GMV bars; 100% stacked tier migration; fair-price estimator; underpriced-trap table (`HTML:L2231–2337`) |
| GMV chart | Posted estimated, calendar-awarded estimated, and calendar-completed estimated GMV (`HTML:L2340–2358`) |
| Migration | Five budget bands over June–November (`HTML:L2360–2378`) |
| Estimator | Skill select plus delivery-days range slider; hardcoded base rate and min/max multipliers (`HTML:L2304–2316, L2339–2394`) |
| Formula | `midUsd = baseRate * days`; `minUsd = midUsd * minMult`; `maxUsd = midUsd * maxMult` (`HTML:L2274–2298`) |
| Control scope | Estimator only. GMV and migration charts do not respond. |
| Validation issue | Slider is 3–45 days, but render-time clamp is 1–90 (`HTML:L2272–2315`) |
| Required data | Parsed budget ranges/currency; monthly posting, award, and completion events; delivery duration; historical awarded pricing by skill; scope/skill/duration/tier features for trap detection |
| Hardcoded aspects | All six-month series, KPI values, estimator map, and trap rows |
| Main gaps | “Realized” is estimated from stated budgets, not accepted bid amounts. Catalog requests skill inflation/deflation and Pareto concentration (`CAT:L29–33`); neither has a visual. Estimator accepts one skill, not a skill combination as catalog wording suggests (`CAT:L224`). |

### 6.4 `/admin/skills`

| Dimension | Specification |
|---|---|
| Components | Bubble opportunity matrix; filterable momentum table; dumbbell bundle-price chart; bundle cards; CSV export (`HTML:L2396–2531`) |
| Bubble | Blue/Balanced/Red series; x=bids per $100, y=median budget, z=volume-derived radius; blue-ocean threshold lines (`HTML:L2539–2582`) |
| Dumbbell | Apex `rangeBar` with `isDumbbell`; base versus bundle price (`HTML:L2584–2617`) |
| Controls | Ocean tabs; skill/category search; reset; export (`HTML:L2430–2450, L2631–2672`) |
| Actual filter scope | Ocean/search filter only the table. Bubble always uses all `SKILLS_DATA`. CSV always exports all `SKILLS_DATA`, not the filtered table. |
| Search behavior | `input` rerenders whole page on each keystroke and calls `.focus()` on the replacement input; caret position is not preserved (`HTML:L2642–2650`) |
| Chart issue | Architecture says bubble size=volume and color=fill rate (`ARCH:L36`). Mockup colors by ocean class and uses different volume divisors/minimums per class (`HTML:L2547–2549`), so cross-class bubble area is not consistently proportional to volume. |
| Required data | Project-skill joins; proposal counts; parsed budgets; fill outcomes; dated volume windows for WoW/MoM; skill co-occurrence pairs; minimum-sample metadata |
| Hardcoded aspects | Ten skills, five bundles, ocean labels, thresholds, and all metrics |
| Missing catalog analytics | Scope focus versus kitchen-sink briefs (`CAT:L45`); no sample badges/suppression in production view |

### 6.5 `/admin/clients`

| Dimension | Specification |
|---|---|
| Components | Four segment KPIs; segment-share versus awarded-GMV-share grouped bars; account-age cohort table; repeat/cadence/reopen/three-close-cap watchlist (`HTML:L2677–2833`) |
| Chart | Four client segments, two percentage series (`HTML:L2835–2851`) |
| Controls | None |
| Required data | Owner metadata; registration age; hiring rate; completed/open/in-progress counts; posting cadence; awarded GMV; communications; repost/duplicate detection; close/reopen history |
| Hardcoded aspects | All segments, KPIs, cohorts, and watchlist rows |
| Catalog fit | Covers segmentation, age cohorts, cadence, repost/duplicate, and close-cap themes (`CAT:L174–187`) |
| Current-data gap | Current documented owner schema lacks completed-project count and rating claimed by the catalog (`SCHEMA:L42–56`; `CAT:L176`). Awarded GMV and posting-cadence history require lifecycle/time-series data absent from the write-once schema. |
| Privacy issue | Catalog requires aggregate/privacy focus (`CAT:L263`); a production watchlist with identifiable clients needs an explicit disclosure/access policy. |

### 6.6 `/admin/freelancers`

| Dimension | Specification |
|---|---|
| Components | Seven tier chips; three rating filters; 100% stacked bidder-quality chart; speed-vs-rating/inter-arrival lines; persona/BCQI/sniper table (`HTML:L2854–2925`) |
| Quality mix | Four rating groups across six budget tiers (`HTML:L2927–2945`) |
| Speed chart | Rated/unrated arrival series plus inter-arrival gap series (`HTML:L2947–2969`) |
| Controls | Tier and rating chips rerender (`HTML:L2971–2982`) |
| Actual filter scope | Tier affects no data. Rating only adds/removes the first two speed-chart series. Quality-mix chart and persona table ignore both. |
| Required data | `freelancers`; `project_bids`; point-in-time rating/title at bid; bid timestamps/ranks; verification/seniority; BCQI; cross-category/sniper behavior (`CAT:L50–117`) |
| Hardcoded aspects | Every rating mix, arrival time, persona, BCQI, and sniper row |
| Missing catalog analytics | Verification/badge/seniority mix, cross-tier mobility, repeat targeting of whale clients, and bid pricing dynamics (`CAT:L59–77`) |
| Current-data gap | Neither table exists in the documented current schema. Catalog’s integer `project_id` also conflicts with current composite source identity (`CAT:L79–117`; `CONTRACT:L7–16`). |

### 6.7 `/admin/timing`

| Dimension | Specification |
|---|---|
| Components | Two timezone buttons; three metric-layer buttons; 7×24 heatmap; payday bar chart; three anomaly cards (`HTML:L2985–3057`) |
| Heatmap | Rows Fri→Sat; hours 00h→23h; Cairo/Riyadh offset; volume/budget/density formulas (`HTML:L3059–3112`) |
| Payday | Three day-of-month cohorts; Avg Daily Postings and Median Budget on one numeric axis (`HTML:L3114–3128`) |
| Anomalies | Static z-score/anomaly cards (`HTML:L3040–3055`) |
| Actual control scope | Timezone and layer affect only synthetic heatmap values. Payday and anomaly cards remain static. |
| Static badge | Quiet Window `04:00–08:00` does not recalculate (`HTML:L3020–3024`) |
| Required data | UTC event timestamps; IANA conversion; posting counts; bid timestamps/density; parsed budgets; matured outcomes; weekday/weekend and monthly/seasonal cohorts; anomaly baselines |
| Hardcoded aspects | Heatmap values are generated by sine waves and modular arithmetic, not timestamps (`HTML:L3063–3080`) |
| Chart issue | Payday chart mixes counts and dollars on one axis without a secondary axis or normalization (`HTML:L3123–3127`) |
| Missing catalog analytics | Separate weekday/weekend dynamics, annual/cultural seasonality, and real-time z-score computation (`CAT:L199–202`) |

### 6.8 `/admin/content`

| Dimension | Specification |
|---|---|
| Components | Attachment conversion bars; brief-length/bilingual bars; Arabic keyword table; five category chips (`HTML:L3144–3222`) |
| Attachment chart | PDF/Figma/DOCX/XLSX/Text-only; matured fill rate and median budget divided by 10 on one axis (`HTML:L3224–3240`) |
| Length chart | Four word buckets; pure-Arabic versus bilingual technical-term fill percentages (`HTML:L3242–3257`) |
| Keyword table | Eight Arabic phrases with occurrence, fill, budget, time-to-hire, category, and signal (`HTML:L3184–3216`) |
| Controls | Category chips filter table only (`HTML:L3259–3264`) |
| Arabic behavior | `.font-arabic`, `dir="auto"`, tooltip text, Unicode isolation (`HTML:L98–102, L3206`) |
| Required data | Full descriptions; asset metadata/type/size; word counts; bullet/number structure; Arabic/English term detection; NLP phrases; outcome/budget linkage |
| Hardcoded aspects | Every chart value and keyword row |
| Current-data gap | `assets` has URL/path/download time but no explicit type/size columns, and attachment download defaults off (`SCHEMA:L67–77`; `CONFIG:L32–38`) |
| Missing catalog analytics | Zip and file-size breakdown, structural clarity, semantic idea clustering (`CAT:L208–216`) |

### 6.9 `/admin/scoring`

| Dimension | Specification |
|---|---|
| Components | Opportunity queue; minimum-score slider; CSV export; Inspect modal; seriousness histogram; fill-probability calibration (`HTML:L3267–3370`) |
| Queue | Six hardcoded open projects with budget, age, bids, BCQI, score, fill probability, and note (`HTML:L1297–1382`) |
| Threshold | Slider 60–95 filters queue and exported rows (`HTML:L3280–3290, L3405–3423`) |
| Inspect | Four score cards (seriousness, budget strength, low-BCQI advantage, freshness), analyst note, close controls (`HTML:L3426–3451`) |
| Charts | Six-bin seriousness bars; ideal versus realized calibration line (`HTML:L3372–3403`) |
| Actual control scope | Slider affects queue/export only; histogram and calibration stay static |
| Required data | Owner reliability/history; attachments; description quality; budget realism; open-project clutter; BCQI; publish timestamp; model weights/version; matured realized outcomes and calibration metrics |
| Hardcoded aspects | All scores, explanations, histogram/calibration values, queue rows |
| Product issue | The four displayed breakdown values average exactly to each total score, implying equal weighting. Catalog calls for a weighted score (`CAT:L222–224`); weights/model version are not shown. |
| Missing behavior | No real project route/detail page, no model freshness/version, no confidence interval, no calibration date/Brier score, no retry or permission state |

### 6.10 `/admin/telemetry`

| Dimension | Specification |
|---|---|
| Components | Pause/resume and Trigger P1 Poll; four throughput KPIs; four DWRR lane cards; three dormant/post-close/audit cards; DOM-drift line; VARIANT JSON inspector (`HTML:L3454–3576`) |
| KPI cards | Active RPM/cap, due backlog/pressure, 24h P1 polls, worker/pressure detail (`HTML:L3478–3496`) |
| DWRR lanes | P1 listing, P2 active enrichment, lifecycle/dormant, settled archive (`HTML:L3498–3548`) |
| Drift chart | hire_rate, bids, proposal_count, budget fallback percentages over 14 days (`HTML:L3578–3602`) |
| VARIANT inspector | Static samples selected by all/budget/hire_rate/proposal_count/bids (`HTML:L1384–1439, L3560–3575, L3623–3628`) |
| Controls | Pause toggles in-memory state/indicators/toast; Trigger Poll increments `pollCount`; field buttons swap static JSON (`HTML:L3604–3628`) |
| Actual backend effect | None. No queue, limiter, worker, HTTP, parser, or database operation occurs. |
| State issue | `pressureMultiplier` and `dueBacklog` never change; pressure logic is display-only (`HTML:L1227–1228, L3458–3489`) |
| Required data | Queue/backlog age; worker states; RPM/spacing; HTTP status/latency; poll outcomes; priority-lane distribution; parser events/fallbacks; VARIANT payloads; lifecycle queue state |
| Missing catalog analytics | Discovery latency, HTTP health envelope versus RPM, and re-poller health distribution/backlog-age charts (`CAT:L247–251`) |
| Current-contract conflict | Current app has per-source pipelines and a shared-per-source limiter (`CONTRACT:L20–27, L44–47`; `CONFIG:L101–110`), not the mockup’s global DWRR/anti-starvation model. |

### 6.11 `/admin/settings`

| Dimension | Specification |
|---|---|
| Components | Eight-input rate/lifecycle form; Save; four scheduled jobs; storage-growth area; cookie vault card (`HTML:L3631–3734`) |
| Editable inputs | Steady RPM cap, worker count, minimum spacing, 429 cooldown, P1 floor, P2 start interval, active cutoff, 21d auto-close check (`HTML:L3651–3669`) |
| Latent state | Post-close audit days and jitter percentage exist but have no inputs (`HTML:L1240–1241, L3534, L3486`) |
| Save behavior | `Number(value) || default`; zero/invalid silently falls back; negatives/decimals accepted for integer-like fields; no bounds/cross-field validation; memory only; fake hot-reload success toast (`HTML:L3760–3773`) |
| Jobs | Four hardcoded jobs; Run Now only sets `lastRun='Just now'` and shows success (`HTML:L3676–3698, L3776–3785`) |
| Storage | Stacked area for admin_live.db, analytics.duckdb, archive Parquet (`HTML:L3736–3758`) |
| Cookie vault | Reveal toggles hardcoded demo text; Verify Session always reports HTTP 200 after a hardcoded 310ms claim (`HTML:L3714–3730, L3787–3800`) |
| Missing actions | Cookie upload/paste/import, clear, expiry/status, source selection, failure/retry; no job running/error; no save pending/success/failure model; no destructive confirmation |
| Current-contract conflict | Mockup claims `/data/settings.json`, Linux DataProtection, FusionCache, BackgroundService/Cronos, DuckDB/SQLite/Parquet. Current app uses scoped preferences and per-source encrypted cookie stores (`CONTRACT:L40–56`; `UNITS:L402–407`). |

## 7. Interaction-by-Interaction Matrix

| Interaction | Actual result | Data effect | Fake / limitation | Evidence |
|---|---|---|---|---|
| Sidebar route click | Updates hash and page; announces route | None | Works only as client-side navigation | `HTML:L3947–3951` |
| Browser hash change | Resolves known route or falls back to Overview | None | No query/filter deep linking | `HTML:L3883–3904, L3992–3995` |
| Desktop collapse | Rail 280→76px; updates `aria-expanded`/title; delayed resize | None | Not persisted; label says “Collapse” even when expanded | `HTML:L3913–3923` |
| Mobile menu/backdrop/close/Escape | Opens/closes drawer; focus close/restoration on explicit paths | None | No focus trap, inert background, or scroll lock | `HTML:L3925–3942, L3981–3989` |
| Sidebar ArrowUp/Down/Home/End | Moves focus among nav buttons | None | All buttons remain tab stops; no roving-tabindex model | `HTML:L3953–3965` |
| Preview Production/Empty/Loading | Replaces route body | None | Manual preview, not async data state | `HTML:L3906–3910, L3836–3844` |
| Empty-state primary action | Returns production and optionally navigates | None | Settings action only returns production | `HTML:L1732–1745, L3859–3870` |
| Cache refresh | Toast + rerender | None | Claims FusionCache/DuckDB refresh without call | `HTML:L3973–3977` |
| Overview alert actions | Navigate to Telemetry/Timing/Settings | None | Navigation is real within SPA | `HTML:L1851–1873, L1937–1941` |
| Lifecycle tier | Rerenders; table + velocity change | Partial | Survival/outcome/BoxPlot unchanged; synthetic data | `HTML:L2063–2228` |
| Economics skill select | Rerenders estimator | Estimator only | GMV/migration unchanged | `HTML:L2380–2385` |
| Economics days slider | Rerenders estimator on each input | Estimator only | Full-page rebuild during drag; clamp mismatch | `HTML:L2387–2392, L2272–2315` |
| Skills ocean/search | Rerenders table | Table only | Bubble unchanged; full rebuild per keystroke; focus/caret disrupted | `HTML:L2430–2450, L2634–2652` |
| Skills reset | Clears search/ocean and rerenders | Table only | Only rendered when table has no matches | `HTML:L2447–2450, L2655–2662` |
| Skills CSV | Downloads all ten skill rows | None | Does not honor active filters | `HTML:L2664–2672` |
| Freelancer tier | Rerenders selected chip | None | No chart/table change | `HTML:L2971–2975` |
| Freelancer rating | Toggles speed-chart series | One chart only | Quality mix/table unchanged | `HTML:L2947–2969, L2977–2982` |
| Timing timezone | Shifts heatmap one hour | Heatmap only | No real timezone conversion; payday/anomalies unchanged | `HTML:L3060–3112, L3130–3135` |
| Timing layer | Changes synthetic heatmap formula/colors | Heatmap only | No real metric query | `HTML:L3070–3110, L3136–3141` |
| Content category | Filters keyword table | Table only | Charts unchanged | `HTML:L3259–3264` |
| Scoring threshold | Filters queue and CSV | Queue/export only | Histogram/calibration unchanged; rerender on slider input | `HTML:L3405–3423` |
| Scoring Inspect | Opens demo score modal | None | No project navigation or action beyond Close | `HTML:L3426–3451` |
| Modal close/backdrop/Escape | Removes modal | None | No focus trap/name/restoration | `HTML:L1598–1614, L3985–3989` |
| Telemetry pause/resume | Mutates flag, indicators, RPM display, toast | None | No pipeline command | `HTML:L3604–3612` |
| Trigger P1 poll | `pollCount += 1`, rerender, toast | None | No network/queue operation | `HTML:L3614–3621` |
| VARIANT field buttons | Swap hardcoded JSON | None | No telemetry query | `HTML:L3623–3628` |
| Settings save | Writes eight values to memory, toast | None | No validation, persistence, or hot reload | `HTML:L3760–3773` |
| Job Run Now | Changes last-run text, toast | None | No job execution | `HTML:L3776–3785` |
| Cookie Reveal/Mask | Toggles demo string | None | Not a real secret store | `HTML:L3787–3793` |
| Verify Session | Shows success toast | None | No request; hardcoded 310ms/200 claim | `HTML:L3795–3800` |
| Tooltip hover/focus | Shows escaped, clamped floating content | None | No `aria-describedby`; some targets are not keyboard focusable | `HTML:L1616–1699` |
| Toast auto-dismiss | Removes message after dwell/fade | None | Always success styling; no action | `HTML:L1541–1555` |

## 8. Chart Inventory and Architecture Comparison

### 8.1 Actual chart inventory

| # | Route / chart ID | Apex type / height | Series and encodings | Control coupling | Evidence |
|---:|---|---|---|---|---|
| 1 | Overview `chart-overview-pulse` | Mixed line/columns / 340px | Posted projects, awards occurring, same-day award rate; separate % axis | None | `HTML:L1881–1935` |
| 2 | Lifecycle `chart-lc-survival` | Line stepline / 330px | Three aggregated budget groups; still-open % over 1h–21d | Ignores tier selection | `HTML:L2075–2111` |
| 3 | Lifecycle `chart-lc-velocity` | Area / 320px | Median and P90 cumulative proposals over 5m–24h | Tier changes values and golden annotation | `HTML:L2113–2146` |
| 4 | Lifecycle `chart-lc-funnel` | Horizontal distributed bar / 340px | Eight status/outcome categories; labels include % of 3,420 | Ignores tier selection | `HTML:L2148–2195` |
| 5 | Lifecycle `chart-lc-boxplot` | BoxPlot / 320px | Six tiers; five-number hours arrays | Ignores tier selection | `HTML:L2197–2221` |
| 6 | Economics `chart-econ-gmv` | Grouped bar / 320px | Posted, awarded, completed estimated GMV | None | `HTML:L2340–2358` |
| 7 | Economics `chart-econ-migration` | 100% stacked area / 320px | Five budget bands over six months | None | `HTML:L2360–2378` |
| 8 | Skills `chart-skills-bubble` | Bubble / 340px | x=bids/$100, y=median budget, z=volume proxy; series=ocean | Ignores search/ocean filters | `HTML:L2539–2582` |
| 9 | Skills `chart-skills-dumbbell` | RangeBar dumbbell / 310px | Base versus bundle price for five bundles | None | `HTML:L2584–2617` |
| 10 | Clients `chart-clients-segments` | Grouped bar / 320px | Account share versus awarded-GMV share for four segments | None | `HTML:L2835–2851` |
| 11 | Freelancers `chart-fr-mix` | 100% stacked bar / 330px | Four bidder-rating groups across six tiers | Ignores tier/rating | `HTML:L2927–2945` |
| 12 | Freelancers `chart-fr-speed` | Line / 310px | Rated/unrated arrival minutes plus inter-arrival gap | Rating toggles first two series only | `HTML:L2947–2969` |
| 13 | Timing `chart-timing-heatmap` | Heatmap / 340px | 7 days × 24 hours; three metric layers | Timezone/layer change synthetic values | `HTML:L3059–3112` |
| 14 | Timing `chart-timing-payday` | Grouped bar / 300px | Daily posting count and median budget in dollars on one axis | None | `HTML:L3114–3128` |
| 15 | Content `chart-content-attach` | Grouped bar / 310px | Fill % and median budget divided by 10 | None | `HTML:L3224–3240` |
| 16 | Content `chart-content-length` | Grouped bar / 310px | Arabic versus bilingual fill % across four length buckets | None | `HTML:L3242–3257` |
| 17 | Scoring `chart-scoring-hist` | Distributed bar / 310px | Six seriousness-score bins | Ignores threshold | `HTML:L3372–3385` |
| 18 | Scoring `chart-scoring-calib` | Line / 310px | Ideal versus realized matured fill calibration | Ignores threshold | `HTML:L3387–3403` |
| 19 | Telemetry `chart-tel-drift` | Line / 320px | Four per-field fallback rates over 14 days | None | `HTML:L3578–3602` |
| 20 | Settings `chart-settings-storage` | Stacked area / 310px | SQLite WAL, DuckDB, ZSTD Parquet disk usage | None | `HTML:L3736–3758` |

### 8.2 Actual mockup versus proposed Blazor architecture

| Topic | Architecture requirement | Actual mockup | Assessment |
|---|---|---|---|
| Runtime | .NET 10 Blazor Interactive Server + MudBlazor (`ARCH:L1–25`) | Standalone HTML/JS SPA | Different implementation, not a Blazor prototype |
| Apex version | Blazor-ApexCharts v8.x / core 8.8 (`ARCH:L31`) | ApexCharts 3.54.0 CDN (`HTML:L18`) | Version/API parity must be revalidated |
| Styling | MudTheme, Mud props/utilities, global app.css, scoped CSS with `::deep` (`ARCH:L147–241`) | One inline stylesheet plus Tailwind utility classes | Requires a real component/token mapping, not file conversion |
| Tailwind | Not required; disable preflight if added (`ARCH:L232–234`) | Tailwind CDN drives many grids/flex/spacing classes (`HTML:L17`) | Direct coexistence with MudBlazor would risk reset conflicts |
| Body font size | 15.5px (`ARCH:L183`) | 15px (`HTML:L86`) | Small visual discrepancy |
| Funnel | Native Apex Funnel (`ARCH:L39`) | Horizontal distributed bars (`HTML:L2149–2195`) | Geometry mismatch and weaker funnel semantics |
| Bubble semantics | Size=volume, color=fill rate (`ARCH:L36`) | Color=ocean class; class-specific volume divisors (`HTML:L2547–2549`) | Encoding mismatch |
| Chart interaction | C# `OnDataPointSelection` may filter grids/navigate (`ARCH:L139`) | No chart click/selection handlers | Interactivity described in architecture is absent |
| SVG polish | Optional CSS glow on SVG (`ARCH:L106–117`) | No series glow implementation | Optional, not a blocker |
| Heatmap performance | Canvas renderer noted (`ARCH:L35`) | Default renderer; no explicit canvas setting | Needs performance decision for 24×7 and future volume |
| Icons | No admin icon library decided | Lucide 0.460.0 | Requires target icon-system decision; current shipped app uses Tabler (`DESIGN:L62–64`) |

The architecture’s statement that ApexCharts covers 100% of the catalog is a library-capability claim. It does not mean this mockup implements every catalog visual, and the mockup itself demonstrates geometry differences for funnel and bubble semantics.

## 9. Accessibility, Responsive, RTL, and Motion Review

### 9.1 Implemented accessibility features

- Document language is explicitly English (`HTML:L2`).
- Skip link and focusable main target (`HTML:L991, L1047`).
- Visible 2px focus ring with 2px offset on `:focus-visible` (`HTML:L108–111`).
- Active navigation uses `aria-current="page"`; inactive uses `aria-current="false"` (`HTML:L1711, L3828–3830`).
- Preview buttons expose pressed state; preview group has an accessible label (`HTML:L1040–1043`).
- Polite live announcer and toast container (`HTML:L992, L995`).
- Loading skeleton has `role="status"` and route-specific label (`HTML:L1747–1764`).
- Sidebar supports ArrowUp/ArrowDown/Home/End (`HTML:L3953–3965`).
- Escape closes modal or mobile drawer (`HTML:L3985–3989`).
- Mobile menu exposes `aria-controls` and `aria-expanded`; drawer close receives focus (`HTML:L1024, L3925–3941`).
- Dynamic strings are escaped through `esc()` in page, tooltip, modal, and initialization error rendering (`HTML:L1439–1479, L1653–1655, L3433–3448, L4012–4018`).
- Semantic `aside`, `nav`, lists, headings, main, and tables are used.
- Wide tables scroll horizontally (`HTML:L694–700`).
- Tooltips support keyboard focus on explicitly focusable targets (`HTML:L1688–1695, L3323–3324`).

### 9.2 Missing or weak accessibility behavior

- Modal has `role="dialog"` and `aria-modal`, but **no accessible name**, focus trap, initial focus, background inerting, or focus restoration (`HTML:L1598–1614`).
- Mobile drawer has no focus trap, inert background, or scroll lock (`HTML:L3925–3942`).
- Route changes do not explicitly focus the new `h1` or main; screen-reader announcement occurs, but visual/keyboard focus may remain on a removed button (`HTML:L3891–3904, L3846–3855`).
- Custom tooltip has `role="tooltip"` but targets do not receive `aria-describedby`; some tooltip-bearing spans are not focusable (`HTML:L1616–1699, L3206`).
- Inputs use `outline: none`; focus is only a border-color change, so the global ring is overridden for `.input-calm` (`HTML:L108–111, L679–691`).
- Labels for search and several settings fields are visual text without `for`/wrapping associations (`HTML:L2439, L3655–3668`).
- Tables have no captions, `scope` attributes, sortable model, pagination, selection model, or row keyboard interaction.
- Charts have no textual/data-table alternative and no chart keyboard interaction contract.
- No reduced-motion handling for rail, tooltip, toast, skeleton, or Apex animation.
- No high-contrast/forced-colors treatment.
- Toasts are always success-styled; error/warning announcements are not differentiated.
- Rerendering on search/slider input destroys focus and can disrupt screen-reader context (`HTML:L2642–2650, L3405–3410`).
- No authentication or authorization accessibility state exists.
- Initialization error displays a stack trace to the user; no user-safe retry/support path (`HTML:L4002–4021`).

### 9.3 Responsive rules

| Breakpoint | Behavior | Evidence |
|---|---|---|
| Above 959px | Fixed 280px rail; work area has left margin; desktop collapse available | `HTML:L378–390, L958–980` |
| At/below 959px | Rail becomes off-canvas left drawer; work-area margin zero; mobile menu/close shown; desktop collapse hidden; sync pill hidden; canvas/page padding reduced | `HTML:L958–980` |
| At/below 639px | Route slug hidden; preview buttons shrink; zone/chart padding reduced | `HTML:L982–987` |
| Tailwind responsive grids | KPI/control layouts wrap using utility classes | Throughout page markup, e.g. `HTML:L1773–1879` |
| Wide tables | Horizontal scrolling, minimum-width behavior in markup | `HTML:L694–700` and page tables |
| Charts | Recreated on render; no dedicated chart resize listener or mobile simplification | `HTML:L3803–3878, L3997–3999` |

There are no mobile-specific chart simplifications, card/table transformations, or touch-target guarantees beyond browser defaults and utility spacing.

### 9.4 RTL and Arabic behavior

- Root is `lang="en"` with no global `dir` (`HTML:L2`).
- Rail, work area, skip link, and toast use physical left/right positioning (`HTML:L118–131, L144–158, L378–399, L913–917`).
- `.font-arabic` sets RTL direction and Unicode isolation (`HTML:L98–102`).
- Arabic project/keyword/tooltip content uses `dir="auto"` (`HTML:L1654–1655, L3206, L3323–3324`).
- Overall admin chrome and copy are English; Arabic is embedded content.
- This differs from the shipped product’s Arabic-first, logical-property RTL model (`DESIGN:L38–45`) and the current physical-left rail decision for the MAUI V3 shell (`UNITS:L123`).
- No shell mirroring, Arabic locale switch, Arabic number/date formatting, or source-aware currency direction exists.
- An explicit decision is required on whether this admin is intentionally English/LTR, bilingual, or Arabic-first; the mockup alone cannot settle it.

### 9.5 Motion

- UI transitions use 160ms and the standard ease-out curve.
- Tooltip transition is 140ms.
- Toast entrance is 200ms; dismissal is 180ms after a 3000ms dwell.
- ApexCharts animation is 320ms and enabled by default.
- Sidebar collapse dispatches a resize after 200ms.
- No `prefers-reduced-motion`, ambient-hidden, or animation-cancellation contract exists in the mockup.
- The current MAUI animation-safety rules and `MotionPreferences`/`TickerGuard` lessons remain relevant conceptually, but their WinUI/MAUI mechanisms cannot be copied into Blazor (`UNITS:L118–119`; `.repertoire/.steering/v3/animation-safety.md`).

## 10. Missing States, Demo Behavior, and Unresolved Contradictions

### 10.1 State coverage gaps

| State | Present? | Notes |
|---|---|---|
| Production populated | Yes | Entirely hardcoded |
| Whole-route empty | Yes | Manually selected preview only |
| Generic loading | Yes | Skeleton preview only; not async |
| Full-page data error | No | Only initialization error and chart-local error fallback |
| Partial data | No | No missing-section/unsupported-metric treatment |
| Stale data | No | “Live” has no last-updated timestamp or stale badge |
| Offline | Partial | Chart fallback if Apex global is missing; Tailwind/icons/fonts still CDN-dependent |
| Table no-results | Skills only | Other filtered tables/charts can become blank or static without explanation |
| Small-sample suppression | No | Empty copy mentions `N >= 10`, but populated view has no badges/suppression |
| Form validation | No | No bounds, integer checks, cross-field checks, or inline errors |
| Save pending/success/failure | Fake success only | No request state |
| Job running/success/failure | Fake success only | `lastRun` string changes |
| Cookie saved/rejected/expired | No | Reveal/verify demo only |
| Permission denied | No | No authorization model |
| Confirmation | No | Pause/save/run/clear actions have no confirmation |
| Retry | No | Cache refresh is fake; no failed-operation retry |
| Pagination/sort/bulk action | No | All tables are static small samples |

### 10.2 Catalog coverage gaps

| Catalog pillar | Mockup coverage | Missing or materially weak |
|---|---|---|
| Lifecycle & survival (`CAT:L8–19`) | Survival, velocity, outcomes, quantiles, golden window | Distinct ghost-project rate; planned-vs-actual delivery; decision paralysis |
| Economics (`CAT:L23–33`) | GMV, effective-rate estimator, trap table, migration | Skill inflation/deflation; Pareto concentration; realized accepted-bid pricing |
| Skills/graph (`CAT:L37–46`) | Bubble, momentum, bundles, table | Scope focus versus kitchen-sink; fill-rate color encoding; sample guardrails |
| Freelancer/bidder (`CAT:L50–117`) | Rating mix, arrival chart, persona/BCQI table | Verification/seniority mix; cross-tier mobility; repeat whale targeting; bid pricing; point-in-time fields not exposed |
| Client/owner (`CAT:L174–187`) | Segments, age cohorts, cadence/repost watchlist | Communication-to-award signal; aggregate/privacy policy; current owner schema prerequisites |
| Timing (`CAT:L191–202`) | Heatmap, timezone/layer controls, payday, anomaly cards | Weekday/weekend analytical view; annual/cultural seasonality; real z-score computation |
| Content/NLP (`CAT:L206–216`) | Attachment, length/bilingual, keyword table | File size/zip; structural clarity; semantic clustering |
| Scoring (`CAT:L220–225`) | Queue, four-factor breakdown, histogram, calibration | Model weights/version, confidence, calibration date/Brier, empirical computation |
| Additional page signals (`CAT:L229–240`) | Some budget/category/bid concepts | Average bid, verification badges, country/currency/dialect cues |
| Operations (`CAT:L243–251`) | DOM drift, DWRR cards, storage | HTTP health envelope, discovery latency, re-poller health distribution and backlog-age analytics |
| Guardrails (`CAT:L255–263`) | Some medians/quantiles; aggregate-looking freelancer/client views | Consistent 14-day maturity rule; minimum-sample badges/suppression; point-in-time bidder snapshots; explicit privacy enforcement |

### 10.3 Mockup/catalog contradictions

1. **Cohort maturity:** catalog requires excluding the last 14 days for fill/ghost metrics (`CAT:L260`); mockup repeatedly uses 21-day matured cohorts and 21–45-day latent-hire audit (`HTML:L2179–2186, L3399`).
2. **Expiry/ghost behavior:** catalog defines ghost behavior around 14-day expiry (`CAT:L17`); mockup models a 21-day auto-close cliff, 21.5-day check, and 45.5-day post-close audit (`HTML:L2089–2106, L2186, L3527–3535`).
3. **Golden window:** catalog example says 24–48 hours for $1000+ (`CAT:L15`); mockup table/annotation use 36h/6h depending on location (`HTML:L2118, L2040–2052`).
4. **Scoring weights:** catalog says weighted (`CAT:L222–223`); displayed breakdown values imply a simple equal average (`HTML:L1297–1382, L3441–3446`).
5. **Funnel geometry:** architecture calls for native Funnel; mockup uses bars (`ARCH:L39`; `HTML:L2149–2195`).
6. **Bubble encoding:** architecture says fill-rate color; mockup uses ocean classification and inconsistent size scaling (`ARCH:L36`; `HTML:L2547–2549`).
7. **Chart version:** target core 8.8; mockup core 3.54.0 (`ARCH:L31`; `HTML:L18`).

### 10.4 Mockup/current-app contract conflicts

| Area | Current documented contract | Mockup assumption | Impact |
|---|---|---|---|
| Project identity | `SourceProjectId(SourceId, long)` is the only cross-layer identity (`CONTRACT:L7–16`) | Plain numeric project IDs (`HTML:L1297–1382, L3419`) | Cross-source collisions and wrong drill-through risk |
| Catalog schema | Catalog uses integer `project_id` foreign keys (`CAT:L79–117`) | Same integer assumption | Catalog schema must be reconciled with composite identity |
| Storage | Current app uses SQLite `mostaqlk.db` and store-and-forget (`SCHEMA:L14–20`; `CONTRACT:L98–100`) | `admin_live.db`, `analytics.duckdb`, Parquet, continuous snapshots (`HTML:L3747–3750`; `CAT:L3`) | Separate analytics datastore/migration strategy required |
| Settings | Scoped `ISettingsRepository`; system/per-source containers (`CONTRACT:L40–47`) | `/data/settings.json` global file (`HTML:L3646`) | Persistence and ownership model undefined |
| Cookies | Per-source encrypted `CookieStore`/`ICookieJar` (`CONTRACT:L49–55`) | One demo cookie card with reveal/verify (`HTML:L3714–3730`) | Source selection, encryption, upload/clear/expiry missing |
| Rate defaults | Mostaql 2 RPM, Nafezly 8 RPM; per-source private limiters (`CONFIG:L87, L101–110`) | 28 RPM cap and 11.8 RPM active globally (`HTML:L1221–1223`) | Unsafe defaults and wrong scope |
| Scheduler | Per-source pipeline/queue/limiter; no documented global DWRR (`CONTRACT:L20–27`) | AntiStarvationScheduler/DWRR/P1/P2/P3 (`HTML:L3498–3548`) | Backend scheduling model is proposed, not current |
| Project mutability | Write-once project policy (`SCHEMA:L18–20`) | Lifecycle re-polling and snapshots (`CAT:L10–18`) | Requires explicit admin-only mutable history design |
| Currency | Source-specific `CurrencySuffix`; Mostaql SAR, Nafezly `$` (`CONTRACT:L66–71`) | USD everywhere (`HTML:L2349–2356, L2551–2552`) | Multi-source monetary aggregation policy unresolved |
| Owner metadata | Current schema lacks completed count/rating (`SCHEMA:L42–56`) | Catalog assumes both (`CAT:L176`) | Client segmentation prerequisites incomplete |
| Assets | Optional, default false; URL/path/time only (`CONFIG:L32–38`; `SCHEMA:L67–77`) | File-type conversion analytics (`HTML:L3234–3239`) | Capture/schema/NLP expansion required |
| Language/direction | Shipped app Arabic-first/logical RTL (`DESIGN:L38–45`) | English/LTR physical shell (`HTML:L2, L144–158, L378–399`) | Admin language/direction decision required |
| Brand/theme | Shipped blue/green + light/dark tokens (`DESIGN:L18–36`) | Calm Sea light-only (`HTML:L25–73`) | Admin-specific brand/theme authority required |
| Icons/fonts | Tabler + Lyra Arabic (`DESIGN:L56–64`) | Lucide + IBM Plex Sans Arabic (`HTML:L9–18, L98–102`) | Reuse versus admin-specific system decision required |
| Authentication | Current shipped app has no auth/login screen (`UNITS:L192–198`) | Admin routes imply privileged operational controls | Admin security model entirely undefined |

### 10.5 Undefined delivery contracts

The mockup defines no:

- REST/gRPC/Blazor circuit endpoint contracts;
- authentication, authorization, role, tenant, or source-selection model;
- request/response DTOs;
- pagination, sorting, filtering, or aggregation query contracts;
- freshness timestamps, cache invalidation, stale-while-revalidate, or streaming update contract;
- real-time transport or reconnect behavior;
- cancellation/timeout/retry behavior;
- operation idempotency for pause, poll, save, run-job, or cookie verification;
- audit logging for privileged settings/session actions;
- API versioning or error taxonomy;
- server/client state synchronization rules.

These are blockers to treating the mockup as implementation-ready.

## 11. `docs/UNITS.md` Reuse Analysis

### 11.1 Transferable concepts and pure logic

| Existing unit(s) | Reusable concept for Blazor admin | Portability note | Evidence |
|---|---|---|---|
| `NavigationControl` | Shell/navigation composition and route grouping | Rebuild with MudBlazor layout/navigation; do not port MAUI `Grid`/Shell mechanism | `UNITS:L154–167` |
| `Drawer`, `ModalPresenter`, `ActionMenu` | Drawer/modal/action-sheet behavior contracts | Reuse behavior semantics, not WinUI `ContentDialog`/`FlyoutPage`/`DisplayActionSheetAsync` | `UNITS:L161–163` |
| `AppButton`, `AppCard`, `AppEntry`, `AppToggle`, `PressableEffect` | Shared control anatomy, press/hover feedback, card/read-state semantics | Map to MudBlazor components/CSS; MAUI base types and behaviors are not reusable | `UNITS:L109–116, L181–183` |
| `SettingsRow` | Descriptor-driven shapes, bounded numeric rows, source contributions, scope bands | Strong conceptual match; implement a Blazor renderer over descriptors | `UNITS:L127` |
| `FilterModal` | Typed facet model, data-driven controls, round-trip unknown params | Reuse facet contract and preservation rule, not MAUI overlay/event mechanism | `UNITS:L142` |
| `ShimmerBox` | Loading placeholder concept; shared/gated animation discipline | Rebuild in Blazor/CSS; MAUI dispatcher timer implementation is not portable | `UNITS:L178` |
| `LabelWithSubText` | External message plus fix hint for empty/error states | Pure UX pattern; useful for missing admin states | `UNITS:L180` |
| `SourceFeedStore` | Provisional/confirmed/stale/broken state vocabulary | Reuse state model if applicable; not a Blazor control | `UNITS:L58` |
| `NeutralTokenSet`, `ThemeTokens`, `DesignTokens`, `BrandPalette` | Semantic token authority and theme/source palette projection | Map tokens to MudTheme/app.css; do not copy MAUI resource dictionaries | `UNITS:L138–139, L175–177` |
| `SourceId`, `SourceProjectId`, `SourceRegistry`, `ISourceDescriptor` | Source-blind identity, currency, cadence, capabilities, contributions | Pure domain contracts should govern all admin DTOs/queries | `UNITS:L328–329`; `CONTRACT:L7–16` |
| `ScopedSettings`, `PlatformEnablement`, `NotificationMute` | System/per-source setting scope and enablement invariants | Pure logic reusable; settings UI must respect scope | `UNITS:L96–100` |
| `SourcePipelineStatus`, `GlobalAppStatusService` | Aggregate/per-source pipeline status projection | Reuse semantic projection; not MAUI dispatcher implementation | `UNITS:L331`; `CONTRACT:L20–27` |
| `BudgetFormatter`, `ArabicRelativeTime`, `LastScanText`, `PipelineTelemetryFormatter` | Single presentation grounds for budget/time/telemetry | Pure helpers are candidates if made Blazor-safe and currency/source-aware | `UNITS:L83–85, L233–235` |
| `StringNormalization`, `ArabicProposalParser`, `SkillsFormatter` | Arabic normalization, proposal formatting, skill tags | Pure parsing/formatting logic reusable | `UNITS:L80–82, L236` |
| `Debouncer` / `DebouncedEntry` | Avoid full-page rerender on every search keystroke | Reuse debounce principle with Blazor input events | `UNITS:L79, L113` |
| `InteractionLogger`, `ErrorOutcome` discipline | Structured operation/failure evidence | Reuse logging/error semantics, not MAUI storage/attributes blindly | `UNITS:L256–268` |
| Privacy/aggregate and no-source-branch rules | Source-blind UI and aggregate freelancer/client intelligence | Mandatory architectural constraints | `UNITS:L332, L423`; `CONTRACT:L96`; `CAT:L263` |

### 11.2 Mechanisms that cannot be reused directly in Blazor

| MAUI/WinUI mechanism | Why not directly reusable | Blazor implication |
|---|---|---|
| `ContentView`, `Border`, `Button`, `Entry`, `Switch`, `Label` inheritance | MAUI control types and handlers | Use Razor components/MudBlazor controls and CSS |
| XAML `Grid`, `DynamicResource`, bindable properties, gestures | XAML/MAUI runtime constructs | Use Razor markup, CSS, MudBlazor parameters |
| `PlatformSelect` and `.Windows.cs`/mobile partials | Compile-time MAUI platform selection | Use .NET abstractions/DI or browser capability checks as appropriate |
| WinUI `ContentDialog`, `FlyoutPage`, `MenuFlyout` | Native Windows UI objects | Use Blazor/MudBlazor dialog/drawer/menu with equivalent focus behavior |
| `IDrawable`, `PipelineRadarDrawable` | MAUI graphics surface | Use ApexCharts/SVG/Canvas or Blazor drawing approach |
| MAUI dispatcher timers and `Animation.Commit` | WinUI/MAUI crash-sensitive callbacks | Use Blazor lifecycle/JS interop/CSS with cancellation and error boundaries |
| WinUI composition objects, `RenderTargetBitmap` | Windows composition-only | Do not port source/theme morph implementation |
| `TransformReuseMapping`, `TickerGuard`, `MotionPreferences` as implementations | MAUI/WinUI-specific safety mechanisms | Preserve safety principles, redesign for Blazor/browser |
| MAUI tray integration and `Shell_NotifyIcon` | Windows native tray host | Out of admin web scope unless hosting model explicitly requires desktop integration |
| MAUI `FlowDirection` converter | XAML binding mechanism | Use CSS logical properties and `dir`/Unicode isolation |

The correct reuse boundary is **concept/domain contract/pure helper**, not framework control or platform mechanism.

## 12. Verification and Limitations

- Full source reading was completed for every assigned input.
- Exact chart count was verified by enumerating all 20 `mountChart()` calls.
- Full-file search verified the absence of network/storage APIs in the prototype.
- Route registry, state fields, handler ranges, chart series, responsive rules, ARIA markup, and external dependencies were cross-checked directly.
- No runtime rendering was performed, so CSS/browser behavior is specified from source rather than screenshots or computed layout.
- No production database, credentials, cookies, environment files, user rows, or network endpoints were accessed.
- No source/config/report other than this report was written.
- No build or quality gate was run because the assignment explicitly prohibited execution and this is documentation-only discovery.

## Raw Evidence

| ID | File and lines | Raw observation |
|---|---|---|
| E01 | `HTML:L1–21` | English HTML document; Google Fonts; Tailwind CDN; ApexCharts 3.54.0; Lucide 0.460.0 |
| E02 | `HTML:L25–73` | Complete Calm Sea color, dimension, radius, easing, and duration token set |
| E03 | `HTML:L79–116` | 15px Plus Jakarta body; JetBrains Mono; IBM Plex Arabic; focus ring; scrollbars |
| E04 | `HTML:L138–390` | Fixed left rail; 280/76px widths; nav states; work-area margin |
| E05 | `HTML:L392–516` | Sticky topbar, route slug, sync/refresh, three-state preview switcher |
| E06 | `HTML:L517–783` | Page/surface/zone/card/badge/button/input/table/tooltip-target CSS |
| E07 | `HTML:L784–987` | Tooltip, empty/loading, modal, toast, drawer, 959px and 639px breakpoints |
| E08 | `HTML:L990–1047` | Shell markup, live regions, sidebar, topbar, main |
| E09 | `HTML:L1055–1202` | Four groups, eleven route definitions, default route |
| E10 | `HTML:L1204–1249` | Complete in-memory state object and settings defaults |
| E11 | `HTML:L1256–1439` | Hardcoded skills, bundles, estimator, keywords, opportunities, VARIANT samples |
| E12 | `HTML:L1481–1539` | Apex base defaults, chart destruction, mount fallback behavior |
| E13 | `HTML:L1541–1764` | Toast, announcer, pipeline indicators, CSV, modal, tooltip, empty/loading renderers |
| E14 | `HTML:L1773–1942` | Overview components, KPI values, chart series, alert navigation |
| E15 | `HTML:L1944–2229` | Lifecycle components, four charts, tier behavior, table |
| E16 | `HTML:L2231–2394` | Economics components, GMV/migration charts, estimator and handlers |
| E17 | `HTML:L2396–2675` | Skills components, bubble/dumbbell, filters, export |
| E18 | `HTML:L2677–2852` | Client components, segment chart, cohort/watchlist tables |
| E19 | `HTML:L2854–2983` | Freelancer components, mix/speed charts, tier/rating handlers |
| E20 | `HTML:L2985–3142` | Timing components, synthetic heatmap, payday chart, controls |
| E21 | `HTML:L3144–3265` | Content components, attachment/length charts, keyword filter |
| E22 | `HTML:L3267–3452` | Scoring queue, slider/export, histogram/calibration, Inspect modal |
| E23 | `HTML:L3454–3629` | Telemetry controls, DWRR cards, drift chart, fake actions |
| E24 | `HTML:L3631–3801` | Settings form/jobs/storage/cookie card and handlers |
| E25 | `HTML:L3803–3878` | Page handler registry and full-page render lifecycle |
| E26 | `HTML:L3883–4029` | Hash routing, collapse/drawer, global events, initialization catch, bootstrap |
| E27 | `ARCH:L1–241` | .NET 10/MudBlazor/Blazor-ApexCharts target; chart mapping; four styling layers; Tailwind warning |
| E28 | `CAT:L1–274` | Full analytics catalog, supply schema, guardrails, phased prerequisites |
| E29 | `UNITS:L1–537` | Complete unit catalog and MAUI mechanism descriptions |
| E30 | `CONTRACT:L1–106` | Composite source identity, scoped settings, per-source cookies/pipelines, storage guarantees |
| E31 | `CONFIG:L1–155` | Current RPM defaults, per-source scope, bounds authority, asset defaults |
| E32 | `SCHEMA:L1–94` | Current write-once SQLite projects/owners/skills/assets schema |
| E33 | `DESIGN:L1–91` | Current Arabic-first logical RTL, light/dark tokens, Tabler/Lyra design system |
| E34 | Full-file search over `HTML:L1–4031` | No `fetch(`, `XMLHttpRequest`, `WebSocket`, `EventSource`, `axios`, `/api/`, `localStorage`, or `sessionStorage`; only mockup `/data/settings.json` copy |
| E35 | `HTML:L1888–3750` | Exactly 20 `mountChart()` calls |

## Findings

1. **Visual prototype is broad but operationally inert.** Eleven routes and twenty charts are specified, but all data is hardcoded and no backend operation exists.
2. **Controls are not consistently connected.** At least seven filter/control groups affect only a subset of their page: lifecycle tier, skill filters, freelancer tier/rating, timing timezone/layer, content category, scoring threshold, and economics estimator.
3. **Preview states are not production states.** Empty/loading are manual design previews; there is no async loading, partial/stale data, full-page error, or permission model.
4. **Accessibility is partially implemented but not complete.** Skip link, focus ring, ARIA state, announcements, and keyboard nav exist; dialogs/drawers lack focus management, charts lack alternatives, inputs lose the focus ring, and reduced motion is absent.
5. **RTL is content-level only.** The admin is English/LTR with Arabic snippets, unlike the shipped Arabic-first product. Shell mirroring and locale behavior require a decision.
6. **Architecture parity is not established.** The mockup uses raw Tailwind/JS and Apex 3.54.0, while the target is MudBlazor/Blazor-ApexCharts 8.x with four styling layers and 15.5px body text.
7. **Chart semantics diverge.** The funnel is bars, bubble color/size do not match the architecture, and two charts mix incompatible units on one axis.
8. **Catalog coverage is partial.** Important lifecycle, supply-side, temporal, telemetry, and statistical-guardrail features are missing or static.
9. **Current data is insufficient.** Lifecycle snapshots, bids/freelancers, awards/completions, owner ratings/completed counts, NLP features, and parser VARIANT history are not in the documented current schema.
10. **Contract conflicts are material.** Numeric project IDs, global settings.json, USD-only values, 28/11.8 RPM, global DWRR, single-source cookie UX, and write-once-to-snapshot migration all conflict with current source-aware contracts.
11. **Cohort rules conflict.** The catalog’s 14-day maturity/ghost guardrail conflicts with the mockup’s 21/21.5/45.5-day lifecycle model.
12. **MAUI reuse must stay conceptual.** Descriptor-driven settings/filters, state vocabulary, source identity, formatters, and token concepts transfer; XAML/WinUI/tray/dispatcher/graphics mechanisms do not.
13. **Admin security is undefined.** Pause, poll, settings, jobs, and cookie controls imply privileged access, but no authentication, authorization, audit, or secret-handling contract exists.
14. **Implementation readiness is low.** API DTOs, freshness, pagination, error taxonomy, state synchronization, validation, and operational confirmation/retry behavior are unspecified.

## Open Questions / Blockers

1. Is the proposed admin a separate Blazor Server application, a module in the existing MAUI app, or a remotely hosted service? The mockup’s `/data`, Linux DataProtection, BackgroundService, and database assumptions imply a server deployment not defined in current contracts.
2. What is the admin authentication/authorization model, and which operational actions require confirmation or audit logging?
3. Is the admin intentionally English/LTR, bilingual, or Arabic-first? Should its shell mirror in RTL, and which currency/date/number locale applies?
4. What is the canonical project identity across all admin DTOs and queries: `SourceProjectId(SourceId, long)` or another analytics key? How will the catalog’s integer foreign keys be migrated?
5. Is `admin_live.db`/DuckDB/Parquet a new datastore derived from current SQLite, or a replacement? What is the migration, retention, backup, and source-isolation policy?
6. Does lifecycle re-polling supersede or coexist with the shipped write-once project policy? What collection frequency, legal/permission boundary, and snapshot retention apply?
7. What are the authoritative maturity and expiry rules: 14 days, 21 days, 21.5-day check, 45.5-day audit, or separate metrics with distinct definitions?
8. Which scheduler/rate model is intended: current per-source private limiters or global DWRR/anti-starvation queues? What safe defaults replace the mockup’s 28/11.8 RPM?
9. How are multi-source currencies normalized for GMV, budgets, fill, and comparisons? Are source-currency reports required alongside any converted aggregate?
10. Which settings are system-scoped versus per-source, and where are they persisted? How do admin settings relate to current `ISettingsRepository` and `preferences.dat`?
11. What is the cookie/session UX per source: import, replace, clear, expiry, verify, failure, and encryption? No real cookie value should be exposed by a reveal control without an explicit security design.
12. Which chart encodings are authoritative: native funnel versus outcome bars; bubble fill-rate color versus ocean class; one-axis mixed units versus dual axes/small multiples?
13. Should every page filter affect every related visual, or are independent panels intentional? The mockup does not label independent scopes.
14. What are the scoring weights, model version, training cohort, calibration window, and minimum-confidence rules?
15. What pagination, sorting, date-range, source filter, export scope, and drill-through behavior is required for production tables/charts?
16. Which catalog features are in the first admin release versus later phases? The mockup includes later-phase visuals without indicating data readiness.
17. What are the freshness, stale-data, retry, partial-data, and real-time update contracts?
18. Which existing brand/theme/font/icon tokens should the admin inherit, and is Calm Sea an approved admin-specific system?
19. What accessibility acceptance criteria apply to dialogs, drawers, charts, tables, reduced motion, and screen-reader announcements?
20. What privacy/disclosure policy applies to client and freelancer intelligence, especially identifiable watchlists and Inspect details?

## Suggested Next Actions for Parent

1. **Freeze a contract decision pass before implementation.** Resolve hosting, security, identity, storage, source scope, currency, settings ownership, scheduler/rate model, and cohort definitions first.
2. **Create a mockup-to-Blazor parity matrix.** Map every shell region, page component, chart, and state to MudBlazor/ApexCharts components using the architecture’s four styling layers; explicitly record deviations such as 15px versus 15.5px and Apex 3.54 versus 8.x.
3. **Define API/DTO contracts.** Include `SourceProjectId`, source/currency metadata, freshness timestamps, cohort definitions, sample counts, pagination/sorting/filter parameters, and operation error/cancellation semantics.
4. **Separate design-preview controls from production behavior.** Keep Production/Empty/Loading only in a design harness or clearly mark them as non-production; implement real loading/empty/error/stale/partial states in the application.
5. **Make filter scope explicit.** Decide whether each control filters all related panels or only one panel, then label independent scopes and update the mockup accordingly.
6. **Reconcile chart geometry and units.** Choose native funnel versus outcome bars, fill-rate versus ocean bubble color, consistent bubble sizing, and dual-axis/small-multiple treatment for mixed units.
7. **Reconcile analytics guardrails.** Adopt one maturity/expiry policy or define separate metrics; add minimum-sample badges/suppression, point-in-time bidder fields, and privacy/aggregate rules.
8. **Build a data-readiness matrix by catalog phase.** Mark each visual as available now, requiring lifecycle snapshots, requiring bidder capture, or requiring mature historical/archive data; do not ship static values as if live.
9. **Map reusable units by concept, not framework.** Reuse source identity, descriptors, scoped settings, typed facets, formatters, and token concepts; create Blazor-native components for controls, dialogs, drawers, and motion.
10. **Harden accessibility and interaction behavior.** Add named/focus-managed dialogs and drawers, input focus rings/labels, chart text alternatives, reduced-motion support, preserved focus/caret on filtering, and table keyboard/pagination semantics.
11. **Define operational safety.** Add validation, dirty/save states, pending/success/failure, idempotency, confirmation, retry, audit logging, and real per-source cookie management before enabling pause/poll/settings/job actions.
12. **Update the mockup only after decisions are made.** Remove fake success claims, add freshness/sample/source context, align filters and chart semantics, and document intentional demo data.
