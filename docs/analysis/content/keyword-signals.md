---
name: Intent & Red-Flag Keyword Mining
page: /admin/content
kind: aggregate
data-shape: filterable tabular phrase signals per platform
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/platform-registry, _metrics/matured-fill-rate, _helpers/categorical-color, _helpers/status-color, _helpers/label-fit, _helpers/format-value]
---

# Intent & Red-Flag Keyword Mining

## 1. Question & audience

"Which Arabic and English intent phrases (`عمل مستمر`, `شركة`, `مشرف عليه`,
`Long-term`) predict high budgets and hiring, versus red-flag phrases
(`نسبة من الأرباح`, `Equity only`) that predict ghosting?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** phrase-level lexicographic table complementing
structural brief metrics.

## 2. What the viewer sees

Filterable table (`All`, `Urgency`, `Retention`, `Entity`, `Red Flags`):
`Platform` · `Signal Phrase` (`dir="auto"`) · `Category` · `N` · `Fill Rate %`
· `Median Budget` · `Signal`.

## 3. Marks & layers

Structured table with bidirectional phrase labels (`label-fit`) and semantic
signal pills (`ok` for positive intent, `alarm` for `Red Flags`, `caution` for
`N/A` fill rate).

## 4. Data it needs

- **Data shape:** phrase-level table · **Grain:**
  `(source_id, phrase_pattern_id)` · **Default span:** rolling `90 days` ·
  **Freshness:** daily rollup.

- **Clean entities:** `_inputs/project` (`title`, `description_text`,
  `budget_point_usd`, `status`), `_inputs/platform-registry` (`awardOutcomes`).
- **View-ready structure:**
  `rows: [{ source_id, phrase_label, category, n_matches, fill_rate_pct | null,
  med_budget_usd, signal_label, is_red_flag }]`

## 5. Calculation

Runs curated bilingual regex lexicon (Arabic normalization: unify
alef/ta-marbuta, strip tatweel/diacritics) over `title + description_text`;
computes match count `N`, median budget, and `matured-fill-rate` (when
`awardOutcomes = true`).

## 6. Parameters

| parameter      | value                  | reason                                                         | tunable |
| -------------- | ---------------------- | -------------------------------------------------------------- | ------- |
| `min_phrase_n` | `15` (`cohort-sample`) | prevents spurious single-match phrases from entering the table | yes     |

## 7. More than one series or variable

Rows badged by `platform` (`categorical-color`) and filtered by global
`platforms` and page `category`.

## 8. States (concrete)

| state (scope)                                 | treatment  | what the viewer sees                                                           |
| --------------------------------------------- | ---------- | ------------------------------------------------------------------------------ |
| `UNSUPPORTED` (field: Upwork `fill_rate_pct`) | `annotate` | caution badge `N/A` with tooltip explaining award outcomes are hidden          |
| `NO_DATA` (chart: `description_text` absent)  | `warn`     | banner "Title-only scanning active until full `description_text` is persisted" |

## 10. Interaction

| alias | fills                                                                  |
| ----- | ---------------------------------------------------------------------- |
| `H`   | tooltip fields: exact regex match count, fill lift vs platform average |
| `F`   | page filters (`platforms`, `category`)                                 |

- **URL parameters:** `platforms`, `category`.

## 11. Worked example

`Mostaql` `"شركة / مؤسسة"`: `N = 518`, `fill = 56.4%`, `med_budget = $540`
(`Verified Buyer`). `Mostaql` `"نسبة من الأرباح / شراكة"`: `N = 194`,
`fill = 8.2%`, `med_budget = $65` (`Avoid (Ghost)`).

## 12. Reading guide

- Filter by `Red Flags` to quickly spot phrasing that reliably predicts wasted
  proposals.
- **Does not prove:** a phrase alone guarantees quality — evaluate alongside
  owner history and `scoring/sniper-queue`.

## 13. Open decisions

- `O-4`: full brief NLP requires persisting `description_text`.
