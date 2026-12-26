---
name: Skill Momentum & Demand
page: /admin/skills
kind: aggregate
data-shape: ranked tabular comparison per (platform, skill)
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/project-skill, _inputs/platform-registry, _metrics/normalized-competition, _metrics/matured-fill-rate, _algorithms/skill-opportunity-and-fair-rate, _helpers/categorical-color, _helpers/status-color, _helpers/format-value]
---

# Skill Momentum & Demand

## 1. Question & audience

"Which skills are growing week-over-week (`WoW %`), what is their Empirical
Bayes matured fill rate, and which ocean tier do they fall into?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** tabular counterpart and accessible simpler view for
`opportunity-matrix`.

## 2. What the viewer sees

Sortable multi-column table: `Platform` (shown when `N >= 2`) ·
`Skill & Category` · `Projects (N)` · `WoW %` · `Median Budget` · `Bids/$100` ·
`Fill Rate %` · `Ocean`.

## 3. Marks & layers

Structured table with semantic pills (`WoW >= 0` -> `ok`, `WoW < 0` -> `alarm`;
`Ocean` -> `ok` / `accent` / `alarm`; masked fill rate -> `caution` `"N/A"`).

## 4. Data it needs

- **Data shape:** tabular summary · **Grain:**
  `(source_id, canonical_skill_id)` · **Default span:** `30d` (with
  `7d vs prev 7d` for `WoW`) · **Freshness:** daily rollup.
- **Clean entities:** `_inputs/project`, `_inputs/project-skill`,
  `_inputs/platform-registry`.
- **View-ready structure:**
  `rows: [{ source_id, canonical_skill_id, skill_category, n_30d, n_7d,
  n_prev_7d, wow_pct, med_budget, comp_per_100, fill_eb_pct | null, ocean }]`

## 5. Calculation

Delegates to `_algorithms/skill-opportunity-and-fair-rate.md` (including
Empirical Bayes `m = 15` shrinkage on `fill_eb_pct` for small `N`).

## 6. Parameters

| parameter             | value | reason                                                              | tunable |
| --------------------- | ----- | ------------------------------------------------------------------- | ------- |
| `eb_prior_strength_m` | `15`  | cuts `N = 10` fill-rate MAE from `11.76pp` to `6.07pp` (`computed`) | yes     |

## 7. More than one series or variable

Rows include platform badge column automatically when `len(platforms) >= 2`.

## 8. States (concrete)

| state (scope)                               | treatment  | what the viewer sees                                           |
| ------------------------------------------- | ---------- | -------------------------------------------------------------- |
| `UNSUPPORTED` (field: Upwork `fill_eb_pct`) | `annotate` | caution badge `N/A` with tooltip "Upwork hides award outcomes" |
| `TOO_FEW` (unit: `n_prev_7d < 5`)           | `annotate` | tooltip shows raw `n_7d` vs `n_prev_7d` beside `WoW %`         |
| `NO_DATA` (filter match empty)              | `replace`  | inline message "No skills match the active filters"            |

## 10. Interaction

| alias | fills                                                                  |
| ----- | ---------------------------------------------------------------------- |
| `H`   | tooltip fields on `N/A` and `WoW %`: raw weekly counts, EB prior note  |
| `F`   | page filters (`platforms`, `ocean`, live `search`) + CSV export button |

- **URL parameters:** `platforms`, `ocean`.

## 11. Worked example

`Nafezly` `AI / LLM & RAG`: `n_30d = 98`, `WoW = +42.1%`, `med_budget = $440`,
`comp_per_100 = 2.2`, `fill_eb = 51.4%`, `Blue Ocean`. `Upwork`
`AI / LLM & RAG`: `n_30d = 640`, `med_budget = $1,450`, `fill_eb = NULL`
(`N/A`).

## 12. Reading guide

- Combine `WoW %` with `N` so a `+100%` jump from `2 -> 4` projects isn't
  mistaken for a mass market shift.
- **Does not prove:** a declining `WoW %` in one week may reflect a regional
  holiday rather than structural decline.

## 13. Open decisions

- None.
