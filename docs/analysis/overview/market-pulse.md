---
name: 14-Day Market Pulse
page: /admin/overview
kind: aggregate
data-shape: daily time series, one point per local day per platform
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/platform-registry, _inputs/pipeline-telemetry, _metrics/daily-listed-volume, _metrics/same-day-award-rate, _metrics/matured-fill-rate, _algorithms/multi-platform-aggregation, _helpers/categorical-color, _helpers/status-color, _helpers/domain-fit, _helpers/label-fit, _helpers/format-value]
---

# 14-Day Market Pulse

## 1. Question & audience

"Is marketplace posting activity speeding up or slowing down across our tracked
platforms, and how fast are new projects being awarded?" Asked daily by
operators and agency leads.
Literacy tier: **A** (`C-1`).
**Consolidation check:** the 4 headline KPIs (24h Discovered, 21d Matured Fill
Rate, Median Time-to-Hire, Pipeline Throughput) sit in the top summary strip;
this chart owns the 14-day trend. In single-platform mode, daily volume and
same-day award rate share one x-axis across two stacked panels (never dual
y-axes, `C-3`).

## 2. What the viewer sees

**Single-platform mode (`awardOutcomes = true`):** two stacked panels sharing
one local-day x-axis.

|                 | meaning                                                                                                  | unit / scale                                                            |
| --------------- | -------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------- |
| X (shared)      | local calendar day in selected `zone`, oldest left -> newest right; final slot labelled "today (so far)" | 14 consecutive local days (`nice-ticks`)                                |
| Y, top panel    | projects first listed on day D (`listed`) and awards occurring on day D (`awards`)                       | whole counts, zero-based (`domain-fit`)                                 |
| Y, bottom panel | share of day D's listed projects awarded within `24h` (`same_day_pct`)                                   | `0..100%`, padded domain (`domain-fit`, never clipped to a fixed range) |

**Multi-platform mode (`N >= 2`):** single panel comparing all active platforms
by switched measure (`Daily Posted Volume` or `Same-Day Award Rate %`), with
optional `scale = index` toggle (`_algorithms/multi-platform-aggregation.md`).

- Frame (`C-2`): title "14-Day Market Pulse", description, selected `zone`
  label, as-of timestamp, caveat chip when any selected platform lacks
  `awardOutcomes`.
- Number formats: `C-6` via `format-value`.

## 3. Marks & layers

| # | drawable (role)                                                                                  | represents                              | source         | drawn when                                                                                           | label                                        |
| - | ------------------------------------------------------------------------------------------------ | --------------------------------------- | -------------- | ---------------------------------------------------------------------------------------------------- | -------------------------------------------- |
| 1 | **Posted projects** (data series, columns in single mode / straight-segment lines in multi mode) | `daily-listed-volume` per platform      | `listed`       | always (or `measure = volume`)                                                                       | legend = platform name (`categorical-color`) |
| 2 | **Awards occurring** (data series, narrower columns)                                             | awards with `awarded_at` on local day D | `awards`       | single mode AND `awardOutcomes = true`                                                               | legend "Awards occurring" (`neutral` role)   |
| 3 | **Same-day award rate** (data series, line + markers)                                            | `same-day-award-rate`                   | `same_day_pct` | single mode lower panel OR multi mode `measure = award_rate` (platforms with `awardOutcomes = true`) | legend "Same-day award %"                    |
| 4 | **Today boundary** (reference line + annotation)                                                 | start of incomplete current local day   | calendar       | always                                                                                               | tag "today"                                  |
| 5 | **Weekend band** (event window, neutral)                                                         | locale weekend days                     | calendar       | always                                                                                               | header label "weekend"                       |

- `[EXCEPTION]` Legacy prototype showed counts + percent on dual y-axes in
  single mode; this spec enforces stacked panels per `C-3` and straight
  segments between daily observations per `M2`.

## 4. Data it needs

- **Data shape:** daily time series · **Grain:** `(source_id, local_day)` ·

  **Default span:** last `14` local days · **Freshness:** rolling live
  ingestion.
- **Clean entities:** `_inputs/project` (`source_id`, `listed_at`,
  `awarded_at`, `is_duplicate_of`), `_inputs/platform-registry`
  (`awardOutcomes`).
- **View-ready structure:**
  `rows: [{ source_id, local_day, listed, awards | null, same_day_pct | null,
  is_provisional, state_flags[] }]`

## 5. Calculation

```text
FOR EACH active platform P and each local day D in [today - 13d .. today]:
    listed <- daily_listed_volume(P, D, zone)
    IF P.capabilities.awardOutcomes:
        awards       <- count(project WHERE source_id=P AND is_duplicate_of IS NULL AND local_date(awarded_at, zone)=D)
        same_day_pct <- same_day_award_rate(P, D, zone)
    ELSE:
        awards <- NULL ; same_day_pct <- NULL
IF multi_mode AND scale == index:
    replace plotted values with equal-weight index via multi-platform-aggregation
```

## 6. Parameters

| parameter           | value     | reason                                                     | tunable           |
| ------------------- | --------- | ---------------------------------------------------------- | ----------------- |
| `default_span_days` | `14 days` | captures two full weekly cycles for weekday/weekend rhythm | yes (`7d`..`90d`) |

## 7. More than one series or variable

Series entity: `platform` (`platform-registry`). Follows `C-3` (`single` ->
`overlay` for `2–4` -> `small-multiples` for `5–8` -> `top-n-others` for `9+`).
Colors and secondary cues from `categorical-color`; panel reflow from
`layout-panels`.

## 8. States (concrete)

| state (scope)                                             | treatment       | what the viewer sees                                                                                 |
| --------------------------------------------------------- | --------------- | ---------------------------------------------------------------------------------------------------- |
| `NO_DATA` (chart)                                         | `replace`       | empty card "No market data recorded yet" with link to `/admin/telemetry`                             |
| `LOW_HISTORY` (chart)                                     | `warn`          | caption "Showing `<n>` of 14 days available"                                                         |
| `UNSUPPORTED` (series: Upwork on `award_rate` / awards)   | `hide` + `warn` | Upwork omitted from award panel/series; inline warning banner naming Upwork's public feed limitation |
| `TOO_FEW` (unit: day `< 20` listings)                     | `reduce`        | `same_day_pct` point broken (`M3`); tooltip states "Too few listings (`<n> < 20`) to compute rate"   |
| `PROVISIONAL` (unit: today & yesterday on `same_day_pct`) | `annotate`      | hollow marker + tooltip "Provisional — 24h window still open"                                        |
| `NULL` (unit: collector outage day)                       | `reduce`        | gap in line (`M3`), never plotted as zero                                                            |

## 10. Interaction

| alias | fills                                                                                                                                                                                                |
| ----- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, local date, listed count, awards count (if supported), same-day award % (`1` decimal), provisional/unsupported notes · guide: cross-panel vertical hairline in single mode |
| `S`   | selectable: platform series (`awards` / `today` reference non-toggleable)                                                                                                                            |
| `M`   | options (multi mode): `volume` (Daily Posted Volume) \| `award_rate` (Same-Day Award Rate %) · `scale`: `absolute` \| `index`                                                                        |
| `F`   | page filters (`overview/index.md`)                                                                                                                                                                   |
| `C`   | Operational Alert cards below chart navigate to diagnostic pages (see Redirections)                                                                                                                  |

- **URL parameters:** `platforms`, `zone`, `measure`, `scale`.

### Redirections (Operational Alerts companion strip)

- **Trigger:** click alert action button (`Open Abusing Projects`,
  `Inspect Telemetry`, `View Client Signal`, `Open Parity Report`).
- **Destination routes:** `/admin/abuse`, `/admin/telemetry`, `/admin/clients`,
  `/admin/parity` (all documented in `_context.md`).
- **Parameters carried:** `platforms` (scoped to the alerting platform or
  current selection).
- **Open mode:** same-tab route transition; browser Back restores previous
  `platforms` and `zone`.

## 11. Worked example

On `Mostaql` for `Nov 26`: `listed = 124`, `awards = 53`, projects listed on
`Nov 26` awarded within `24h` = `26` ->
`same_day_pct = 26 / 124 * 100 = 20.967...%` -> displayed as `21.0%`
(`PROVISIONAL` until `Nov 27 23:59` local). On `Upwork` for `Nov 26`:
`listed = 318`, `awards = NULL`, `same_day_pct = NULL` (`UNSUPPORTED`).

## 12. Reading guide

- Read the top panel for demand momentum and the bottom panel for buyer
  decisiveness.
- **Does not prove:** a drop in `awards` on a single day does not mean the
  market crashed if `listed` dropped due to a holiday; compare against
  `same_day_pct` and `lifecycle/survival-curve`.

## 13. Open decisions

- `O-2`: confirm whether "same-day award" remains rolling `24h` from
  `listed_at` or same local calendar day.
