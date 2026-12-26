# Enum Deserialization Strictness

- **Description:** Separates safe fallback enum parsing for untrusted stored,
  wire, and UI values from strict fail-fast enum parsing for startup and
  settings configuration. Excludes bitmask flag combinations not backed by
  named members.
- **Ownership:** AoU — Layer 1 (Pure Domain & Capabilities), Layer 2 (Runtime &
  Site Sources), and Layer 3 (App Hosts) adhere strictly to these two parsing
  modes instead of invoking unguarded language casts or ad-hoc enum parsing.
- **Reason:** Language defaults silently accept undefined numeric values like
  negative or out-of-range integers, hiding corrupt DB rows while also letting
  invalid configuration boot quietly. Explicit mode splitting surfaces
  misconfiguration immediately while keeping persisted reads total.
