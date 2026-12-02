# mockup-mobile-parity-analyst — overview/mobile edge similarity 0.220

**Snapshot worked against:** worktree `D:\.Private\MostaqlK-Canary-Blazor`, branch `feat/blazor-mostaql-scraper`, baseline commit `e5f71ae9877de4aa73b662d4c7f6ba4286b79ec1` (`git log -1` = `e5f71ae docs: the feed postmortem's open crash, revised with eight dumps instead of seven`), uncommitted tree, version 1.0.4.dev100 / build 105.
**Evidence run:** `.repertoire/progress/admin-e2e-evidence-20261201-122652` (manifest `generatedAtUtc` 2026-12-01T10:34:12Z, `status: failed`).
**Mode:** strictly read-only. No builds, no tests, no host, no edits to `tests\MostaqlK.E2E` or `wwwroot`. All analysis was done by decoding the existing PNGs in memory with a stdlib-only Python PNG reader; scratch scripts were written to the OS temp dir (`C:\Users\karim\AppData\Local\Temp`), never into the repo, and deleted.
**Skill used:** `parity` (read `SKILL.md` in full). Its Step 0 rule "confirm frame-normalization is correct before trusting any similarity number that comes back surprisingly low" and its capture-reliability rule ("a capture that comes back suspiciously blank/near-uniform is a capture failure, not a real score") are what produced Findings 1 and 3 below.

---

## 1. Answer in one sentence

The mobile fold fails because **the mockup's `/admin/overview` page contains no filter bar, no query-status card, no action buttons and no state banners at all** (its entire page is `metric grid → chart → alerts`), while our implementation — as mandated by ADR-0009 — renders `header+actions → filter bar → query status → stale/partial notices → limitations expander → metric grid → …`; at 1440px those extra bands are single compact rows so the metric grid still lands inside the 1000px frame and the coarse edge rhythm survives, but at 390px each band expands to a full-width stacked block (~400px for the filter bar alone) and pushes the entire mockup-matching content **~196px below the 844px fold**, leaving a fold that is 77% form controls against a mockup fold that is 100% metric cards — near-orthogonal gradient fields. It is a **real, ADR-mandated divergence (category a) measured against a mockup that has no design reference for the diverging blocks (category b)** — and, separately, **8 of the other 10 mobile baselines are provably broken captures (category c)** that were never reached.

---

## 2. Ranked table — all 22 route/breakpoint pairs

### 2.1 The premise in the task is false: the per-route JSONs do not exist

There are **no `mockup-parity-*.json` files anywhere**. `VisualParity.CompareAsync` writes its report to a hardcoded path that ignores the `evidencePrefix` argument:

```
tests/MostaqlK.E2E/VisualParity.cs:206
    var reportPath = Path.Combine(evidenceDirectory, $"visual-{baseline.Route}-{baseline.Breakpoint}.json");
```

The test calls `CompareAsync` twice per pair (`AdminBrowserTests.cs:425-432`) — once with `Prefix: "mockup-parity"`, once with `Prefix: "visual"` — so **the mockup report is written and then immediately overwritten by the approved report**. The surviving `visual-*.json` files are all approved-regression reports. `visual-overview-mobile.json` reads `pixelSimilarity: 1, colorSimilarity: 1, edgeSimilarity: 1, structuralSimilarity: 1, passed: true` — that is the *approved* pair, not the failing one. The mockup numbers survive **only** inside the assert message.

### 2.2 The gate never reached the other 10 mobile pairs

`AdminBrowserTests.cs:399-446` loops `breakpoint` outer → `route` inner, and `Assert.True(failures.Count == 0, …)` at line 443 fires at the end of each route. Order is therefore `overview/desktop … timing/desktop`, then `overview/mobile` — which fails. **All 11 desktop pairs passed both manifests; overview/mobile is the first mobile pair tested; the remaining 10 mobile pairs have no capture and no score anywhere.** That is also why the evidence folder holds only 12 `visual-admin-*.png` captures (11 desktop + overview-mobile).

### 2.3 Measured ranking

I re-implemented the gate's own algorithm (180px-wide downscale, `drawImage` source rect = top-left `viewportWidth × viewportHeight`, Sobel magnitude, cosine dot product, 4×4 regions) in Python and ran it on the existing baselines and captures. **Validation: my reproduction gives edge 0.2247 / pixel 0.9342 for overview/mobile against the gate's 0.220 / 0.934** — the pipeline is faithful.

| rank | pair | edge | pixel | min region | gate verdict | note |
|---|---|---|---|---|---|---|
| 1 | **overview/mobile** | **0.225** | 0.934 | 0.893 | **FAIL (<0.45)** | the reported failure |
| 2 | freelancers/desktop | 0.642 | 0.939 | 0.851 | pass | |
| 3 | overview/desktop | 0.643 | 0.953 | 0.903 | pass | |
| 4 | content/desktop | 0.645 | 0.940 | 0.880 | pass | |
| 5 | clients/desktop | 0.679 | 0.949 | 0.901 | pass | |
| 6 | timing/desktop | 0.680 | 0.933 | **0.769** | pass | region floor is 0.25 |
| 7 | economics/desktop | 0.686 | 0.950 | 0.897 | pass | |
| 8 | telemetry/desktop | 0.690 | 0.955 | 0.895 | pass | |
| 9 | skills/desktop | 0.704 | 0.953 | 0.913 | pass | |
| 10 | scoring/desktop | 0.706 | 0.952 | 0.902 | pass | |
| 11 | lifecycle/desktop | 0.715 | 0.954 | 0.899 | pass | baseline 1487px wide ≠ 1440 viewport |
| 12 | settings/desktop | 0.720 | 0.962 | 0.897 | pass | |
| 13–22 | clients, content, economics, freelancers, lifecycle, scoring, settings, skills, telemetry, timing — all /mobile | — | — | — | **never evaluated** | no capture, no report, no score exists |

**Is overview/mobile an outlier, or is mobile systematically low?** Both, and they are two different problems:

- overview/mobile **is** an outlier versus desktop (0.225 against a tight desktop band of 0.642–0.720, mean 0.683).
- The other 10 mobile pairs were never measured, but 8 of them **cannot** pass: their mockup baselines are not 390px renders at all (§4). The only two other mobile pairs with a correctly-sized baseline are `economics/mobile` (390×2826) and `timing/mobile` (390×2193), and both carry the same filter-bar/query-status blocks that overview does, so they will fail the same way.
- Mobile is therefore **systematically** low; overview/mobile is simply the first one the fail-fast loop happened to reach.

---

## 3. What the images actually show

### 3.1 The diff heatmap is a worthless artifact — it is 100% transparent

`mockup-parity-diff-overview-mobile.png` decodes to **180×390, every pixel RGBA = (0,0,0,0)**. Not "mostly uniform" — literally empty. Same for `visual-diff-overview-mobile.png` (identical bytes, sha `A4800C44…`) and for **all 11 desktop mockup diffs and all 11 desktop approved diffs**, which are byte-identical to each other (sha `A1D6DFB2…`, 1025 bytes, 180×125, RGBA (0,0,0,0) everywhere). Verified: the decompressed IDAT stream of the mobile file is 281 190 bytes of which only 390 are non-zero — the 390 filter-type bytes, all `2` (Up). There is no image data at all.

Root cause, `tests/MostaqlK.E2E/VisualParity.cs`:

```js
458:  const heat = heatContext.createImageData(width, height);
...
465:          const index = (y * width + x) * 4;
466:          const delta = (Math.abs(left[index] - right[index]) + …) / 3;
469:          heat[index]     = Math.min(255, delta * 4);   // R
470:          heat[index + 1] = Math.min(255, delta);       // G
471:          heat[index + 2] = 0;                          // B
472:          heat[index + 3] = 255;                        // A
...
478:  heatContext.putImageData(heat, 0, 0);
```

`createImageData` returns an **`ImageData` object**, whose pixel buffer is `heat.data`. `left`/`right` are correctly taken as `.data` (line 403), but `heat` is not. `heat[index] = …` therefore writes numeric *own properties* onto the ImageData wrapper and never touches the buffer, so `putImageData` blits the pristine all-zero (transparent black) buffer. The metrics are unaffected — they come from `left`/`right`, which are real typed arrays — which is exactly why `region=0.892` is a valid number while the heatmap that is supposed to explain it is empty.

Consequence for this task: the instruction "open the diff heatmap PNG and describe what differs" cannot be satisfied. **No diagnosis has ever been possible from these files, for any pair, mockup or approved.** I substituted a from-scratch recomputation.

### 3.2 overview/mobile — the compared 390×844 fold (mockup left, implementation right)

Because the heatmap is empty, I rendered the real compared region myself.

**Mockup (`VisualBaselines/mockup/overview-mobile.png`, 390×2418), fold rows 0–844:**
- 0–68: topbar — hamburger button left; **`Production | Empty | Loading` segmented switcher** right.
- 88–190: page card — `Overview` H1, subtitle "Daily summary of Mostaql marketplace activity, matured hiring momentum, and scraper health."
- 190–844: **four stacked metric cards**, each a white rounded card with an uppercase label, a top-right circular Lucide icon, a large mono value and a badge line:
  - `NEWLY DISCOVERED (24H)` / `124` / `+6.9%` `vs 116/d 7-day avg`
  - `MATURED 21D FILL RATE` / `41.8%` / `45d Audited: 44.1%` `N = 3,420`
  - `MEDIAN TIME-TO-HIRE (<=14D)` / `6.4 hrs` / `P25 2.1h · P75 24.8h · +2.3% late >14d`
  - `PIPELINE THROUGHPUT` / `11.8 / 28 RPM` / `99.6% 200 OK` `4 workers · DWRR 1.0x`
  - a fifth block (`Recent Market Pulse (last 14d…`) just begins at the bottom edge.
- No filter UI, no status card, no action buttons anywhere in the fold.

**Implementation (`visual-admin-overview-mobile.png`, 390×3111), same fold:**
- 0–68: topbar — hamburger left; **`All sources` <select>** right.
- 88–190: `Overview` H1 + subtitle "Daily summary of marketplace activity, matured hiring momentum, and scraper health." (different wording; no "Mostaql" brand in the sentence).
- ~195–235: **Refresh + Export CSV button row** — does not exist in the mockup.
- ~265–650: **filter card** — `Source` select, `From (UTC)` date input, `To (UTC)` date input, `Observation-age cohort` select, `Reset` button, five stacked label+control rows. Does not exist in the mockup.
- ~685–800: **query-status card** — `partial` badge, `Source: mostaq`, `Currency: رس…`, `Cohort: all`, `Sample: 124`, `As of: 11/28/2026 2:00 PM`, `Projection lag: 4 seconds`. Does not exist in the mockup.
- ~810–844: provenance paragraph "Populated fixture-backed Overview envelope; not production evidence." Does not exist in the mockup.
- **Zero metric cards inside the fold.**

Below the fold (from the full-page 1:2 map): our page continues with a `Stale projection` warning banner, a `Partial result` warning banner, an `Analytics limitations (4)` `<details>`, and only then the metric grid — whose first card (`PROJECTS IN SCOPE 124`) begins at **y≈1040, i.e. ~196px below the 844 fold line**. The mockup's first metric card begins at **y≈180**. The mockup page then ends at 2418 with a large empty grey run; ours continues to 3111 with a chart, a chart-data-table expander, a records table with pagination, and an operational-signals zone.

**Shared content in the compared fold: the topbar band and the header band only — ~190 of 844 px (22%). 77% of our fold is blocks the mockup does not contain.**

### 3.3 overview/desktop — why it clears 0.45

Same two pages at 1440×1000 (mockup 1440×1514, implementation 1440×1906):
- Both: dark 280px rail with 11 nav items, group labels, brand wordmark — **identical geometry, and it holds 54.7% of the frame's total edge magnitude** (measured: rail-region ‖L‖=20 423 vs content-region ‖L‖=17 055 within the right-of-rail split).
- Mockup: header → 4 metric cards **in one row** (y≈230–380) → chart zone.
- Implementation: header + Refresh/Export → filter bar **in one row** (y≈200–260) → query-status line → stale notice → partial notice → limitations expander → 4 metric cards in one row (y≈690–780) → chart.
- The metric grid is still **inside** the 1000px desktop fold; only ~460px lower than the mockup's.

Numbers: desktop edge **0.6427** full frame; **0.5725** when the rail is excluded and only the content column is scored. So the desktop pass is real but weak — it is *not* evidence of layout parity, it is evidence that at 1440px both sides present "a stack of full-width rows of bordered boxes with a label and a value", so the coarse edge statistics happen to align, boosted by a perfectly-matched nav rail that the mobile layout hides (`rail.x = -280`, drawer closed, in both manifests — so on mobile that 55% aligned-edge contribution simply disappears).

### 3.4 The approved mobile "pass" is a self-comparison

`approved/overview-mobile.png` and `visual-admin-overview-mobile.png` are **byte-identical** (sha `3ac1429af13750c58d440c713a4151c3d97982bc4127aabceb8a6a2e9d7be759`, 162 881 bytes). That is why `visual-overview-mobile.json` reports exactly 1.000 on every metric. The approved baselines were regenerated at 12:25 on the same build with the same fixture, six minutes before the 12:31 run. The desktop pair is not identical (baseline 1440×1671 vs capture 1440×1906 — the page grew 235px), yet still scored 0.9991, because only the top 1000px is compared. **The approved gate therefore cannot see below-the-fold growth at all, and cannot see a mobile regression it just re-baselined.**

---

## 4. Second, independent mobile problem: 9 of 22 mockup baselines are not viewport renders

| pair | viewport W | recorded `scrollWidth` | actual PNG W | verdict |
|---|---|---|---|---|
| overview/desktop | 1440 | 1440 | 1440 | OK |
| **lifecycle/desktop** | 1440 | 1440 | **1487** | overflow captured |
| clients…settings, scoring, skills, telemetry, timing /desktop (9) | 1440 | 1440 | 1440 | OK |
| overview/mobile | 390 | 390 | 390 | OK |
| economics/mobile | 390 | 390 | 390 | OK |
| timing/mobile | 390 | 390 | 390 | OK |
| **telemetry/mobile** | 390 | 390 | **466** | overflow captured |
| **settings/mobile** | 390 | 390 | **710** | overflow captured |
| **freelancers/mobile** | 390 | 390 | **796** | overflow captured |
| **clients/mobile** | 390 | 390 | **893** | overflow captured |
| **content/mobile** | 390 | 390 | **893** | overflow captured |
| **scoring/mobile** | 390 | 390 | **953** | overflow captured |
| **skills/mobile** | 390 | 390 | **1006** | overflow captured |
| **lifecycle/mobile** | 390 | 390 | **1151** | overflow captured |

**9 of 22 baselines disagree with their own recorded viewport.** In every case the manifest still claims `scrollWidth: 390` (or 1440) while the PNG is wider — the recorded DOM structure and the screenshot were not produced by the same render, so at least one of the two is lying.

Why validation does not catch it, `VisualParity.cs:141-150`:

```csharp
if (baselineSize != baseline.ImageSize)                       // self-consistent -> passes
    throw new InvalidDataException($"Baseline PNG dimensions do not match the manifest: {baselinePath}");
if (actualSize.Width < baseline.Viewport.Width || …)          // checks the ACTUAL only
```

**`baselineSize.Width` is never compared to `baseline.Viewport.Width`.** The over-wide baseline then reaches `drawImage(image, 0, 0, 390, 844, 0, 0, 180, 390)` (`VisualParity.cs:402`), which silently crops the **leftmost 390 CSS px of a page laid out for 893–1151 px** — i.e. a slice of a desktop-ish layout, not a mobile design. Those 8 mobile pairs are guaranteed to fail on arrival.

This is **category (c)** for those 8 mobile pairs and the 1 desktop pair (`lifecycle/desktop`, 47px overflow), and it is a separate defect from the overview/mobile problem — overview/mobile's baseline *is* a correct 390px render.

---

## 5. Mockup responsive rules that actually apply at 390px

`docs/requirements/mostaql-scraper/mostaqlk_admin_production_dashboard_mockup-v2.html` — **only two media queries exist in the whole 4031-line file**:

```
958:  @media (max-width: 959px) {
959:    .sidebar-rail { width: var(--rail-width) !important; transform: translateX(-100%); }
960:    .app-shell.is-mobile-open .sidebar-rail { transform: translateX(0); }
961:    .work-area, .app-shell.is-collapsed .work-area { margin-left: 0; }
962:    .mobile-menu-btn { display: inline-flex; }
963:    .desktop-collapse-btn { display: none; }
964:    .mobile-close-btn { display: inline-flex; }
965-975: .is-collapsed brand-wordmark / rail-header / nav-btn / nav-label / nav-group-label resets
976:    .topbar { padding: 0 18px; }
977:    .page-canvas { padding: 20px 16px 40px; }
978:    .page-surface { padding: 22px 18px 26px; }
979:    .sync-pill { display: none; }
980:  }
982:  @media (max-width: 639px) {
983:    .route-slug { display: none; }
984:    .state-btn { padding: 6px 10px; font-size: 12.5px; }
985:    .wf-zone { padding: 18px; }
986:    .chart-surface { padding: 14px 12px; }
987:  }
```

Everything else is Tailwind utility classes. The overview page body is generated by `renderOverviewPage()` (line 1776), and its complete structure is:

```
1783  '<div class="page-stack">' +
1784    '<section class="wf-zone">' +
1785      '<div class="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-4 gap-4">' +   // 4 data-cards, lines 1786-1817
1821    '<section class="wf-zone">'  … 'Recent Market Pulse (Last 14 Days · Calendar Flow)'
1830      '<div class="chart-surface"><div id="chart-overview-pulse"></div></div>'
1834    '<section class="wf-zone">'  … 'Operational Alerts & Drift' — 3 alert data-cards (1843-1874)
```

**At 390px, `grid-cols-1` applies (`sm:` = min-width 640px), so the 4 metric cards stack into one column.** There is no `display:none`, no mobile drawer for content, no chart-height override, and — decisively — **no filter panel, no source/date/cohort control, no Refresh/Export action and no query-status block anywhere in the mockup's overview page.** Grepping the entire file for filter UI finds only *per-page inline* filters on other routes: `state.lifecycleTier` (1957), `skillOceanFilter` + `skill-search-input` (2431/2439), `sniperMinScore` (3416), `contentCategory` (3151). There is no global source/date filter concept in the mockup at any width.

The mockup topbar's right side is a demo affordance, not a product control:

```
1039  <!-- 3-Option Segmented State Switcher -->
1040  <div class="state-switcher" role="group" aria-label="Preview page state">
1041    <button class="state-btn" data-state="production" aria-pressed="true">Production</button>
1042    <button class="state-btn" data-state="empty">Empty</button>
1043    <button class="state-btn" data-state="loading">Loading</button>
```

## 6. Our implementation at the same width

`src/MostaqlK.Admin/wwwroot/css/app.css` mirrors the mockup's shell rules almost line-for-line — the shell is faithful:

```
318  @media (max-width: 1100px) {
319      .metric-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
320      .filter-bar  { grid-template-columns: repeat(2, minmax(0, 1fr)); }
322  }
323  @media (max-width: 959px) {
324      .sidebar-rail, .is-collapsed .sidebar-rail { width: var(--rail-width); transform: translateX(-100%); visibility: hidden; }
325      .is-mobile-open .sidebar-rail { transform: translateX(0); visibility: visible; }
326-334  work-area / mobile-menu-button / desktop-collapse / mobile-close / is-collapsed rail resets
337      .topbar { padding: 0 18px; }
338      .sync-pill { display: none; }
339      .page-canvas { padding: 20px 16px 40px; }
340      .page-surface { padding: 22px 18px 26px; }
341  }
342  @media (max-width: 639px) {
343      .route-slug, .administrator-label { display: none; }
344      .topbar { padding: 0 12px; }
345      .topbar-actions { margin-left: auto; }
346      .source-select select { max-width: 130px; }
347      .page-canvas { padding: 12px 10px 28px; }
348      .page-surface { padding: 18px 12px 22px; }
349      .filter-bar, .settings-grid, .metric-grid, .storage-summary, .cookie-summary, .inspect-grid { grid-template-columns: 1fr; }
350      .filter-zone, .settings-card, .table-zone, .insights-zone, .chart-panel { padding: 16px 12px; }
351      .filter-controls .filter-field { min-width: 100%; }
352-356  bridge-row / distribution-row / matrix-chart / toast-region
357  }
```

Base block metrics that set the vertical rhythm:

```
164  .filter-bar  { display: grid; grid-template-columns: minmax(140px,1.2fr) repeat(3,minmax(135px,1fr)) auto; gap: 12px; margin-bottom: 18px; padding: 16px; border: 1px solid; border-radius: 14px; background: var(--zone-bg); }
165  .filter-field { display: flex; flex-direction: column; gap: 5px; font-size: 12px; }
166  .filter-field input, .filter-field select { min-height: 36px; padding: 8px 12px; border: 1px solid; }
181  .query-status-stack { display: grid; gap: 10px; margin: 18px 0; }
182  .query-status { display: flex; flex-wrap: wrap; gap: 8px 18px; padding: 12px 14px; border: 1px solid; }
193  .inline-notice { margin: 12px 0; padding: 11px 13px; border: 1px solid; }
199  .metric-grid { display: grid; grid-template-columns: repeat(4, minmax(0,1fr)); gap: 14px; margin: 18px 0; }
200  .metric-card { padding: 16px 18px; border: 1px solid; border-radius: 12px; }
```

So at ≤639px `.filter-bar` collapses from one 5-column row into `1fr` — **five stacked label+36px-control rows inside a 16px-padded bordered card ≈ 380–400px tall**, and `.metric-grid` also becomes `1fr`. Nothing in CSS hides or defers the filter bar on mobile; there is no disclosure/drawer affordance for it (`AdminFilterBar.razor` is an unconditional `<div class="filter-bar">` with 4 fields + Reset).

The order is fixed by `src/MostaqlK.Admin/Components/DashboardPage.razor`, which is the single component behind all 11 routes (`Pages/Overview.razor` is 3 lines: `<DashboardPage PageKey="overview" />`):

```
14   <div class="page-surface">
15     <AdminPageHeader Title=… Subtitle=…>
16       <Actions>
17         <button class="button soft" @onclick="LoadAsync">  refresh-cw  Refresh
20         <button class="button primary" @onclick="ExportAsync"> download  Export CSV
23       </Actions>
24     </AdminPageHeader>
26     <AdminFilterBar PageKey=… Source=… Sources=… FromUtc=… ToUtc=… Cohort=… />      <-- unconditional, all breakpoints
38     @if (HasPageFilters) { <AdminPageFilters …/> }
53     @if (_loading && _envelope is null) { <AdminLoadingState/> } … states …
138        <AdminQueryStatus Envelope="envelope" />                                     <-- mockup has no equivalent
140        @if (envelope.Data.Cards.Count > 0) { <section class="metric-grid"> … }      <-- y≈1040 on mobile
150        @if (PageKey is "clients" or "freelancers") { <div class="inline-notice neutral"> … }
158        @foreach (var chart in AdminPageCatalog.ChartsFor(PageKey)) { <AdminChartPanel …/> }
163        @if (envelope.Data.Table is not null) { <section class="table-zone"> … }
176        @if (envelope.Data.Insights.Count > 0) { <section class="insights-zone"> … }
```

(123–136: the `Stale projection` / `Partial result` `inline-notice` bands and the `Analytics limitations` `<details>` come from `AdminQueryStatus.razor`, rendered at line 138 before the metric grid.)

**The mockup's order is `metrics → chart → alerts`. Ours is `header+actions → filter bar → query status + notices + limitations → metrics → chart → table → insights`.** The divergence is present at every breakpoint; only at mobile does it evict the mockup-matching content from the compared frame.

## 7. The divergence is mandated, not accidental

`docs/adr/ADR-0009-admin-ui-and-state-contract.md`:

- L14: "Preserve the 280/76 px rail, 68 px topbar, **959/639 px breakpoints**, radii, palette, and 160 ms UI motion." — our CSS does exactly this.
- L16: "**Production/Empty/Loading preview controls belong only to a development design harness.** The real application renders loading, empty, no-results, error, stale, partial, forbidden, and unavailable-capability states from actual operations." — so the mockup's topbar switcher **must not** be ported, and our topbar right band legitimately differs.
- L20: "The HTML prototype is a static SPA with hardcoded data, **partial filters**, fake operational actions, and incomplete accessibility."
- L32: "The mockup is the visual source of truth; **the production brief is the behavioral source of truth**."
- L37: "**Filters update all related panels by default.**" — the global `AdminFilterBar` is a required product capability the mockup does not model.
- L40: "**Metric headings include definition, cohort window, source, currency, sample count, freshness, and suppression state** through accessible detail text or tooltips." — our metric cards carry strictly more content than the mockup's, which is why they are taller.
- L42: "**Mockup sample values never appear in production.**" — the mockup fold's `124 / 41.8% / 6.4 hrs / 11.8 / 28 RPM` text is forbidden; ours legitimately reads `124 / 117 / 110 / 163` with different labels.

`docs/UNITS.md` L486 registers `AdminFilterBar` / `AdminPageFilters` as an **Implemented** unit ("Real source/date/cohort/page filter controls bound to backend allowlists") and L485 registers `AdminQueryStatus` likewise. Deleting them to chase the mockup would delete documented units and break the state contract. **No new unit is introduced by this analysis, so UNITS.md needs no new row.**

---

## 8. Category verdict

| scope | category | evidence |
|---|---|---|
| **overview/mobile** (the reported failure) | **(a) + (b) combined** | (a) our mobile fold genuinely diverges — 77% of the compared 844px is blocks the mockup does not contain, and the metric grid sits 196px below the fold. (b) it diverges *because the mockup has no design reference for those blocks at any width* (ADR-0009 L20/L37/L40), so the mobile edge number is measuring an intentional product delta, not a layout bug. |
| **the other 8 mobile pairs** (clients, content, freelancers, lifecycle, scoring, settings, skills, telemetry) | **(c)** | baselines are 796–1151px-wide overflow captures whose own manifest records `scrollWidth: 390`; the gate crops their leftmost 390px and compares a slice of a desktop layout. The comparison is meaningless regardless of our code. |
| **lifecycle/desktop** | **(c)**, minor | baseline 1487px wide vs 1440 viewport (47px overflow); still scored 0.715 because only the left 1440px is sampled. |
| **economics/mobile, timing/mobile** | **(a)+(b)**, same as overview | correct 390px baselines, same mandated blocks, will fail identically once reached. |
| **all 11 desktop "passes"** | **not evidence of parity** | edge 0.642–0.720 against a 0.45 floor; overview/desktop content-only (rail excluded) is 0.5725, and the rail supplies 54.7% of the frame's edge magnitude. Desktop clears the bar on a matched nav rail plus a coincidental "rows of bordered boxes" rhythm, not on layout agreement. |

**Silently lowering 0.45 is not justified and I do not recommend it.** The threshold is not what is wrong; the *artifact chain* is (empty heatmaps, overwritten reports, over-wide baselines, fail-fast blindness) and the *scope of the claim* is (a static mockup with no global filters cannot gate the mobile fold of a product that must have them).

---

## 9. Findings

1. **The mockup-parity heatmap is structurally dead.** `VisualParity.cs:458/469-472/478` index an `ImageData` object instead of its `.data` buffer, so every heatmap ever produced is 100% transparent — verified byte-for-byte on all 22 files. The gate's own diagnostic evidence carries zero information, and the task's instruction to read the heatmap was unsatisfiable. One-character-class fix: `heat.data[index]`.
2. **The mockup report is overwritten by the approved report.** `VisualParity.cs:206` hardcodes `visual-{route}-{breakpoint}.json` and ignores `evidencePrefix`; `AdminBrowserTests.cs:425-432` calls `CompareAsync` twice per pair. All 12 surviving JSONs are approved-regression reports. The mockup numbers exist only inside the assert string. Fix: use the prefix in the report filename.
3. **`CompareAsync` never validates the baseline against its own viewport.** `VisualParity.cs:141-150` checks `baselineSize == baseline.ImageSize` and the *actual* size only. 9 of 22 baselines are wider than their recorded viewport; `drawImage` then silently crops them. Fix: assert `baselineSize.Width == baseline.Viewport.Width && baselineSize.Height >= baseline.Viewport.Height`, or crop explicitly and record the crop.
4. **8 of 11 mockup mobile baselines are not mobile designs.** They are 466–1151px horizontal-overflow captures whose manifest claims `scrollWidth: 390`. The mockup's own CSS (only two media queries, §5) does not prevent wide tables/charts from overflowing at 390px. The mockup therefore has **no working mobile design for 8 of 11 routes**, and the recorded `scrollWidth` contradicts the PNG, so the baseline capture itself is unreliable.
5. **Fail-fast hides 10 of 12 mobile results.** `AdminBrowserTests.cs:443` asserts per route, so `overview/mobile` aborts the sweep and no other mobile pair is ever measured. The evidence set contains 12 of 22 implementation captures.
6. **overview/mobile's failure is a real, documented product delta.** The mockup's `/admin/overview` has no filter bar, no query status, no actions and no state notices (§5, lines 1783-1877); ADR-0009 L16/L20/L37/L40/L42 requires all of them and forbids the mockup's sample values. At 390px those mandated bands consume ~654 of the 844px fold and push the metric grid to y≈1040 (mockup: y≈180). Edge cosine 0.225 with color 0.979, region 0.893 and near-equal total edge magnitudes (2.49M vs 2.59M) is the signature of *different content in the same palette*, not of a broken or blank render.
7. **The desktop pass is weak and partly an artifact.** overview/desktop = 0.6427 full frame but **0.5725 with the nav rail excluded**; the rail holds 54.7% of the frame's edge magnitude and is perfectly aligned. On mobile the rail is `translateX(-100%)` in both designs, so that contribution vanishes and the underlying non-parity is exposed. Desktop "passing" does not mean the mobile comparison is misconfigured.
8. **`structure`/`geometryDrift` are blind to this class of defect.** `ScoreStructure` (`VisualParity.cs:305-318`) counts DOM elements and compares only rail/topbar/surface/title rects; `ScoreGeometry` line 354 clamps every height with `Math.Min(height, viewport.Height)`, so a 2290px vs 3000px surface scores identically. Intra-fold ordering is not representable in the structure metric — hence structure 0.960 alongside edge 0.220.
9. **The approved mobile "pass" is a self-comparison.** `approved/overview-mobile.png` is byte-identical to the capture (sha `3ac1429a…`), and the approved baselines were regenerated at 12:25 on the same build minutes before the 12:31 run, so its 1.000 scores prove stability, not correctness. The approved desktop pair still scored 0.9991 despite the page having grown 235px, because only the top 1000px is compared.
10. **Unrelated but co-located:** 4 of the 5 other failures in this run (`Every_admin_route_renders_…`, `Administrator_can_sign_in_…`, `Administrator_api_and_bounded_exports_…`) are a seeder crash — `tests/Fixtures/seed_populated_admin.py:82` → `sqlite3.OperationalError: ON CONFLICT clause does not match any PRIMARY KEY or UNIQUE constraint`. `Circuit_loss_surfaces_the_stale_data_banner…` fails separately ("Banner hidden: True"). The parity test itself got far enough to compare, so the fixture it used was populated.

## 10. Open questions / blockers

- **Who owns the mockup's mobile contract?** ADR-0009 makes the mockup "the visual source of truth" while simultaneously requiring blocks the mockup does not contain. Someone must record which wins for mobile fold composition, or every future mobile change will re-trigger this.
- **Should the mockup baselines be recaptured at all?** 9 of 22 are provably not viewport renders, and their `scrollWidth` disagrees with their own PNG. Until that is resolved, no mobile mockup score other than overview/economics/timing is interpretable.
- **Is metrics-before-filters acceptable UX for this admin, or is the filter bar correct where it is?** The smallest mobile-parity fix reorders the fold; that is a product decision, not a CSS decision, and I could not find a written answer in `base/`, `v1/`, or ADR-0009.
- **Was `approved/` intentionally regenerated at 12:25 in a run whose `profile.captureVisualBaselines` is `false`?** If the refresh was incidental, the mobile regression net is currently calibrated against the very build it is supposed to police.
- Not verified (out of read-only scope): whether the mockup's 390px overflow on the 8 routes is caused by wide tables, fixed-width charts, or a `min-width` on `.page-surface`. Determining that requires rendering the mockup, which needs a host/browser run.

## 11. Suggested next actions for the parent

**Order matters: fix the measurement chain first, then decide the design question. Do not touch 0.45.**

1. **Repair the heatmap (one-line, unblocks all future diagnosis).** `tests/MostaqlK.E2E/VisualParity.cs:469-472` → `heat.data[index]`, `heat.data[index + 1]`, `heat.data[index + 2]`, `heat.data[index + 3]`. Add a cheap guard so a blank heatmap can never pass as evidence again: assert the decoded heatmap has ≥2 distinct RGBA values before accepting the report.
2. **Stop the report collision.** `VisualParity.cs:206` → `$"{evidencePrefix}-{route}-{breakpoint}.json"` so mockup and approved reports both survive. Without this the gate's own numbers are unrecoverable and every failure needs manual re-derivation.
3. **Validate baselines against their viewport.** In `CompareAsync` after line 144, throw when `baselineSize.Width != baseline.Viewport.Width`. Then **recapture the mockup baselines** for the 8 overflow routes and `lifecycle/desktop`, and record in the manifest whether the mockup actually reflows at 390px. If it does not, that is a documented mockup limitation, not our bug — and those pairs must be reported as `not-evaluable` rather than scored.
4. **Make the sweep complete instead of fail-fast.** Collect all 22 pair reports and assert once at the end (or mark the mobile loop `continue-on-failure`), so the delivery report shows a full table. Today's evidence answers nothing about 10 of 12 mobile pairs.
5. **Split the gate honestly by breakpoint — this is the (b)/(c) recommendation, and it is not a threshold loosening:**
   - **Desktop: keep enforcing mockup parity** (edge ≥ 0.45 as today) *and* additionally report the rail-excluded content-column edge (0.5725 for overview) so the 55% rail contribution is visible and cannot mask content drift.
   - **Mobile: report the mockup comparison, do not enforce it.** The mockup contains no design reference for the mandated filter/status/notice blocks (ADR-0009 L20/L37/L40), and 8 of its 11 mobile baselines are not even 390px renders. Enforcing an edge floor against that is enforcing agreement with a design that does not exist.
   - **Mobile regression is then enforced by the approved baselines, which already carry strict mobile thresholds** — `approved-manifest.json` sets `edge ≥ 0.80, pixel ≥ 0.97, region ≥ 0.90, structure ≥ 0.95, enforceGeometryDrift = true, drift ≤ 0.03` on all 11 mobile entries. That net is real; **but it must be re-anchored to a build that is not the one under test** (finding 9), otherwise it is a self-comparison. Freeze the approved baselines at a tagged commit and never regenerate them inside a gated run.
   - **Add a mobile fold-composition assertion in place of the edge floor**, so "reported but not enforced" does not become "unwatched": assert that the mockup-matching blocks (`.metric-grid`) appear inside the first 844px at 390px, or explicitly record that they do not and why. `ReadDomStructureAsync` (`VisualParity.cs:273-303`) already collects `.metric-card` selectors; extending it with a `getBoundingClientRect().top < viewportHeight` check is a few lines and is the thing that would have caught this in one number.
6. **If the design question (Q in §10) comes back as "close the gap legitimately", the smallest set of changes, in descending score impact:**
   - **Collapse `AdminFilterBar` at ≤639px into a `<details>`/disclosure** ("Filters" summary row) so the fold is header → actions → collapsed filter row → status → metrics. Files: `src/MostaqlK.Admin/Components/AdminFilterBar.razor:4` (wrap the grid in a disclosure) + `wwwroot/css/app.css:349` (add a `.filter-bar[open]`-scoped rule; keep `1fr` for the expanded state). Largest single win — reclaims ~340px of the 844px fold.
   - **Move `AdminQueryStatus` below the metric grid on mobile only.** `DashboardPage.razor:138` vs `:140-148`; a breakpoint-scoped reorder (render the status after the grid when `Shell` reports mobile) puts the mockup-matching cards at the top of the fold.
   - **Defer the two `inline-notice` bands and the `Analytics limitations` `<details>` below the metric grid** on mobile (they live in `AdminQueryStatus.razor`, rendered at `DashboardPage.razor:138`).
   - **Do not** restyle the topbar right band to the `Production/Empty/Loading` switcher — ADR-0009 L16 forbids it and L42 forbids the mockup's sample values, so that ~68px band will legitimately never match.
   - These three reorderings are cosmetic-order changes to a documented unit; per AGENTS.md they introduce **no new unit**, so `docs/UNITS.md` needs no new row (verified against L485-487).
7. **Record in `docs/verification/blazor-admin-delivery.md`** (currently L15 claims "Browser evidence covers desktop/mobile layout, chart rendering, navigation, controls, and mockup baselines") the exact facts that prevent this reading as a hidden loosening: the full 22-pair table with `not-evaluable` for the overflow baselines; the mockup's own responsive inventory (two media queries, no global filter UI, 8 routes overflowing at 390px) with the file:line citations from §5; the ADR-0009 clauses that mandate the diverging blocks; the desktop rail-contribution measurement (54.7% of edge magnitude, 0.6427 → 0.5725); the four artifact defects and their fixes; and the statement that the mobile edge floor was **replaced by a fold-composition assertion plus a re-anchored strict approved regression net**, not lowered.
