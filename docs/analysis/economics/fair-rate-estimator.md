---
name: Cross-Platform Fair Price & Daily Rate Estimator
page: /admin/economics
kind: derived
data-shape: interactive parameterized estimate cards per platform
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/project-skill, _inputs/risk-project, _metrics/implied-daily-rate, _algorithms/skill-opportunity-and-fair-rate, _helpers/categorical-color, _helpers/layout-panels, _helpers/format-value]
---

# Cross-Platform Fair Price & Daily Rate Estimator

## 1. Question & audience

"For a given primary skill and delivery duration (`3–45 days`), what is a fair
asking price band on each platform?" Used directly by freelancers preparing
proposals.
Literacy tier: **A** (`C-1`).
**Consolidation check:** interactive calculator producing per-platform
benchmark cards; complements aggregate `posted-gmv`.

## 2. What the viewer sees

One responsive card per active platform (`layout-panels`), updated in place
when the user changes `Primary Skill` or drags `Delivery Window (days)`.
Each card displays: platform badge · median daily rate (`$X/day`) · point
estimate (`$fair_mid`) · fair quoting band (`$low–$high`) · sample size `N`
(and `ESTIMATED` chip if category prior was used).

## 3. Marks & layers

Structured numeric cards (no plotted axes):

| # | drawable (role)                             | represents                                      | source                  | drawn when | label                      |
| - | ------------------------------------------- | ----------------------------------------------- | ----------------------- | ---------- | -------------------------- |
| 1 | **Daily rate pill** (annotation, ok role)   | robust median USD/day for `(platform, skill)`   | `daily_rate`            | always     | `"$<r>/day"`               |
| 2 | **Point estimate & band** (numeric readout) | `daily_rate * days` and robust IQR/bounded band | `fair_mid`, `fair_band` | always     | `"Fair Band: $<lo>–$<hi>"` |

## 4. Data it needs

- **Data shape:** parameterized per-platform summary · **Grain:**
  `(source_id, canonical_skill_id)` · **Default span:** rolling `90 days` ·
  **Freshness:** daily rollup.

- **Clean entities:** `_inputs/project`, `_inputs/project-skill`,
  `_inputs/risk-project`.
- **View-ready structure:**
  `rates: [{ source_id, canonical_skill_id, n_projects, daily_rate_med,
  daily_rate_p25, daily_rate_p75, is_category_fallback }]`

## 5. Calculation

Delegates to `_algorithms/skill-opportunity-and-fair-rate.md` (Median daily
rate over clean `90d` projects excluding `abusive_high`, multiplied by
requested `delivery_days`, bounded by
`[max(P25*D, 0.80*mid), min(P75*D, 1.25*mid)]`).

## 6. Parameters

| parameter       | value                       | reason                                                | tunable           |
| --------------- | --------------------------- | ----------------------------------------------------- | ----------------- |
| `delivery_days` | `3..45 days` (default `14`) | covers sprint tasks through 6-week builds             | yes (live slider) |
| `band_clamp`    | `0.80x .. 1.25x`            | keeps quoting band actionable even on wide-IQR niches | yes               |

## 7. More than one series or variable

One card per active `platform` arranged via `layout-panels`.

## 8. States (concrete)

| state (scope)                                         | treatment  | what the viewer sees                                                    |
| ----------------------------------------------------- | ---------- | ----------------------------------------------------------------------- |
| `ESTIMATED` (series: `< 10` skill rows on a platform) | `annotate` | caution chip "Category fallback (`N=<n>`)"                              |
| `NO_DATA` (series: zero priced rows in category)      | `replace`  | card displays "Insufficient pricing data for `<skill>` on `<platform>`" |

## 10. Interaction

| alias | fills                                                                                                                                                        |
| ----- | ------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `F`   | global `platforms` + local inline controls (`Primary Skill` selector + `Delivery Window` live slider updating DOM in place without re-rendering page charts) |

- **URL parameters:** `platforms`.

## 11. Worked example

For `.NET / Blazor` at `14 days`: `Mostaql` (`$48/d`) -> `$672` (Fair Band
`$538–$840`); `Nafezly` (`$36/d`) -> `$504` (`$403–$630`); `Upwork` (`$115/d`)
-> `$1,610` (`$1,288–$2,013`). Live project `1295093` (`WordPress`, `30d`) sits
at `$33.33/d`, above Mostaql's general WordPress median (`$18/d`) because it
bundles WooCommerce + Android + AI integration.

## 12. Reading guide

- Use the fair band as an anchor when pricing proposals; multi-skill bundles
  justify quoting toward or above the upper bound (`skills/bundle-price-lift`).
- **Does not prove:** linear scaling holds past 45 days (long contracts often
  carry volume discounts).

## 13. Open decisions

- None.
