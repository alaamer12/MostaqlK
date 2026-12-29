# Source Module Isolation

- **Description:** Encapsulates each external freelance marketplace's base
  URLs, DOM selectors, fetch transport rules, capability declarations, lexicon
  overrides, and disjoint numeric ID band inside one self-contained module.
  Excludes host UI morph transitions and shared worker scheduling policies.
- **Ownership:** OoU — Layer 2 (Runtime & Site Sources) confines every
  site-specific adapter cleanly inside isolated per-platform modules without
  sibling dependencies; Layer 1 and Layer 3 remain strictly source-blind.
- **Reason:** Hardcoding platform names or domains anywhere outside isolated
  source modules forces cross-layer shotgun surgery whenever a site changes
  HTML or a new site is onboarded. Price paid: cross-cutting features must
  extend shared descriptor seams cleanly rather than branching on site names.

## References

- [Medallion Bronze/Silver Projection](medallion_bronze_silver_projection.md)
  — each isolated source module additionally owns its Bronze `ISchemaModule`,
  `ISourceBronzeStore`, and `ISourceToCanonicalProjector` under
  `sources/*/Persistence/`; Core never names a Bronze table.
- Capability Parity Orchestration — evaluates feature coverage purely from each
  source module's manifest.
- Adaptive Domain Terminology — resolves terminology overrides supplied by
  isolated source modules.
