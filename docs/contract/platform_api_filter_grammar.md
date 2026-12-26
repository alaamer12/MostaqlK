# Platform API Filter Grammar

- **Description:** Defines the hermetic filter DSL contract — allowlisted
  indexed fields only (`sourceId`, `categorySlug`, `publishedAtUtc`,
  `proposalCount`, `budgetMin`, `budgetMax`), max 20 predicates, depth ≤ 4,
  parameterized-SQL compilation, and unknown-field `400` + `suggestion`
  responses. Excludes `fieldMask` projection (response shaping) and sort/order
  parameters (feed `seq` is the only order).
- **Ownership:** AoU — Layer 0 (Storage) declares which columns are indexed and
  therefore filterable; Layer 3 (App Hosts) owns
  `HermeticFilterParser`/`FieldMaskParser` enforcement and the
  `API-004`/`API-006` problem mapping. The allowlist vocabulary itself is
  frozen by `docs/api/API-CONTRACT.md` §7.
- **Reason:** Filterability is meaningless without indexes (Layer 0 knows the
  physical truth) yet only the host can reject and explain violations (Layer 3
  knows the wire). Splitting ownership this way keeps "what may be filtered"
  anchored to storage reality while "how violations are reported" stays
  uniform. Price paid: adding a filterable field is a two-layer change — index
  first, grammar second — never grammar-only.

## References

- Platform API Error Envelope — grammar violations surface as
  `API-004`/`API-006` with `errors[]` suggestions.
- Capability Parity Orchestration — `/fc` manifests inform consumers which
  fields exist per source, but the allowlist stays storage-indexed, not
  capability-derived.
- Source Module Isolation — source-specific fields never enter the shared
  grammar; sources stay behind the neutral vocabulary.
