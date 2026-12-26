---
name: Bidder Quality Mix by Budget Tier (100% Stacked)
page: /admin/freelancers
kind: aggregate
data-shape: categorical composition (100% stacked) per budget tier per platform
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/proposal-bidder, _inputs/platform-registry, _helpers/sequential-ramp, _helpers/layout-panels, _helpers/format-value]
---

# Bidder Quality Mix by Budget Tier (100% Stacked)

## 1. Question & audience

"At each budget bracket, what share of competing bids come from `5.0-star`
specialists vs `4.5–4.9` rated freelancers vs unrated newcomers?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** measures *who* is competing (quality mix); complements
`specialist-response-speed` (*how fast* top specialists arrive).

## 2. What the viewer sees

One `100%` stacked bar panel per supported platform (`layout-panels`).

|   | meaning                                                               | unit / scale               |
| - | --------------------------------------------------------------------- | -------------------------- |
| X | 5 budget tiers (`$25–50`, `$50–100`, `$100–250`, `$250–500`, `$500+`) | ordered categorical        |
| Y | share of submitted proposals from each bidder quality tier            | `0–100%`, exact sum `100%` |

## 3. Marks & layers

| # | drawable (role)                                              | represents                                                    | source           | drawn when                           | label                                                |
| - | ------------------------------------------------------------ | ------------------------------------------------------------- | ---------------- | ------------------------------------ | ---------------------------------------------------- |
| 1 | **3 bidder tier stacks** (data series, 100% stacked columns) | share of `specialist_5_0`, `rated_4_5_plus`, `unrated_or_low` | `tier_share_pct` | platform has `bidderProfiles = true` | legend = 3 ordered quality tiers (`sequential-ramp`) |

- `[EXCEPTION]` Always `small-multiples` for `N >= 2` supported platforms
  (`C-3` rule for `100%` stacks).

## 4. Data it needs

- **Data shape:** composition shares · **Grain:**
  `(source_id, budget_tier, bidder_tier)` · **Default span:** rolling `30 days`
  · **Freshness:** daily rollup.
- **Clean entities:** `_inputs/project` (`budget_point_usd`),
  `_inputs/proposal-bidder` (`bidder_tier`), `_inputs/platform-registry`
  (`bidderProfiles`).
- **View-ready structure:**
  `panels: [{ source_id, tiers: [{ budget_tier, n_bids, pct_5_0, pct_4_5_plus,
  pct_unrated }] }]`

## 5. Calculation

Joins `_inputs/proposal-bidder` to `_inputs/project` on `project_key` (clean
projects in last `30d`), groups by `(source_id, budget_tier)`, computes
percentage share of each `bidder_tier`.

## 6. Parameters

| parameter                  | value        | reason                                                                 | tunable |
| -------------------------- | ------------ | ---------------------------------------------------------------------- | ------- |
| `specialist_min_completed` | `3 projects` | prevents 1-review lucky `5.0` accounts from inflating specialist share | yes     |

## 7. More than one series or variable

One panel per supported platform via `layout-panels`.

## 8. States (concrete)

| state (scope)                                   | treatment       | what the viewer sees                                                                                            |
| ----------------------------------------------- | --------------- | --------------------------------------------------------------------------------------------------------------- |
| `UNSUPPORTED` (all selected, e.g., Upwork only) | `replace`       | unsupported card ("Upwork hides competing freelancer cards and ratings") + "Include Supported Platforms" button |
| `UNSUPPORTED` (subset)                          | `hide` + `warn` | Upwork omitted with partial-coverage warning banner                                                             |
| `TOO_FEW` (unit: budget tier `< 30` bids)       | `annotate`      | hatched bar + tooltip noting low bid sample                                                                     |

## 10. Interaction

| alias | fills                                                                                       |
| ----- | ------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, budget tier, `%` and count for all 3 bidder tiers, total bids `N` |
| `F`   | global `platforms`                                                                          |

- **URL parameters:** `platforms`.

## 11. Worked example

On `Mostaql` `$25–50`: `5.0-star` specialists are `14%`, unrated `65%`. On
`$500+`: `5.0-star` specialists jump to `54%`, unrated drop to `20%`.

## 12. Reading guide

- High budgets attract veteran specialists; winning them requires stronger
  portfolio proof and speed (`specialist-response-speed`).
- **Does not prove:** `5.0-star` bidders always win — price alignment and brief
  tailoring still dominate.

## 13. Open decisions

- `O-4`: requires `proposal-bidder` ingestion table in SQLite.
