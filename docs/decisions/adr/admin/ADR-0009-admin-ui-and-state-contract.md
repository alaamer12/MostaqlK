# ADR-0009 — Admin UI, Visual Fidelity, and State Contract

| Field          | Value                                                               |
| -------------- | ------------------------------------------------------------------- |
| Status         | Accepted                                                            |
| Date           | 2026-11-27                                                          |
| Deciders       | Implementation agent under the no-question continuation instruction |
| Technical area | Blazor UI, accessibility, analytics presentation                    |
| Supersedes     | —                                                                   |
| Superseded by  | —                                                                   |

## Decision

Implement the mockup's English/LTR Calm Sea shell with all 11 routes, 20 chart
positions, Lucide icons, Plus Jakarta Sans, JetBrains Mono, and IBM Plex Sans
Arabic for embedded Arabic content. Use MudBlazor and Blazor-ApexCharts 8.x
without Tailwind. Preserve the 280/76 px rail, 68 px topbar, 959/639 px
breakpoints, radii, and 160 ms UI motion.

The palette is preserved with one deliberate deviation: the mockup's status and
focus accents (`#2B7A5B`, `#B76E22`, `#B54545`, `#56B4C4`) are darkened in
`app.css` (`#176044`, `#7a3e00`, `#8f2727`, `#0b6575`) because the shipped UI
must clear measured contrast floors that the mockup does not test, and
`UiDisplayTests` enforces them — 4.5:1 for each status colour against its
composited background, 3.0:1 for each focus ring against canvas, surface and
rail. Where the delivered app adds chrome the mockup never drew — the
query-scope band, freshness and partial-result notices, the limitations
disclosure — the mockup is the reference for the blocks it contains, not for
the absence of blocks it does not.

Production/Empty/Loading preview controls belong only to a development design
harness. The real application renders loading, empty, no-results, error, stale,
partial, forbidden, and unavailable-capability states from actual operations.
Every control must affect its declared scope; no success message is shown
before the operation succeeds.

## Context

The HTML prototype is a static SPA with hardcoded data, partial filters, fake
operational actions, and incomplete accessibility. The target documents select
MudBlazor and Blazor-ApexCharts. The shipped desktop is Arabic-first, but this
Admin mockup is explicitly English with Arabic content snippets.

Visual fidelity is required, but copying fake behavior would violate the
production brief. Chart version differences and mixed-unit encodings also need
explicit treatment.

## Options considered

- **Port the HTML/JavaScript directly into Blazor.** This would preserve
  superficial markup but retain Tailwind coupling, fake state, and difficult
  component ownership. It was rejected.
- **Redesign the Admin in the desktop's Arabic-first theme.** This would
  disregard the approved mockup. It was rejected.
- **Rebuild the mockup with Blazor-native components and real state
  contracts.** This preserves the visual direction while replacing demo
  behavior. This is the chosen option.

## Rationale

The mockup is the visual source of truth; the production brief is the
behavioral source of truth. MudBlazor supplies accessible dialogs, drawers,
forms, and tables, while scoped CSS and semantic tokens preserve the Calm Sea
design.

## Consequences

- The shell remains English/LTR. Arabic values use `dir="auto"`, Unicode
  isolation, and an appropriate font. No global RTL mirroring is introduced.
- Filters update all related panels by default. If a panel intentionally has a
  different scope, its heading states that scope.
- Search is debounced and does not replace the focused input. Tables support
  sorting and paging over the rows the query returned, and state the loaded cap
  when the query bounded them; server-side keyset pagination is not
  implemented, because the analytics contract returns a bounded top-N and the
  UI must not imply a cursor it does not have. Charts expose a
  textual/data-table alternative.
- Dialogs and drawers have accessible names, initial focus, focus return,
  Escape behavior, and background inerting. Reduced-motion preferences disable
  nonessential chart and CSS animation.
- Metric headings include definition, cohort window, source, currency, sample
  count, freshness, and suppression state through accessible detail text or
  tooltips.
- Mixed-unit charts use separate axes or small multiples. Bubble area is
  proportional to volume; color encodes the declared classification. Funnel
  geometry is revalidated against ApexCharts 8 and may use accessible outcome
  bars when that is clearer.
- Mockup sample values never appear in production. Test/demo data is isolated
  to test projects and an explicitly marked development harness.
- Unsupported bidder, award, or attachment analytics show a
  capability/readiness explanation rather than fabricated series.

## Reversal boundary

Theme tokens, chart wrappers, and route components isolate visual changes. A
later Arabic-first Admin or dark theme can be added without changing backend
contracts, but it is a separate design decision.

## Addendum (2026-12-05 — Native ApexCharts 8, Viewport Animation & Full Projections)

- Replaced static HTML/CSS custom chart fallbacks (`OpportunityMatrix`,
  `PriceBridge`, `Distribution`) in `AdminChartPanel.razor` with native
  `Blazor-ApexCharts 8.0.0` series (`<ApexBubbleSeries>`, `<ApexRangeSeries>`
  with `IsDumbbell = true`, and `<ApexBoxPlotSeries>`), matching the mockup's
  interactive tooltips while retaining `<AdminChartDataTable>` for
  accessibility.
- Added `IntersectionObserver`-driven viewport activation
  (`adminInterop.observeChartVisibility` / `OnChartVisible`) so below-the-fold
  charts mount and play smooth easing animations when scrolled into view
  (immediately bypassed when `prefers-reduced-motion: reduce` is set or in
  non-browser unit-test contexts).
- Extended `DuckDbAnalyticsProjection` (schema version 3) and
  `DashboardPageReader` to project `lifecycle_events`, `performers`,
  `project_bidders`, `telemetry_events`, and `projection_storage_history` so
  all 11 routes and 20 chart positions compute from real SQLite/DuckDB data
  when populated while preserving honest `empty`/`unavailable` states when
  underlying rows are absent.
