# Algorithm: Poisson-aware guarded EWMA surge detector

- **Used by:** `abuse/abuse-flow-surge`.
- **Input:** daily numeric series `x[0..T-1]` (oldest -> newest) for ONE
  platform (or one unified series), plus `unit_mode` (`count` | `share_pct`).

## 1. Requirements & failure diagnosed

- **Purpose:** detect coordinated multi-day bot waves (`z > 2.5`) while
  preventing the wave itself from corrupting the learned "normal" baseline
  (`mu`) and without crying wolf on ordinary Poisson count noise.
- **Failures diagnosed in Phase 3 (`computed`, 200 Monte Carlo runs x 90
  days):**
  1. **Baseline poisoning (Plain EWMA):** on a 5-day `3.5x` bot wave
     (`10 -> 36, 42, 39, 38, 35`), Plain EWMA absorbs the surge, misses `3/5`
     wave days, drifts `mu` by `+17.0`, and takes `14` days to recover.
  2. **Poisson false-alert inflation (Static floor `1.8`):** on steady clean
     count traffic (`lambda = 10..22/day`), natural Poisson std
     `sqrt(lambda) = 3.2..4.7` exceeds the fixed floor `1.8`, causing
     `1.53–1.54` false alerts per 30 days (`5.1%` daily FPR).
  3. **Unit mismatch:** applying a count floor (`1.8`) to percentage shares
     (`0..100%`) suppresses legitimate share surges.

## 2. Chosen procedure (stack-neutral pseudo-code)

```text
mu       <- x[0]
variance <- 4.0 IF unit_mode == count ELSE 1.0

FOR EACH day t = 0 .. T-1 with value x_t:
    IF unit_mode == count:
        eff_floor <- max(count_floor, sqrt(max(1.0, mu)))   # Poisson-aware floor
    ELSE:
        eff_floor <- share_floor                            # 0.8 percentage points

    spread <- max(eff_floor, sqrt(variance))
    z      <- (x_t - mu) / spread
    alert  <- (t >= warmup_gate) AND (z > z_threshold)

    EMIT (day = t, baseline = mu, ceiling = mu + z_threshold * spread, z = z, alert = alert)

    IF alert:
        # Winsorized / guarded update: freeze variance, cap pull on mean
        x_eff <- min(x_t, mu + winsor_k * spread)
        mu    <- alert_alpha * x_eff + (1.0 - alert_alpha) * mu
    ELSE:
        diff     <- x_t - mu
        mu       <- alpha * x_t + (1.0 - alpha) * mu
        variance <- (1.0 - alpha) * (variance + alpha * diff * diff)
```

## 3. Parameters & derivations

| Parameter     | Value                          | Derivation / Tag                                                                           | Tunable |
| ------------- | ------------------------------ | ------------------------------------------------------------------------------------------ | ------- |
| `alpha`       | `0.20`                         | `given` — ~5-day effective memory (`1 / alpha`)                                            | yes     |
| `z_threshold` | `2.5`                          | `given` — upper surge ceiling `mu + 2.5 * spread`                                          | yes     |
| `count_floor` | `1.8` (paired with `sqrt(mu)`) | `derived` — cuts 30d steady false alerts by `63–73%` (`1.54 -> 0.42–0.57/30d`, `computed`) | yes     |
| `share_floor` | `0.8 pp`                       | `derived` — prevents collapse on flat `%` series without hiding real `3+ pp` jumps         | yes     |
| `winsor_k`    | `1.5`                          | `given` — bounds single-day pull during active alerts                                      | yes     |
| `alert_alpha` | `0.05`                         | `given` — slows baseline drift to `< 1.0` across a 5-day `3.5x` wave                       | yes     |
| `warmup_gate` | `t >= 4` (full maturity `30d`) | `given` — no alerts emitted during initial `4` days; days `5..29` flagged `LOW_HISTORY`    | no      |

## 4. Verified behaviour (`computed`)

| Scenario                                            | Plain EWMA              | Guarded Static (`1.8`) | Guarded Poisson (`max(1.8, sqrt(mu))`) |
| --------------------------------------------------- | ----------------------- | ---------------------- | -------------------------------------- |
| Steady `lambda=5/d` (false alerts / 30d)            | `0.79`                  | `1.12`                 | **`0.57`**                             |
| Steady `lambda=10/d` (false alerts / 30d)           | `0.95`                  | `1.53`                 | **`0.56`**                             |
| Steady `lambda=22/d` (false alerts / 30d)           | `0.86`                  | `1.54`                 | **`0.42`**                             |
| 5-day `3.5x` Bot Wave (detected / drift / recovery) | `2/5` · `+17.0` · `14d` | `5/5` · `+0.54` · `0d` | **`5/5` · `+0.97` · `1d`**             |

## 5. Guarantees, non-guarantees, and tripwires

- **Guaranteed:** baseline never drifts above `winsor_k * alert_alpha * spread`
  per alert day; recovers within `<= 2` normal days after a 5-day wave.
- **Not guaranteed:** if a platform permanently doubles its legitimate organic
  growth (regime shift, not a wave), `alert_alpha = 0.05` delays adaptation for
  ~20+ days; operators should inspect **Abuse % Share** mode to separate
  organic growth from a bot wave.
- **Tripwire:** alert operator if `alert == true` for `> 10` consecutive days
  (indicates permanent regime shift or broken baseline rather than a transient
  wave).
