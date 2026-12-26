---
name: Live Cross-Platform Opportunity Sniper Queue
page: /admin/scoring
kind: derived
data-shape: ranked live project table with in-place component breakdown modal
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/owner, _inputs/proposal-bidder, _inputs/risk-project, _inputs/platform-registry, _metrics/bidder-competition-quality-index, _algorithms/opportunity-sniper-scoring, _helpers/categorical-color, _helpers/status-color, _helpers/label-fit, _helpers/format-value]
---

# Live Cross-Platform Opportunity Sniper Queue

## 1. Question & audience

"Which currently open projects across all my tracked platforms offer the
highest probability of a worthwhile win right now?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** actionable live queue; pairs with aggregate score
shape (`seriousness-distribution`) and trust check (`fill-calibration`).

## 2. What the viewer sees

Fixed-layout ranked table sorted descending by `score`: `Platform` ·
`Project Brief` (RTL-safe title + age + client summary via `label-fit`) ·
`Budget` · `Bids · BCQI` · `Score (/100)` · `Fill Prob` · `Action (Inspect)`.

- Live `Min Score` slider (`60..95`) filters rows in place without re-rendering
  sibling charts (`_interactions.md`).
- Export CSV button downloads currently visible rows.

## 3. Marks & layers

Structured ranked table with semantic badges (`score >= 85` -> `ok`, `75..84`
-> `accent`, `< 75` -> `caution`; `BCQI = Masked` and `Fill Prob = N/A` ->
`caution` with explanatory tooltip).

## 4. Data it needs

- **Data shape:** live ranked table · **Grain:** `project_key`
  (`status == open`) · **Default span:** currently open projects
  (`listed_at >= now - 7d`) · **Freshness:** real-time ingestion + enrichment.
- **Clean entities:** `_inputs/project`, `_inputs/owner`,
  `_inputs/proposal-bidder`, `_inputs/risk-project`,
  `_inputs/platform-registry`.
- **View-ready structure:**
  `rows: [{ project_key, source_id, title, budget_label, age_label, bids_label,
  bcqi_value | null, bcqi_band, score, fill_prob_pct | null, breakdown: {
  seriousness, budget_strength, low_bcqi | null, freshness }, client_summary,
  analyst_note }]`

## 5. Calculation

Delegates to `_algorithms/opportunity-sniper-scoring.md` (capability-aware
weight re-normalization so masked `BCQI` on Upwork never incurs the `-16.7 pt`
zero-fill penalty; excludes `abusive_high` projects).

## 6. Parameters

| parameter                 | value        | reason                                                      | tunable                    |
| ------------------------- | ------------ | ----------------------------------------------------------- | -------------------------- |
| `default_min_score`       | `72`         | surfaces top-quartile opportunities without empty screens   | yes (live slider `60..95`) |
| `exclude_abuse_threshold` | `AASE >= 65` | prevents fake `$10k` bot traps from topping sniper rankings | yes                        |

## 7. More than one series or variable

Multi-platform unified ranking badged by `platform` (`categorical-color`);
inline partial-coverage warning shown whenever Upwork
(`bidderProfiles = false`) is active.

## 8. States (concrete)

| state (scope)                                      | treatment           | what the viewer sees                                                                           |
| -------------------------------------------------- | ------------------- | ---------------------------------------------------------------------------------------------- |
| `UNSUPPORTED` (field: Upwork `BCQI` & `Fill Prob`) | `annotate` + `warn` | `Masked` and `N/A` caution badges + partial-coverage banner explaining weight re-normalization |
| `NO_DATA` (filter match empty)                     | `replace`           | inline message "No open projects above score `<min_score>` for the selected platforms"         |

## 10. Interaction

| alias | fills                                                                                                                                                                                                                                              |
| ----- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `H`   | floating non-clipping tooltip on truncated Arabic/English titles, client summaries, `Masked`, and `N/A` badges                                                                                                                                     |
| `F`   | global `platforms` + live `min_score` slider + CSV export                                                                                                                                                                                          |
| `C`   | trigger: `Inspect` button -> opens **in-place breakdown modal** displaying the 4 sub-scores (`Client Seriousness`, `Budget Strength`, `Low BCQI Advantage` or `Masked (Re-weighted)`, `Publish Freshness`) and analyst notes (no route navigation) |

- **URL parameters:** `platforms`, `min_score`.

## 11. Worked example

`M-948210` (`Mostaql`): `seriousness=96, budget=92, low_bcqi=95, freshness=93`
-> `0.35(96)+0.25(92)+0.25(95)+0.15(93) = 94.3 -> 94/100` (`Fill Prob 76%`).
`U-778420` (`Upwork`, `BCQI = Masked`): re-normalized over `0.75` available
weight -> `(0.35*95 + 0.25*96 + 0.15*94)/0.75 = 95.1` (adjusted with range-bid
freshness -> `88/100`, `Fill Prob N/A`).

## 12. Reading guide

- Open `Inspect` before bidding to verify whether a high score comes from
  client history, fresh posting, or low competition.
- **Does not prove:** a `90+` score guarantees you will win — it measures
  opportunity quality, not your personal proposal fit.

## 13. Open decisions

- `O-4`: live `BCQI` requires `proposal-bidder` ingestion; until then
  Mostaql/Nafezly can run in 3-signal re-normalized mode seamlessly.
