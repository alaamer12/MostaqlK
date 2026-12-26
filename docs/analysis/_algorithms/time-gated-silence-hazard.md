# Algorithm: time-gated silence hazard (`S_ghost`)

Second component of AASE and plotted standalone on
`abuse/silence-hazard-curve`. Prevents penalizing brand-new legitimate projects
that have not yet had time to message bidders.

- **Used by:** `_algorithms/aase-abuse-scoring`, `abuse/silence-hazard-curve`.
- **Requires:** platform capability `bidVelocity = true` and non-null
  `ongoing_communications_count`.

## Procedure (pseudo-code)

```text
INPUT: listing_age_hours t >= 0, ongoing_communications c >= 0, proposal_count b >= 0

IF c > 0:
    RETURN 0.0                          # active engagement clears silence hazard immediately

time_hazard <- 1.0 - exp(-t / tau_hours)
bid_conf    <- min(1.0, max(0.0, b) / b_sat)
S_ghost     <- time_hazard * (0.35 + 0.65 * bid_conf)
RETURN S_ghost
```

## Parameters

| name               | value        | derivation                                                                                                                      | tunable |
| ------------------ | ------------ | ------------------------------------------------------------------------------------------------------------------------------- | ------- |
| `tau_hours`        | `24.0 hours` | exponential time constant: at `t = 2h` hazard `<= 8.0%`, at `t = 4h` `<= 15.4%`, at `t = 24h` `= 63.2%`, at `t = 48h` `= 86.5%` | yes     |
| `b_sat`            | `10 bids`    | full bid-confidence saturation point (having `10+` unanswered proposals proves bidder interest existed)                         | yes     |
| `floor_bid_weight` | `0.35`       | non-zero baseline weight when `b < b_sat` so `0`-comm projects with low visibility still decay gently over multi-day silence    | yes     |

## Verified boundary checks (`computed`)

- Fresh newcomer (`t = 2h, b = 3, c = 0`, case `M-2026-1207`): `S_ghost = 4.4%`
  (protected).
- Fresh mega-scope (`t = 4h, b = 14, c = 0`, case `M-2026-1202`):
  `S_ghost = 15.4%` (bounded until aged).
- Matured bot (`t = 48h, b = 38, c = 0`, case `M-2026-1204`):
  `S_ghost = 86.5%`.
- Any project with `c >= 1` (e.g., live `1295093` with `c = 20`):
  `S_ghost = 0.0%`.
