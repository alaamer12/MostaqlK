---
name: Hiring Rate & Account Age Cohorts
page: /admin/clients
kind: aggregate
data-shape: tabular cohort comparison per platform
interaction: interactive
variations: none
uses: [_inputs/owner, _inputs/project, _helpers/categorical-color, _helpers/status-color, _helpers/format-value]
---

# Hiring Rate & Account Age Cohorts

## 1. Question & audience

"How much more reliably do veteran or verified high-spend clients hire — and
how much higher do they budget — compared to brand-new accounts?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** tabular cohort matrix giving concrete hire-rate and
budget thresholds per platform.

## 2. What the viewer sees

Table with columns: `Platform` · `Client Cohort` · `Owners (N)` · `Hire Rate %`
· `Median Budget` · `Signal` (`Prime Target` / `Verified Whale` /
`Low Conversion` / `High Ghost Risk`).

## 3. Marks & layers

Structured table with status role badges (`ok`, `caution`, `alarm`) and
platform badges (`categorical-color`).

## 4. Data it needs

- **Data shape:** cohort table · **Grain:** `(source_id, cohort_id)` ·

  **Default span:** rolling `90 days` · **Freshness:** daily rollup.

- **Clean entities:** `_inputs/owner` (`account_age_days`,
  `hiring_rate_percent`, `lifetime_spend_usd`, `payment_verified`),
  `_inputs/project` (`budget_point_usd`).
- **View-ready structure:**
  `rows: [{ source_id, cohort_label, n_owners, median_hire_rate_pct,
  median_budget_usd, signal_role }]`

## 5. Calculation

Buckets active owners by platform-relevant tenure/spend cohorts
(`Newcomer <30d`, `Growing 1–6m`, `Established 6–18m`, `Veteran 18+m`; on
Upwork also `Enterprise $10k+` vs `Unverified Newcomer`), computing median
non-null `hiring_rate_percent` and median clean `budget_point_usd`.

## 6. Parameters

| parameter           | value                  | reason                                        | tunable |
| ------------------- | ---------------------- | --------------------------------------------- | ------- |
| `min_cohort_owners` | `15` (`cohort-sample`) | avoids erratic median budgets on tiny cohorts | yes     |

## 7. More than one series or variable

Rows filtered by global `platforms` and grouped/badged by `source_id`.

## 8. States (concrete)

| state (scope)                                           | treatment  | what the viewer sees                             |
| ------------------------------------------------------- | ---------- | ------------------------------------------------ |
| `TOO_FEW` (unit: cohort `< 15` owners)                  | `annotate` | muted row with tooltip noting thin cohort sample |
| `NULL` (unit: all owners in newcomer cohort unverified) | `annotate` | shows `"Unverified"` instead of `0%` (rule `O3`) |

## 10. Interaction

| alias | fills                                                                                 |
| ----- | ------------------------------------------------------------------------------------- |
| `H`   | tooltip fields on `Hire Rate` and `Signal`: unverified owner share, `IQR` budget band |
| `F`   | global `platforms`                                                                    |

- **URL parameters:** `platforms`.

## 11. Worked example

`Mostaql Veteran (18+ mo)` (`N = 518`): `71.4%` hire rate, `$520` median budget
(`Prime Target`). `Mostaql Newcomer (<30d)` (`N = 1,148`): `26.4%` hire rate,
`$115` median budget (`High Ghost Risk`). Live owner `Ibrahim A.` (`138d`
tenure -> `Growing 1–6m`, `33.33%` hire rate, `$1,000` budget).

## 12. Reading guide

- Use cohort differences to calibrate bid prioritization alongside individual
  brief quality.
- **Does not prove:** every newcomer is a ghost — newcomers with attachments or
  specific specs still convert well.

## 13. Open decisions

- None.
