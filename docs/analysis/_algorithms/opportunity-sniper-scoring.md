# Algorithm: capability-aware Opportunity Sniper & Beta-Binomial fill calibration

- **Used by:** `scoring/sniper-queue`, `scoring/seriousness-distribution`,
  `scoring/fill-calibration`.

## 1. Requirements & failure diagnosed

- **Purpose:** rank live open projects across all selected platforms on a
  comparable `0..100` scale and calibrate predicted fill probabilities against
  realized 21-day awards.
- **Failures diagnosed (`computed`, `N = 1,000` runs):**
  1. **Cross-platform penalty bias:** zero-filling missing `BCQI` on Upwork
     creates a `-16.7 pt` mean downward bias (worst case `-23.7 pts`), pushing
     strong enterprise Upwork jobs artificially below mediocre Mostaql/Nafezly
     jobs. Re-normalizing available weights removes systematic bias (`3.9 pt`
     MAE).
  2. **Small-bin calibration wobble:** raw bin fill percentages at `N = 10`
     suffer `12.75pp` MAE (`25.0pp` P95 error). Beta-Binomial shrinkage
     (`m = 20`) cuts P95 error to `18.3pp` at `N = 10` and `15.0pp` at
     `N = 30`.

## 2. Sniper scoring procedure (pseudo-code)

```text
# Component sub-scores (each 0..100):
#   c_seriousness: weighted function of owner.hiring_rate_percent, completed_projects / lifetime_spend,
#                  account_age_days, supervised_escrow flag, and attachment/description richness
#   c_budget:      percentile rank of budget_point_usd within platform + primary skill (capped at 100)
#   c_low_bcqi:    100 - BCQI  IF caps.bidderProfiles ELSE NULL
#   c_freshness:   100 * exp(-listing_age_minutes / freshness_tau_min)   # default tau = 180 min

weights <- { seriousness: 0.35, budget: 0.25, low_bcqi: 0.25, freshness: 0.15 }
avail_w <- sum(weights[k] FOR k WHERE component[k] IS NOT NULL)
score   <- round(sum(weights[k] * component[k] FOR k WHERE component[k] IS NOT NULL) / avail_w)

# Guardrail: exclude abusive_high projects (AASE >= 65) from top sniper recommendations
# or display an explicit alarm badge so fake $10k spam never tops the queue.
```

## 3. Empirical fill probability calibration (`awardOutcomes = true` only)

```text
# Partition matured (listed_at <= now - 21d) scored projects into fixed predicted probability bins
# (e.g., 0-20%, 20-35%, 35-50%, 50-65%, 65-80%, 80-100%; displayed by bin midpoint):
FOR EACH bin b on platform P:
    n_b <- count(matured projects in bin b)
    k_b <- count(awarded projects in bin b)
    IF n_b < calibration-bin (30):
        mark bin TOO_FEW
    p_raw    <- k_b / n_b
    p_shrunk <- (k_b + m * p_platform_prior) / (n_b + m)     # m = 20 pseudo-observations
    EMIT (bin_mid, n_b, realized_pct = 100 * p_raw, shrunk_pct = 100 * p_shrunk)
```

## 4. Guarantees, non-guarantees, and tripwires

- **Guaranteed:** comparable `[0, 100]` scale across full-telemetry and masked
  platforms; fake `abusive_high` projects cannot silently hijack top sniper
  ranks.
- **Not guaranteed:** Upwork fill probabilities remain `UNSUPPORTED` (`N/A`)
  until award outcomes are observable; calibration is never extrapolated across
  platforms.
- **Tripwire:** alert if Expected Calibration Error
  (`ECE = sum((n_b / N) * |realized_b - pred_b|)`) exceeds `8.0pp` over 30d
  matured cohorts (signals weight re-fit needed).
