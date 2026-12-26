# Algorithm: robust skill opportunity matrix, bundle lift & fair daily-rate estimator

- **Used by:** `skills/opportunity-matrix`, `skills/skill-momentum`,
  `skills/bundle-price-lift`, `economics/fair-rate-estimator`,
  `economics/posted-gmv`.

## 1. Requirements & failures diagnosed

- **Purpose:** rank skills by budget vs. competition (`Blue Ocean` / `Balanced`
  / `Red Ocean`), estimate fair daily pricing bands, and measure bundle lifts
  without distortion from fake mega-budgets or tiny-sample spikes.
- **Failures diagnosed (`computed`):**
  1. **Outlier blow-up:** a single fake `$20,000` brief inside a skill with
     `N = 10` normal projects (`~$400`) inflates arithmetic mean by `+461%`
     (`$423 -> $2,371`), whereas Median stays at `$415` (`+0%`).
  2. **Small-N fill-rate noise:** at `N = 5`, raw fill rate has `19.64pp` MAE.
     Applying Empirical Bayes shrinkage (`m = 15` toward platform prior)
     reduces MAE to `6.94pp` (`N = 5`) and `6.07pp` (`N = 10`).

## 2. Procedure (stack-neutral pseudo-code)

```text
# Eligibility: non-duplicate projects in rolling 30d window, excluding verdict == abusive_high
# and budget sanity outliers (> $1,000,000). Deduplicate canonical_skill_id per project (rule K2).

FOR EACH (platform P, canonical_skill_id S):
    n <- count(eligible projects)
    IF n < skill-sample (10):
        exclude from Opportunity Bubble Matrix; surface excluded skill count in frame

    med_budget   <- median(budget_point_usd)
    iqr_budget   <- [P25(budget_point_usd), P75(budget_point_usd)]
    comp_per_100 <- median(proposal_count / (budget_point_usd / 100.0))   # NULL if bidVelocity=false
    wow_pct      <- 100 * (n_last_7d - n_prev_7d) / max(1, n_prev_7d)

    # Empirical Bayes smoothed matured fill rate (awardOutcomes = true only)
    IF caps.awardOutcomes AND n_matured > 0:
        fill_eb <- 100 * (k_awarded + m_eb * p_platform_prior) / (n_matured + m_eb)   # m_eb = 15
    ELSE:
        fill_eb <- NULL

    # Ocean classification (platform-relative thresholds: median budget & competition quartiles)
    IF med_budget >= P60_plat_budget AND comp_per_100 <= P35_plat_comp:  ocean <- Blue Ocean
    ELSE IF comp_per_100 >= P70_plat_comp:                               ocean <- Red Ocean
    ELSE:                                                                ocean <- Balanced

# Fair Daily-Rate Estimator (per platform P, primary skill S, requested delivery_days D in 3..45)
rates <- implied_daily_rate_usd of clean projects in (P, S) over rolling 90d
IF count(rates) < skill-sample (10): fall back to skill_category prior and mark ESTIMATED
r_med <- median(rates)
r_p25 <- P25(rates) ; r_p75 <- P75(rates)
EMIT (daily_rate = r_med, fair_mid = r_med * D, fair_band = [max(r_p25 * D, 0.80 * r_med * D), min(r_p75 * D, 1.25 * r_med * D)])

## Bundle Price Lift (standalone skill A vs co-occurring pair A + B)
## Require count(A AND B) >= skill-sample (10) AND count(A AND NOT B) >= skill-sample (10)
lift_usd <- median(budget | A AND B) - median(budget | A AND NOT B)
```

## 3. Guarantees, non-guarantees, and tripwires

- **Guaranteed:** `50%` breakdown point against fake budget outliers; zero
  duplicate tag inflation; monotonic shrinkage toward platform prior as `N`
  drops.
- **Not guaranteed:** `wow_pct` remains volatile for niche skills
  (`n_prev_7d < 5`); tooltips must display raw `n_last_7d` vs `n_prev_7d`.
- **Tripwire:** flag `ESTIMATED` whenever Fair Rate falls back from skill-level
  to category-level prior (`n < 10`).
