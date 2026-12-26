---
name: Day-21 Auto-Close & Day-45 Post-Close Latent Hire Recovery (Mostaql Exclusive)
page: /admin/lifecycle
kind: aggregate
data-shape: monthly 100% stacked cohort outcomes
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/status-log, _inputs/platform-registry, _metrics/matured-fill-rate, _helpers/status-color, _helpers/format-value]
---

# Day-21 Auto-Close & Day-45 Post-Close Latent Hire Recovery (Mostaql Exclusive)

## 1. Question & audience

"How many Mostaql projects that looked dead after the 21-day auto-close
actually hired someone between day 21 and day 45?" Used by analysts auditing
true marketplace fill rate.
Literacy tier: **A** (`C-1`).
**Consolidation check:** platform-exclusive chart unlocked **only** when
`mostaql` is in `platforms` (`exclusiveCapabilities.dormantAudit45d`). Never
blended into cross-platform charts because Nafezly and Upwork lack this
post-close audit trail.

## 2. What the viewer sees

|   | meaning                                                        | unit / scale                     |
| - | -------------------------------------------------------------- | -------------------------------- |
| X | monthly publication cohort (last `6` fully 45d-matured months) | chronological month labels       |
| Y | share of cohort in each 45-day final disposition               | `0–100%` stacked bar, zero-based |

- Frame (`C-2`): Mostaql platform badge + exclusive-signal pill + headline chip
  ("`+<x>pp` Latent Hire Lift") + as-of.

## 3. Marks & layers

| # | drawable (role)                                                       | represents                              | source             | drawn when         | label                                                 |
| - | --------------------------------------------------------------------- | --------------------------------------- | ------------------ | ------------------ | ----------------------------------------------------- |
| 1 | **Active Award (`<=14d`)** (data series, stacked segment)             | awarded within active window            | `active_award_pct` | `mostaql` selected | legend "Active Award (<=14d)" (`categorical` Mostaql) |
| 2 | **Latent Post-Close Hire (`21d–45d`)** (data series, stacked segment) | hired after day-21 expiry               | `latent_hire_pct`  | `mostaql` selected | legend "Latent Post-Close Hire (21d–45d)" (`ok` role) |
| 3 | **Manual Early Close (`<20.5d`)** (data series, stacked segment)      | closed by client before auto-close      | `manual_close_pct` | `mostaql` selected | legend "Manual Early Close (<20.5d)" (`caution` role) |
| 4 | **Day-21 Auto-Close Dead-End** (data series, stacked segment)         | expired at 21d with no hire through 45d | `dead_end_pct`     | `mostaql` selected | legend "Day-21 Auto-Close Dead-End" (`alarm` role)    |

## 4. Data it needs

- **Data shape:** monthly cohort composition · **Grain:** `publish_month`
  (Mostaql only) · **Default span:** last `6` cohorts matured `>= 45 days` ·
  **Freshness:** monthly cohort close + daily audit re-check.

- **Clean entities:** `_inputs/project`, `_inputs/status-log`
  (`is_auto_closed_21d`, `is_latent_hire_45d`), `_inputs/platform-registry`.
- **View-ready structure:**
  `rows: [{ cohort_month, n_cohort, active_award_pct, latent_hire_pct,
  manual_close_pct, dead_end_pct }]`

## 5. Calculation

```text
FOR EACH month M with end_of_month(M) + 45d <= now (Mostaql only, matching tier):
    partition non-duplicate projects into 4 mutually exclusive 45d outcomes summing to 100%:
      active_award, latent_hire_45d, manual_early_close, auto_close_dead_end
    latent_lift_pp <- mean(latent_hire_pct over visible cohorts)
```

## 6. Parameters

| parameter            | value     | reason                                                                                                                | tunable |
| -------------------- | --------- | --------------------------------------------------------------------------------------------------------------------- | ------- |
| `audit_horizon_days` | `45 days` | Mostaql clients frequently finalize negotiation offline/in messages up to ~3 weeks after day-21 auto-close (`stated`) | yes     |

## 7. More than one series or variable

Single platform (`mostaql`); 4 mutually exclusive outcome segments styled via
semantic status roles (`C-4`). Zone is completely hidden when `mostaql` is not
selected.

## 8. States (concrete)

| state (scope)                                           | treatment  | what the viewer sees                                                                    |
| ------------------------------------------------------- | ---------- | --------------------------------------------------------------------------------------- |
| `UNSUPPORTED` (Mostaql deselected)                      | `hide`     | entire exclusive zone is omitted cleanly                                                |
| `LOW_HISTORY` (chart: `< 45d` history)                  | `replace`  | notice "45-day post-close audit activates once the first cohort reaches 45 days of age" |
| `PROVISIONAL` (unit: latest cohort between 21d and 45d) | `annotate` | hatched cap + tooltip "Still inside 21d–45d latent audit window"                        |

## 10. Interaction

| alias | fills                                                                            |
| ----- | -------------------------------------------------------------------------------- |
| `H`   | tooltip fields: cohort month, cohort `N`, exact count and `%` for all 4 outcomes |
| `F`   | honors `tier` and hides when `mostaql` is absent from `platforms`                |

- **URL parameters:** `platforms`, `tier`.

## 11. Worked example

For the `Nov Cohort` (`N = 3,420`): `active_award = 42.6%`,
`latent_hire = 2.6%` (`89` recovered hires), `manual_close = 13.8%`,
`dead_end = 41.0%` (sum = `100.0%`). True 45d audited fill rate =
`42.6 + 2.6 = 45.2%`.

## 12. Reading guide

- Explains why `overview`'s 45d audited fill rate sits ~`2–3pp` higher than the
  21d fill rate.
- **Does not prove:** a project that auto-closed is still worth bidding on
  (bidding closes at day 21); latent hires happen among freelancers who already
  submitted earlier.

## 13. Open decisions

- `O-4`: requires a low-frequency Day-30 and Day-45 audit re-poll pass in
  `status-log` for closed Mostaql projects.
