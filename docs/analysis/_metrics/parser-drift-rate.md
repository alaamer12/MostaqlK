# Metric: parser DOM drift rate (%)

Daily share of extracted field observations that fell back from deterministic
structural extraction to heuristic inference or failed.

- **Used by:** `telemetry/parser-dom-drift`, `overview/market-pulse`
  (operational alert trigger).
- **Input:** `_inputs/pipeline-telemetry` (`parser-drift-log`).
- **Definition:**
  `100 * count(extraction_source IN {inference_fallback, failed} OR drift_code
  IS NOT NULL) / count(all field observations)` per `(source_id, local_day)`.
- **Alert thresholds:** `caution` when `>= 5.0%` on any core field (`budget`,
  `hire_rate`, `proposal_count`); `alarm` when `>= 15.0%` or any `failed` spike
  `>= 3.0%`.
- **Live pipeline note:** on live project `1295093`, all `11` fields extracted
  with `structural` (confidence `1.0`), while `NormalizeBudget` logged
  `DRIFT_SHAPE_CHANGED` because fixed-price `"$1,000.00"` arrived against
  expected shape `Range`. Distinguishing **shape drift** (recoverable) from
  **extraction failure** prevents false severity escalation.
