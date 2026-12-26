---
name: Supervised Escrow ("مشرف عليه") & Match-Score Impact (Nafezly Exclusive)
page: /admin/clients
kind: aggregate
data-shape: paired categorical comparison (Supervised vs Standard briefs) across 4 KPIs
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/platform-registry, _metrics/matured-fill-rate, _helpers/categorical-color, _helpers/status-color, _helpers/layout-panels, _helpers/format-value]
---

# Supervised Escrow ("مشرف عليه") & Match-Score Impact (Nafezly Exclusive)

## 1. Question & audience

"Do Nafezly projects marked platform-supervised (`مشرف عليه`) convert higher,
pay more, and attract less noise than standard self-managed briefs?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** platform-exclusive chart unlocked **only** when
`nafezly` is selected (`exclusiveCapabilities.supervisedEscrow`).

## 2. What the viewer sees

Four small-multiple metric panels (or normalized side-by-side cards/bars with
explicit per-metric units — avoiding the prototype's `$x10` scaling hack per
`C-3`):

1. `Matured Fill Rate (%)`
2. `Median Budget (USD)`
3. `Median Competing Bids (count)`
4. `Avg Skill Match Score (%)`

Each panel compares `Supervised ("مشرف عليه")` vs `Standard Self-Managed`.

- Frame (`C-2`): Nafezly badge + exclusive-signal pill + headline chip
  (`"+<x>pp Fill Rate on Supervised"`) + as-of.

## 3. Marks & layers

| # | drawable (role)                           | represents                                      | source           | drawn when         | label                                                     |
| - | ----------------------------------------- | ----------------------------------------------- | ---------------- | ------------------ | --------------------------------------------------------- |
| 1 | **Supervised bar** (data series, columns) | value for `is_supervised_escrow = true` briefs  | `supervised_val` | `nafezly` selected | legend `"Supervised (مشرف عليه)"` (`categorical` Nafezly) |
| 2 | **Standard bar** (data series, columns)   | value for `is_supervised_escrow = false` briefs | `standard_val`   | `nafezly` selected | legend `"Standard Self-Managed"` (`neutral` role)         |

- `[EXCEPTION]` Prototype squeezed `Median Budget ($x10)`, `%`, and `Bids` onto
  one y-axis; this spec splits the 4 metrics into 4 clean mini-panels via
  `layout-panels` so every metric keeps its native unit (`C-3`).

## 4. Data it needs

- **Data shape:** paired comparison · **Grain:**
  `(is_supervised_escrow, metric)` (Nafezly only) · **Default span:** `30d`
  matured cohort · **Freshness:** daily rollup.
- **Clean entities:** `_inputs/project` (`is_supervised_escrow`,
  `budget_point_usd`, `proposal_count`, `status`), `_inputs/platform-registry`.
- **View-ready structure:**
  `metrics: [{ metric_id, unit, supervised_val, standard_val, n_supervised,
  n_standard, lift_delta }]`

## 5. Calculation

Partitions Nafezly clean projects by `is_supervised_escrow` and computes
matured `21d` fill rate, median budget, median proposal count, and mean match
score for each group.

## 6. Parameters

| parameter     | value                  | reason                                          | tunable |
| ------------- | ---------------------- | ----------------------------------------------- | ------- |
| `min_group_n` | `15` (`cohort-sample`) | ensures stable comparison for supervised subset | yes     |

## 7. More than one series or variable

Single platform (`nafezly`); hidden cleanly whenever `nafezly` is deselected.

## 8. States (concrete)

| state (scope)                              | treatment | what the viewer sees                      |
| ------------------------------------------ | --------- | ----------------------------------------- |
| `UNSUPPORTED` (Nafezly deselected)         | `hide`    | exclusive zone omitted                    |
| `TOO_FEW` (unit: `< 15` supervised briefs) | `warn`    | caveat chip noting thin supervised sample |

## 10. Interaction

| alias | fills                                                                             |
| ----- | --------------------------------------------------------------------------------- |
| `H`   | tooltip fields: group, metric value in native unit, sample `N`, delta vs standard |
| `F`   | global `platforms` (visible only when `nafezly` active)                           |

- **URL parameters:** `platforms`.

## 11. Worked example

`Supervised`: fill rate `57.8%`, median budget `$420`, median bids `7.2`, match
score `86%`. `Standard`: fill rate `36.4%`, median budget `$190`, median bids
`14.5`, match score `61%` -> `+21.4pp` fill lift and `2.2x` higher budget with
half the bid noise.

## 12. Reading guide

- Supervised escrow briefs are the highest-signal bidding targets on Nafezly.
- **Does not prove:** every standard brief is low quality — combine with
  `clients/hiring-cohorts`.

## 13. Open decisions

- None.
