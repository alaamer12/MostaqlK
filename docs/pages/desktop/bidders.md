# Desktop: Project Bidders (`bidders`)

> Competitor field analysis screen ("about us" — comparing the user's profile against all rivals on one project).
> Mockup: [`../../../design/surfaces/desktop/pages/bidders.html`](../../../design/surfaces/desktop/pages/bidders.html).

- **Status:** `planned` (design spec & backend `project_bidders` table landed in `canary`; MAUI desktop view awaits Phase 7 weights/rendering per `ADR-0019`).
- **Design Rules (`R3` / `R4.13` / `D66` / `D67`):**
  - Capability-gated (`HasBidderRows` — `true` on Nafezly, `false` on Mostaql per `C16`).
  - Batch-resolved (`EnrichmentKind.BidderBatch` queued via `DiscoveryQueue`); unresolved batches show coverage + explicit failure banner (`#resolve-fail`), never partial counts.
  - Rival threat and odds indicators render on the **0–100 integer index** (`D67`) using `--brand` scale tints (`D66`), never state green/amber/red.
  - Links to `performer-profile` carry no `?profile=true` parameter (`R5.5`).
