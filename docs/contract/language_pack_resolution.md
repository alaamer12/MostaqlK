# Language Pack Resolution

- **Description:** Resolves immutable BCP-47 language fallback chains, shared
  domain vocabularies, lexical word-count rules, and duration unit scales
  without inline language strings inside business evaluators. Excludes UI
  framework localization resource files and scraper DOM selector maps.
- **Ownership:** OoU — Layer 1 (Pure Domain & Capabilities) owns fallback
  resolution order, cycle detection, and merged pack lookup over built-in and
  source-supplied language packs.
- **Reason:** Keeping vocabularies declarative lets new human languages and
  dialects compose onto existing normalizers without modifying shared core
  algorithms. Price paid: domain rules pay a small lookup abstraction instead
  of embedding localized string arrays directly.

## References

- Adaptive Domain Terminology — builds platform-adaptive label overrides atop
  language packs.
- Canonical Value Normalization — consumes resolved vocabularies and scales
  dynamically during normalization.
