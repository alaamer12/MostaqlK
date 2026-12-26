---
name: 6-Month Posted Estimated GMV Comparison
page: /admin/economics
kind: aggregate
data-shape: monthly time series per platform (USD)
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/owner, _inputs/risk-project, _inputs/platform-registry, _metrics/estimated-gmv, _helpers/categorical-color, _helpers/domain-fit, _helpers/format-value]
---

# 6-Month Posted Estimated GMV Comparison

## 1. Question & audience

"How large is monthly posted budget volume (USD) across each platform, and how
much of it turns into realized awarded GMV?" Asked by business leads and
freelancers choosing which market to invest time in.
Literacy tier: **A** (`C-1`).
**Consolidation check:** KPI cards above summarize 30-day Posted GMV, Est.
Awarded GMV, Implied Realization %, and High-Ticket (`$500+`) share; this chart
shows the 6-month trajectory.

## 2. What the viewer sees

|   | meaning                                                | unit / scale                                      |
| - | ------------------------------------------------------ | ------------------------------------------------- |
| X | calendar month (last `6` months, UTC month boundaries) | chronological month labels                        |
| Y | monthly Posted Est. GMV                                | USD (`$k` compact via `format-value`), zero-based |

- Frame (`C-2`): title, description, caveat chip naming excluded `abusive_high`
  fake-budget count + Upwork proxy notice when Upwork is selected.

## 3. Marks & layers

| # | drawable (role)                                       | represents                                   | source           | drawn when | label                                   |
| - | ----------------------------------------------------- | -------------------------------------------- | ---------------- | ---------- | --------------------------------------- |
| 1 | **Monthly Posted GMV** (data series, grouped columns) | sum of clean `budget_point_usd` per platform | `posted_gmv_usd` | always     | legend = platform (`categorical-color`) |

## 4. Data it needs

- **Data shape:** monthly time series · **Grain:** `(source_id, month)` ·

  **Default span:** `6` months · **Freshness:** daily rollup.

- **Clean entities:** `_inputs/project` (`budget_point_usd`, `budget_shape`,
  `listed_at`, `is_duplicate_of`), `_inputs/risk-project` (`verdict`),
  `_inputs/owner` (`hiring_rate_percent` for KPI awarded proxy).
- **View-ready structure:**
  `rows: [{ source_id, month, posted_gmv_usd, awarded_gmv_usd,
  is_awarded_proxy, excluded_abuse_count, excluded_hourly_count }]`

## 5. Calculation

Delegates to `_metrics/estimated-gmv.md`.

- **Outliers (`C-11`):** Detect via `budget_point_usd > $1,000,000` (rule `P4`)
  OR `risk-project.verdict == abusive_high`. Represent: excluded count surfaced
  in frame chip. Participate: excluded from GMV sums so one fake `$10k` bot
  wave cannot inflate GMV.

## 6. Parameters

| parameter     | value      | reason                                                                  | tunable       |
| ------------- | ---------- | ----------------------------------------------------------------------- | ------------- |
| `span_months` | `6 months` | reveals quarterly seasonality and growth without compressing bar widths | yes (`3..12`) |

## 7. More than one series or variable

Series entity: `platform` (`C-3` grouped bars for `2–4`, small multiples or
`index` mode for `5+` or when Upwork's scale dwarfs smaller platforms).

## 8. States (concrete)

| state (scope)                                             | treatment  | what the viewer sees                                                    |
| --------------------------------------------------------- | ---------- | ----------------------------------------------------------------------- |
| `ESTIMATED` (KPI awarded GMV when Upwork selected)        | `warn`     | inline banner explaining Upwork Awarded GMV uses client hire-rate proxy |
| `PROVISIONAL` (unit: current incomplete month)            | `annotate` | hatched bar cap + tooltip "Month in progress (`<days>` elapsed)"        |
| `PARTIAL_COVERAGE` (series: `> 30%` hourly unconvertible) | `warn`     | caveat chip with count of excluded hourly Upwork listings               |

## 10. Interaction

| alias | fills                                                                                                        |
| ----- | ------------------------------------------------------------------------------------------------------------ |
| `H`   | tooltip fields: platform, month, Posted GMV (USD), project count `N`, excluded abuse/hourly counts           |
| `S`   | selectable: platform series                                                                                  |
| `M`   | optional `scale`: `absolute` \| `index` (`100 = 6m mean`) so smaller platforms remain readable beside Upwork |
| `F`   | global `platforms`                                                                                           |

- **URL parameters:** `platforms`, `scale`.

## 11. Worked example

In `Nov`, `Mostaql` had `3,420` clean projects totaling `$154,800` posted
(`$71,200` exact awarded -> `46.0%` realization). Live project `1295093`
(`$1,000.00`, `clean`) contributes `+$1,000` to `Dec` Posted GMV, while bot
case `M-2026-1204` (`$10,000`, `abusive_high`) is excluded
(`excluded_abuse_count += 1`).

## 12. Reading guide

- Use `index` mode when comparing growth rates across platforms of very
  different dollar scale (e.g., Upwork `$520k` vs Nafezly `$68k`).
- **Does not prove:** Posted GMV equals freelancer revenue — always compare
  against Awarded GMV and implied realization %.

## 13. Open decisions

- `O-9`: confirm whether hourly Upwork projects without explicit hours-per-week
  should remain excluded or use a configurable default duration estimator.
