---
name: When projects are posted (24x7 Activity Heatmap)
page: /admin/timing
kind: aggregate
data-shape: cyclic calendar (weekday x 2-hour slot) averaged over rolling 28 days
interaction: interactive
variations: [weekly grid, 24-hour curve]
uses: [_inputs/project, _inputs/platform-registry, _algorithms/multi-platform-aggregation, _helpers/sequential-ramp, _helpers/categorical-color, _helpers/domain-fit, _helpers/layout-panels, _helpers/format-value]
---

# When projects are posted (24x7 Activity Heatmap)

## 1. Question & audience

"On which days of the week and hours of the day do projects peak in volume,
budget, or bidder competition across each platform?" Used by freelancers
scheduling active bidding hours.
Literacy tier: **B** (`C-1`).
**Consolidation check:** the `weekly grid` (Small Multiples) and
`24-hour curve` (Overlay) render the exact same aggregate (the curve averages
across weekdays) -> one chart with two variations, not two charts.

## 2. What the viewer sees

Default variation (`weekly grid`): one `7 x 12` heatmap panel per active
platform (`layout-panels`), sharing one synchronized sequential scale
(`sequential-ramp`).

|            | meaning                                                                    | unit / scale                             |
| ---------- | -------------------------------------------------------------------------- | ---------------------------------------- |
| Rows       | `7` weekdays ordered by configured locale week start                       | `7` rows                                 |
| Columns    | `12` two-hour local slots (`00h, 02h ... 22h`) in selected `zone`          | `12` columns                             |
| Cell color | selected layer (`Posting Volume` / `Median Budget ($)` / `Bidder Density`) | shared `sequential-ramp` capped at `P95` |

- Frame (`C-2`): title, description, IANA `zone` badge,
  `"last 28 days (4 full weeks)"`, as-of.

### Reading aids (tier B, `C-1`)

| slot         | this chart                                                                                                             |
| ------------ | ---------------------------------------------------------------------------------------------------------------------- |
| plain title  | "When projects are posted"                                                                                             |
| how to read  | "Darker tiles mean higher average activity in that weekday and 2-hour slot; hatched tiles have fewer than 5 projects." |
| takeaway     | generated: "Busiest on `<platform>`: `<weekday> <slot>`; quietest: `<weekday> <slot>`."                                |
| simpler view | `24-hour curve` variation (section 9) and tabular CSV export                                                           |

## 3. Marks & layers

| # | drawable (role)                    | represents                                     | source                              | drawn when                             | label                  |
| - | ---------------------------------- | ---------------------------------------------- | ----------------------------------- | -------------------------------------- | ---------------------- |
| 1 | **Heatmap tile** (cell)            | layer value for `(platform, weekday, 2h slot)` | `value`                             | always (states style `TOO_FEW`/`NULL`) | continuous legend (#2) |
| 2 | **Color ramp legend** (annotation) | min to `>= P95` mapping with true max stated   | `domain_min`, `cap_p95`, `true_max` | always                                 | legend strip           |

## 4. Data it needs

- **Data shape:** cyclic `7x12` calendar grid · **Grain:**
  `(source_id, weekday, slot_2h)` · **Default span:** last `28` full local days
  (`4` complete weeks) · **Freshness:** daily rollup.
- **Clean entities:** `_inputs/project` (`listed_at`, `budget_point_usd`,
  `proposal_count`, `is_duplicate_of`), `_inputs/platform-registry`
  (`bidVelocity`).
- **View-ready structure:**
  `panels: [{ source_id, cells: [{ weekday, slot_2h, value | null, n_items,
  state_flags[] }] }]`

## 5. Calculation

Delegates to `_algorithms/multi-platform-aggregation.md` §2C (DST-safe IANA
conversion, `4` equal weekday occurrences over `28d`, `cell-sample >= 5` gate
for `budget` and `density` layers).

- **Outliers (`C-11`):** Detect via `P95` across visible cells. Represent:
  color ramp caps at `P95` (`>= <p95>`); tooltip shows exact unclipped value.
  Participate: true values retained in cell medians.

## 6. Parameters

| parameter     | value     | reason                                                                                                                            | tunable                              |
| ------------- | --------- | --------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------ |
| `window_days` | `28 days` | computed simulation proved `7d` leaves `43.8%` of Nafezly cells `TOO_FEW (<5)`, while `28d` drops sparsity to `6.9%` (`computed`) | yes (`28d` / `56d` multiples of `7`) |

## 7. More than one series or variable

`weekly grid` always uses `small-multiples` (`layout-panels`); `24-hour curve`
uses `overlay` (`categorical-color`) for `2–4` platforms (`C-3`).

## 8. States (concrete)

| state (scope)                                                  | treatment             | what the viewer sees                                                                      |
| -------------------------------------------------------------- | --------------------- | ----------------------------------------------------------------------------------------- |
| `UNSUPPORTED` (layer `density` when Upwork only)               | `replace`             | unsupported card ("Upwork masks exact bid counts") + "Include Supported Platforms" button |
| `UNSUPPORTED` (layer `density`, Upwork + others)               | `hide` + `warn`       | Upwork panel omitted with partial-coverage banner                                         |
| `TOO_FEW` (unit: cell `< 5` projects in `budget` or `density`) | `reduce` + `annotate` | hatched tile; tooltip states "Too few projects (`<n> < 5`)"                               |
| `LOW_HISTORY` (chart: `< 28d` history)                         | `warn`                | banner "Less than 4 full weeks collected — weekday weights may be uneven"                 |
| `ZERO` (unit: `volume` layer cell with `0` posts)              | `none`                | lightest ramp tone (distinct from hatched `TOO_FEW`)                                      |

## 9. Variations

- **`weekly grid` (default):** `7 x 12` heatmap small multiples per platform;
  best for spotting Friday/weekend dips vs weekday peaks.
- **`24-hour curve`:** averages across all `7` weekdays onto a single `24`-hour
  line plot (`00h..23h`, straight segments `M2`) comparing platforms directly
  on one x-axis (e.g., Upwork US-afternoon peak vs Mostaql/Nafezly Cairo/Riyadh
  midday peak). Available whenever `N >= 2` (or as simpler view).

## 10. Interaction

| alias | fills                                                                                                                                                  |
| ----- | ------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `H`   | tooltip fields: platform, weekday, 2-hour slot (with `zone`), layer value, sample `N` · guide: cell highlight (`grid`) or vertical crosshair (`curve`) |
| `M`   | layer options: `volume` (Posting Volume) \| `budget` (Median Budget $) \| `density` (Bidder Density)                                                   |
| `V`   | variations: `multiples` (`weekly grid`) \| `overlay` (`24-hour curve`)                                                                                 |
| `F`   | page filters (`platforms`, `zone`)                                                                                                                     |

- **URL parameters:** `platforms`, `zone`, `measure`, `view`.

## 11. Worked example

In `Africa/Cairo` over `28d`, `Nafezly` (`~1,904` projects) has `93.1%` of its
`84` cells meeting `n >= 5` (`6.9%` hatched in `02h–06h` troughs). `Upwork`
peaks shifted `~5h` later than `Mostaql`/`Nafezly` due to US/EU client
workdays.

## 12. Reading guide

- Switch to `Bidder Density` in `Africa/Cairo` to find hours where good budgets
  post while competing bidders are asleep.
- **Does not prove:** a high-volume hour has a higher win probability — check
  `density` and `budget` layers together.

## 13. Open decisions

- None.
