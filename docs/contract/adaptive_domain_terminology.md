# Adaptive Domain Terminology

- **Description:** Translates freelance domain concepts between platform-native
  labels when viewing a single source and neutral wording when zero or multiple
  sources are active. Excludes UI page copy, localization resource catalogs,
  and scraper selector vocabularies.
- **Ownership:** OoU — Layer 1 (Pure Domain & Capabilities) evaluates the
  active scope against registered override dictionaries supplied by Layer 2
  sources.
- **Reason:** Keeping scope resolution in Pure Domain prevents host UIs and
  analytics queries from drifting into hardcoded source branches or stale
  phrasing. Price paid: each registered source must explicitly declare
  overrides or intentionally accept neutral fallback terms.

## References

- Source Module Isolation — per-source native overrides originate strictly
  inside isolated source declarations.
- Language Pack Resolution — fallback chains supply localized singular and
  plural strings without inline literals.
