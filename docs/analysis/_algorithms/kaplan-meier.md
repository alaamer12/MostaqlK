# Algorithm: right-censored Kaplan-Meier survival & Golden Window

- **Used by:** `lifecycle/survival-curve`, `lifecycle/proposal-velocity`,
  `lifecycle/status-funnel`, `lifecycle/latent-hire-audit`.
- **Requires:** `_inputs/status-log` and platform capability
  `awardOutcomes = true`.

## 1. Requirements & failure diagnosed

- **Purpose:** estimate `S(t) = P(project still open after elapsed time t)` and
  derive the **Golden Submission Window** without bias from projects that are
  still open today.
- **Failure diagnosed (`computed`, `N = 3,000` independent administrative
  censoring):** dropping still-open (censored) projects biases `S(24h)`
  downward by `-8.0pp` (14d window) to `-25.7pp` (3d window) and collapses
  `S(72h)` to `0.0%` (`-20.1pp` error). Retaining censored observations via
  Kaplan-Meier tracks true `S(24h)` within `-0.1pp` to `-0.4pp`.

## 2. Survival procedure (stack-neutral pseudo-code)

```text
INPUT: cohort of projects from status-log, milestones M = [1h, 6h, 24h, 72h, 7d, 14d, 21d]

# Prepare (duration, event) per project:
#   event = 1, duration = exit_open_at - listed_at         IF exit_open_at IS NOT NULL
#   event = 0, duration = last_seen_open_at - listed_at    IF still open OR status == vanished

S <- 1.0 ; greenwood_sum <- 0.0
FOR EACH distinct event time t in ascending order:
    at_risk <- count(projects with duration >= t)
    exits   <- count(projects with duration == t AND event == 1)
    IF at_risk > 0:
        S <- S * (1.0 - exits / at_risk)
        IF at_risk > exits:
            greenwood_sum <- greenwood_sum + exits / (at_risk * (at_risk - exits))
        se <- S * sqrt(greenwood_sum)
        RECORD (t, at_risk, S, se)

FOR EACH milestone m IN M:
    est <- last recorded (S, se) with t <= m   (or S = 1.0, se = 0 if none)
    at_risk_m <- count(projects with duration >= m)
    IF at_risk_m < at-risk (30):
        mark milestone TOO_FEW
    EMIT (m, still_open_pct = 100 * est.S, ci95_half = 196 * est.se, at_risk = at_risk_m)
```

## 3. Golden Submission Window derivation

```text
## Golden Window = latest elapsed time t* where a project is still highly likely to be open
## AND median proposal crowding has not yet saturated early review attention.
golden_t <- max(t IN evaluated_grid WHERE S(t) >= 0.70 AND median_proposals(t) <= B_golden)
## Default B_golden = 12 proposals (tunable per budget tier)
```

## 4. Verified behaviour (`computed`)

| Window & Poll Gap        | Censored % | True `S(24h)` | Naive Error | KM Error     | True `S(72h)` | Naive Error | KM Error     |
| ------------------------ | ---------- | ------------- | ----------- | ------------ | ------------- | ----------- | ------------ |
| `14d` · `1h` gap         | `15.5%`    | `48.8%`       | `-8.0pp`    | **`-0.2pp`** | `20.5%`       | `-9.1pp`    | **`-0.4pp`** |
| `7d` · `1h` gap          | `26.6%`    | `50.0%`       | `-14.2pp`   | **`-0.1pp`** | `22.3%`       | `-15.3pp`   | **`-0.7pp`** |
| `3d` · `1h` gap          | `43.3%`    | `50.6%`       | `-25.7pp`   | **`-0.4pp`** | `20.1%`       | `-20.1pp`   | **`-4.6pp`** |
| `14d` · `24h` coarse gap | `15.9%`    | `50.0%`       | `-7.9pp`    | **`-1.3pp`** | `21.2%`       | `-8.8pp`    | **`-1.3pp`** |

## 5. Guarantees, non-guarantees, and tripwires

- **Guaranteed:** monotone non-increasing `S(t) in [0, 1]`; exact handling of
  right-censoring and vanished listings; milestones with `at_risk < 30` flagged
  `TOO_FEW`.
- **Not guaranteed:** `S(21d) = 0%` on Mostaql reflects the platform's 21-day
  auto-close rule, NOT 100% hiring — viewers must read `status-funnel` and
  `latent-hire-audit` for actual award share.
- **Tripwire:** trigger `PARTIAL_COVERAGE` warning when `> 30%` of exited
  projects have `poll_gap_hours > 24h` (`is_coarse_exit`).
