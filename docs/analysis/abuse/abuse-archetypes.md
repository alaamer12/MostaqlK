---
name: 30-Day Flagged Archetypes Breakdown & AASE Audit Queue
page: /admin/abuse
kind: derived
data-shape: horizontal categorical count bars + filterable audited project queue with in-place trace modal
interaction: interactive
variations: none
uses: [_inputs/risk-project, _inputs/project, _inputs/owner, _algorithms/aase-abuse-scoring, _helpers/categorical-color, _helpers/status-color, _helpers/label-fit, _helpers/domain-fit, _helpers/format-value]
---

# 30-Day Flagged Archetypes Breakdown & AASE Audit Queue

## 1. Question & audience

"What *kind* of abusive or misleading projects dominate each platform over the
last 30 days, and why did each individual project receive its AASE score?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** combines the 30-day archetype distribution bars with
the live, filterable AASE Audit Queue and per-project mathematical trace modal.

## 2. What the viewer sees

- **Chart (Archetype bars):** horizontal grouped bars across `5` categories
  (`Impossible $/Day Bot Spam`, `Peer-Dev Pricing Probe`,
  `Recurring Contract Trap`, `Lead-Gen / Phishing Magnet`,
  `Stale / Cost-Shock (Non-Abuse)`). X = `30-Day Audited Listings` (zero-based
  count).
- **Companion Audit Queue:** filterable by `verdict` pills (`All`,
  `Abusive >=65`, `Watch 45–64`, `Stale / Cost-Shock`, `Protected Clean`) and
  live `Min Score` slider (`0..90`, step `5`) patching rows in place + CSV
  export. Columns: `Platform` · `Project Brief & Owner` (RTL-safe `label-fit`)
  · `Budget · Days (Rate & Z)` · `Acct · Comms` · `AASE Score + Conf %` ·
  `Classification` · `Audit`.

## 3. Marks & layers

| # | drawable (role)                                                 | represents                                                                          | source             | drawn when | label                                                                  |
| - | --------------------------------------------------------------- | ----------------------------------------------------------------------------------- | ------------------ | ---------- | ---------------------------------------------------------------------- |
| 1 | **Archetype count bars** (data series, grouped horizontal bars) | 30-day project count per `(platform, archetype)`                                    | `n_listings`       | always     | legend = platform (`categorical-color`); direct count label at bar end |
| 2 | **Non-abuse separator** (annotation)                            | visually distinguishes `Stale / Cost-Shock (Non-Abuse)` from the 4 abuse archetypes | archetype metadata | always     | category suffix `"(Non-Abuse)"`                                        |

## 4. Data it needs

- **Data shape:** categorical counts + project-level queue · **Grain:**
  `(source_id, archetype)` and `project_key` · **Default span:** rolling
  `30 days` · **Freshness:** hourly scoring.
- **Clean entities:** `_inputs/risk-project`, `_inputs/project`,
  `_inputs/owner`.
- **View-ready structure:**
  `archetypes: [{ source_id, archetype, n_listings }]`,
  `queue: [{ project_key, source_id, title, client_name, client_role,
  budget_usd, days, is_recurring, daily_rate, z_rate, acct_age_days, age_hours,
  comms | null, bids | null, aase_score, confidence_pct, verdict, archetype,
  components: { s_eco, s_ghost | null, s_acct, s_brief, protected }, rationale
  }]`

## 5. Calculation

Delegates to `_algorithms/aase-abuse-scoring.md`; groups scored projects over
rolling `30d` by `(source_id, archetype)`.

## 6. Parameters

| parameter     | value     | reason                                   | tunable |
| ------------- | --------- | ---------------------------------------- | ------- |
| `window_days` | `30 days` | matches rolling economic baseline window | yes     |

## 7. More than one series or variable

Series entity: `platform` (`C-3` grouped bars for `2–4`, small multiples for
`5+`).

## 8. States (concrete)

| state (scope)                                     | treatment  | what the viewer sees                                                                  |
| ------------------------------------------------- | ---------- | ------------------------------------------------------------------------------------- |
| `UNSUPPORTED` (field: Upwork comms/bids in queue) | `annotate` | `Masked` in `Acct · Comms` cell + `72% conf` badge under score                        |
| `NO_DATA` (queue filter match empty)              | `replace`  | inline message "No listings match the current verdict filter and minimum abuse score" |

## 10. Interaction

| alias | fills                                                                                                                                                                                                                                                          |
| ----- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields on bars: platform, archetype, count, `%` of platform's audited rows; tooltip on queue titles: full RTL brief + mathematical rationale                                                                                                           |
| `S`   | selectable: platform bar groups                                                                                                                                                                                                                                |
| `F`   | page filters (`platforms`, `verdict`, live `min_score` slider) + CSV export                                                                                                                                                                                    |
| `C`   | trigger: `Audit` button on any queue row -> opens **in-place Audit Modal** showing exact `S_eco (Z)`, `S_ghost` (or `Masked`), `S_acct`, `S_brief` (with `Shield 0.58x` badge if active), confidence %, full rationale, and human-in-the-loop invariant notice |

- **URL parameters:** `platforms`, `verdict`, `min_score`.

## 11. Worked example (verified via `aase-abuse-scoring.md`)

- `M-2026-1204` (`Mostaql`, `$10k / 4d`, `3d acct`, `0 comms / 38 bids`,
  `spec 0.10`): `Score = 100.0`, `100% conf`, `abusive_high`
  (`Impossible $/Day Bot Spam`).
- `M-2026-1129` (`Mostaql`, `$5k / 90d`, `8d acct`, `2 comms / 46 bids`,
  `spec 0.92`): `Shield 0.58x -> Score = 24.6`, `stale_benchmark`
  (`Stale / Cost-Shock`).
- `U-2026-8841` (`Upwork`, `$9.5k / 5d`, `2d acct`, `comms/bids Masked`,
  `spec 0.14`): `Score = 89.1`, `72% conf`, `abusive_high`.
- Live Mostaql `1295093` (`$1k / 30d`, `138d acct`, `20 comms / 50 bids`,
  `33.33% hire`): `Score = 7.5`, `100% conf`, `clean`.

## 12. Reading guide

- Separating `Stale / Cost-Shock` from the 4 true abuse archetypes ensures
  legitimate slow buyers aren't mixed into fraud reports.
- **Does not prove:** automated moderation should delete flagged listings —
  AASE is strictly human-in-the-loop triage.

## 13. Open decisions

- `O-4`: deterministic `description_specificity` rubric and `client_role`
  extraction need implementation in `DetailParser` + normalizer pipeline.
