# Blank Value Normalization

- **Description:** Defines what counts as blank text, trims non-blank strings
  consistently, collapses whitespace-only values to null, and specifies the
  universal em-dash glyph for missing scalar displays. Excludes numeric zero,
  boolean false, and empty collection states.
- **Ownership:** AoU — Layer 1 (Pure Domain & Capabilities), Layer 2 (Runtime &
  Site Sources), and Layer 3 (App Hosts) apply one blank-collapse rule and one
  missing-value display symbol uniformly.
- **Reason:** Ad-hoc checks across scrapers, mappers, and views produce
  drifting empty strings, hyphens, and corrupted whitespace in storage and
  dashboards. A shared protocol keeps stored absence distinguishable from
  presentation placeholders without extra mapping overhead.
