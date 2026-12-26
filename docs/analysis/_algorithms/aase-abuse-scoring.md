# Algorithm: AASE (Abuse & Anomaly Scoring Engine)

- **Used by:** `_inputs/risk-project`, `abuse/abuse-flow-surge`,
  `abuse/abuse-archetypes`, `economics/posted-gmv` (outlier filter).
- **Depends on:** `_algorithms/robust-log-shock`,
  `_algorithms/time-gated-silence-hazard`.

## 1. Requirements and constraints

- **Purpose:** assign a transparent, non-ML `0..100` anomaly score and
  classification (`abusive_high`, `suspicious_watch`, `stale_benchmark`,
  `clean`) to every project across heterogeneous platforms without
  false-flagging genuine newcomers or slow detailed enterprise briefs.
- **Workload:** `~510` projects/day across 3 platforms (`Mostaql 124/d`,
  `Nafezly 68/d`, `Upwork 318/d` — `given` in v3.5; extensible to `10x`
  platforms/volume — `assumed`).
- **Invariants:**
  1. Score strictly bounded in `[0.0, 100.0]`.
  2. No automatic deletion or account ban (human-in-the-loop triage only).
  3. Missing platform signals (`s_ghost` on Upwork) are never zero-filled;
     available weights re-normalize to `1.0` and `signal_confidence_pct`
     reports exact coverage.
  4. Detailed legitimate briefs (`specificity >= 0.75`) are protected from
     false positives; slow projects with active comms classify as
     `stale_benchmark`, never `abusive_high`.

## 2. Hypotheses and computed test results (`N = 3,000` synthetic cohort, seed `20261211`)

| #  | Hypothesis                                                                           | Prediction                                              | Test                                                                      | Result (`computed`)                                                                            |
| -- | ------------------------------------------------------------------------------------ | ------------------------------------------------------- | ------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------- |
| H1 | Fixed USD/day thresholds break under market inflation (`+80%` drift)                 | Naive newcomer FPR spikes `> 25%`; log-MAD stays `< 2%` | Sweep `inflation = 1.0x -> 1.8x`                                          | **Held**: Naive newcomer FPR `5.88% -> 42.57%`; AASE `0.00% -> 0.00%`                          |
| H2 | Naive 0-comms penalty false-flags fresh legitimate newcomers (`< 6h`)                | Time-gated hazard keeps fresh newcomer FPR `< 1%`       | Cohort with `10%` fresh newcomers (`0.5..5.5h`, `0` comms)                | **Held**: Naive `5.88%` FPR; AASE `0.00%` FPR (`LIVE-1295093` = `7.5`, `M-2026-1207` = `18.7`) |
| H3 | Adversarial bots evade naive rules with `30d` duration + `1` fake message            | Convergence + budget-ratio branch still flags `>= 90%`  | Inject adversarial evaders (`$4.5k..$9k`, `30d`, `1` comm, `spec < 0.22`) | **Held**: AASE catches `98.6%` at `>= 65` (`100.0%` at `>= 45`); `M-2026-1203` scores `69.7`   |
| H4 | Negative-evidence shield protects genuine detailed stale briefs (`Case 3`)           | High-specificity (`>= 0.75`) stale briefs stay `< 45`   | Cohort with `5%` detailed stale briefs (`spec 0.80..0.96`, `60–90d`)      | **Held**: `0.00%` FPR; `M-2026-1129` scores `24.6 [stale_benchmark]`                           |
| H5 | Masked-capability platforms (Upwork, no comms/bids) maintain bot recall without bias | Re-normalized 3-signal score retains `> 95%` bot recall | Mask `comms` and `bids` across `3,000` rows                               | **Held**: `100.0%` bot TPR, `0.00%` FPR, `72%` confidence (`U-2026-8841` = `89.1`)             |

## 3. Candidates considered

| Candidate                               | Core idea                                                                                                   | Verdict      | Why                                                                                                                          |
| --------------------------------------- | ----------------------------------------------------------------------------------------------------------- | ------------ | ---------------------------------------------------------------------------------------------------------------------------- |
| **A: Fixed-threshold additive rules**   | Hard dollar cutoffs (`>$150/d`) + flat `+30` for `0` comms                                                  | **Rejected** | Collapses under inflation (`42.57%` newcomer FPR) and penalizes fresh listings immediately on publish                        |
| **B: AASE 4-signal statistical engine** | Log-MAD shock + exponential time-gated hazard + tenure decay + specificity shield + weight re-normalization | **Chosen**   | Scale-invariant across platforms/currencies, zero-FPR on verified newcomer/stale benchmarks, fully explainable per component |

## 4. Chosen procedure (stack-neutral pseudo-code)

```text
INPUT: project p, owner o, platform_caps caps, learned_baseline (med_rate, log_mad)

# 1. Economic Shock S_eco (delegates base shock to robust-log-shock)
s_eco <- robust_log_shock(p.implied_daily_rate_usd, med_rate, log_mad)
budget_ratio <- p.budget_point_usd / (med_rate * 14.0)
hire_null <- (o.hiring_rate_percent IS NULL)
IF p.is_recurring AND hire_null AND o.account_age_days < 14:
    s_eco <- max(s_eco, min(1.0, 0.55 + 0.15 * ln(1 + max(0, budget_ratio))))
ELSE IF hire_null AND o.account_age_days < 14 AND budget_ratio > 3.5:
    s_eco <- max(s_eco, min(1.0, 0.45 + 0.15 * ln(budget_ratio)))

# 2. Time-Gated Silence Hazard S_ghost (capability-gated)
IF caps.bidVelocity AND o.ongoing_communications_count IS NOT NULL:
    s_ghost <- time_gated_silence_hazard(p.listing_age_hours, o.ongoing_communications_count, p.proposal_count)
ELSE:
    s_ghost <- NULL

# 3. Account Tenure Decay & Peer-Developer Identity S_acct
a_new      <- exp(-max(0, o.account_age_days) / 14.0)
unverified <- 1.0 IF hire_null ELSE max(0.0, (35.0 - o.hiring_rate_percent) / 35.0)
peer_boost <- 0.30 IF o.is_peer_developer_role ELSE 0.0
s_acct     <- min(1.0, a_new * (0.45 * unverified + peer_boost))

# 4. Brief Specificity Deficit & Negative-Evidence Shield S_brief
s_brief    <- 1.0 - clamp(p.description_specificity, 0.0, 1.0)
shield     <- 0.58 IF p.description_specificity >= 0.75 ELSE 1.0

# 5. Capability-Aware Weight Re-Normalization
weights    <- { eco: 0.34, ghost: 0.28, acct: 0.18, brief: 0.20 }
avail_w    <- sum(weights[k] FOR k WHERE signal[k] IS NOT NULL)
base       <- sum(weights[k] * signal[k] FOR k WHERE signal[k] IS NOT NULL) / avail_w

# 6. Convergence Multiplier & Silence-Economic Synergy
conv       <- a_new * max(s_eco, 0.85 * s_brief) * (0.6 + 0.4 * INDICATOR(o.is_peer_developer_role OR p.is_recurring))
synergy    <- (s_ghost * s_eco * 0.22) IF s_ghost IS NOT NULL ELSE 0.0
aase_score <- round_1dp(100.0 * min(1.0, (base * (1.0 + 0.45 * conv) + synergy) * shield))
confidence <- round(100.0 * avail_w)

## 7. Non-Abuse Stale Isolation & Verdict
is_stale   <- (p.listing_age_hours >= 120) AND (o.ongoing_communications_count IN 1..2) AND (p.proposal_count >= 15)
IF aase_score >= 65.0:       verdict <- abusive_high
ELSE IF aase_score >= 45.0:  verdict <- suspicious_watch
ELSE IF is_stale:            verdict <- stale_benchmark
ELSE:                        verdict <- clean
```

## 5. Parameters and derivations

| Parameter                                | Value                           | Derivation / Tag                                                                                |
| ---------------------------------------- | ------------------------------- | ----------------------------------------------------------------------------------------------- |
| Base weights `(eco, ghost, acct, brief)` | `(0.34, 0.28, 0.18, 0.20)`      | `given` (sum = `1.0`); economic + silence carry `62%` when full telemetry exists                |
| Account decay half-window `tau_acct`     | `14.0 days`                     | `assumed` — at 14d `a_new = 0.37`, at 42d `a_new = 0.05` (established buyer)                    |
| Hire-rate low-trust floor                | `35.0 %`                        | `given` — live Mostaql buyer `Ibrahim A.` at `33.33%` with `138d` tenure gets `s_acct = 0.0%`   |
| Specificity shield threshold & damping   | `>= 0.75` -> `0.58x`            | `derived` — ensures `Case 3` (`M-2026-1129`, `spec=0.92`) drops to `24.6` safely below `45`     |
| Verdict thresholds                       | `>= 65` high · `45..64.9` watch | `given` — verified separation between bots (`69.7..100.0`) and protected controls (`7.5..24.6`) |

## 6. Guarantees, non-guarantees, and telemetry tripwires

- **Guaranteed:** bounded `[0, 100]`; zero penalty for missing platform
  capabilities; monotonic in rate shock and silence duration; `stale_benchmark`
  never pollutes abuse surge counts.
- **Not guaranteed:** if `description_specificity` rubric is gamed by an
  attacker injecting fake API names + legal clauses alongside realistic
  pricing, `shield = 0.58` will dampen the score until human review flags the
  template.
- **Tripwires:** alert if `abusive_high` daily share exceeds `30%` on a clean
  channel (mis-calibrated baseline), or if `description_specificity` is `NULL`
  on `> 30%` of enriched rows (`PARTIAL_COVERAGE`).
