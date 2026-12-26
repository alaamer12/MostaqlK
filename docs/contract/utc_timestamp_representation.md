# UTC Timestamp Representation

- **Description:** Enforces invariant UTC ISO-8601 round-trip formatting for
  all stored and transported timestamps alongside safe total parsing on reads,
  permitting local timezone formatting solely for human display. Excludes
  relative Arabic time phrasing rules and scheduler interval arithmetic.
- **Ownership:** AoU — Layer 0 (Storage), Layer 1 (Pure Domain & Capabilities),
  Layer 2 (Runtime & Site Sources), and Layer 3 (App Hosts) share the invariant
  timestamp representation and safe parse protocol.
- **Reason:** A single backend or UI layer storing host-local dates under
  ambient regional formatting breaks cross-timezone diffs and Admin projections
  silently. Requiring UTC across storage and boundaries keeps ordering
  deterministic across every machine and OS culture.

## References

- Blank Value Normalization — defines null collapse for absent timestamp inputs
  prior to fallback parsing.
