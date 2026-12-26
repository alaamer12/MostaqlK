---
name: Data Asymmetry & Completeness Breakdown
page: /admin/parity
kind: raw
data-shape: horizontal stacked capability counts (HAVE / HAVE MORE / HAVE NOT) per platform
interaction: interactive
variations: none
uses: [_inputs/platform-registry, _helpers/status-color, _helpers/categorical-color, _helpers/layout-panels, _helpers/format-value]
---

# Data Asymmetry & Completeness Breakdown

## 1. Question & audience

"Exactly which analytics capabilities does each platform HAVE
(`shared baseline`), HAVE MORE (`exclusive signals`), or HAVE NOT
(`masked gaps`), and where do those gaps or bonus charts live?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** summarizes `platform-registry` visually as stacked
horizontal bars, paired with per-platform scorecards, deep-dive audit cards,
and the 15-row diff matrix with CSV/JSON export.

## 2. What the viewer sees

|   | meaning                                                                            | unit / scale             |
| - | ---------------------------------------------------------------------------------- | ------------------------ |
| Y | each registered (or active-scope) platform with its baseline coverage `%`          | categorical              |
| X | count of declared capabilities across 3 segments (`HAVE`, `HAVE MORE`, `HAVE NOT`) | whole counts, zero-based |

## 3. Marks & layers

| # | drawable (role)                                                                  | represents                                     | source            | drawn when | label                                  |
| - | -------------------------------------------------------------------------------- | ---------------------------------------------- | ----------------- | ---------- | -------------------------------------- |
| 1 | **HAVE (Shared Baseline)** (data series, stacked bar segment, ok role)           | count of `12` baseline capabilities `== true`  | `have_count`      | always     | legend `"HAVE (Shared Baseline)"`      |
| 2 | **HAVE MORE (Exclusive Bonus)** (data series, stacked bar segment, accent role)  | count of `exclusive_capabilities`              | `exclusive_count` | always     | legend `"HAVE MORE (Exclusive Bonus)"` |
| 3 | **HAVE NOT (Missing / Masked)** (data series, stacked bar segment, caution role) | count of `12` baseline capabilities `== false` | `missing_count`   | always     | legend `"HAVE NOT (Missing / Masked)"` |

## 4. Data it needs

- **Data shape:** registry capability counts · **Grain:** `source_id` ·

  **Default span:** current registry configuration · **Freshness:** immediate
  on registry update.
- **Clean entities:** `_inputs/platform-registry`.
- **View-ready structure:**
  `rows: [{ source_id, baseline_coverage_pct, have_count, exclusive_count,
  missing_count }]`

## 5. Calculation

Direct counts from `_inputs/platform-registry`: `have = count(cap == true)`,
`missing = count(cap == false)`, `exclusive = count(exclusive_capabilities)`.

## 6. Parameters

None (derived strictly from `platform-registry`).

## 7. More than one series or variable

Works for `1..N` registered platforms; `3` semantic status segments (`ok`,
`accent`, `caution`) rather than categorical colors (`C-4`).

## 8. States (concrete)

| state (scope)                                | treatment | what the viewer sees                     |
| -------------------------------------------- | --------- | ---------------------------------------- |
| `NO_DATA` (chart: zero platforms registered) | `replace` | empty card pointing to `/admin/settings` |

## 10. Interaction

| alias | fills                                                                                                              |
| ----- | ------------------------------------------------------------------------------------------------------------------ |
| `H`   | tooltip fields: platform, `HAVE`, `HAVE MORE`, `HAVE NOT` counts, baseline coverage `%`                            |
| `F`   | `parity_scope` (`all` \| `selected`), `parity_filter`, `parity_focus` + CSV & JSON report export                   |
| `C`   | destination buttons in deep-dive cards and diff matrix navigate directly to each signal's chart (see Redirections) |

- **URL parameters:** `platforms`, `parity_scope`, `parity_filter`.

### Redirections

- **Trigger:** click `Open Chart` or route link (`lifecycle ->`,
  `economics ->`, `clients ->`, etc.) on any exclusive or baseline capability
  row.
- **Destination route:** the `route` declared in `_inputs/platform-registry`
  (all verified within the 13 routes of `_context.md`).
- **Parameters carried:** `platforms` (if clicking a platform's exclusive
  capability while that platform is unselected, automatically appends that
  `source_id` to `platforms` and notifies via toast).
- **Open mode:** same-tab route transition; Back returns to `/admin/parity`
  with previous filter state.

## 11. Worked example

Current 3-platform registry (`12` baseline + `3` exclusive):

- `Mostaql`: `12 HAVE`, `+1 HAVE MORE` (`dormantAudit45d`), `0 HAVE NOT`
  (`100%` baseline).
- `Nafezly`: `12 HAVE`, `+1 HAVE MORE` (`supervisedEscrow`), `0 HAVE NOT`
  (`100%` baseline — `attachments` became public 2026-12-12 via project-card
  CDN chips).
- `Upwork`: `7 HAVE`, `+1 HAVE MORE` (`connectsAndSpend`), `5 HAVE NOT` (`58%`
  baseline).

## 12. Reading guide

- Use this page to audit why a chart omits a platform or shows a bonus
  exclusive section before debugging the scraper.
- **Does not prove:** a `HAVE` flag guarantees 100% live parser health — verify
  live extraction drift on `telemetry/parser-dom-drift`.

## 13. Open decisions

- None.
