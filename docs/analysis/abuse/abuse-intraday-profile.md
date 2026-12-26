---
name: 24-Hour Intraday Abuse Arrival Profile
page: /admin/abuse
kind: aggregate
data-shape: cyclic 24-hour average arrival profile per platform
interaction: interactive
variations: none
uses: [_inputs/risk-project, _algorithms/multi-platform-aggregation, _helpers/categorical-color, _helpers/status-color, _helpers/domain-fit, _helpers/format-value]
---

# 24-Hour Intraday Abuse Arrival Profile

## 1. Question & audience

"At what hours of the day (in local time) do automated bot dumps cluster versus
quiet clean marketplace windows?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** cleanly separated from `abuse-flow-surge` (which
tracks calendar-day surges) because this chart averages across a rolling 28-day
window by local hour (`00h..23h`). In the v3.5 UI it is reached via the
`24h Intraday Curve` tab.

## 2. What the viewer sees

|   | meaning                                            | unit / scale                                             |
| - | -------------------------------------------------- | -------------------------------------------------------- |
| X | local hour of day (`00h..23h`) in selected `zone`  | `24` hourly ticks                                        |
| Y | average flagged (`abusive_high`) projects per hour | projects / hour (`1` decimal), zero-based (`domain-fit`) |

## 3. Marks & layers

| # | drawable (role)                                                     | represents                                             | source              | drawn when                                | label                                   |
| - | ------------------------------------------------------------------- | ------------------------------------------------------ | ------------------- | ----------------------------------------- | --------------------------------------- |
| 1 | **Hourly abuse arrival** (data series, straight segments + markers) | rolling `28d` mean flagged projects listed in hour `h` | `avg_flagged_per_h` | always                                    | legend = platform (`categorical-color`) |
| 2 | **Peak dump window** (event window, alarm)                          | contiguous hours `> 1.5x` platform 24h mean            | derived from data   | whenever any hour exceeds `1.5x` mean     | header label `"Elevated Bot Window"`    |
| 3 | **Quiet clean window** (event window, ok)                           | contiguous hours `< 0.5x` platform 24h mean            | derived from data   | whenever any hour falls below `0.5x` mean | header label `"Quiet / Clean Window"`   |

## 4. Data it needs

- **Data shape:** cyclic 24-hour average · **Grain:** `(source_id, local_hour)`
  · **Default span:** last `28` full local days · **Freshness:** daily rollup.
- **Clean entities:** `_inputs/risk-project` (`verdict == abusive_high`,
  `listed_at`).
- **View-ready structure:**
  `rows: [{ source_id, local_hour, avg_flagged_per_h, total_flagged_28d }]`

## 5. Calculation

Converts each `abusive_high` project's `listed_at` to `selected_zone` using
per-timestamp IANA rules (`multi-platform-aggregation.md`), sums per
`(source_id, local_hour)` over `28` days, and divides by `28`.

## 6. Parameters

| parameter          | value                              | reason                                                               | tunable |
| ------------------ | ---------------------------------- | -------------------------------------------------------------------- | ------- |
| `window_days`      | `28 days`                          | `4` full weeks eliminate weekday bias                                | yes     |
| `band_multipliers` | `> 1.5x` elevated · `< 0.5x` quiet | derived dynamically from data (never hardcoded to `01h–04h`, `C-15`) | yes     |

## 7. More than one series or variable

Series entity: `platform` (`C-3` overlay for `2–4`, small multiples for `5+`).

## 8. States (concrete)

| state (scope)                           | treatment | what the viewer sees                                        |
| --------------------------------------- | --------- | ----------------------------------------------------------- |
| `LOW_HISTORY` (chart: `< 14d`)          | `warn`    | caption noting fewer than 2 full weeks averaged             |
| `NO_DATA` (series: zero flagged in 28d) | `none`    | flat zero line with note `"0 flagged listings in last 28d"` |

## 10. Interaction

| alias | fills                                                                                          |
| ----- | ---------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, local hour (`zone`), avg flagged/hour (`1` decimal), total 28d count |
| `S`   | selectable: platform series                                                                    |
| `T`   | tab switch back to `14-Day Surge Flow` (`abuse-flow-surge.md`)                                 |
| `F`   | page filters (`platforms`, `zone`)                                                             |

- **URL parameters:** `platforms`, `zone`, `tab`.

## 11. Worked example

In `Africa/Cairo`, `Mostaql` peaks at `02h` (`5.4` flagged/hr — `2.4x` its
`2.2` hourly mean -> auto-banded elevated) and troughs at `07h` (`0.5`
flagged/hr -> auto-banded quiet).

## 12. Reading guide

- Helps operators schedule moderation sweeps and rate-limit watch windows
  around peak off-hour bot dumps.
- **Does not prove:** a project posted at `02h` is fake — time of day is

  **not** an input to AASE (`aase-abuse-scoring.md`).

## 13. Open decisions

- None.
