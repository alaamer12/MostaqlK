---
name: Log-Space Economic Rate Shock Curve (S_eco)
page: /admin/abuse
kind: model-curve
data-shape: continuous logistic function evaluated over a log grid of USD/day rates per platform
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/risk-project, _metrics/implied-daily-rate, _algorithms/robust-log-shock, _helpers/categorical-color, _helpers/status-color, _helpers/nice-ticks, _helpers/format-value]
---

# Log-Space Economic Rate Shock Curve (`S_eco`)

## 1. Question & audience

"At what implied daily budget (`USD/day`) does asking price alone become
economically implausible on Mostaql vs Nafezly vs Upwork?" Used by analysts
auditing AASE calibration and learning why high-rate listings scored high.
Literacy tier: **B** (`C-1`).
**Consolidation check:** explains Component 1 (`34%` weight) of AASE; paired
alongside `silence-hazard-curve` (Component 2) in the Mathematical Mechanics
zone.

## 2. What the viewer sees

|   | meaning                                                 | unit / scale                                                                                                                                    |
| - | ------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------- |
| X | implied daily rate (`budget_point_usd / delivery_days`) | `[EXCEPTION]` **log scale** (`USD/day`, ticks via `nice-ticks`, e.g., `$15..$2,500/d`) so equal multiples of the median span equal width (`M8`) |
| Y | economic shock score `S_eco`                            | `0–100%`, zero-based                                                                                                                            |

### Reading aids (tier B, `C-1`)

| slot         | this chart                                                                                                                           |
| ------------ | ------------------------------------------------------------------------------------------------------------------------------------ |
| plain title  | "How daily rate alone raises suspicion"                                                                                              |
| how to read  | "Moving right multiplies the daily budget; higher on the curve means the asking rate is far above what is typical on that platform." |
| takeaway     | generated: "Typical on `<platform>` is `$<med>/d`; daily rate alone crosses `50%` shock at `$<r50>/d`."                              |
| simpler view | benchmark reference table under the curve (platform median, `50%` shock rate, `90%` shock rate, marked real cases)                   |

## 3. Marks & layers

| # | drawable (role)                                                                                 | represents                                                                                        | source                         | drawn when            | label                                                        |
| - | ----------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------- | ------------------------------ | --------------------- | ------------------------------------------------------------ |
| 1 | **Shock curve `S_eco(r)`** (data series, `[EXCEPTION]` smooth curve on dense log grid per `M2`) | logistic shock function for each platform's learned `(med_rate, log_mad)`                         | `_algorithms/robust-log-shock` | always                | legend = `"<platform> (med $<med>/d)"` (`categorical-color`) |
| 2 | **Platform median tick** (reference line, short)                                                | learned 30d median daily rate                                                                     | `med_rate`                     | always per platform   | tooltip / axis tick                                          |
| 3 | **Benchmark callouts** (reference line + annotation)                                            | real reference listings (e.g., live `1295093` `$33.3/d`, `Case 3` `$55.6/d`, `Case 2` `$2,500/d`) | selected audit rows            | when present in scope | header strip tags (`ok` / `alarm`)                           |

## 4. Data it needs

- **Data shape:** function over dense log grid · **Grain:**
  `(source_id, grid_point)` · **Default span:** parameters learned from rolling
  `30 days` · **Freshness:** daily parameter refresh.
- **Clean entities:** `_inputs/project` (`implied_daily_rate_usd`),
  `_inputs/risk-project` (for excluding `abusive_high` from baseline).
- **View-ready structure:**
  `curves: [{ source_id, med_rate, log_mad, is_estimated, pool_n, points: [{
  rate_usd, s_eco_pct }] }]`

## 5. Calculation

Delegates to `_algorithms/robust-log-shock.md`, evaluated across `60`
log-spaced points spanning `[min(15, 0.3 * min_med), max(2500, 30 * max_med)]`
via `domain-fit` and `nice-ticks`.

## 6. Parameters

Algorithm-owned (`k = 1.5`, `z0 = 1.8`, `default_log_mad = 0.65`,
`baseline-pool = 200`); chart-level parameter: `grid_points = 60` (dense smooth
evaluation).

## 7. More than one series or variable

Series entity: `platform` (`C-3` overlay for `2–4`, small multiples for `5+`).

## 8. States (concrete)

| state (scope)                                            | treatment  | what the viewer sees                                                     |
| -------------------------------------------------------- | ---------- | ------------------------------------------------------------------------ |
| `ESTIMATED` (series: `< 200` clean projects in 30d pool) | `annotate` | dashed curve + tooltip "Using default platform baseline (`N=<n> < 200`)" |

## 10. Interaction

| alias | fills                                                                                                      |
| ----- | ---------------------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, daily rate (`USD/d`), `z_rate` (`+x.xxσ`), `S_eco %`, platform median & `pool_n` |
| `S`   | selectable: platform curves                                                                                |
| `F`   | global `platforms`                                                                                         |

- **URL parameters:** `platforms`.

## 11. Worked example

With `Mostaql med = $42/d, log_mad = 0.65` (`spread = 0.9637`):

- Live project `1295093` (`$33.33/d`): `z = -0.24σ`, `S_eco = 4.5%` (safe).
- `Case 3` (`M-2026-1129`, `$55.6/d`): `z = +0.29σ`, `S_eco = 9.4%` (base rate
  safe; budget-ratio branch raises `S_eco` only on unverified `<14d` accounts,
  then specificity shield `0.58x` protects it).
- `Case 2` (`M-2026-1204`, `$2,500/d`): `z = +4.24σ`, `S_eco = 97.5%`.

On `Upwork` (`med = $105/d`), `$2,500/d` is `z = +3.29σ`, `S_eco = 90.3%`.

## 12. Reading guide

- Notice that the exact same `$500/day` rate is extreme on `Nafezly`
  (`med $30/d`), elevated on `Mostaql` (`$42/d`), and near-normal on `Upwork`
  (`$105/d`).
- **Does not prove:** a high `S_eco` alone flags a project as abusive —
  high-specificity legitimate enterprise projects are protected by AASE's
  `0.58x` shield.

## 13. Open decisions

- None.
