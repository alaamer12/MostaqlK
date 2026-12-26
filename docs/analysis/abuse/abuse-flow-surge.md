---
name: Abuse Flow & Bot-Wave Surge Curve
page: /admin/abuse
kind: derived
data-shape: daily time series (flagged count or share %) with Poisson-aware Guarded EWMA baseline and control limit
interaction: interactive
variations: none
uses: [_inputs/risk-project, _inputs/platform-registry, _metrics/daily-listed-volume, _algorithms/guarded-ewma, _algorithms/aase-abuse-scoring, _helpers/categorical-color, _helpers/status-color, _helpers/layout-panels, _helpers/domain-fit, _helpers/format-value]
---

# Abuse Flow & Bot-Wave Surge Curve

## 1. Question & audience

"Is flagged abusive inflow normal today, or is a coordinated bot wave underway
on any platform?" Used by operators deciding whether to tighten intake alerts.
Literacy tier: **A** (`C-1`); underlying `z` scores stay in tooltips in plain
language (`+6.4x spread`).
**Consolidation check:** `Count` and `Abuse % Share` are two measures of one
question (`M` switch). The `24h Intraday Curve` tab in the prototype answers a
distinct cyclic question ("what time of day do bots dump?") and has its own
spec (`abuse-intraday-profile.md`).

## 2. What the viewer sees

|   | meaning                                                                                                                 | unit / scale                                                                         |
| - | ----------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------ |
| X | local calendar day in selected `zone`, oldest -> newest                                                                 | `14` days shown by default (detector warms up on prior `30d` hidden prefix)          |
| Y | flagged projects (`verdict == abusive_high`) per day (**Count**) or `100 * flagged / daily_listed_volume` (**Share %**) | whole counts or `%` (`1` decimal in tooltip, `0` on axis), zero-based (`domain-fit`) |

- Frame (`C-2`): title, description, method chip
  `"Guarded EWMA · Anti-Poisoning Baseline"`, capability-aware re-normalization
  banner when Upwork is selected, generated takeaway
  (`"<n> surge days detected: <dates>, peak +<z>σ"` or
  `"Within normal range"`), as-of.

## 3. Marks & layers

**Rule `M1` enforcement:** when multiple platforms are selected, render **one
panel per platform** plus an optional `"All Selected"` summary panel via
`layout-panels`, so **every** baseline (`mu`) and alert ceiling
(`mu + 2.5*sigma`) is computed strictly from the exact series in its own panel.

| # | drawable (role)                                                 | represents                                          | source     | drawn when              | label                                        |
| - | --------------------------------------------------------------- | --------------------------------------------------- | ---------- | ----------------------- | -------------------------------------------- |
| 1 | **Flagged inflow** (data series, straight segments + markers)   | daily count or `%` share of `abusive_high` projects | `value`    | always                  | panel title = platform (`categorical-color`) |
| 2 | **Guarded baseline `mu`** (expected-value line, dashed neutral) | normal level with alert days winsorized out         | `baseline` | after warm-up (`>= 5d`) | legend `"Guarded EWMA Baseline (μ)"`         |
| 3 | **Surge alert ceiling** (control limit, dashed alarm)           | `mu + 2.5 * spread`                                 | `ceiling`  | after warm-up (`>= 5d`) | legend `"Surge Alert Ceiling (μ + 2.5σ)"`    |
| 4 | **Surge run highlight** (event window, alarm)                   | consecutive days with `alert == true`               | `alert`    | any alert day in span   | header tag `"Bot Wave Surge (+2.5σ)"`        |

- `[EXCEPTION]` Legacy prototype overlaid a combined surge ceiling onto
  unstacked per-platform curves and used curved splines; this spec enforces
  `M1` (per-panel baselines) and `M2` (straight segments between daily
  observations).

## 4. Data it needs

- **Data shape:** daily series + learned control limits · **Grain:**
  `(source_id, local_day)` · **Default span:** `14` displayed days (fed by `44`
  days total for `30d` EWMA warm-up) · **Freshness:** hourly rollup.
- **Clean entities:** `_inputs/risk-project` (`verdict`, `scored_at`, rule `R1`
  48h maturity & rule `R3` stale exclusion), `_metrics/daily-listed-volume`.
- **View-ready structure:**
  `panels: [{ source_id, days: [{ local_day, flagged, listed, value, baseline,
  ceiling, z, alert, is_provisional }] }]`

## 5. Calculation

Delegates directly to `_algorithms/guarded-ewma.md` (Poisson-aware count floor
`max(1.8, sqrt(mu))` in `count` mode; `0.8 pp` floor in `pct` mode). Excludes
`stale_benchmark` from `flagged` (rule `R3`).

- **Outliers (`C-11`):** Detect via `z > 2.5`. Represent: alarm marker + event
  window band. Participate: winsorized (`min(x, mu + 1.5*spread)`) at `0.05`
  weight with variance frozen so sustained waves never poison `mu`.

## 6. Parameters

| parameter               | value                    | reason                                                       | tunable |
| ----------------------- | ------------------------ | ------------------------------------------------------------ | ------- |
| `display_window_days`   | `14 days`                | matches Market Pulse cadence; EWMA uses `30d` prior warm-up  | yes     |
| `flagged_verdict_scope` | `abusive_high` (`>= 65`) | isolates high-confidence abuse from watch-list noise (`O-6`) | yes     |

## 7. More than one series or variable

`[EXCEPTION]` Overrides `C-3` overlay default for `2–4` platforms: uses
`small-multiples` (`layout-panels`) so each platform carries its own
`M1`-compliant baseline and ceiling without visual clutter or cross-series
mismatch.

## 8. States (concrete)

| state (scope)                                                   | treatment  | what the viewer sees                                                          |
| --------------------------------------------------------------- | ---------- | ----------------------------------------------------------------------------- |
| `PROVISIONAL` (unit: latest `2` days `< 48h` mature, rule `R1`) | `annotate` | hollow markers + tooltip "Provisional — silence hazard still maturing (<48h)" |
| `LOW_HISTORY` (series: `5..29` days)                            | `warn`     | banner "Baseline still warming up (`<n>/30` days)"                            |
| `LOW_HISTORY` (series: `< 5` days)                              | `reduce`   | raw inflow drawn; baseline & ceiling withheld                                 |
| `PARTIAL_COVERAGE` (series: Upwork `72%` signal confidence)     | `warn`     | inline banner noting `s_ghost` excluded via weight re-normalization           |
| `TOO_FEW` (unit: `pct` mode day `< 20` listed)                  | `reduce`   | break in `%` line (`M3`); tooltip notes denominator `< 20`                    |

## 10. Interaction

| alias | fills                                                                                                                                                |
| ----- | ---------------------------------------------------------------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, date, flagged count, total listed, abuse `%`, baseline `mu`, ceiling, plain-language deviation (`+x.xσ`), provisional note |
| `M`   | options: `count` (Flagged Count) \| `pct` (Abuse % Share)                                                                                            |
| `T`   | prototype switches to `abuse-intraday-profile` (`24h` tab)                                                                                           |
| `F`   | page filters (`platforms`, `zone`)                                                                                                                   |

- **URL parameters:** `platforms`, `zone`, `measure`, `tab`.

## 11. Worked example

`Mostaql` 14d counts (`[9, 10, 8, 11, 9, 10, 9, 11, 34, 42, 39, 14, 11, 10]`):
Poisson-aware Guarded EWMA holds baseline near `~9.6`, flags `Dec 02–04`
(`34, 42, 39`, peak `Z > +6.0σ`), keeps baseline drift `< +1.0` across the
3-day wave, and returns immediately to normal on `Dec 05–07` (`14, 11, 10`).

## 12. Reading guide

- Always check **Abuse % Share** when a surge triggers: if both Count and Share
  jump together, it is a true bot wave; if only Count rose alongside a payday
  traffic spike, Share stays flat.
- **Does not prove:** every flagged project is malicious — inspect individual
  entries in `abuse-archetypes` / Audit Queue.

## 13. Open decisions

- `O-6`: confirm whether `suspicious_watch` (`45–64.9`) should stay excluded or
  become an optional secondary toggle on this chart.
