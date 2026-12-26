# Shared Capabilities Overview

> Product capabilities implemented in `MostaqlK.Capabilities` and surfaced
> differently per host.
> Deep specs live in [`../../../features/index.md`](../../../features/index.md).

- **Two-Tier Discovery & Enrichment (`shipped (main)` / `canary`):** Listing
  polls feed a FIFO backlog enriched under bounded per-source rate limits.
- **Multi-Source Morphing & Schema Adaptation (`canary`):** Dynamic per-source
  palette tokens, filter facets (`FilterFacets`), currency formatting, and
  adaptive field rendering (`DetailSchemaRenderer`).
- **Bilingual Full-Text & Normalized Extraction (`canary`):** Arabic
  diacritic/Alef/digit normalization (`TextNormalization`), OCP language packs
  (`Core/Languages/`), and T->T+1 field drift telemetry
  (`CanonicalValueNormalizer`).
- **Profile Completeness & Winnability (`canary`):** Per-source canon
  completeness (`ProfileCompletenessEngine`) and non-probabilistic 0–100
  winnability / rival-threat evaluation (`WinnabilityEngine`).
- **Market Health & Abuse Intelligence (`canary` Admin):** Cohort analysis,
  skill pricing/lift, survival curves, and AASE abuse scoring
  ([`../../../analysis/index.md`](../../../analysis/index.md)).
