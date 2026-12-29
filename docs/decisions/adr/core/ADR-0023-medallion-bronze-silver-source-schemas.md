# ADR-0023 — Medallion Bronze/Silver Source-Owned 3NF Schemas

| Field          | Value                                                                              |
| -------------- | ---------------------------------------------------------------------------------- |
| Status         | Accepted                                                                           |
| Date           | 2026-12-27                                                                         |
| Deciders       | Owner (delegated full implementation autonomy, `/full-access-mode` session)        |
| Technical area | Database (core schema v15 → v16), sources, runtime medallion seams, analytics      |
| Supersedes     | Rigid v11 enriched-contract triggers (`0011_add_enriched_contract_triggers.sql`) and source-hardcoded URL triggers (`0012_add_project_url_shape_trigger.sql`) |
| Superseded by  | —                                                                                  |
| Plan           | `medallion-bronze-silver-migration-plan.md` (repo root, worktree `MostaqlK-sources`) |
| Extends        | ADR-0020 (core 3NF normalization), ADR-0022 (lossless full-parse; `0015` retained as T→T+1 drift overflow only) |

## Question the work asked

Live ingestion proved the shared canonical `projects` table was being used as a
**single rigid mold**: migration-0011/0014 triggers hard-required `budget`,
`client_name`, and `delivery_days`/`renewal_period` on every `Enriched` row —
assumptions that are true for Mostaql v1 but false for the other three
marketplaces. The result was 13 honest Elharefa jobs (`budgetFrom=0,
budgetTo=0` = "client did not set a budget") downgraded to `Failed`, plus
fabricated `"Elharefa client"` / `"Upwork client"` owner labels and a synthetic
`deadline − created` delivery-days estimate. How do we store each source's real
domain without forcing fake values, while keeping one canonical Silver read
model?

## Context

- `trg_projects_enriched_contract_{ins,upd}` (0011/0014) aborts any `Enriched`
  row missing `budget`, non-empty `client_name`, or a duration — Mostaql-shaped
  rules applied to all sources.
- `ProjectRepository.EnrichedContractViolation` duplicated the same rigid rules
  in C#.
- `trg_projects_url_shape_{ins,upd}` hardcoded `'mostaql'`/`'nafezly'` URL
  patterns inside Core SQL — an OCP violation.
- Elharefa's public API legitimately reports unset budgets (`0/0`), auth-gated
  client profiles (401), and engagement **buckets** (`duration` enum) rather
  than day counts. Upwork exposes anonymous clients. Forcing these into the
  mold produced fabricated data or false `Failed` states.
- `0015_full_parse_3nf_attributes.sql` (ADR-0022) already provides the
  lossless T→T+1 attribute overflow tables — it must stay scoped to *unmodeled*
  drift, not known native columns.

## Decision

Adopt a **Medallion Bronze/Silver** architecture:

1. **Bronze — source-owned native 3NF.** Each `ISourceModule` registers its own
   `ISchemaModule` (`source.mostaql`, `source.nafezly`, `source.upwork`,
   `source.elharefa`) inside `sources/MostaqlK.Sources.<Site>/Persistence/`.
   Bronze tables mirror each site's real business domain verbatim: NULL where
   the upstream allows unset/auth-gated values, `CHECK` constraints and URL
   shape rules owned by the source (never in Core), lookup tables for integer
   enum codes, `ON DELETE CASCADE` children, zero JSON blobs.
   `CoreSchemaModule` and `MostaqlK.Runtime` never name a Bronze table —
   enforced by the new `MedallionBoundaryGate`.

2. **Silver — polymorphic canonical projection.** Core `projects` gains shape
   columns: `budget_shape` (`exact|range|hourly_range|qualitative|unset|unknown`),
   `budget_min`/`budget_max`/`budget_currency`, `duration_shape`
   (`exact_days|range_days|recurring|bucket|unset|unknown`),
   `client_identity_state` (`named|anonymous|auth_gated|unknown`), and
   `bronze_synced_at_utc`. The rigid enriched-contract triggers are replaced by
   **shape-consistent** triggers: `Enriched` always requires `project_status`
   and `enriched_at`; budget/client/duration requirements apply only when the
   corresponding shape demands them. Honest `unset`/`auth_gated`/`anonymous`/
   `bucket` rows are now first-class `Enriched` citizens.

3. **Retire all fabrications.** `"Elharefa client"`, `"Upwork client"`,
   synthetic `deadline − created`, and the null-budget → `Failed` downgrade are
   removed. Fallback display labels render strictly at the UI/Telegram layer
   from `client_identity_state`/`budget_shape`/`duration_shape`.

4. **Atomic commits + offline re-projection.** `BronzeSilverCoordinator`
   executes Bronze upsert → Silver projection → `0015` drift overflow →
   FTS/outbox inside one `DbWriteContext` transaction on every
   discovery/enrichment write (`EnrichmentWorker`, `PollService`,
   `AdminIngestionStore`). `ReprojectSourceAsync(sourceId)` replays Bronze →
   Silver deterministically with **zero HTTP calls**, so projection-rule fixes
   never require re-scraping.

5. **Zero-data-loss migration.** v15→v16 backfills existing Silver rows into
   honest shapes (fabricated client names nulled and re-stated as
   `auth_gated`/`anonymous`), then each Bronze module runs an idempotent
   one-time backfill of its own `source_id` rows from legacy Silver tables.
   100% of existing rows are preserved.

6. **Anti-poisoning analytics.** DuckDB/Admin analytics filter aggregates to
   priced shapes only (`budget_shape IN ('exact','range')`) and emit
   `unset_budget_count` so consumers see how many jobs were honestly excluded —
   `unset` is never coerced to `0` in averages, medians, or percentiles.

## Consequences

- The 13 Elharefa `0/0`-budget jobs ingest as `Enriched` with
  `budget_shape='unset'` — the live regression suite asserts 13/13.
- Display layers (Desktop, Mobile, Admin Blazor, Telegram) must render
  localized fallback copy from shape columns; the DB stores `NULL`, never fake
  strings.
- `0015_full_parse_3nf_attributes.sql` remains, scoped to unmodeled T→T+1
  drift only; known native columns live in typed Bronze tables.
- New sources follow the same pattern: Bronze `ISchemaModule` + store +
  pure projector, registered in the module's `Register`.
