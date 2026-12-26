# Metric: Bidder Competition Quality Index (BCQI)

Composite `0..100` score measuring how formidable the existing competing
bidders on an open project are.

- **Used by:** `scoring/sniper-queue`,
  `_algorithms/opportunity-sniper-scoring`.
- **Requires:** `bidderProfiles = true` (Mostaql, Nafezly). On platforms with
  `bidderProfiles = false` (Upwork), `BCQI` is `UNSUPPORTED` (`Masked`) and
  omitted via weight re-normalization.
- **Input:** `_inputs/proposal-bidder` (`bidder_tier`,
  `bidder_completed_count`, `minutes_since_publish`).
- **Definition:**

  ```text
  n_total     = count(bidders on project)
  n_spec      = count(bidder_tier == specialist_5_0)
  n_rated     = count(bidder_tier == rated_4_5_plus)
  volume_term = min(1.0, n_total / 25.0)
  quality_term= min(1.0, (1.0 * n_spec + 0.45 * n_rated) / 6.0)
  BCQI        = round(100 * (0.35 * volume_term + 0.65 * quality_term))
  ```

- **Bands:** `Low (0..35)` · `Moderate (36..65)` · `High (66..100)`.
- **Advantage term in Sniper:** `low_bcqi_advantage = 100 - BCQI`.
