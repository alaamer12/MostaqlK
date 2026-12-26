---
name: Empirical Fill Probability Calibration
page: /admin/scoring
kind: derived
data-shape: reliability diagram (predicted fill probability vs realized 21-day fill rate)
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/status-log, _inputs/platform-registry, _metrics/matured-fill-rate, _algorithms/opportunity-sniper-scoring, _helpers/categorical-color, _helpers/status-color, _helpers/format-value]
---

# Empirical Fill Probability Calibration

## 1. Question & audience

"When Sniper says a project has a `70%` chance of hiring, do roughly `70%` of
those projects actually get awarded within 21 days?" Used by operators to audit
model honesty.
Literacy tier: **B** (`C-1`).
**Consolidation check:** diagnostic reliability curve; unique verification role
on the Scoring page.

## 2. What the viewer sees

|   | meaning                                                                            | unit / scale         |
| - | ---------------------------------------------------------------------------------- | -------------------- |
| X | predicted fill probability bin midpoint (`10%`, `25%`, `40%`, `55%`, `70%`, `85%`) | `0–100%` linear      |
| Y | realized 21-day matured fill rate (%)                                              | `0–100%`, zero-based |

### Reading aids (tier B, `C-1`)

| slot         | this chart                                                                                                                  |
| ------------ | --------------------------------------------------------------------------------------------------------------------------- |
| plain title  | "Are our fill-probability predictions accurate?"                                                                            |
| how to read  | "Points close to the diagonal dashed line mean predictions match reality; below the line means the model is overconfident." |
| takeaway     | generated: "`<platform>` calibration error (ECE): `<ece>pp` across `<N>` matured projects."                                 |
| simpler view | calibration bin table (`bin x platform`: predicted %, realized %, shrunk %, `N`)                                            |

## 3. Marks & layers

| # | drawable (role)                                                    | represents                     | source         | drawn when                        | label                                                    |
| - | ------------------------------------------------------------------ | ------------------------------ | -------------- | --------------------------------- | -------------------------------------------------------- |
| 1 | **Ideal calibration diagonal** (reference line, dashed neutral)    | perfect calibration (`y = x`)  | identity line  | always                            | legend `"Ideal (y = x)"`                                 |
| 2 | **Realized fill curve** (data series, straight segments + markers) | realized 21d fill rate per bin | `realized_pct` | platform has `calibration = true` | legend = `"<platform> Realized %"` (`categorical-color`) |

## 4. Data it needs

- **Data shape:** binned reliability curve · **Grain:** `(source_id, pred_bin)`
  · **Default span:** matured cohort `listed_at` in `[now - 81d .. now - 21d]`
  (`60d` matured) · **Freshness:** daily rollup.
- **Clean entities:** `_inputs/project`, `_inputs/status-log`,
  `_inputs/platform-registry` (`calibration`).
- **View-ready structure:**
  `rows: [{ source_id, bin_mid_pct, n_bin, realized_pct, shrunk_pct,
  ece_platform_pp }]`

## 5. Calculation

Delegates to `_algorithms/opportunity-sniper-scoring.md` §3
(`calibration-bin >= 30`, Beta-Binomial `m = 20` diagnostic shrinkage, `ECE`
tripwire `> 8.0pp`).

## 6. Parameters

| parameter      | value    | reason                                            | tunable |
| -------------- | -------- | ------------------------------------------------- | ------- |
| `ece_alert_pp` | `8.0 pp` | signals material scoring weight drift (`assumed`) | yes     |

## 7. More than one series or variable

Series entity: `platform` (`C-3` overlay for `2–4` supported platforms).
Platforms with `calibration = false` (Upwork) are excluded.

## 8. States (concrete)

| state (scope)                                   | treatment       | what the viewer sees                                                                                             |
| ----------------------------------------------- | --------------- | ---------------------------------------------------------------------------------------------------------------- |
| `UNSUPPORTED` (all selected, e.g., Upwork only) | `replace`       | unsupported card ("Empirical calibration requires public award outcomes") + "Include Supported Platforms" button |
| `UNSUPPORTED` (subset)                          | `hide` + `warn` | Upwork omitted with partial-coverage banner                                                                      |
| `TOO_FEW` (unit: bin `< 30` matured projects)   | `annotate`      | hollow marker + tooltip showing shrunk estimate alongside raw `N`                                                |

## 10. Interaction

| alias | fills                                                                                                         |
| ----- | ------------------------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, predicted bin, realized `%`, shrunk `%`, error (`realized - pred`), matured bin `N` |
| `S`   | selectable: platform curves (`Ideal y=x` non-hideable)                                                        |
| `F`   | global `platforms`                                                                                            |

- **URL parameters:** `platforms`.

## 11. Worked example

`Mostaql` across the 6 bins (`10, 25, 40, 55, 70, 85%`): realized =
`10.8, 24.4, 41.2, 54.6, 69.4, 83.2%` (max deviation `1.8pp`, well within the
`8.0pp` ECE tripwire).

## 12. Reading guide

- Trust Sniper `Fill Prob` values when the curve hugs the diagonal; if a
  platform drifts systematically above or below, re-calibrate its weights.
- **Does not prove:** calibration on `Mostaql` transfers to `Upwork` (Upwork
  lacks observed awards).

## 13. Open decisions

- `O-4`: requires `status-log` award outcomes to compute realized fill rates on
  live data.
