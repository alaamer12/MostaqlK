---
name: How long projects stay open (Kaplan-Meier survival)
page: /admin/lifecycle
kind: derived
data-shape: durations with right-censoring summarized at fixed elapsed milestones
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/status-log, _inputs/platform-registry, _algorithms/kaplan-meier, _helpers/categorical-color, _helpers/nice-ticks, _helpers/format-value]
---

# How long projects stay open (Kaplan-Meier survival)

## 1. Question & audience

"If a project is published right now, what is the probability it is still open
after `1h`, `6h`, `24h`, `72h`, `7d`, `14d`, or `21d`?" Used by freelancers and
sniper operators deciding how urgently to bid.
Literacy tier: **B** (`C-1`).
**Consolidation check:** distinct from `status-funnel` (final outcomes) and
`proposal-velocity` (bid crowding speed); stays separate.

## 2. What the viewer sees

|   | meaning                                           | unit / scale                                                                                                                             |
| - | ------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------- |
| X | elapsed time since `listed_at`                    | `[EXCEPTION]` non-linear milestone axis (`1h`, `6h`, `24h`, `72h`, `7d`, `14d`, `21d`) so early high-hazard hours are not crushed (`M8`) |
| Y | estimated share of projects **still open** `S(t)` | `0–100%`, zero-based, whole percent on axis                                                                                              |

- Frame (`C-2`): title, one-line description, active `tier` chip, cohort window
  (`last 30d`), as-of time, `PARTIAL_COVERAGE` chip if `is_coarse_exit > 30%`.

### Reading aids (tier B, `C-1`)

| slot         | this chart                                                                                                                                  |
| ------------ | ------------------------------------------------------------------------------------------------------------------------------------------- |
| plain title  | "How long projects stay open"                                                                                                               |
| how to read  | "Each point shows the share of projects still open after that elapsed time; lower means more projects have already been awarded or closed." |
| takeaway     | generated: "Half of `<platform>` projects leave open status within `<median_duration>`."                                                    |
| simpler view | milestone summary table below chart (`milestone x platform` with `at_risk` count and `95% CI`)                                              |

## 3. Marks & layers

| # | drawable (role)                                                               | represents                             | source                      | drawn when                          | label                                   |
| - | ----------------------------------------------------------------------------- | -------------------------------------- | --------------------------- | ----------------------------------- | --------------------------------------- |
| 1 | **Survival curve `S(t)`** (data series, straight segments between milestones) | right-censored share still open        | `still_open_pct`            | platform has `awardOutcomes = true` | legend = platform (`categorical-color`) |
| 2 | **Milestone marker** (data-point marker)                                      | estimate at each of the `7` milestones | `still_open_pct`, `at_risk` | milestone has data                  | x-axis milestone ticks                  |
| 3 | **Greenwood 95% band** (uncertainty band)                                     | `S(t) +/- 1.96 * SE`                   | `ci95_half`                 | `at_risk >= 30`                     | legend "95% confidence band"            |
| 4 | **50% reference line** (reference line)                                       | median open duration threshold         | constant `50%`              | always                              | edge tag "50% (median)"                 |

- `[EXCEPTION]` Legacy prototype drew `stepline` between sparse milestones;
  spec uses straight segments between evaluated milestones (`M2`) because
  stepline across multi-day gaps falsely implies zero exits between milestones.

## 4. Data it needs

- **Data shape:** right-censored durations · **Grain:**
  `(source_id, milestone)` · **Default span:** projects listed in last
  `30 days` · **Freshness:** re-poller cadence.
- **Clean entities:** `_inputs/project` (`listed_at`, `budget_point_usd`),
  `_inputs/status-log` (`exit_open_at`, `last_seen_open_at`, `is_coarse_exit`),
  `_inputs/platform-registry` (`awardOutcomes`).
- **View-ready structure:**
  `rows: [{ source_id, milestone_h, still_open_pct, ci95_half, at_risk,
  coarse_share_pct, state_flags[] }]`

## 5. Calculation

Delegates directly to `_algorithms/kaplan-meier.md` over projects matching
`tier` listed in the last `30 days`.

## 6. Parameters

| parameter            | value                           | reason                                                                               | tunable |
| -------------------- | ------------------------------- | ------------------------------------------------------------------------------------ | ------- |
| `cohort_window_days` | `30 days`                       | ensures `>= 30` projects reach `21d` milestone even on smaller platforms             | yes     |
| `milestones_h`       | `[1, 6, 24, 72, 168, 336, 504]` | spans immediate sniper window (`1h–6h`) to Mostaql's `21d` (`504h`) auto-close cliff | yes     |

## 7. More than one series or variable

Series entity: `platform` (`C-3` overlay for `2–4`, small multiples for `5–8`).
Only platforms with `awardOutcomes = true` plot curves.

## 8. States (concrete)

| state (scope)                                         | treatment       | what the viewer sees                                                                                             |
| ----------------------------------------------------- | --------------- | ---------------------------------------------------------------------------------------------------------------- |
| `UNSUPPORTED` (all selected, e.g., Upwork only)       | `replace`       | unsupported card explaining Upwork hides award/close timestamps + one-click "Include Supported Platforms" button |
| `UNSUPPORTED` (subset)                                | `hide` + `warn` | unsupported platforms omitted with inline partial-coverage banner                                                |
| `TOO_FEW` (unit: milestone `at_risk < 30`)            | `annotate`      | hollow marker + dashed continuation + tooltip "Fewer than 30 projects at risk (`<n>`)"                           |
| `PARTIAL_COVERAGE` (series: `> 30%` `is_coarse_exit`) | `warn`          | caveat chip "Exit timestamps coarse (`> 24h` poll gap on `<pct>%`)"                                              |
| `NO_DATA` (chart)                                     | `replace`       | empty card prompting to review re-poller settings                                                                |

## 10. Interaction

| alias | fills                                                                                                                                                  |
| ----- | ------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `H`   | tooltip fields: platform, milestone, `still_open_pct` (`1` decimal), `95% CI`, `at_risk` count, coarse-exit caveat · guide: snaps to nearest milestone |
| `S`   | selectable: platform curves                                                                                                                            |
| `F`   | page filters (`platforms`, `tier`)                                                                                                                     |

- **URL parameters:** `platforms`, `tier`.

## 11. Worked example

In simulation (`30d` / `14d` window, `1h` poll gap, `N=3,000`, `15.5%`
right-censored), `KM` yields `S(24h) = 48.5%` (vs true `48.8%`, error `-0.2pp`)
and `S(72h) = 20.1%` (vs true `20.5%`, error `-0.4pp`). On Mostaql at
`t = 504h (21d)`, platform auto-close forces `S(21d) = 0.0%`.

## 12. Reading guide

- Steep early drops (`1h–6h`) signal fast-moving budget tiers where bidding
  late wastes effort.
- **Does not prove:** `S(21d) = 0%` does NOT mean 100% of projects were hired —
  Mostaql automatically closes expired projects at day 21 (check
  `status-funnel` and `latent-hire-audit`).

## 13. Open decisions

- `O-4`: persist `status-log` snapshots in SQLite/DuckDB with `< 1h` early
  re-poll cadence so `1h` and `6h` milestones stay crisp.
