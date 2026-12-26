# Canonical Value Normalization

- **Description:** Normalizes raw monetary, count, and duration captures into
  uniform structures under inference-first schema-drift recovery while
  isolating invalid fields individually. Excludes HTML selector extraction,
  persistence writes, and log file I/O.
- **Ownership:** OoU — Layer 1 (Pure Domain & Capabilities) owns normalization
  semantics and per-field lineage grading, driven purely by registered language
  packs and source-supplied hints.
- **Reason:** Isolating value recovery in zero-I/O domain logic keeps Desktop
  and Admin identical while preventing a single mutated DOM field from
  quarantining otherwise valid project listings. Price paid: external site
  modules must supply language packs and expected shapes rather than baking
  parsing hacks directly inside shared pipelines.

## References

- Language Pack Resolution — provides all currency tokens, open-range markers,
  and lexical word rules externally.
- Field Drift Telemetry Logging — persists diagnostic drift verdicts
  asynchronously without blocking normalization.
