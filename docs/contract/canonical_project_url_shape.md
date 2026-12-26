# Canonical Project URL Shape

- **Description:** Enforces that every persisted project web address matches
  the site's canonical slugged project URL pattern rather than a bare numeric
  fetch shortcut. Excludes non-project links and cosmetic differences in
  site-generated versus derived URL slugs.
- **Ownership:** AoU — Layer 0 (Storage), Layer 1 (Pure Domain & Capabilities),
  and Layer 2 (Runtime & Site Sources) share enforcement: Layer 1 owns shape
  validation and slug derivation, Layer 2 repairs non-canonical links during
  ingest, and Layer 0 guards real site hosts via structural triggers.
- **Reason:** Scraped shortcuts corrupt exported records even when enrichment
  succeeds; defense in depth requires pure shape rules, ingest-time repair, and
  DB rejection triggers to agree on one invariant. Price paid: synthetic test
  fixtures must use reserved test hostnames exempt from live domain triggers.

## References

- Source Module Isolation — each external site declares its base host and
  canonical builder within one isolated module.
- Typed Domain Primitives — rejects malformed project URLs at domain
  construction boundaries.
