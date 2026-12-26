---
name: Proposal Velocity & Golden Window
page: /admin/lifecycle
kind: derived
data-shape: elapsed-time quantiles of cumulative proposal inflow
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/status-log, _inputs/platform-registry, _algorithms/kaplan-meier, _helpers/categorical-color, _helpers/domain-fit, _helpers/nice-ticks, _helpers/format-value]
---

# Proposal Velocity & Golden Window

## 1. Question & audience

"How quickly do competing proposals pile up after a project goes live, and when
does the Golden Submission Window close?" Used by freelancers timing their
bids.
Literacy tier: **B** (`C-1`).
**Consolidation check:** measures supply-side crowding over minutes/hours
(`5m..24h`), whereas `survival-curve` measures demand-side open duration
(`1h..21d`); separate charts.

## 2. What the viewer sees

|   | meaning                              | unit / scale                                                                                 |
| - | ------------------------------------ | -------------------------------------------------------------------------------------------- |
| X | elapsed time since `listed_at`       | `[EXCEPTION]` non-linear milestone axis (`5m`, `15m`, `30m`, `1h`, `3h`, `6h`, `24h`) (`M8`) |
| Y | median cumulative proposals received | whole count, zero-based (`domain-fit`)                                                       |

### Reading aids (tier B, `C-1`)

| slot         | this chart                                                                                                               |
| ------------ | ------------------------------------------------------------------------------------------------------------------------ |
| plain title  | "How fast proposals pile up"                                                                                             |
| how to read  | "Higher curves mean faster crowding; submit before the Golden Window marker to stay near the top of the client's inbox." |
| takeaway     | generated: "`<platform>` hits `<B_golden>` median proposals by `<golden_t>` (Golden Window)."                            |
| simpler view | tabular velocity breakdown (`milestone x platform`, median + `P25–P75` IQR)                                              |

## 3. Marks & layers

| # | drawable (role)                                                       | represents                                                                                | source             | drawn when                                    | label                                   |
| - | --------------------------------------------------------------------- | ----------------------------------------------------------------------------------------- | ------------------ | --------------------------------------------- | --------------------------------------- |
| 1 | **Median proposal inflow** (data series, straight segments + markers) | median cumulative proposals at each milestone                                             | `median_proposals` | platform has `bidVelocity = true`             | legend = platform (`categorical-color`) |
| 2 | **IQR spread** (uncertainty band)                                     | `P25` to `P75` proposal count                                                             | `p25`, `p75`       | single-platform mode                          | legend "Middle 50% (IQR)"               |
| 3 | **Golden Window cutoff** (reference line + annotation)                | latest time `golden_t` before crowding exceeds `B_golden` (`12` bids) while `S(t) >= 70%` | `golden_t`         | per platform (`single`) or earliest (`multi`) | tag "Golden Window (`<t>`)"             |

## 4. Data it needs

- **Data shape:** elapsed-time quantiles · **Grain:**
  `(source_id, milestone_min)` · **Default span:** last `30 days` ·
  **Freshness:** early-stage re-poller.

- **Clean entities:** `_inputs/project` (`listed_at`, `budget_point_usd`),
  `_inputs/status-log` (`observed_at`, `proposal_count`),
  `_inputs/platform-registry` (`bidVelocity`).
- **View-ready structure:**
  `rows: [{ source_id, milestone_min, median_proposals, p25, p75, n_observed,
  golden_t_min }]`

## 5. Calculation

```text
FOR EACH (source_id, milestone m IN [5, 15, 30, 60, 180, 360, 1440] minutes):
    # Match each project's snapshot closest to listed_at + m within tolerance +/- max(2m, 0.20 * m)
    obs <- matched proposal_count for projects matching tier
    IF count(obs) < at-risk (30): mark milestone TOO_FEW
    EMIT median(obs), P25(obs), P75(obs)
golden_t <- derive via _algorithms/kaplan-meier.md (S(t) >= 0.70 AND median(obs) <= 12)
```

## 6. Parameters

| parameter        | value                             | reason                                                                  | tunable |
| ---------------- | --------------------------------- | ----------------------------------------------------------------------- | ------- |
| `milestones_min` | `[5, 15, 30, 60, 180, 360, 1440]` | matches rapid early Arabic freelance bidding (`5m–1h`) through 24h      | yes     |
| `B_golden`       | `12 proposals`                    | threshold where client inbox review attention drops sharply (`assumed`) | yes     |

## 7. More than one series or variable

Series entity: `platform` (`C-3` overlay for `2–4`, small multiples for `5–8`).
Area fill permitted only in `single` mode (`C-13`).

## 8. States (concrete)

| state (scope)                                   | treatment       | what the viewer sees                                                                                   |
| ----------------------------------------------- | --------------- | ------------------------------------------------------------------------------------------------------ |
| `UNSUPPORTED` (all selected, e.g., Upwork only) | `replace`       | unsupported card ("Upwork exposes coarse proposal ranges only") + "Include Supported Platforms" button |
| `UNSUPPORTED` (subset)                          | `hide` + `warn` | Upwork omitted with inline warning banner                                                              |
| `TOO_FEW` (unit: milestone `< 30` observations) | `annotate`      | hollow marker + tooltip noting thin early-poll sample                                                  |

## 10. Interaction

| alias | fills                                                                                                            |
| ----- | ---------------------------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, elapsed milestone, median proposals, `P25–P75` IQR, sample `N` · guide: milestone snap |
| `S`   | selectable: platform curves                                                                                      |
| `F`   | page filters (`platforms`, `tier`)                                                                               |

- **URL parameters:** `platforms`, `tier`.

## 11. Worked example

Live Mostaql project `1295093` reached `50` detail-page proposals at `42 min`
(far above typical Mostaql median of `18` at `30m` and `25` at `1h`, indicating
an unusually crowded WooCommerce brief). For typical Mostaql `$100–250` briefs,
`median_proposals` crosses `12` around `~20m–2h`, placing the Golden Window
before `2h`.

## 12. Reading guide

- Steeper curves mean you must rely on live alerts (`scoring/sniper-queue`)
  rather than manual browsing.
- **Does not prove:** high bid count does not guarantee high bid *quality* —
  inspect `freelancers/bidder-quality-mix` and `BCQI`.

## 13. Open decisions

- `O-4`: early poll schedule (`5m`, `15m`, `30m`) required in re-poller to
  populate the first three milestones accurately.
