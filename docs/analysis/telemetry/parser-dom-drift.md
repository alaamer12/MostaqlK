---
name: 14-Day Parser DOM Drift Rate (%)
page: /admin/telemetry
kind: aggregate
data-shape: daily time series (% fallback/drift rate) per platform
interaction: interactive
variations: none
uses: [_inputs/pipeline-telemetry, _metrics/parser-drift-rate, _helpers/categorical-color, _helpers/status-color, _helpers/domain-fit, _helpers/format-value]
---

# 14-Day Parser DOM Drift Rate (%)

## 1. Question & audience

"Are target platform HTML structures changing and forcing our parser from
deterministic `StructuralExtractor` onto heuristic `InferenceEngine` fallback
(or shape drift)?" Used daily by scraper engineers.
Literacy tier: **A** (`C-1`).
**Consolidation check:** pairs with real-time per-platform RPM/DWRR control
cards above and raw VARIANT payload inspector below.

## 2. What the viewer sees

|   | meaning                             | unit / scale                                                                                            |
| - | ----------------------------------- | ------------------------------------------------------------------------------------------------------- |
| X | local calendar day (last `14` days) | chronological dates                                                                                     |
| Y | daily `parser-drift-rate` (%)       | `%`, zero-based (`domain-fit`, auto-expanding above `10%` if an outage occurs — never clipped at `10%`) |

## 3. Marks & layers

| # | drawable (role)                                                    | represents                                             | source           | drawn when           | label                                                    |
| - | ------------------------------------------------------------------ | ------------------------------------------------------ | ---------------- | -------------------- | -------------------------------------------------------- |
| 1 | **Fallback/drift rate** (data series, straight segments + markers) | daily `%` of field parses triggering fallback or drift | `drift_rate_pct` | always               | legend = `"<platform> Fallback %"` (`categorical-color`) |
| 2 | **Caution threshold** (reference line, dashed caution)             | `5.0%` DOM drift warning level                         | constant `5.0%`  | always               | edge label `"5% Drift Watch"`                            |
| 3 | **Alarm threshold** (reference line, dashed alarm)                 | `15.0%` critical parser breakage level                 | constant `15.0%` | when domain `>= 12%` | edge label `"15% Critical"`                              |

## 4. Data it needs

- **Data shape:** daily percentage series · **Grain:** `(source_id, local_day)`
  · **Default span:** last `14` days · **Freshness:** real-time per scrape run.
- **Clean entities:** `_inputs/pipeline-telemetry` (`parser-drift-log`).
- **View-ready structure:**
  `rows: [{ source_id, local_day, total_fields, structural_hits,
  inference_fallbacks, shape_drifts, hard_failures, drift_rate_pct }]`

## 5. Calculation

Delegates to `_metrics/parser-drift-rate.md`. Separately surfaces
`shape_drifts` (like live project `1295093`'s `DRIFT_SHAPE_CHANGED` on fixed
budget `"$1,000.00"`) vs `inference_fallbacks` and `hard_failures` in the
tooltip.

## 6. Parameters

| parameter                   | value            | reason                                                                         | tunable |
| --------------------------- | ---------------- | ------------------------------------------------------------------------------ | ------- |
| `caution_pct` / `alarm_pct` | `5.0%` / `15.0%` | catches silent selector changes before extraction fails completely (`assumed`) | yes     |

## 7. More than one series or variable

Series entity: `platform` (`C-3` overlay for `2–4`, small multiples for `5+`).

## 8. States (concrete)

| state (scope)                                            | treatment  | what the viewer sees                                 |
| -------------------------------------------------------- | ---------- | ---------------------------------------------------- |
| `NO_DATA` (chart)                                        | `replace`  | empty card "Telemetry stream is currently idle"      |
| `STALE` (series: platform paused or `> 2` cycles silent) | `annotate` | caution pill on platform card + break in line (`M3`) |
| `PROVISIONAL` (unit: today)                              | `annotate` | hollow marker on current day                         |

## 10. Interaction

| alias | fills                                                                                                                                                    |
| ----- | -------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, date, total drift `%`, breakdown (`structural`, `inference_fallback`, `shape_drift`, `hard_failure`), top drifting `field_key` |
| `S`   | selectable: platform lines                                                                                                                               |
| `F`   | global `platforms`                                                                                                                                       |

- **URL parameters:** `platforms`.

## 11. Worked example

Live Mostaql probe on project `1295093`: `11` fields parsed via `structural`
(`100%` structural extraction), `1` normalizer shape drift (`budget`: expected
`Range`, observed `Exact "$1,000.00"` -> `DRIFT_SHAPE_CHANGED`, recovered
cleanly). In a `360`-field day where `23` `hire_rate` fields hit inference
fallback: `23 / 360 * 100 = 6.39%` -> displayed `6.4%`, crossing the `5.0%`
Watch line.

## 12. Reading guide

- Distinguish recoverable **shape drift** (normalizer succeeded) from rising

  **inference fallback** (HTML selector broke and needs patching in
  `DetailParser`).
- **Does not prove:** `0%` drift means fresh data — always verify
  `HTTP 200 OK %` and `24h Polls` in the pipeline cards above.

## 13. Open decisions

- `O-4`: `FieldDriftLogger` currently writes `FieldProvenance` and
  `RequiresDriftLog` events to JSONL (`field-drift-*.jsonl`); add a
  SQLite/DuckDB `parser_drift_events` sink so this chart queries field-level
  provenance directly alongside `projection_telemetry`.
