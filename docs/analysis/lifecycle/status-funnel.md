---
name: Project Status Funnel & Time-to-Hire Quantiles
page: /admin/lifecycle
kind: aggregate
data-shape: categorical comparison (lifecycle stage shares) + companion quantile table
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/status-log, _inputs/platform-registry, _metrics/matured-fill-rate, _helpers/categorical-color, _helpers/format-value]
---

# Project Status Funnel & Time-to-Hire Quantiles

## 1. Question & audience

"Out of every 100 matured projects published, how many get bids, get awarded,
finish, or expire auto-closed — and how long does hiring take per budget tier?"
Used by operators benchmarking conversion health across platforms.
Literacy tier: **A** (`C-1`).
**Consolidation check:** combines the matured outcome funnel (bars) with the
tier quantile breakdown (`P50`, `P75`, `Golden Window`, `Auto-Closed %`) in one
zone because both answer outcome conversion.

## 2. What the viewer sees

|                | meaning                                                                                          | unit / scale         |
| -------------- | ------------------------------------------------------------------------------------------------ | -------------------- |
| Y (categories) | 6 lifecycle stages (`Published`, `>= 1 Bid`, `>= 5 Bids`, `Awarded`, `Completed`, `Auto-Closed`) | ordered categorical  |
| X              | share of matured cohort (`listed_at <= now - 21d`) reaching each stage                           | `0–100%`, zero-based |

- Companion table below chart lists
  `(Platform, Budget Tier, Median P50, P75, Golden Window, Auto-Closed 21d %)`.
- Frame (`C-2`): title, description, matured cohort date range, `tier` filter
  chip, as-of.

## 3. Marks & layers

| # | drawable (role)                                             | represents                             | source      | drawn when                          | label                                   |
| - | ----------------------------------------------------------- | -------------------------------------- | ----------- | ----------------------------------- | --------------------------------------- |
| 1 | **Stage share bars** (data series, grouped horizontal bars) | `%` of matured projects reaching stage | `stage_pct` | platform has `awardOutcomes = true` | legend = platform (`categorical-color`) |

## 4. Data it needs

- **Data shape:** categorical comparison · **Grain:** `(source_id, stage)` +
  `(source_id, tier)` · **Default span:** matured cohort `listed_at` in
  `[now - 51d .. now - 21d]` (`30d` matured window) · **Freshness:** daily
  rollup.
- **Clean entities:** `_inputs/project`, `_inputs/status-log`,
  `_inputs/platform-registry` (`awardOutcomes`).
- **View-ready structure:**
  `funnel: [{ source_id, stage, stage_pct, n_cohort }]`,
  `quantiles: [{ source_id, tier, p50_h, p75_h, golden_window, auto_closed_pct,
  n_awarded }]`

## 5. Calculation

```text
cohort <- non-duplicate projects on platform P with listed_at IN [now - 51d .. now - 21d] matching tier
FOR EACH stage IN [Published, >=1 Bid, >=5 Bids, Awarded, Completed, Auto-Closed]:
    stage_pct <- 100 * count(cohort matching stage) / count(cohort)
## Quantiles computed over awarded projects in cohort:
p50_h <- median(awarded_at - listed_at) ; p75_h <- P75(awarded_at - listed_at)
```

## 6. Parameters

| parameter       | value     | reason                                                                                       | tunable |
| --------------- | --------- | -------------------------------------------------------------------------------------------- | ------- |
| `maturity_days` | `21 days` | aligns with `MATURITY_AWARD_DAYS` (`_states.md`) so open projects do not depress `Awarded %` | no      |

## 7. More than one series or variable

Series entity: `platform` (`C-3` grouped bars for `2–4`, small multiples for
`5+`).

## 8. States (concrete)

| state (scope)                                   | treatment       | what the viewer sees                                    |
| ----------------------------------------------- | --------------- | ------------------------------------------------------- |
| `UNSUPPORTED` (all selected)                    | `replace`       | unsupported card + "Include Supported Platforms" button |
| `UNSUPPORTED` (subset)                          | `hide` + `warn` | Upwork omitted with partial-coverage banner             |
| `LOW_VOLUME` (series: `< 100` matured projects) | `warn`          | caveat badge "Small matured cohort (`N=<n>`)"           |
| `TOO_FEW` (unit: tier row `< 15` awarded)       | `annotate`      | quantile cell muted with tooltip noting low award count |

## 10. Interaction

| alias | fills                                                                                |
| ----- | ------------------------------------------------------------------------------------ |
| `H`   | tooltip fields: platform, stage, `stage_pct` (`1` decimal), exact count / cohort `N` |
| `S`   | selectable: platform bar groups                                                      |
| `F`   | page filters (`platforms`, `tier`)                                                   |

- **URL parameters:** `platforms`, `tier`.

## 11. Worked example

In a `30d` matured cohort (`N = 3,420` Mostaql projects), `1,430` reach
`Awarded` (`41.8%`), `1,300` reach `Completed` (`38.0%`), and `1,436` expire
`Auto-Closed` (`42.0%`). Among `$100–250` Mostaql awards, `P50 = 8.8h` and
`P75 = 26.5h`.

## 12. Reading guide

- Note that `Awarded` + `Auto-Closed` may sum below `100%` because manual early
  cancellations and manually closed projects make up the remainder.
- **Does not prove:** `Auto-Closed` projects on Mostaql can still convert into
  a latent hire up to day 45 — inspect `latent-hire-audit`.

## 13. Open decisions

- `O-4`: requires `status-log` to separate `auto_closed` from manual `closed`.
