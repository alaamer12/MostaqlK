# Metric: normalized competition (bids per $100)

Proposal crowding normalized by project budget so low-ticket and high-ticket
niches compare fairly.

- **Used by:** `skills/opportunity-matrix`, `skills/skill-momentum`.
- **Input:** `_inputs/project` (`proposal_count`, `proposal_lo`, `proposal_hi`,
  `budget_point_usd`).
- **Definition:**
  - On exact-bid platforms (`bidVelocity = true`):
    `median(proposal_count / (budget_point_usd / 100))` across eligible
    projects in the skill.
  - On range-only platforms (`bidVelocity = false`, e.g., Upwork): optional
    `ESTIMATED` fallback using `midpoint(proposal_lo, proposal_hi)` **only**
    when flagged as `ESTIMATED` with a caveat chip; otherwise `UNSUPPORTED`
    (`NULL`) (open decision O-8).
- **Precondition:** exclude rows with `budget_point_usd < 10` or `NULL` to
  prevent division blow-up.
