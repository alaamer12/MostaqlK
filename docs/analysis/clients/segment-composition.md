---
name: Client Segment Composition by Platform
page: /admin/clients
kind: aggregate
data-shape: categorical percentage comparison across 4 buyer archetypes per platform
interaction: interactive
variations: none
uses: [_inputs/owner, _inputs/project, _algorithms/multi-platform-aggregation, _helpers/categorical-color, _helpers/domain-fit, _helpers/format-value]
---

# Client Segment Composition by Platform

## 1. Question & audience

"What share of active buyers on each platform are Repeat Whales, Serious
Newcomers, Agencies, or Window Shoppers?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** structural buyer-mix view; complements the
tenure-based `hiring-cohorts` table below.

## 2. What the viewer sees

|   | meaning                                                                                                   | unit / scale                                             |
| - | --------------------------------------------------------------------------------------------------------- | -------------------------------------------------------- |
| X | 4 mutually exclusive buyer segments (`Repeat Whales`, `Serious Newcomers`, `Agencies`, `Window Shoppers`) | categorical                                              |
| Y | share of active owners on that platform                                                                   | `%` (`0..100%` auto-padded via `domain-fit`, zero-based) |

## 3. Marks & layers

| # | drawable (role)                                       | represents                               | source        | drawn when | label                                   |
| - | ----------------------------------------------------- | ---------------------------------------- | ------------- | ---------- | --------------------------------------- |
| 1 | **Segment share bars** (data series, grouped columns) | `%` of distinct active owners in segment | `segment_pct` | always     | legend = platform (`categorical-color`) |

## 4. Data it needs

- **Data shape:** categorical share comparison · **Grain:**
  `(source_id, segment)` · **Default span:** owners active in last `90 days` ·
  **Freshness:** daily rollup.

- **Clean entities:** `_inputs/owner`, `_inputs/project`.
- **View-ready structure:**
  `rows: [{ source_id, segment, n_owners, segment_pct }]`

## 5. Calculation

Assigns each distinct active owner to one of 4 segments via the deterministic
rules in `_algorithms/multi-platform-aggregation.md` §2B; computes
`100 * n_segment / n_total_owners` per platform.

## 6. Parameters

| parameter            | value     | reason                                                                        | tunable |
| -------------------- | --------- | ----------------------------------------------------------------------------- | ------- |
| `active_window_days` | `90 days` | captures repeat posting behavior without carrying dormant multi-year accounts | yes     |

## 7. More than one series or variable

Series entity: `platform` (`C-3` grouped bars for `2–4`, small multiples for
`5+`).

## 8. States (concrete)

| state (scope)                                                                                      | treatment | what the viewer sees                                                                          |
| -------------------------------------------------------------------------------------------------- | --------- | --------------------------------------------------------------------------------------------- |
| `LOW_VOLUME` (series: `< 100` active owners)                                                       | `warn`    | caveat chip noting small owner pool                                                           |
| `PARTIAL_COVERAGE` (series: `> 30%` owners missing `hiring_rate_percent` and `lifetime_spend_usd`) | `warn`    | note explaining Whale classification relies on available platform activity & hire-rate fields |

## 10. Interaction

| alias | fills                                                                                |
| ----- | ------------------------------------------------------------------------------------ |
| `H`   | tooltip fields: platform, segment, share `%` (`1` decimal), distinct owner count `N` |
| `S`   | selectable: platform series                                                          |
| `F`   | global `platforms`                                                                   |

- **URL parameters:** `platforms`.

## 11. Worked example

`Mostaql`: Repeat Whales `14.2%`, Serious Newcomers `31.8%`, Agencies `19.6%`,
Window Shoppers `34.4%` (`sum = 100.0%`). Live owner `Ibrahim A.` (`open = 2`,
`in_progress = 0`, `comms = 20`, `hire_rate = 33.33%`) classifies into
`Serious Newcomers` (since `hire_rate < 60%` for Repeat Whales and `< 45%` for
Agencies, while `>= 25%` so not a Window Shopper).

## 12. Reading guide

- High `Window Shoppers` share warns freelancers to screen client hiring rate
  before spending bid time.
- **Does not prove:** a `Serious Newcomer` won't hire — check `hiring-cohorts`
  and `content/attachment-lift`.

## 13. Open decisions

- `O-10`: validate `Window Shopper` (`hiring_rate_percent < 25%`) and
  `Repeat Whale` (`hiring_rate_percent >= 60%` + activity `>= 5`) thresholds
  against 90d live owner history.

> **Implementation margin (remove once shipped):** Uses
> `owners.hiring_rate_percent` + activity counters (`open_projects_count`,
> `in_progress_projects_count`, `ongoing_communications_count`) already
> persisted in `projection_owners` instead of `completed_projects_count` (which
> Mostaql does not expose on project pages).
