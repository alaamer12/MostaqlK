# Typed Domain Primitives

- **Description:** Isolates raw language primitives behind invariant-enforced
  domain primitives, validated domain brands, and composite value shapes so
  business domain boundaries reject malformed scalars at construction. Excludes
  UI toolkit bindings and low-level database driver readers.
- **Ownership:** OoU — Layer 1 (Pure Domain & Capabilities) owns primitive
  wrappers, domain brands, and composite shape definitions while Layer 2 and
  Layer 3 convert untrusted strings or scalars once at system edges.
- **Reason:** Passing bare strings and unvalidated numbers through core engines
  delays corrupt-data detection until persistence or display fails. Enforcing
  types downward prevents raw leaks while accepting explicit conversion
  wrappers at serialization, UI, and SQL boundaries.

## References

- Scraped Detail Coercion — uses validated text brands to reject malformed
  scrapes at ingest.
- Canonical Project URL Shape — enforces canonical project link structure as a
  typed domain brand.
