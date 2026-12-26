# Algorithm: volume-safe multi-platform aggregation, client cohorts & DST-safe 24x7 binning

- **Used by:** `overview/market-pulse`, `clients/segment-composition`,
  `clients/hiring-cohorts`, `timing/activity-heatmap`, `timing/payday-cycle`.

## 1. Requirements & failures diagnosed

- **Purpose:** combine or compare `N` platforms of wildly different volumes
  (Upwork `318/d` vs Mostaql `124/d` vs Nafezly `68/d`) without letting the
  largest platform drown out smaller markets, and bin UTC timestamps into local
  `24x7` grids cleanly across DST boundaries.
- **Failures diagnosed (`computed`):**
  1. **Volume dominance masking:** if Nafezly surges `+40%` (`+27/d`) while
     Upwork dips `-8%` (`-25/d`), raw pooled totals move `+0.39%`, hiding the
     Nafezly surge completely. An equal-weight platform index
     (`mean(v_p / own_mean_p) * 100`) moves `+10.61%`, preserving the signal.
  2. **Heatmap sparsity:** on Nafezly (`68/d`), a 7-day `7x12` grid (`84`
     cells) leaves `43.8%` of cells `TOO_FEW (< 5)`. Extending default window
     to `28` days cuts sparsity to `6.9%` (`computed`, 200 runs).

## 2. Procedures (stack-neutral pseudo-code)

### A. Cross-platform index & summary aggregation

```text
## Absolute comparison: plot one series per platform (never pool heterogeneous rates into unweighted sums)
## Equal-weight multi-platform index (when scale = index):
FOR EACH platform P:
    base_P <- mean(series_P over visible window, excluding PROVISIONAL and NULL)
    idx_P[t] <- 100.0 * series_P[t] / base_P
```

### B. Deterministic client segmentation (`owner` cohorts)

>
> **Implementation margin (remove once shipped):** Mostaql project pages do not
> expose `completed_projects_count`, so `Repeat Whales` uses
> `hiring_rate_percent` + activity counters (`open_projects_count`,
> `in_progress_projects_count`, `ongoing_communications_count`) on platforms
> where completed count and lifetime spend are absent.

```text
# Evaluated per platform using platform-available owner history:
IF (o.lifetime_spend_usd >= 10000)
   OR (o.completed_projects_count >= 5)
   OR (o.hiring_rate_percent >= 60 AND (o.open_projects_count + o.in_progress_projects_count + o.ongoing_communications_count) >= 5):
    segment <- Repeat Whales
ELSE IF (o.open_projects_count + o.in_progress_projects_count >= 3) AND (o.hiring_rate_percent >= 45):
    segment <- Agencies
ELSE IF (o.hiring_rate_percent IS NOT NULL AND o.hiring_rate_percent < 25)
        AND ((o.open_projects_count + o.in_progress_projects_count) >= 2 OR o.ongoing_communications_count >= 5):
    segment <- Window Shoppers
ELSE:
    segment <- Serious Newcomers
```

### C. DST-safe `24x7` cyclic binning (`timing/activity-heatmap`)

```text
# Default window = last 28 full local days (4 complete weeks so every weekday appears exactly 4 times)
FOR EACH eligible project p in window:
    local_dt <- convert_utc_to_iana(p.listed_at, selected_zone)   # per-timestamp DST rules
    wd       <- local_weekday(local_dt)                           # ordered by locale week start
    slot     <- floor(local_hour(local_dt) / 2)                   # 12 two-hour slots: 00-02 .. 22-24
    append p to bucket[p.source_id, wd, slot]

FOR EACH cell (wd, slot):
    n_weeks  <- count of occurrences of weekday wd in the 28-day window (always 4)
    n_items  <- count(bucket)
    IF layer == volume:
        value <- n_items / n_weeks                                # real zero allowed
    ELSE:
        IF n_items < cell-sample (5): mark cell TOO_FEW; value <- NULL
        ELSE IF layer == budget:      value <- median(budget_point_usd)
        ELSE IF layer == density:     value <- median(proposal_count)  # bidVelocity=true only
```

## 3. Guarantees, non-guarantees, and tripwires

- **Guaranteed:** every weekday has identical weight (`4` occurrences in
  `28d`); DST fall-back/spring-forward days never crash or double-count
  offsets; smaller platforms remain readable in `index` or `small-multiples`
  views.
- **Not guaranteed:** on a brand-new platform with `< 28` days of history,
  heatmap sparsity will exceed `20%` until 4 full weeks accumulate
  (`LOW_HISTORY` banner shown).
- **Tripwire:** surface `PARTIAL_COVERAGE` on the heatmap if `> 30%` of cells
  are `TOO_FEW` in `budget` or `density` layer.
