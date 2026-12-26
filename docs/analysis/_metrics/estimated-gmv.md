# Metric: estimated GMV (posted & awarded USD)

Estimated marketplace gross merchandise value from normalized project budgets.

- **Used by:** `economics/posted-gmv`.
- **Input:** `_inputs/project` (`budget_point_usd`, `status`, `awarded_at`),
  `_inputs/owner` (`hiring_rate_percent`), `_inputs/platform-registry`
  (`awardOutcomes`).
- **Definitions:**
  - **Posted Est. GMV:** `sum(budget_point_usd)` for non-duplicate,
    sanity-bounded (`0 < budget <= 1,000,000`), non-`abusive_high` projects
    listed in period `P`.
  - **Awarded Est. GMV (exact-outcome platforms, `awardOutcomes = true`):**
    `sum(budget_point_usd)` for projects awarded in period `P`.
  - **Awarded Est. GMV (masked-outcome platforms, `awardOutcomes = false`,
    e.g., Upwork):** proxy
    `sum(budget_point_usd * clamp(owner.hiring_rate_percent / 100, 0.05, 0.95))`
    with missing owner hire rates falling back to the platform's rolling prior
    (`0.42`). Always tagged `ESTIMATED` with explicit proxy banner.
- **Outlier exclusion:** projects flagged `verdict = abusive_high` (fake $10k
  spam) are excluded from GMV sums and their excluded count is surfaced
  (`C-11`).
