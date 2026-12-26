---
name: Payday Cycle Effect (Days 1–5 vs Month-End)
page: /admin/timing
kind: aggregate
data-shape: categorical comparison across 3 day-of-month billing periods per platform
interaction: interactive
variations: none
uses: [_inputs/project, _metrics/daily-listed-volume, _helpers/categorical-color, _helpers/domain-fit, _helpers/format-value]
---

# Payday Cycle Effect (Days 1–5 vs Month-End)

## 1. Question & audience

"Do clients post significantly more projects around monthly payday (`Days 1–5`)
compared to mid-month (`Days 6–21`) and month-end (`Days 22–31`)?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** day-of-month billing rhythm, distinct from
day-of-week/hour rhythm (`activity-heatmap`).

## 2. What the viewer sees

|   | meaning                                                                                     | unit / scale                              |
| - | ------------------------------------------------------------------------------------------- | ----------------------------------------- |
| X | 3 billing-period buckets (`Days 1–5 Payday`, `Days 6–21 Mid-Month`, `Days 22–31 Month-End`) | ordered categorical                       |
| Y | average daily posted projects in that period                                                | projects / day, zero-based (`domain-fit`) |

## 3. Marks & layers

| # | drawable (role)                                        | represents                            | source            | drawn when | label                                   |
| - | ------------------------------------------------------ | ------------------------------------- | ----------------- | ---------- | --------------------------------------- |
| 1 | **Period average bars** (data series, grouped columns) | mean `daily-listed-volume` per bucket | `avg_daily_posts` | always     | legend = platform (`categorical-color`) |

## 4. Data it needs

- **Data shape:** categorical period averages · **Grain:**
  `(source_id, month_period)` · **Default span:** last `3` full calendar months
  (`~90d`) · **Freshness:** daily rollup.
- **Clean entities:** `_inputs/project` (`listed_at`, `is_duplicate_of`).
- **View-ready structure:**
  `rows: [{ source_id, period_id, avg_daily_posts, n_days,
  lift_vs_month_end_pct }]`

## 5. Calculation

```text
# Compute daily_listed_volume(P, D, zone) for every complete day D in last 3 full months:
bucket(D) <- "Days 1-5"  IF day_of_month(D) <= 5
          <- "Days 6-21" IF 6 <= day_of_month(D) <= 21
          <- "Days 22-31" OTHERWISE
avg_daily_posts <- mean(daily_listed_volume FOR D IN bucket)
```

## 6. Parameters

| parameter     | value           | reason                                                                                  | tunable |
| ------------- | --------------- | --------------------------------------------------------------------------------------- | ------- |
| `span_months` | `3 full months` | guarantees every period includes multiple full cycles so weekend placement averages out | yes     |

## 7. More than one series or variable

Series entity: `platform` (`C-3` grouped columns for `2–4`, `index` option for
comparing `%` payday lift across different-sized platforms).

## 8. States (concrete)

| state (scope)                          | treatment | what the viewer sees                                                   |
| -------------------------------------- | --------- | ---------------------------------------------------------------------- |
| `LOW_HISTORY` (chart: `< 30d` history) | `warn`    | notice "Fewer than 1 full month observed — payday lift is preliminary" |

## 10. Interaction

| alias | fills                                                                                                            |
| ----- | ---------------------------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, period, avg projects/day (`1` decimal), number of days `n_days`, `%` lift vs month-end |
| `S`   | selectable: platform series                                                                                      |
| `F`   | page filters (`platforms`, `zone`)                                                                               |

- **URL parameters:** `platforms`, `zone`.

## 11. Worked example

`Mostaql`: `Days 1–5` = `138.0/day`, `Days 6–21` = `119.0/day`, `Days 22–31` =
`104.0/day` (`+32.7%` payday lift over month-end). `Nafezly`:
`78.0 / 66.0 / 58.0` (`+34.5%` lift). `Upwork`: `345.0 / 308.0 / 282.0`
(`+22.3%` lift).

## 12. Reading guide

- Regional salary cycles (especially KSA/Egypt/GCC) create a pronounced Day 1–5
  demand wave on Arabic platforms.
- **Does not prove:** month-end projects pay less — filter or inspect
  `economics/posted-gmv` separately.

## 13. Open decisions

- None.
