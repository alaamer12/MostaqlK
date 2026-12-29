# Medallion Bronze/Silver Projection

- **Description:** Owns the two-tier persistence contract between source-native
  Bronze tables and the canonical Silver read model. Each `ISourceModule`
  registers a source-owned `ISchemaModule` (Bronze, strict 3NF, site-shaped),
  an `ISourceBronzeStore`, and a pure `ISourceToCanonicalProjector`; the shared
  `BronzeSilverCoordinator` commits Bronze upsert → Silver projection →
  T→T+1 drift overflow → FTS/outbox in one `DbWriteContext` transaction and
  replays Bronze → Silver offline via `ReprojectSourceAsync`. Excludes host UI
  rendering decisions and analytics query shaping.
- **Ownership:** OoU — Layer 2 (Runtime & Site Sources) owns Bronze schemas,
  stores, and projectors inside `sources/MostaqlK.Sources.<Site>/Persistence/`;
  Layer 1 (Types/Capabilities) owns the polymorphic shape brands
  (`BudgetShapeKind`, `DurationShapeKind`, `ClientIdentityState`,
  `BronzePayloadHash`); Layer 3 (hosts) consumes only Silver columns and
  renders shape-driven labels. `CoreSchemaModule`/`MostaqlK.Runtime` never
  name a Bronze table — enforced by `MedallionBoundaryGate`.
- **Reason:** A single rigid Silver mold forced fabricated values
  (`"Elharefa client"`, `"Upwork client"`, synthetic `deadline − created`) and
  false `Failed` states onto honest upstream data (Elharefa `0/0` budgets,
  auth-gated clients, engagement buckets). Price paid: display layers must
  translate shape columns into localized copy, and analytics must exclude
  `unset`/`unknown` shapes from numeric aggregates.

## Contract rules

1. **Bronze is verbatim.** Bronze tables mirror each site's real domain:
   `NULL` wherever upstream allows unset/auth-gated values, never `0` for the
   Elharefa `0/0` budget sentinel (`budget_state='unset'` with NULL bounds,
   `currency_code` preserved as raw fact). Source URL `CHECK`s live in the
   source's own schema module.
2. **Silver is polymorphic, never fabricated.** `projects` carries
   `budget_shape`/`budget_min`/`budget_max`/`budget_currency`,
   `duration_shape`, `client_identity_state`, `bronze_synced_at_utc`. Shape
   columns use the closed wire vocabularies owned by the Tier-2 brands.
3. **Shape-consistent enrichment contract.** `Enriched` requires
   `project_status` + `enriched_at` always; `budget_min`/`budget_currency`
   only for priced shapes; `client_name` only for `named`; `delivery_days`
   only for `exact_days`; `renewal_period` only for `recurring`. Honest
   `unset`/`auth_gated`/`anonymous`/`bucket` rows are valid `Enriched` rows.
4. **One atomic commit.** Discovery/enrichment writes execute Bronze upsert,
   Silver upsert, `0015` unmodeled-drift overflow, and FTS/outbox update in a
   single transaction — a crash never leaves Bronze ahead of Silver.
5. **Offline re-projection.** `ReprojectSourceAsync(sourceId)` regenerates
   Silver deterministically from Bronze with zero HTTP calls; projection-rule
   fixes never require re-scraping.
6. **Zero data loss.** v15→v16 migration preserves 100% of existing rows;
   each Bronze module backfills only its own `source_id` rows, idempotently.
7. **Anti-poisoning.** `unset`/`unknown` budget shapes never enter numeric
   aggregates as `0`; analytics emit `unset_budget_count` alongside priced
   summaries.

## References

- [ADR-0023 — Medallion Bronze/Silver Source-Owned 3NF Schemas](../decisions/adr/core/ADR-0023-medallion-bronze-silver-source-schemas.md)
- [Relational Write Arbitration](relational_write_arbitration.md) — serializes
  the shared write context the coordinator commits inside.
- [Source Module Isolation](source_module_isolation.md) — the per-source
  module boundary Bronze schemas extend.
- [Schema Migration Ordering](schema_migration_ordering.md) — orders Core v16
  before the dependent `source.*` Bronze modules.
- [Scraped Detail Coercion](scraped_detail_coercion.md) — boundary coercion
  rules the projectors apply when mapping Bronze → Silver.
