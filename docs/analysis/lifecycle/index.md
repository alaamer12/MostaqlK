# Page: Lifecycle & Velocity (`/admin/lifecycle`)

## Page-level filters (`F`)

- `platforms` (URL, default: all registered): narrows every chart; platforms
  with `awardOutcomes = false` or `bidVelocity = false` degrade per chart.
- `tier` (URL, default: `all`): budget bracket filter (`All Tiers`, `$25–50`,
  `$50–100`, `$100–250`, `$250–500`, `$500+`).

## Charts on this page

- [`survival-curve`](survival-curve.md) — Kaplan-Meier Survival Curve (`0h` to
  `21d`).
- [`proposal-velocity`](proposal-velocity.md) — Proposal Velocity & Golden
  Window (`5m` to `24h`).
- [`status-funnel`](status-funnel.md) — Project Status Funnel & Time-to-Hire
  Quantiles.
- [`latent-hire-audit`](latent-hire-audit.md) — *(Mostaql Exclusive)* Day-21
  Auto-Close & Day-45 Post-Close Latent Hire Recovery.
