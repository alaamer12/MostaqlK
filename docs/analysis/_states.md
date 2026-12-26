# Data states (single owner of definitions)

**Abstraction** half: defines every state, scope, trigger condition, named
threshold, aggregation rule, and treatment vocabulary once. Chart files provide
only the **concrete** mapping (`state · treatment · what the viewer sees`) for
states that apply to them.

## Scope levels

| scope    | meaning                                                |
| -------- | ------------------------------------------------------ |
| `chart`  | the entire dataset the chart reads                     |
| `series` | one platform, skill, or cohort inside the chart        |
| `unit`   | one day, hour, cell, milestone, bin, or single project |

## Thresholds (named; single source of truth)

| name                  | meaning                                                                    | default                                                    |
| --------------------- | -------------------------------------------------------------------------- | ---------------------------------------------------------- |
| `MIN_HISTORY_DAYS`    | observed history below which a time-series chart is `LOW_HISTORY`          | `14 days`                                                  |
| `MIN_WARMUP_DAYS`     | history required before learned baselines/EWMA exit warm-up                | `30 days` (hard gate `>= 5 days` for provisional baseline) |
| `MIN_ROWS`            | eligible rows in window below which volume is `LOW_VOLUME`                 | `100 rows`                                                 |
| `COVERAGE_WARN`       | excluded or coarse-precision share above which `PARTIAL_COVERAGE` triggers | `30 %`                                                     |
| `STALE_AFTER`         | age of last successful ingestion before `STALE` triggers                   | `2 ingestion cycles`                                       |
| `MATURITY_SAME_DAY_H` | wait time after local day close before 24h award rate is final             | `24 hours`                                                 |
| `MATURITY_AWARD_DAYS` | cohort age required before 21d fill rate is final                          | `21 days` (`45 days` for Mostaql latent audit)             |
| `MATURITY_RISK_H`     | project age at which AASE silence hazard reaches ~86% maturity             | `48 hours`                                                 |

**Unit sample minimums** (below these a unit is `TOO_FEW`):

| unit type         | counts                                                        | default |
| ----------------- | ------------------------------------------------------------- | ------- |
| `day-denominator` | projects created on one day for rate denominators             | `20`    |
| `at-risk`         | projects still under observation at a Kaplan-Meier milestone  | `30`    |
| `skill-sample`    | normalized projects carrying a skill tag in window            | `10`    |
| `cell-sample`     | projects inside one weekday x 2-hour heatmap cell             | `5`     |
| `calibration-bin` | matured projects inside one predicted-probability bin         | `30`    |
| `cohort-sample`   | owners or briefs inside one cohort/keyword row                | `15`    |
| `baseline-pool`   | clean projects in a platform's 30-day rolling baseline window | `200`   |

A chart requiring a different threshold marks it `[EXCEPTION]` with its
derivation.

## States

| id                 | state            | scope                | condition                                                                                                                     |
| ------------------ | ---------------- | -------------------- | ----------------------------------------------------------------------------------------------------------------------------- |
| `NO_DATA`          | no data          | chart, series        | zero eligible rows in the selected window and platform scope                                                                  |
| `LOW_HISTORY`      | low history      | chart, series        | observed history is `> 0` and `< MIN_HISTORY_DAYS` (or `< MIN_WARMUP_DAYS` for learned detectors)                             |
| `LOW_VOLUME`       | low volume       | chart, series        | eligible rows `> 0` and `< MIN_ROWS`                                                                                          |
| `TOO_FEW`          | too few          | unit                 | unit sample is below its named unit sample minimum                                                                            |
| `ESTIMATED`        | estimated        | series, unit         | model parameter fell back to a prior/default (`< baseline-pool`), or a metric uses a proxy (e.g., Upwork hire-rate GMV proxy) |
| `UNSUPPORTED`      | unsupported      | chart, series, field | one or more selected platforms declare `false` for a required capability in `platform-registry`                               |
| `PARTIAL_COVERAGE` | partial coverage | chart, series        | excluded/unparseable/un-enriched/coarse-poll rows exceed `COVERAGE_WARN`, or subset of selected platforms is `UNSUPPORTED`    |
| `NULL`             | unknown          | unit                 | value could not be observed (fetch failure, masked field, missing duration); **never** zero                                   |
| `ZERO`             | zero             | unit                 | value was genuinely observed as `0`                                                                                           |
| `PROVISIONAL`      | provisional      | unit                 | maturity condition (`MATURITY_*`) is not yet met; value will still move                                                       |
| `STALE`            | stale            | chart, series        | last successful ingestion for an active platform is older than `STALE_AFTER`                                                  |
| `ERROR`            | error            | chart                | query execution or computation threw an error                                                                                 |

## Aggregation & precedence rules

- **Aggregation:** `NULL`, `UNSUPPORTED`, and `TOO_FEW` units are **excluded**
  from averages, medians, and sums — never coerced to `0`. `ZERO` is always
  included. `PROVISIONAL` is included and explicitly flagged.
- **Chart-scope precedence:** `ERROR` > `UNSUPPORTED` (when all selected
  platforms fail capability) > `NO_DATA` > `LOW_HISTORY` > `LOW_VOLUME` >
  `PARTIAL_COVERAGE` / `ESTIMATED` > `STALE`. Unit-level states render
  independently alongside chart-scope notices.

## Treatment vocabulary

| treatment  | meaning                                                                                           |
| ---------- | ------------------------------------------------------------------------------------------------- |
| `replace`  | replace the chart (or affected panel) with a structured empty/unsupported/error card              |
| `reduce`   | draw the chart while withholding, muting, hatching, or hiding the affected portion                |
| `hide`     | omit the affected series or layer and name it in a companion banner/note                          |
| `annotate` | draw the value and mark it visibly (hollow marker, hatched cell, provisional badge, tooltip note) |
| `warn`     | draw unchanged with an inline warning banner or caveat chip                                       |
| `none`     | draw normally without special marking                                                             |

Default treatments for `ERROR` (inline error panel) and `STALE` (caution as-of
indicator) follow `C-10`; charts list them only when overriding the default.
