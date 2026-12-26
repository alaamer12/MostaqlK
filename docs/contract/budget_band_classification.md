# Budget Band Classification

- **Description:** Parses numeric monetary ranges across Unicode digit scripts
  and classifies midpoints along half-open intervals into localized budget
  bands. Excludes cross-currency foreign-exchange conversion and qualitative
  non-numeric budget labels.
- **Ownership:** OoU — Layer 1 (Pure Domain & Capabilities) owns range parsing,
  midpoint calculation, threshold rules, and localized band label lookup.
- **Reason:** Both analytics projections and client filtering require identical
  band boundaries; placing thresholds in SQL queries or host charts guarantees
  silent category drift. Price paid: storage queries must read or invoke pure
  classification rather than hardcoding inline case expressions.

## References

- Identifier Key Normalization — supplies Unicode decimal digit folding prior
  to range parsing.
- Canonical Value Normalization — owns non-numeric and drifting monetary inputs
  upstream of numeric banding.
