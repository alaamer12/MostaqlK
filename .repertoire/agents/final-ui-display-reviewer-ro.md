# Final UI / Display / Accessibility Review — final-ui-display-reviewer-ro

## Scope and method

- Worktree: `D:\.Private\MostaqlK-Canary-Blazor`
- Reviewed all 11 Admin routes, shell, login code, shared dialogs, tables, charts, filters, settings, telemetry, empty/loading/error/stale/unavailable states, mobile drawer behavior, focus/Escape handling, RTL isolation, and mockup fidelity.
- Read the required V1 steering, `docs/UNITS.md`, ADR-0009, ADR-0012, the production mockup, and the relevant Admin source.
- Inspected 28 supplied screenshots: all 11 routes at desktop and mobile sizes, mockup/parity captures, Hangfire, and the two live Mostaql captures.
- Skills used: `code-review`, `pvc`, and `amongus` (another agent was changing the shared worktree).
- No builds, tests, formatters, publishes, hosts, or code changes were performed. This report is the only file written.

Severity: **High** = should block release; **Medium** = user-visible correctness/accessibility issue to fix; **Low** = polish or edge-case issue.

## Findings

### F-01 — High — Focus and semantic-status colors fail contrast requirements

**Evidence:** `src/MostaqlK.Admin/wwwroot/css/app.css:36-41,78,180-189,288`.

The light-surface focus ring `#56b4c4` is approximately **2.1–2.3:1** against `#eaf1f3` / `#f6fafb`, below the WCAG 2.2 AA focus-appearance target of 3:1. The 12 px status badges and 13 px notices also use insufficient text contrast on their tinted backgrounds: warning is approximately **3.2:1**, danger **4.1:1**, and success **4.0:1**, below 4.5:1 for normal text.

**Impact:** Keyboard users can lose the focus indicator; low-vision users struggle with the most important state labels and warnings.

**Fix:** Keep the Calm Sea hues but add darker text tokens for light surfaces and a dark focus token (with the existing light token retained for the dark rail). Verify every semantic foreground/background pair at 4.5:1 and focus indicators at 3:1.

### F-02 — High — Closed mobile drawer remains in the tab order and accessibility tree

**Evidence:** `src/MostaqlK.Admin/Components/AdminShell.razor:22-47`; `src/MostaqlK.Admin/wwwroot/css/app.css:308-321`; `src/MostaqlK.Admin/wwwroot/admin-interop.js:14-24`.

At widths below 960 px the sidebar is only transformed off-canvas. It is not `inert`, `aria-hidden`, or otherwise removed from keyboard/assistive-technology navigation while closed. The mobile close button, 11 route links, and sign-out control therefore precede the visible menu button in tab order.

**Impact:** Keyboard and screen-reader users traverse invisible navigation before reaching page content; focus can disappear off-screen.

**Fix:** Track the mobile breakpoint and apply `inert` + `aria-hidden="true"` to the closed drawer, removing both when opened or when switching to desktop. Add a regression test that starts at the skip link and proves no off-canvas control receives focus.

### F-03 — High — Resizing an open mobile drawer to desktop leaves the page inert and scroll-locked

**Evidence:** `src/MostaqlK.Admin/wwwroot/admin-interop.js:46-100`; `src/MostaqlK.Admin/wwwroot/css/app.css:308-321`. No resize/breakpoint handler exists. The mockup has one at `mostaqlk_admin_production_dashboard_mockup-v2.html:3997-3999`.

Opening the drawer sets body overflow to hidden, marks topbar/main inert, and installs a focus trap. If the viewport then grows to 960 px or wider, CSS displays the rail as desktop navigation but none of that browser state is cleared.

**Impact:** The page can appear normal while keyboard focus is trapped and scrolling remains disabled until the user happens to press Escape.

**Fix:** Listen to the 959/960 breakpoint and invoke the same close path when entering desktop mode. Clear inert state, body overflow, dialog semantics, and focus trap, then restore focus appropriately.

### F-04 — High — Table sorting is lexicographic, including numeric columns

**Evidence:** `src/MostaqlK.Admin/Components/AdminDataTable.razor:76-80,112-113`.

All values are strings and every column is sorted with `StringComparer.OrdinalIgnoreCase`. Numeric columns therefore order `100` before `20`, and formatted values compound the problem.

**Impact:** Sorting projects, budgets, scores, rates, or counts produces misleading rankings in an analytics console.

**Fix:** Add typed sort metadata/comparers to `TableColumn`, or perform sorting in the query service. Do not infer numeric ordering from display strings.

### F-05 — High — Keyset pagination is advertised but absent; capped rows can be unreachable

**Evidence:** ADR-0009 line 38; `src/MostaqlK.Admin/Components/DashboardPage.razor:165-172`; `src/MostaqlK.Admin/Components/AdminDataTable.razor:47,64,82-83`; `src/MostaqlK.Admin/Contracts/DashboardContracts.cs:15-21,34-36`; `src/MostaqlK.Admin/Analytics/DashboardPageReader.cs:555-577`.

The UI says keyset pagination is available when a cursor exists, but neither `DashboardQuery` nor `DataTable` contains a cursor. Pagination only slices rows already loaded. Scoring explicitly returns `TotalCount = sampleCount` while SQL caps the result at `LIMIT 100`, so a 500-project scope can show “Loaded 100 of 500” with no route to rows 101–500.

**Impact:** Users can make decisions from an incomplete result while the UI implies they can page through the full set.

**Fix:** Implement a cursor-bearing query/table contract and server-side keyset paging. Until then, label capped views as “Top 100” and report the loaded count rather than the full sample count.

### F-06 — High — “Command target” does not scope pause/resume

**Evidence:** `src/MostaqlK.Admin/Components/TelemetryControls.razor:17-36,207-228`; `src/MostaqlK.Admin/Services/IPipelineCoordinator.cs:10`.

The selected source sits above “Run poll now”, “Pause pipeline”, and “Refresh status” under the label “Command target”. Run-now uses the selected source, but pause/resume calls `SetRunningAsync(bool)` with no source and changes the global pipeline.

**Impact:** An operator can believe only Mostaql or Nafezly is being paused while all enabled sources are affected.

**Fix:** Rename the control to “Poll target” and state that pause/resume is global, or implement a per-source pause/resume contract.

### F-07 — Medium — Clients and telemetry page filters are implemented but never rendered

**Evidence:** `src/MostaqlK.Admin/Components/DashboardPage.razor:38-47,250`; `src/MostaqlK.Admin/Components/AdminPageFilters.razor:23-29,49-52,90,95,138`; `src/MostaqlK.Admin/Analytics/AnalyticsScope.cs:77-95,114-117`.

`HasPageFilters` omits `clients` and `telemetry`, although `AdminPageFilters` contains both “Aggregate owner scope” / pseudonymous owner key and “Backlog scope” / status controls, and the backend predicates support them. The supplied Clients and Telemetry screenshots confirm those sections are absent.

**Impact:** Two routes silently lose advertised filter capability.

**Fix:** Include `clients` and `telemetry` in `HasPageFilters` and add route-level component tests for the owner-key and backlog-status controls.

### F-08 — Medium — Empty and unavailable results are labeled “Partial result”

**Evidence:** `src/MostaqlK.Admin/Components/AdminPageCatalog.cs:137-150`; `src/MostaqlK.Admin/Components/AdminQueryStatus.razor:21-33`; `src/MostaqlK.Admin/Services/DashboardQueryService.cs:58-96`; `.repertoire/progress/admin-e2e-evidence-20261130-011727/admin-overview-desktop.png`, `admin-freelancers-desktop.png`, and the corresponding mobile captures.

`IsPartial` treats any warning containing “unavailable” as partial even when status is `empty` or the whole capability is `unavailable`. Empty pages therefore show an “empty” badge plus “Partial result”, followed by many full-width limitation notices. On mobile, these notices push the actual empty state and recovery action far below the fold.

**Impact:** The UI suggests a partially successful ingestion when there is no result, and the repeated warning stack obscures the next action.

**Fix:** Suppress the partial banner for `empty`/`unavailable`, rename static limitations to “Analytics limitations”, and collapse or group them on mobile.

### F-09 — Medium — Metric definition buttons are title-only no-ops

**Evidence:** `src/MostaqlK.Admin/Components/AdminMetricCard.razor:4-8`; `src/MostaqlK.Admin/wwwroot/css/app.css:195`.

The info control has a `title` and an accessible name but no click/focus handler or visible tooltip. Touch users cannot reliably obtain the definition, and sighted keyboard users get no visible explanation.

**Impact:** Metric methodology, cohort, source, and suppression context are effectively unavailable on mobile.

**Fix:** Use an accessible tooltip/popover triggered by hover, focus, and tap, or render the definition as visible/details text.

### F-10 — Medium — Deep-linked source does not synchronize the shell selector

**Evidence:** `src/MostaqlK.Admin/Components/DashboardPage.razor:260-264`; `src/MostaqlK.Admin/Components/AdminShell.razor:68-76`.

A URL such as `/admin/overview?source=mostaql` loads Mostaql data into the page filter but leaves `Shell.Source` unset, so the topbar still says “All sources”.

**Impact:** Two visible source controls disagree on shared links and after client-side navigation.

**Fix:** Initialize `Shell.Source` from the validated query source with `refresh: false`, and treat explicit `source=all` as null rather than falling back to prior shell state.

### F-11 — Medium — Collapsed rail can clip final navigation items on short desktop viewports

**Evidence:** `src/MostaqlK.Admin/wwwroot/css/app.css:96-118,125-131`.

The collapsed nav uses `overflow-y: visible`. With the 280/76 px shell, 11 links, four group labels, 68 px header, and footer, the collapsed content needs roughly 780 px of vertical space. At common 720–768 px laptop heights the final routes and sign-out can extend beyond the fixed rail with no scroll path.

**Impact:** Settings and sign-out can become unreachable when the rail is collapsed.

**Fix:** Permit vertical scrolling in the collapsed state or provide a shorter-height layout. Verify at 1280×720 and 1366×768.

### F-12 — Medium — RTL isolation is incomplete despite good `dir="auto"` coverage

**Evidence:** `src/MostaqlK.Admin/wwwroot/css/app.css:83`; `src/MostaqlK.Admin/Components/AdminDataTable.razor:31`; `src/MostaqlK.Admin/Components/OpportunityInspectDialog.razor:10`; `src/MostaqlK.Admin/Components/DashboardPage.razor:191`; `src/MostaqlK.Admin/Components/AdminChartDataTable.razor:21,25`.

The isolation/font rule matches `[dir="rtl"]` but not `[dir="auto"]`, which is what the Arabic data cells actually use. Metric values and the query-status currency also render without `dir="auto"` (`AdminMetricCard.razor:11`, `AdminQueryStatus.razor:7`).

**Impact:** Mixed Arabic/Latin values, currency suffixes, and punctuation can reorder at cell boundaries, contrary to ADR-0009’s isolation contract.

**Fix:** Apply `unicode-bidi: isolate` to `[dir="auto"]`, retain the Arabic font fallback, and add `dir="auto"` to metric/currency values.

### F-13 — Low — Skill suggestion lists collapse to the filtered result

**Evidence:** `src/MostaqlK.Admin/Components/AdminPageFilters.razor:119-123`; `src/MostaqlK.Admin/Components/DashboardPage.razor:40-45`.

`SkillOptions` is derived from the current payload table. After selecting a skill, the next payload usually contains only that skill, so the datalist can no longer suggest another skill without clearing the filter.

**Impact:** Filter switching is slower and can appear to have lost available values.

**Fix:** Return an unfiltered skill vocabulary/facet from the service, or retain the prior option set while a filter is active.

### F-14 — Low — Not-found state creates nested main landmarks and has no focus target

**Evidence:** `src/MostaqlK.Admin/Components/AdminRoutes.razor:20-31`; `src/MostaqlK.Admin/Components/AdminShell.razor:82-84`.

The routed not-found content inserts a second `<main>` inside the shell’s `<main>`, and the state has no `h1` for `FocusOnNavigate` to target.

**Impact:** Landmark navigation and focus placement are ambiguous on unknown routes.

**Fix:** Render a section/div inside the shell and give the not-found state an `h1` with programmatic focus.

## Clean areas

- All 11 routes rendered at 1440×1000 and 390×844; supplied captures show no unintended horizontal page overflow. Wide tables use internal scroll regions.
- Calm Sea tokens, local Plus Jakarta Sans / JetBrains Mono / IBM Plex Sans Arabic fonts, Lucide icons, 280/76 px rail, 68 px topbar, 959/639 px breakpoints, radii, and 160 ms motion intent match the mockup.
- Production/Empty/Loading preview controls and mockup sample arrays are absent from the real routes. Live evidence shows real Mostaql counts rather than fabricated dashboard values.
- Loading, empty, error/retry, permission, stale, partial, and unavailable states are represented; export and command success copy generally waits for service results.
- Charts have textual/data-table alternatives, an error boundary with retry, and reduced-motion handling. Custom matrix/bridge/distribution renditions include exact-value tables.
- Tables have captions, scoped headers, `aria-sort`, and named scroll regions. Toasts use `status`/`alert`; the shell has a skip link and live announcer.
- MudBlazor dialog providers, named dialogs, Escape options, and the cookie-clear confirmation are present. The supplied E2E code verifies mobile Escape and focus return.
- The root remains English/LTR; Arabic table, dialog, chart-table, and insight values use `dir="auto"` and the Arabic font fallback.
- Login code has associated labels, required errors, password/email autocomplete, safe local return URLs, throttling, and non-secret error copy.

## Evidence limitations

- No supplied screenshot captures the login page, an open mobile drawer, or an open dialog; those areas were reviewed in code and existing test source only.
- Most route captures are empty-state evidence. Populated visual review was limited to the live overview/telemetry captures and the mockup; the other populated chart/table states were reviewed in code.
- No automated accessibility scan, contrast tool, build, test, formatter, or host was run, per instruction.
