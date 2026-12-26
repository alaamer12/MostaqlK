# Scraped Detail Coercion

- **Description:** Validates and coerces verbatim scraped detail text (budget,
  status, project type, renewal period, client meta, performer name) through
  one single coercion rule on both ingest and stored-row read paths. Excludes
  numeric budget canonicalization and non-contractual optional prose.
- **Ownership:** OoU — Layer 1 (Pure Domain & Capabilities) owns
  detail-attribute coercion and shape rejection invariants shared by Layer 2
  parsers and repositories.
- **Reason:** Corrupted numeric scrapes mis-latched into status columns poison
  retries and UI badges unless checked centrally; total shape coercion rejects
  invalid captures cleanly into absent values at the parser boundary without
  hiding real parse failures.

## References

- Typed Domain Primitives — defines the constrained text brands enforced by
  coercion.
- Canonical Value Normalization — extracts numeric amounts downstream from
  valid monetary text.
