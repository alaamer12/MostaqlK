# Conventions: decisions made once for every chart

Per-chart files state only their concrete slot fills and `[EXCEPTION]`
deviations. Numbered so every chart can cite them (`C-4`, `M2`, etc.).

## C-1 Audience and literacy (abstraction)

MostaqlK operators, freelancers, and agency analysts with mixed statistical
literacy. Every chart declares a **literacy tier** in section 1.

| tier                | typical charts                                                                             | required aids (filled in a **Reading aids** table in section 2)                                                                                                                                                            |
| ------------------- | ------------------------------------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **A** lay-readable  | time series, bars, funnels, ranked queues, tables, single KPIs                             | none                                                                                                                                                                                                                       |
| **B** data-literate | survival curves, model curves, hazard curves, heatmaps, calibration plots, bubble matrices | **plain title** (states the question) · **how to read** (one sentence) · **takeaway** (generated sentence from live values) · **simpler view** (a table, milestone summary, or simpler variation reachable from the chart) |

Denser analytical views are always offered as a drill-in from a simpler view,
never the reverse.

## C-2 Chart frame

Every chart displays:

- **title** (states the question or metric directly)
- **description** (one line of plain language)
- **axis titles & units** (never unlabeled axes)
- **covered window & as-of timestamp** (relative age for as-of; exact UTC +
  local timestamp in tooltip)
- **time-zone label** whenever time of day or local day boundaries affect
  grouping
- **caveat / capability chips** when any selected platform is excluded
  (`UNSUPPORTED`), data is `PROVISIONAL`, or a proxy is used (always stating
  the affected platforms or row counts)
- **exclusive-signal badge** when a chart is unlocked solely by one platform's
  `exclusiveCapabilities`

## C-3 Multiple series and variables (abstraction)

Named **presentation modes**, chosen automatically by the count of active
series (`N`). A chart declares a mode only where it differs from the default,
marked `[EXCEPTION]` with a reason.

| series count | default mode                                                                                                                                  |
| ------------ | --------------------------------------------------------------------------------------------------------------------------------------------- |
| 1            | `single`: no legend; direct title/badge identifies the platform                                                                               |
| 2–4          | `overlay`: shared plot with compact legend, platform color role **and** a second visual cue (marker shape, dash pattern, or direct end label) |
| 5–8          | `small-multiples` (synchronized panels on shared axes via `layout-panels`) or `top-n-others` preserving selected entities                     |
| 9+           | `top-n-others` or ranked `table`; "Others" expands on request                                                                                 |

Cross-variable rules:

- **Different units** (counts vs percentages, USD vs Connects) -> stacked
  panels on one shared x-axis, **never** dual y-axes (any legacy dual-axis view
  in the prototype is explicitly refactored or marked `[EXCEPTION]` with
  reason).
- **Composition shares (100% stacked)** across multiple platforms -> **always**
  `small-multiples` (one 100% stacked panel per platform) because stacking
  percentages across platforms is mathematically invalid.
- **Same unit, large scale gap** (e.g., Upwork 318/day vs Nafezly 68/day) ->
  offer `index` mode (`value / own_window_mean * 100`) or per-platform panels
  so high-volume platforms never mask smaller platforms.
- **Extensible N:** series lists always come from `platform-registry`; no chart
  hardcodes 3 platforms.

## C-4 Color roles (identical on every chart; resolved per theme)

Charts name **color roles**, never literal color values. Exact values live in
the design system and resolve per active theme (`_context.md`).

| meaning                                          | role          | resolved by                                                                 |
| ------------------------------------------------ | ------------- | --------------------------------------------------------------------------- |
| a platform or category                           | `categorical` | `categorical-color` (`_helpers.md`): stable by entity id, order-independent |
| alarm / abuse / surge / red-ocean / danger       | `alarm`       | `status-color`                                                              |
| caution / provisional / partial / masked / watch | `caution`     | `status-color`                                                              |
| healthy / blue-ocean / verified / protected / ok | `ok`          | `status-color`                                                              |
| baseline / reference / expected / neutral        | `neutral`     | `status-color`                                                              |
| magnitude (heatmaps, intensity tiles)            | `sequential`  | `sequential-ramp`                                                           |

A categorical role never signals status; a status role never identifies a
platform.

## C-5 Data states

Owned exclusively by [`_states.md`](_states.md). Charts map only their
applicable states onto treatments in section 8.

## C-6 Numbers and time

- **Counts:** 0 decimals, locale thousands separators.
- **Rates / percentages:** 1 decimal in tooltips and tables, 0 decimals on
  axes.
- **Currency (USD):** 0 decimals for amounts `>= $100`, 2 decimals below `$100`
  (e.g., daily rate `$33.33/d`).
- **Durations:** humanized with unit (`18 m`, `6.4 h`, `21 d`).
- **Round late:** compute every statistic at full floating-point precision;
  round only at display via `format-value`.
- **Time storage & display:** store strictly UTC; convert per timestamp using
  IANA zone rules (`Africa/Cairo` default, `Asia/Riyadh`, `UTC`), never a fixed
  UTC offset. Axes show absolute dates; relative time is reserved for live
  listing age and as-of stamps.

## C-7 Windows and progressive disclosure

Each chart declares its default window in section 4. Daily-resolution series
cap at 90 days; spans beyond 90 days roll up weekly or monthly. Changing a
window never deletes underlying history.

## C-8 Interaction

Owned exclusively by [`_interactions.md`](_interactions.md). Charts fill only
the concrete slot table for aliases they actually use.

## C-9 State persistence

- **URL (shareable):** scope filters (`platforms`, `zone`, `tier`), timeframe
  (`tab`), measure/layer (`measure`, `scale`), variation (`view`),
  verdict/threshold filters.
- **Local (session):** legend selection (`S`), sidebar collapse, modal state,
  active theme.
- **Precedence:** code defaults -> configuration -> URL parameters ->
  interactive controls.

## C-10 Failure, graceful degradation, and refresh

- **Isolated failure:** a chart that errors fails alone with an inline message;
  sibling charts remain interactive.
- **Graceful capability degradation:**
  - If *some* selected platforms lack a required capability -> omit those
    platforms from the plot, render a `PARTIAL_COVERAGE` / `UNSUPPORTED` banner
    naming each excluded platform and its documented reason.
  - If *all* selected platforms lack a required capability -> replace the plot
    with an `UNSUPPORTED` card naming the reason and offering a one-click
    action to include supported platforms from `platform-registry`.
- **Three-tier cache invalidation:** raw, clean, and view-ready caches
  invalidate independently; recompute only touched days or cohorts.
- **In-place updates:** live refreshes and slider drags update values without
  full-page re-mounts.
- **Staleness indicator:** as-of turns `caution` when older than `STALE_AFTER`
  (`2` ingestion cycles).

## C-11 Outliers: three separate decisions

Any chart sensitive to extreme values must explicitly state:

1. **Detect** (exact rule, e.g., hard sanity bound `> $1,000,000`, `high_risk`
   abuse label, or `P95` cap).
2. **Represent** (how flagged or capped values appear; true value always shown
   in tooltip).
3. **Participate** (included, excluded with surfaced count, or winsorized in
   axes/baselines).

## C-12 Data-handling defaults

Applied unless overridden in a chart file: daily -> weekly beyond 90 days ·
"Others" bucket at 9+ series · tabular export (CSV/JSON) of plotted data always
available · excluded row counts always surfaced to the viewer.

## C-13 Mark vocabulary and drawing rules

Chart section 3 lists only **data-driven** drawables by role name
(`represents · source · drawn when · label`). Hover guides belong to `H`
(`_interactions.md`); data-state visuals belong to section 8 (`_states.md`);
exact pixel sizes, opacities, and colors belong to the design system.

| role                                    | represents                                              | drawing intent                                                   |
| --------------------------------------- | ------------------------------------------------------- | ---------------------------------------------------------------- |
| **data series**                         | observed values of one measure for one entity           | solid line or bar in entity role; point markers at observations  |
| **data-point marker**                   | one observation or milestone                            | hollow = provisional; alarm fill = flagged                       |
| **area fill**                           | magnitude under a series                                | soft fill in series hue, single-series panels only               |
| **expected-value line (baseline)**      | learned normal level (`mu`)                             | dashed, neutral role                                             |
| **control limit (UCL / LCL)**           | alert threshold (`mu + k * spread`)                     | dashed, alarm role                                               |
| **reference line**                      | fixed comparison (`y = x`, 50%, today boundary, median) | thin dashed, neutral role                                        |
| **event window (highlighted interval)** | time span where an alert or regime holds                | translucent full-height band, status role                        |
| **annotation (callout label)**          | short label tied to a mark, band, or milestone          | header strip, margin, or leader line; never over data            |
| **uncertainty band**                    | confidence interval (e.g., Greenwood SE)                | translucent band in series hue                                   |
| **severity band (zone)**                | threshold regions on an axis                            | low-opacity horizontal band labeled at edge                      |
| **cell (tile)**                         | aggregated value for a 2D category pair                 | sequential ramp fill                                             |
| **bubble**                              | 3-variable point `(x, y, size)`                         | translucent circle in categorical role, area proportional to `N` |
| **dumbbell segment**                    | paired before/after or standalone/bundle span           | thin connecting bar with distinct start/end endpoints            |
| **guide (crosshair)**                   | active hover position                                   | owned by `H` (not listed in section 3)                           |

Rules:

- **M1** A baseline or control limit is drawn **only** with the exact series it
  was computed from — never overlay a combined ceiling on unstacked
  per-platform lines.
- **M2** Observed discrete time points use **straight segments**; spline
  smoothing invents intermediate values and can overshoot below zero. Smooth
  curves are allowed **only** for continuous mathematical functions evaluated
  on a dense grid (`model-curve`), marked `[EXCEPTION]`.
- **M3** A `NULL` breaks the line; never interpolate across missing
  observations.
- **M4** Every drawable has a legend entry or direct label; no unnamed
  reference marks.
- **M5** Annotations stay in margins or header strips; rotated labels are
  reserved for axis titles.
- **M6** Z-order (bottom -> top): severity bands -> gridlines -> area fills ->
  baselines / reference lines / control limits -> event windows -> data series
  -> markers -> annotations -> hover guide.
- **M7** Multi-series plots always pair color with a second cue (dash, marker
  shape, or direct label).
- **M8** Axes are linear and zero-based for counts/bars; log or non-linear axes
  require `[EXCEPTION]` with reason.

## C-14 System adaptation

Every chart adapts to: **bidirectional text** (LTR chrome with `dir="auto"` RTL
Arabic titles, skills, and client names via `label-fit`) · **viewport**
(container-width responsive panels via `layout-panels`) · **accessibility**
(dual encoding M7, keyboard navigation, table export fallback) · **motion**
(respect reduced-motion preference; in-place updates) · **themes** (role tokens
ready for light and future dark theme).

## C-15 No dynamic literals

No chart file may specify hardcoded color arrays, fixed tick lists, hardcoded
platform counts, fixed column counts, or fixed truncation lengths. Every
dynamic layout or scale decision calls a contract in
[`_helpers.md`](_helpers.md).
