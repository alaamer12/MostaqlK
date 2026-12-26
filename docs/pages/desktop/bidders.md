---
name: Desktop Project Bidders
url: desktop://bidders?projectId=[id]&sourceId=[source]
access: public
---

# Desktop Project Bidders

Competitor field analysis screen (`R3` / `R4.13` / `D66` / `D67`) comparing the
user's profile against rival bidders on a single project.

**Status:** `planned` (DB table landed in `canary`; MAUI view awaits Phase 7) ·

## Mockup

[`../../../design/surfaces/desktop/pages/bidders.html`](../../../design/surfaces/desktop/pages/bidders.html)

## Inside

- Capability gate (`HasBidderRows` — `true` on Nafezly, `false` on Mostaql)
- Batch resolution banner showing `<resolved coverage>` or
  `<explicit failure banner>` (`#resolve-fail`)
- Rival list with `<0-100 integer threat and odds indicators>` (`--brand` scale
  tints) and neutral links to `performer-profile` (no `?profile=true`)
