# Algorithm: robust log-space economic shock (`S_eco`)

First component of AASE and plotted standalone on `abuse/economic-shock-curve`.

- **Used by:** `_algorithms/aase-abuse-scoring`, `abuse/economic-shock-curve`.
- **Input:** `implied_daily_rate_usd` (`r`) and a platform's rolling 30-day
  clean rate distribution.

## Baseline learning (per platform, rolling 30 days)

```text
rates  <- implied_daily_rate_usd of non-duplicate projects on platform P in last 30 days,
          excluding NULL rates, sanity outliers (> $1M), and projects already labelled abusive_high
L      <- [ ln(r) FOR r IN rates ]
IF count(L) < baseline-pool (200):
    mark series ESTIMATED
    med_rate <- platform_default_median     # Mostaql $42/d, Nafezly $30/d, Upwork $105/d
    log_mad  <- 0.65
ELSE:
    centre   <- median(L)
    med_rate <- exp(centre)
    log_mad  <- max(0.25, median([ |x - centre| FOR x IN L ]))
spread <- 1.4826 * log_mad                  # consistency factor for normal std equivalence
```

## Shock evaluation

```text
z_rate <- (ln(max(1.0, r)) - ln(med_rate)) / spread
S_eco  <- 1.0 / (1.0 + exp(-k * (z_rate - z0)))     # 0..1 (displayed as 0..100%)
```

## Parameters

| name              | value     | reason                                                                                    | tunable |
| ----------------- | --------- | ----------------------------------------------------------------------------------------- | ------- |
| `k`               | `1.5`     | logistic steepness: transitions `10% -> 90%` across `~2.9` z-units                        | yes     |
| `z0`              | `1.8`     | logistic midpoint (`S_eco = 50%` at `~5.7x` platform median with `log_mad = 0.65`)        | yes     |
| `default_log_mad` | `0.65`    | fallback dispersion until `baseline-pool` (`200`) is reached                              | yes     |
| `mad_floor`       | `0.25`    | prevents division explosion if a small platform clusters tightly around one fixed bracket | yes     |
| `rolling_window`  | `30 days` | adapts smoothly to seasonal or currency inflation without absorbing one-day spam          | yes     |

## Guarantees & non-guarantees

- **Guaranteed:** `50%` breakdown point against extreme fake budgets; strictly
  scale-invariant (doubling all platform prices shifts `ln(med_rate)`
  identically, leaving `z_rate` unchanged).
- **Not guaranteed:** does not catch low-budget scams (`r <= med_rate`); those
  are caught by the recurring-trap branch, `S_ghost`, and `S_brief` inside
  AASE.
