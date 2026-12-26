---
name: Bundle Price Lift (Dumbbell Bridge)
page: /admin/skills
kind: aggregate
data-shape: paired categorical comparison (standalone vs bundled median budget)
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/project-skill, _inputs/risk-project, _algorithms/skill-opportunity-and-fair-rate, _helpers/categorical-color, _helpers/domain-fit, _helpers/label-fit, _helpers/format-value]
---

# Bundle Price Lift (Dumbbell Bridge)

## 1. Question & audience

"How much higher is the median budget when a base skill (e.g., `Python`) is
bundled with a high-value adjacent skill (e.g., `+LLM/RAG`) on each platform?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** compares co-occurring skill pairs (`A` vs `A + B`),
which single-skill rows in `skill-momentum` cannot show.

## 2. What the viewer sees

|   | meaning                                                                                      | unit / scale                         |
| - | -------------------------------------------------------------------------------------------- | ------------------------------------ |
| Y | labelled `(Platform: Base Skill -> +Bundle Skill)` pairs, sorted by descending relative lift | horizontal categorical (`label-fit`) |
| X | median posted budget (`USD`)                                                                 | USD, zero-based (`domain-fit`)       |

## 3. Marks & layers

| # | drawable (role)                                              | represents                                                                | source                   | drawn when               | label                                       |
| - | ------------------------------------------------------------ | ------------------------------------------------------------------------- | ------------------------ | ------------------------ | ------------------------------------------- |
| 1 | **Lift bridge** (dumbbell segment)                           | span from standalone median (`base_med`) to bundled median (`bundle_med`) | `base_med`, `bundle_med` | both sets have `N >= 10` | direct delta annotation `"+$<lift> (<x>x)"` |
| 2 | **Standalone endpoint** (data-point marker, neutral)         | median budget when skill A appears without B                              | `base_med`               | always                   | legend "Standalone median"                  |
| 3 | **Bundled endpoint** (data-point marker, categorical/accent) | median budget when A and B co-occur                                       | `bundle_med`             | always                   | legend "Bundled median"                     |

## 4. Data it needs

- **Data shape:** paired comparison · **Grain:**
  `(source_id, base_skill, addon_skill)` · **Default span:** rolling `90 days`
  · **Freshness:** daily rollup.
- **Clean entities:** `_inputs/project`, `_inputs/project-skill`,
  `_inputs/risk-project`.
- **View-ready structure:**
  `rows: [{ source_id, base_skill, addon_skill, n_base, n_bundle, base_med_usd,
  bundle_med_usd, lift_usd, lift_ratio }]`

## 5. Calculation

Delegates to `_algorithms/skill-opportunity-and-fair-rate.md` (requires
`n_base >= 10` and `n_bundle >= 10`; excludes `abusive_high`).

## 6. Parameters

| parameter                | value             | reason                                                         | tunable |
| ------------------------ | ----------------- | -------------------------------------------------------------- | ------- |
| `max_pairs_per_platform` | `5` (top by lift) | keeps horizontal dumbbell readable across multi-platform views | yes     |

## 7. More than one series or variable

Rows prefix the platform name and tint endpoints via `categorical-color`.

## 8. States (concrete)

| state (scope)                                | treatment | what the viewer sees                                          |
| -------------------------------------------- | --------- | ------------------------------------------------------------- |
| `TOO_FEW` (unit: pair `< 10` co-occurrences) | `hide`    | pair omitted until sample reaches `10`                        |
| `NO_DATA` (chart)                            | `replace` | notice "Not enough multi-skill project pairs (`N >= 10`) yet" |

## 10. Interaction

| alias | fills                                                                                             |
| ----- | ------------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, base skill (`N`, median), bundle (`N`, median), dollar lift, multiplier |
| `F`   | global `platforms`                                                                                |

- **URL parameters:** `platforms`.

## 11. Worked example

`Python -> +LLM/RAG` median budgets: `Mostaql` `$190 -> $640` (`+$450`,
`3.4x`), `Nafezly` `$140 -> $440` (`+$300`, `3.1x`), `Upwork` `$480 -> $1,450`
(`+$970`, `3.0x`).

## 12. Reading guide

- Longer bars indicate strong pricing leverage from upskilling into
  complementary adjacent stacks.
- **Does not prove:** causality — bundled projects are typically larger in
  scope and duration as well.

## 13. Open decisions

- None.
