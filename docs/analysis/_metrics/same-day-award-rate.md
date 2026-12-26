# Metric: same-day (24 h) award rate

Percentage of projects listed on local day `D` that were awarded within
`24 hours` of `listed_at`.

- **Used by:** `overview/market-pulse`.
- **Requires:** platform capability `awardOutcomes = true`. Without it the
  metric is `UNSUPPORTED` (`NULL`, never `0`).
- **Input:** `_inputs/project` (`source_id`, `listed_at`, `awarded_at`,
  `is_duplicate_of`).
- **Definition:**
  `100 * count(awarded_at IS NOT NULL AND (awarded_at - listed_at) <= 24h) /
  count(listed on D)`.
  Measured as rolling 24 hours from `listed_at` so late-evening listings (e.g.,
  23:30) are evaluated fairly (open decision O-2).
- **Maturity:** day `D` is final when `end_of_local_day(D) + 24h <= now`; the
  latest two days are `PROVISIONAL`.
- **Minimum sample:** days with denominator `< day-denominator` (`20`) are
  `TOO_FEW` and emit `NULL`.
- **Distinction:** not identical to "awards occurring on day D" (which counts
  awards whose `awarded_at` falls on `D` regardless of listing date).
- **Precision:** computed at full float precision; displayed with `1` decimal
  in tooltips, `0` on axes (`C-6`).
