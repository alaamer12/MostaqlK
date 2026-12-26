---
name: Seriousness Score Distribution (0–100)
page: /admin/scoring
kind: aggregate
data-shape: histogram of active open projects across 6 score buckets per platform
interaction: interactive
variations: none
uses: [_inputs/project, _algorithms/opportunity-sniper-scoring, _helpers/categorical-color, _helpers/domain-fit, _helpers/format-value]
---

# Seriousness Score Distribution (0–100)

## 1. Question & audience

"Across all currently open projects on each platform, what is the shape of
opportunity quality — mostly low-quality noise or healthy `76+` opportunities?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** shows the full score population (`0..100`) behind the
filtered top slice in `sniper-queue`.

## 2. What the viewer sees

|   | meaning                                                                          | unit / scale                            |
| - | -------------------------------------------------------------------------------- | --------------------------------------- |
| X | 6 composite score buckets (`0–20`, `21–40`, `41–60`, `61–75`, `76–88`, `89–100`) | ordered score intervals                 |
| Y | count of currently open projects in each bucket                                  | whole counts, zero-based (`domain-fit`) |

## 3. Marks & layers

| # | drawable (role)                                      | represents                                  | source      | drawn when | label                                   |
| - | ---------------------------------------------------- | ------------------------------------------- | ----------- | ---------- | --------------------------------------- |
| 1 | **Score bucket bars** (data series, grouped columns) | open project count per `(platform, bucket)` | `n_open`    | always     | legend = platform (`categorical-color`) |
| 2 | **Active Min Score marker** (reference line)         | current `min_score` slider cutoff           | `min_score` | always     | edge tag "Queue cutoff (`<min_score>`)" |

## 4. Data it needs

- **Data shape:** binned distribution · **Grain:** `(source_id, score_bucket)`
  · **Default span:** currently open projects · **Freshness:** live rollup.
- **Clean entities:** `_inputs/project`, output of
  `_algorithms/opportunity-sniper-scoring`.
- **View-ready structure:**
  `rows: [{ source_id, bucket_label, n_open, pct_of_platform }]`

## 5. Calculation

Bins all currently open non-duplicate projects (excluding `abusive_high`) by
composite Sniper score into the 6 fixed buckets.

## 6. Parameters

| parameter | value                                           | reason                                                | tunable |
| --------- | ----------------------------------------------- | ----------------------------------------------------- | ------- |
| `buckets` | `0–20 · 21–40 · 41–60 · 61–75 · 76–88 · 89–100` | finer resolution in the actionable `61..100` top tail | yes     |

## 7. More than one series or variable

Series entity: `platform` (`C-3` grouped columns for `2–4`, `index` or
`% share` toggle when comparing large vs small platforms).

## 8. States (concrete)

| state (scope)     | treatment | what the viewer sees                                  |
| ----------------- | --------- | ----------------------------------------------------- |
| `NO_DATA` (chart) | `replace` | empty card "Scoring models awaiting baseline cohorts" |

## 10. Interaction

| alias | fills                                                                                         |
| ----- | --------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, score bucket, open project count, `%` of platform's open pool       |
| `S`   | selectable: platform series                                                                   |
| `F`   | global `platforms` (ignores `min_score` filter so full distribution stays visible as context) |

- **URL parameters:** `platforms`.

## 11. Worked example

`Mostaql` open pool (`650` projects): `42, 86, 148, 192, 124, 58` across the 6
buckets (`28.0%` sit in `76–100`).

## 12. Reading guide

- Check how many projects lie to the right of your `Min Score` cutoff to
  calibrate your daily bidding capacity.
- **Does not prove:** a rightward skew means the model is accurate — verify
  calibration in `fill-calibration`.

## 13. Open decisions

- None.
