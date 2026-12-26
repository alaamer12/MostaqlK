---
name: Opportunity Bubble Matrix (Skills)
page: /admin/skills
kind: derived
data-shape: 3-variable scatter/bubble (competition x budget x volume) per skill per platform
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/project-skill, _inputs/risk-project, _metrics/normalized-competition, _algorithms/skill-opportunity-and-fair-rate, _helpers/categorical-color, _helpers/status-color, _helpers/domain-fit, _helpers/label-fit, _helpers/format-value]
---

# Opportunity Bubble Matrix (Skills)

## 1. Question & audience

"Which skills combine high median budgets with low normalized competition
(`Blue Ocean`) versus crowded low-ticket niches (`Red Ocean`), and how does the
same skill compare across platforms?"
Literacy tier: **B** (`C-1`).
**Consolidation check:** visual spatial scan of 3 variables; pairs with the
searchable `skill-momentum` table below.

## 2. What the viewer sees

|             | meaning                                   | unit / scale                                             |
| ----------- | ----------------------------------------- | -------------------------------------------------------- |
| X           | normalized competition (`bids per $100`)  | bids / `$100`, linear zero-based (`domain-fit`)          |
| Y           | median posted budget (`USD`)              | USD, linear zero-based (`domain-fit`)                    |
| Bubble area | project count `N` in rolling `30d` window | area proportional to `N` (minimum readable radius floor) |

### Reading aids (tier B, `C-1`)

| slot         | this chart                                                                                                                      |
| ------------ | ------------------------------------------------------------------------------------------------------------------------------- |
| plain title  | "Where high budgets meet low competition"                                                                                       |
| how to read  | "Top-left bubbles are Blue Ocean skills (high budget, fewer bids per $100); bottom-right bubbles are crowded Red Ocean skills." |
| takeaway     | generated: "Top Blue Ocean opportunity: `<skill>` on `<platform>` (`$<budget>` median, `<comp>` bids/$100)."                    |
| simpler view | `skill-momentum` table immediately below with Ocean filter chips and CSV export                                                 |

## 3. Marks & layers

| # | drawable (role)                        | represents                                                            | source                            | drawn when               | label                                                                                                   |
| - | -------------------------------------- | --------------------------------------------------------------------- | --------------------------------- | ------------------------ | ------------------------------------------------------------------------------------------------------- |
| 1 | **Skill bubble** (bubble)              | `(bids_per_100, median_budget_usd, n)` for one `(platform, skill)`    | `comp_per_100`, `med_budget`, `n` | `n >= skill-sample (10)` | direct label on top-N bubbles (`label-fit`); color = platform (`multi`) or ocean status role (`single`) |
| 2 | **Quadrant medians** (reference lines) | platform median budget (horizontal) and median competition (vertical) | platform medians                  | single-platform mode     | edge tags "Median budget", "Median competition"                                                         |

## 4. Data it needs

- **Data shape:** 3-variable bubble scatter · **Grain:**
  `(source_id, canonical_skill_id)` · **Default span:** rolling `30 days` ·
  **Freshness:** daily rollup.

- **Clean entities:** `_inputs/project`, `_inputs/project-skill`,
  `_inputs/risk-project`.
- **View-ready structure:**
  `bubbles: [{ source_id, canonical_skill_id, skill_category, n, med_budget,
  comp_per_100, ocean, is_comp_estimated }]`

## 5. Calculation

Delegates to `_algorithms/skill-opportunity-and-fair-rate.md` (deduplicated
canonical skills per project, excluding `abusive_high`, requiring `n >= 10`).

- **Outliers (`C-11`):** `abusive_high` and `> $1M` excluded before medians;
  excluded count shown in frame.

## 6. Parameters

| parameter     | value                 | reason                                             | tunable |
| ------------- | --------------------- | -------------------------------------------------- | ------- |
| `min_skill_n` | `10` (`skill-sample`) | suppresses noisy 1–3 project flukes (`_states.md`) | yes     |

## 7. More than one series or variable

- `single` mode: bubbles colored by `ocean` status role (`ok` = Blue Ocean,
  `accent` = Balanced, `alarm` = Red Ocean).
- `multi` mode: bubbles colored by `platform` (`categorical-color` + distinct
  marker stroke) so the same skill can be tracked across platforms.

## 8. States (concrete)

| state (scope)                                        | treatment       | what the viewer sees                                                                                             |
| ---------------------------------------------------- | --------------- | ---------------------------------------------------------------------------------------------------------------- |
| `TOO_FEW` (unit: skill `N < 10`)                     | `hide` + `warn` | omitted from plot; header chip "Min sample `N >= 10` (`<k>` rare skills hidden)"                                 |
| `ESTIMATED` (series: Upwork range-based competition) | `annotate`      | dashed bubble outline + caveat note explaining Upwork bids/$100 uses proposal range midpoint (if enabled, `O-8`) |
| `NO_DATA` (chart)                                    | `replace`       | empty card "Skill graph below minimum sample threshold"                                                          |

## 10. Interaction

| alias | fills                                                                                                                             |
| ----- | --------------------------------------------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, skill name + category, `N`, median budget, `IQR`, bids/$100, matured fill rate % (or `N/A`), ocean tier |
| `S`   | selectable: platform series (`multi`) or ocean tiers (`single`)                                                                   |
| `F`   | global `platforms` (ignores table `search` unless opted in)                                                                       |

- **URL parameters:** `platforms`.

## 11. Worked example

`Mostaql` `AI / LLM & RAG`: `N = 184`, `med_budget = $640`,
`comp_per_100 = 1.8` -> `Blue Ocean`. `Mostaql` `WordPress`: `N = 685`,
`med_budget = $110`, `comp_per_100 = 14.2` -> `Red Ocean`. Adding one fake
`$20k` brief to `N = 10` leaves `med_budget` unchanged (`0%` distortion vs
`+461%` on mean).

## 12. Reading guide

- Favor top-left bubbles with large enough `N` to sustain steady deal flow.
- **Does not prove:** low competition means easy win if the skill requires
  niche enterprise credentials; check `fill_eb %` in `skill-momentum`.

## 13. Open decisions

- `O-8`: decide whether Upwork's `bids/$100` uses `ESTIMATED` range midpoint or
  is marked `UNSUPPORTED` in the bubble plot.
