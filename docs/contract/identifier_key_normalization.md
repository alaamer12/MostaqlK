# Identifier Key Normalization

- **Description:** Enforces locale-invariant lowercase identifier key folding,
  universal script digit conversion, bidirectional control stripping, and
  deterministic composite entity key formatting. Excludes Arabic morphological
  root stemming and site-specific filter translations.
- **Ownership:** AoU — Layer 0 (Storage), Layer 1 (Pure Domain & Capabilities),
  and Layer 2 (Runtime & Site Sources) enforce identical canonical keys and
  script folding across persisted indices, keys, and query builders.
- **Reason:** Case-folding under host locales or duplicating digit-conversion
  loops corrupts composite primary keys and search matches across cultures.
  Sharing one key rule prevents cross-source collisions at the cost of
  prohibiting inline string lowercasing on identifiers.

## References

- Blank Value Normalization — defines whitespace trimming and null collapse
  before key construction.
