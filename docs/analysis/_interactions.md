# Interaction catalog (single owner, abstraction)

Defines every interaction pattern actually present in the MostaqlK admin
console. Charts list only the aliases they use in a concrete slot table and
never restate shared behaviour.

## Catalog

| alias | pattern                        | behaviour (defined once)                                                                                                                                                                                                                                                                                                                              | state | chart fills (slots)                                                                                   |
| ----- | ------------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----- | ----------------------------------------------------------------------------------------------------- |
| **H** | hovering / inspecting point    | desktop pointer move shows a guide and floating non-clipping tooltip; touch tap pins a bottom sheet with identical fields and horizontal scrub. Tooltip carries exact unit, sample size `N`, platform badge, provisional/proxy flags, and appends any active unit-level data state message. Hover guide is part of `H` (not listed in Marks & layers) | none  | tooltip **fields**; **guide form** only if non-standard (cross-panel, milestone-snap, cell-highlight) |
| **S** | selecting / isolating series   | clicking a legend entry toggles visibility; double-click or long-press isolates one series while dimming peers; "show all" restores                                                                                                                                                                                                                   | local | which **entities** are selectable (and which structural layers cannot be hidden)                      |
| **T** | timeframing                    | switch covered time window or temporal grain via segmented controls (e.g., `14-Day Surge Flow` vs `24h Intraday`)                                                                                                                                                                                                                                     | URL   | **options** (labels and window definitions)                                                           |
| **M** | measure / layer switching      | switch plotted measure or scaling without overlaying incompatible units (e.g., `Volume` vs `Same-Day Award %`, `Count` vs `Abuse % Share`, `Absolute` vs `Index`)                                                                                                                                                                                     | URL   | **options** (measures and scales)                                                                     |
| **F** | scope filtering                | global topbar platform scope (`platforms`) plus page-level filters declared in `<page>/index.md` (`zone`, `tier`, `ocean`, `verdict`, `min_score`, `search`, `category`)                                                                                                                                                                              | URL   | nothing unless the chart ignores a filter (state which + reason)                                      |
| **V** | variation switching            | switch between alternative visual representations of the exact same aggregate                                                                                                                                                                                                                                                                         | URL   | **variations** (defined in chart section 9)                                                           |
| **C** | clicking through / drilling in | activate a mark, row, or button to open an **in-place audit modal** (detail breakdown) or **navigate** to another documented route                                                                                                                                                                                                                    | none  | **trigger** -> **in-place detail fields** OR **Redirections** subsection (for route navigation)       |

## Shared rules

- **Accessibility & export:** hover is never the sole access path; every chart
  provides tabular CSV (and JSON where applicable) export of the plotted
  view-ready rows, plus keyboard arrow traversal (`Esc` closes tooltips/modals,
  `Enter` activates `C`).
- **Touch targets:** vertical drag always scrolls the page; interactive
  controls maintain minimum touch targets; dense grids reflow via
  `layout-panels`.
- **In-place live sliders:** threshold sliders (`min_score`, `delivery_days`)
  patch only the affected table or estimator cards in place without destroying
  sibling charts.
- **State precedence:** URL-held controls (`F`, `T`, `M`, `V`) reset local
  legend selections (`S`).

## URL parameter registry

| parameter       | alias | values                                                                                  | scope                             |
| --------------- | ----- | --------------------------------------------------------------------------------------- | --------------------------------- |
| `platforms`     | F     | comma-separated registry ids (e.g., `mostaql,nafezly,upwork`); at least 1 active        | all 13 pages                      |
| `zone`          | F     | IANA zone id (`Africa/Cairo`, `Asia/Riyadh`, `UTC`)                                     | `overview`, `timing`, `abuse`     |
| `tier`          | F     | budget bracket id (`all`, `25-50`, `50-100`, `100-250`, `250-500`, `500+`)              | `lifecycle`                       |
| `measure`       | M     | chart-specific measure id (`volume`, `award_rate`, `count`, `pct`, `budget`, `density`) | charts declaring `M`              |
| `scale`         | M     | `absolute` \| `index`                                                                   | multi-platform volume comparisons |
| `tab`           | T     | chart-specific timeframe id (`14d`, `24h`)                                              | charts declaring `T`              |
| `view`          | V     | variation id (`multiples`, `overlay`)                                                   | charts declaring `V`              |
| `ocean`         | F     | `all` \| `blue` \| `balanced` \| `red`                                                  | `skills`                          |
| `category`      | F     | `all` \| `urgency` \| `retention` \| `entity` \| `red_flags`                            | `content`                         |
| `verdict`       | F     | `all` \| `abusive_high` \| `suspicious_watch` \| `stale_benchmark` \| `clean`           | `abuse`                           |
| `min_score`     | F     | integer `0..100`                                                                        | `scoring`, `abuse`                |
| `parity_filter` | F     | `all` \| `more` \| `missing` \| `full`                                                  | `parity`                          |
| `parity_scope`  | F     | `all` \| `selected`                                                                     | `parity`                          |

## Redirections format (only when `C` navigates to another route)

Documented strictly for the 13 routes in `_context.md`. Each navigating chart
includes a **Redirections** subsection specifying:
`trigger · destination route · URL parameters carried · open mode · destination
state guarantee · return behaviour`. Charts using only in-place modals have no
Redirections subsection.
