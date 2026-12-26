# Metric: implied daily rate (USD per day)

Normalized asking budget per stated delivery day.

- **Used by:** `_algorithms/robust-log-shock`,
  `_algorithms/aase-abuse-scoring`, `abuse/economic-shock-curve`,
  `economics/fair-rate-estimator`.
- **Input:** `_inputs/project` (`budget_point_usd`, `delivery_days`,
  `is_recurring`).
- **Definition:** `budget_point_usd / delivery_days` (both strictly positive).
- **Preconditions:** if `budget_point_usd IS NULL` or `delivery_days IS NULL`
  or `delivery_days <= 0` -> metric is `NULL` and the row is skipped from
  rolling medians/MAD baselines (never coerce an unknown duration to `1` day).
- **Recurring projects:** when `is_recurring = true` (e.g., monthly retainer
  `$2,500/mo`), `delivery_days` represents the billing cycle (`30` days); never
  annualize.
- **Worked check (live project `1295093`):**
  `$1,000.00 / 30 days = $33.33/day`.
