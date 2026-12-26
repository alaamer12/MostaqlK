---
name: 5.0-Star Specialist Response Speed Comparison
page: /admin/freelancers
kind: aggregate
data-shape: ordered categorical line (median minutes to first 5.0-star bid by budget tier)
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/proposal-bidder, _inputs/platform-registry, _helpers/categorical-color, _helpers/domain-fit, _helpers/format-value]
---

# 5.0-Star Specialist Response Speed Comparison

## 1. Question & audience

"How many minutes after a project goes live does the first `5.0-star`
specialist submit a proposal, across budget tiers?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** measures arrival latency of top-tier competitors,
distinct from overall proposal velocity (`lifecycle/proposal-velocity`).

## 2. What the viewer sees

|   | meaning                                                                       | unit / scale                       |
| - | ----------------------------------------------------------------------------- | ---------------------------------- |
| X | 5 budget tiers (`$25–50` .. `$500+`)                                          | ordered categorical                |
| Y | median minutes from `project.listed_at` to earliest `specialist_5_0` proposal | minutes, zero-based (`domain-fit`) |

## 3. Marks & layers

| # | drawable (role)                                                          | represents                                | source       | drawn when                           | label                                   |
| - | ------------------------------------------------------------------------ | ----------------------------------------- | ------------ | ------------------------------------ | --------------------------------------- |
| 1 | **Median specialist arrival** (data series, straight segments + markers) | median minutes until first `5.0-star` bid | `median_min` | platform has `bidderProfiles = true` | legend = platform (`categorical-color`) |

## 4. Data it needs

- **Data shape:** ordered categorical series · **Grain:**
  `(source_id, budget_tier)` · **Default span:** rolling `30 days` ·
  **Freshness:** daily rollup.

- **Clean entities:** `_inputs/project`, `_inputs/proposal-bidder`
  (`bidder_tier`, `minutes_since_publish`), `_inputs/platform-registry`.
- **View-ready structure:**
  `rows: [{ source_id, budget_tier, median_min, p25_min, p75_min,
  n_projects_with_spec }]`

## 5. Calculation

```text
FOR EACH project p with >= 1 specialist_5_0 proposal (valid minutes_since_publish per rule B2):
    first_spec_min(p) <- min(minutes_since_publish WHERE bidder_tier == specialist_5_0)
FOR EACH (source_id, budget_tier):
    median_min <- median(first_spec_min)
```

## 6. Parameters

| parameter           | value                  | reason                                         | tunable |
| ------------------- | ---------------------- | ---------------------------------------------- | ------- |
| `min_tier_projects` | `15` (`cohort-sample`) | suppresses noisy medians on rare `$500+` tiers | yes     |

## 7. More than one series or variable

Series entity: `platform` (`C-3` overlay for `2–4`, small multiples for `5+`).

## 8. States (concrete)

| state (scope)                          | treatment       | what the viewer sees                        |
| -------------------------------------- | --------------- | ------------------------------------------- |
| `UNSUPPORTED` (all selected)           | `replace`       | page-level unsupported card                 |
| `UNSUPPORTED` (subset)                 | `hide` + `warn` | Upwork omitted with partial-coverage banner |
| `TOO_FEW` (unit: tier `< 15` projects) | `annotate`      | hollow marker + tooltip noting low sample   |

## 10. Interaction

| alias | fills                                                                                              |
| ----- | -------------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, budget tier, median minutes (`1` decimal), `P25–P75` minutes, sample `N` |
| `S`   | selectable: platform lines                                                                         |
| `F`   | global `platforms`                                                                                 |

- **URL parameters:** `platforms`.

## 11. Worked example

On `Mostaql`, median time to first `5.0-star` bid rises from `11.5 min`
(`$25–50`, quick templated bids) to `46.5 min` (`$500+`, bespoke proposals take
longer to write). On `Nafezly`, `$500+` specialists arrive at median
`54.0 min`.

## 12. Reading guide

- Larger budgets give you a longer `35–55 min` window to craft a thoughtful
  technical proposal before senior specialists flood the inbox.
- **Does not prove:** submitting first beats submitting a tailored spec on
  `$500+` jobs.

## 13. Open decisions

- `O-4`: requires `proposal-bidder` timestamps.
