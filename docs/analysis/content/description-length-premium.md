---
name: Description Length & Bilingual Technical Premium
page: /admin/content
kind: aggregate
data-shape: ordered categorical comparison (median budget USD by word-count bucket)
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/risk-project, _helpers/categorical-color, _helpers/domain-fit, _helpers/format-value]
---

# Description Length & Bilingual Technical Premium

## 1. Question & audience

"How strongly does brief length (word count) correlate with higher median
project budgets across platforms?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** continuous text-length effect; distinct from file
attachments (`attachment-lift`) and specific phrases (`keyword-signals`).

## 2. What the viewer sees

|   | meaning                                                                                        | unit / scale                   |
| - | ---------------------------------------------------------------------------------------------- | ------------------------------ |
| X | 4 description word-count buckets (`< 30 Words`, `30–100 Words`, `100–300 Words`, `300+ Words`) | ordered categorical            |
| Y | median posted budget (`USD`)                                                                   | USD, zero-based (`domain-fit`) |

## 3. Marks & layers

| # | drawable (role)                                       | represents                                            | source           | drawn when                           | label                                   |
| - | ----------------------------------------------------- | ----------------------------------------------------- | ---------------- | ------------------------------------ | --------------------------------------- |
| 1 | **Median budget bars** (data series, grouped columns) | median clean `budget_point_usd` per word-count bucket | `med_budget_usd` | `description_word_count IS NOT NULL` | legend = platform (`categorical-color`) |

## 4. Data it needs

- **Data shape:** ordered categorical medians · **Grain:**
  `(source_id, length_bucket)` · **Default span:** rolling `90 days` ·
  **Freshness:** daily rollup.

- **Clean entities:** `_inputs/project` (`description_word_count`,
  `budget_point_usd`), `_inputs/risk-project` (`verdict`).
- **View-ready structure:**
  `rows: [{ source_id, length_bucket, n_projects, med_budget_usd, iqr_lo,
  iqr_hi }]`

## 5. Calculation

Excludes `abusive_high` and `NULL` budgets/descriptions; groups clean projects
into the 4 word-count buckets (tokenized whitespace-aware for both Arabic and
English); computes median and IQR per `(source_id, length_bucket)`.

## 6. Parameters

| parameter      | value                           | reason                                                       | tunable |
| -------------- | ------------------------------- | ------------------------------------------------------------ | ------- |
| `word_buckets` | `<30 · 30–100 · 100–300 · 300+` | separates 1-line vague posts from structured technical specs | yes     |

## 7. More than one series or variable

Series entity: `platform` (`C-3` grouped bars for `2–4`, small multiples for
`5+`).

## 8. States (concrete)

| state (scope)                                                         | treatment  | what the viewer sees                                                             |
| --------------------------------------------------------------------- | ---------- | -------------------------------------------------------------------------------- |
| `NO_DATA` (chart: `0` enriched projects with non-empty `description`) | `replace`  | empty card "No brief forensics indexed yet" until enriched descriptions populate |
| `TOO_FEW` (unit: bucket `< 15` projects)                              | `annotate` | muted bar + tooltip noting thin bucket sample                                    |

## 10. Interaction

| alias | fills                                                                                 |
| ----- | ------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, word-count bucket, median budget (`USD`), `IQR`, sample `N` |
| `S`   | selectable: platform series                                                           |
| `F`   | global `platforms`                                                                    |

- **URL parameters:** `platforms`.

## 11. Worked example

`Mostaql`: `<30 words` = `$120`, `30–100` = `$240`, `100–300` = `$410`, `300+`
= `$490` (`4.1x` premium). `Upwork`: `$290 -> $1,480` (`5.1x`).

## 12. Reading guide

- Longer briefs signal complex scope and higher willingness to pay.
- **Does not prove:** AI-generated boilerplate fluff earns higher conversion —
  combine with `abuse/abuse-archetypes` (`description_specificity`).

## 13. Open decisions

- `O-4` (resolved): `projects.description` is already persisted in SQLite
  (`DetailParser.ExtractDescription` -> `ProjectRepository.UpsertDetailsAsync`)
  and `description_word_count` is already projected into DuckDB
  `projection_projects`.
