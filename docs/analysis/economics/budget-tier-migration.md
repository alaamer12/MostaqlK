---
name: Longitudinal Budget Tier Migration (100% Stacked)
page: /admin/economics
kind: aggregate
data-shape: monthly composition shares (100% stacked) per platform
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/risk-project, _helpers/status-color, _helpers/layout-panels, _helpers/format-value]
---

# Longitudinal Budget Tier Migration (100% Stacked)

## 1. Question & audience

"Is each marketplace shifting up-market toward higher-ticket projects
(`$250+`), or commoditizing into micro-budgets (`<$50`)?" Asked by freelancers
and platform strategists.
Literacy tier: **A** (`C-1`).
**Consolidation check:** measures budget *mix* (shares), independent of total
dollar volume (`posted-gmv`).

## 2. What the viewer sees

One synchronized `100%` stacked area panel **per selected platform** via
`layout-panels`.

|   | meaning                                                                                   | unit / scale               |
| - | ----------------------------------------------------------------------------------------- | -------------------------- |
| X | calendar month (last `6` months)                                                          | chronological month labels |
| Y | share of monthly projects in each budget bracket (`<$50`, `$50–100`, `$100–250`, `$250+`) | `0–100%`, exact sum `100%` |

- Frame (`C-2`): title, description, badge `"Small Multiples (<N>)"` when
  `N >= 2`, as-of.

## 3. Marks & layers

| # | drawable (role)                                                                             | represents                                                          | source           | drawn when                  | label                                                 |
| - | ------------------------------------------------------------------------------------------- | ------------------------------------------------------------------- | ---------------- | --------------------------- | ----------------------------------------------------- |
| 1 | **4 budget bracket bands** (data series, 100% stacked area in ordered sequential intensity) | monthly share of projects in `<$50`, `$50–100`, `$100–250`, `$250+` | `tier_share_pct` | always (per platform panel) | legend = 4 ordered bracket labels (`sequential-ramp`) |

- `[EXCEPTION]` Always renders as `small-multiples` when `N >= 2` (overrides
  `C-3` overlay default) because overlaying or summing `100%` stacks across
  multiple platforms is mathematically invalid.

## 4. Data it needs

- **Data shape:** monthly composition shares · **Grain:**
  `(source_id, month, budget_bracket)` · **Default span:** `6` months ·
  **Freshness:** daily rollup.

- **Clean entities:** `_inputs/project` (`budget_point_usd`, `listed_at`,
  `is_duplicate_of`), `_inputs/risk-project` (`verdict`).
- **View-ready structure:**
  `panels: [{ source_id, months: [{ month, n_total, pct_lt_50, pct_50_100,
  pct_100_250, pct_250_plus }] }]`

## 5. Calculation

```text
FOR EACH (source_id, month):
    eligible <- non-duplicate projects with budget_point_usd IS NOT NULL AND verdict != abusive_high
    bucket into [<50, [50,100), [100,250), >=250]
    pct_b <- 100 * count(b) / count(eligible)
```

## 6. Parameters

| parameter      | value                           | reason                                                         | tunable |
| -------------- | ------------------------------- | -------------------------------------------------------------- | ------- |
| `brackets_usd` | `<50 · 50–100 · 100–250 · 250+` | matches Arabic/global freelance pricing tiers observed in v3.5 | yes     |

## 7. More than one series or variable

Each panel is one `platform` (laid out by `layout-panels`). Within each panel,
4 ordered budget tiers use monotonic intensity (`sequential-ramp`).

## 8. States (concrete)

| state (scope)                                     | treatment  | what the viewer sees                            |
| ------------------------------------------------- | ---------- | ----------------------------------------------- |
| `LOW_VOLUME` (unit: month `< 20` priced projects) | `annotate` | tooltip warning "Thin monthly sample (`N=<n>`)" |
| `PROVISIONAL` (unit: current month)               | `annotate` | edge marker "Month in progress"                 |

## 10. Interaction

| alias | fills                                                                                              |
| ----- | -------------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, month, all 4 bracket percentages (`1` decimal) and raw counts, total `N` |
| `F`   | global `platforms`                                                                                 |

- **URL parameters:** `platforms`.

## 11. Worked example

In `Nov` on `Mostaql`, `<$50` = `27.0%`, `$50–100` = `24.0%`, `$100–250` =
`23.0%`, `$250+` = `26.0%` (up from `19.0%` in `Jun`, showing `+7.0pp`
up-market shift). On `Upwork`, `$250+` = `43.0%`.

## 12. Reading guide

- Compare the top (`$250+`) and bottom (`<$50`) bands across panels to spot
  which platform is moving up-market fastest.
- **Does not prove:** a growing `$250+` share does not mean total project count
  grew if micro-projects declined; check `posted-gmv` alongside.

## 13. Open decisions

- None.
