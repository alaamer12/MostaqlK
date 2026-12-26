# Page: Abusing Projects (`/admin/abuse`)

## Page-level filters (`F`)

- `platforms` (URL): selects platforms across KPI strip, surge flow,
  mathematical curves, archetypes, and live AASE queue.
- `zone` (URL, default: `Africa/Cairo`): sets local day/hour boundaries for
  flow charts.
- `verdict` (URL, default: `all`): filters audit queue (`all`, `abusive_high`,
  `suspicious_watch`, `stale_benchmark`, `clean`).
- `min_score` (URL, default: `0`, range `0..90`, step `5`): live slider
  filtering the AASE Audit Queue in place.

## Charts on this page

- [`abuse-flow-surge`](abuse-flow-surge.md) — Abuse Flow & Bot-Wave Surge Curve
  (Guarded EWMA, 14-day daily).
- [`abuse-intraday-profile`](abuse-intraday-profile.md) — 24-Hour Intraday
  Abuse Arrival Profile *(split from the prototype's `24h Intraday` tab because
  it answers a cyclic hour-of-day question with a different data shape)*.
- [`economic-shock-curve`](economic-shock-curve.md) — Log-Space Economic Rate
  Shock Curve (`S_eco`).
- [`silence-hazard-curve`](silence-hazard-curve.md) — Time-Gated Silence Hazard
  Curve (`S_ghost`).
- [`abuse-archetypes`](abuse-archetypes.md) — 30-Day Flagged Archetypes
  Breakdown + Flagged & Audited Projects Queue.
