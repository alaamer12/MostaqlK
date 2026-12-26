# Metric: daily listed volume

Number of unique non-duplicate projects first listed on a local calendar day,
per platform.

- **Used by:** `overview/market-pulse`, `abuse/abuse-flow-surge` (denominator
  of abuse share), `timing/payday-cycle`.
- **Input:** `_inputs/project` (`source_id`, `listed_at`, `is_duplicate_of`).
- **Definition:** count rows where `is_duplicate_of IS NULL` and
  `to_local_date(listed_at, selected_zone) == D`.
- **Zone:** day boundary uses the viewer's selected IANA zone (`Africa/Cairo`
  default), never a fixed offset (`C-6`).
- **Partial day:** the current local day is marked `PROVISIONAL` ("today so
  far").
- **Deleted/vanished later:** still counted because the project was listed.
- **Invariant:** any two charts displaying daily listed volume for the same
  `(source_id, D, zone)` must report the exact same integer.
