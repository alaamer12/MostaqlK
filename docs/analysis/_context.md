# Project context (discovered, not assumed)

Every fact below records how it is known: **observed** (read from the live
MostaqlK pipeline test report or the v3.5 admin prototype), **probed**
(verified via executable simulation), **stated** (provided by the user for
multi-platform parity), or **not found**.

| topic                                        | finding                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                   | basis             |
| -------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------- |
| Documentation root                           | `docs/analysis/`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                          | stated            |
| Admin navigation & routes                    | 13 routes across 4 groups observed in `mostaqlk_multi_platform_admin_v3_5.html`: `/admin/overview`, `/admin/lifecycle`, `/admin/economics`, `/admin/skills`, `/admin/clients`, `/admin/freelancers`, `/admin/timing`, `/admin/content`, `/admin/scoring`, `/admin/abuse`, `/admin/parity`, `/admin/telemetry`, `/admin/settings`                                                                                                                                                                                          | observed          |
| Formal `/pages` docs tree                    | **not found**: route structure derived from the v3.5 admin prototype; redirection targets are limited strictly to the 13 routes above                                                                                                                                                                                                                                                                                                                                                                                     | observed          |
| Upstream `VISUALIZATION.md`                  | not found; chart selections are documented directly from the v3.5 admin prototype                                                                                                                                                                                                                                                                                                                                                                                                                                         | observed          |
| Design system & themes                       | Calm Sea 4-tier zero-glare tonal ramp observed in v3.5 prototype (canvas, surface, zone, chart-surface; semantic status roles ok/caution/alarm/accent/neutral; per-platform identity tokens). Light theme observed; dark theme not yet implemented (open decision O-11)                                                                                                                                                                                                                                                   | observed          |
| Locale & text direction                      | Interface is left-to-right (English); project titles, descriptions, client names, skill tags, and dates from Arabic marketplaces (Mostaql, Nafezly) are right-to-left (`dir="auto"` / bidirectional isolation). Display numbers use tabular numerals                                                                                                                                                                                                                                                                      | observed          |
| Time handling                                | Ingestion timestamps (`discovered_at`, `enriched_at`, `last_seen_at`) stored in UTC ISO-8601. Viewer display zone is configurable (`Africa/Cairo` default, `Asia/Riyadh`, `UTC`)                                                                                                                                                                                                                                                                                                                                          | observed          |
| Platform registry                            | Extensible N-platform registry (`mostaql`, `nafezly`, `upwork` currently registered) with declarative capability flags (`12` shared baseline capabilities) and platform-exclusive capabilities (`3` currently declared). All charts must scale to any count `N >= 1`                                                                                                                                                                                                                                                      | observed / stated |
| Live pipeline verification (Mostaql)         | Verified end-to-end through `ListingParser` -> `DetailParser` -> `ISourceNormalizer` -> SQLite `CoreSchemaModule` v10 (`projects` including `description`, `owners`, `project_skills`, `assets`, `project_bidders`, `performers`), plus Admin `IngestionSchema` (`project_snapshots`, `lifecycle_events`) and `DuckDbAnalyticsProjection` (`projection_projects` with `description_word_count` and normalized `budget_*` columns, `projection_observations`, `projection_lifecycle_events`, `projection_storage_history`) | observed          |
| Cross-platform data assumption               | Other platforms (Nafezly, Upwork, future sources) feed the same canonical clean entities with platform-specific coverage and capability masks (e.g., Mostaql public pages do not expose individual bidder lists -> `BidderProfiles = Unsupported`; Upwork masks award outcomes, exact bid counts, competing bidder cards, attachments, and fill calibration; Nafezly restricts attachments)                                                                                                                               | observed / stated |
| Data still missing or needing DB persistence | `listed_at_utc` & `listed_at_precision` (derived from `discovered_at - publish_time_number`), `owners.registered_at_utc` (parsed from Arabic date), `proposal_lo`/`proposal_hi` range columns, `client_role_text` extraction (the `client_meta` job-title/country selector shipped in 1.0.6 for both sources), `parser-drift-log` DB sink (currently JSONL in `FieldDriftLogger`), `canonical_skill_id`/`skill_category` taxonomy, and `risk_projects` (AASE) (open decision O-4)                                         | observed / stated |
| Existing dynamic helpers                     | Palette tokens and status roles exist in v3.5 tokens; `categorical-color`, `sequential-ramp`, `nice-ticks`, `label-fit`, `domain-fit`, `layout-panels`, and `format-value` contracts defined in `_helpers.md`                                                                                                                                                                                                                                                                                                             | observed          |

## Questions asked and answered

| # | question                                                                                                                       | answer                                                                                                                | date       |
| - | ------------------------------------------------------------------------------------------------------------------------------ | --------------------------------------------------------------------------------------------------------------------- | ---------- |
| 1 | Cover all 13 routes (including Operations: parity, telemetry, settings) or only the 10 analytics pages?                        | All 13 routes (full 1:1 coverage of v3.5 admin)                                                                       | 2026-12-11 |
| 2 | How to classify entities absent from the Stage 4 SQLite probe (`status-log`, `proposal-bidder`, `description`, `client_role`)? | Document Stage 4 live tables as `observed` and missing inputs as `planned` with open schema decisions                 | 2026-12-11 |
| 3 | Include full 7-phase algorithm design & numerical verification inside `_algorithms/`?                                          | Yes: every algorithm spec embeds verified hypotheses, computed simulation tables, guarantees, and telemetry tripwires | 2026-12-11 |

---

## Implementation Margin: Exact Gap Boundaries & Build Plan (remove once shipped)

> **Purpose:** Unambiguous handoff boundaries for the implementation agent.
> Every item below separates what **already exists** in the 5-tier codebase
> from what **still needs to be built**, with exact table/column names, types,
> and tier placement. Remove this section once all `O-4` items ship so this
> file stays a pure single source of truth.

### 1. Already Implemented (DO NOT recreate)

- **Full project description & word count:** `DetailParser.ExtractDescription`
  -> SQLite `projects.description` (`CoreSchemaModule` v10) -> `projects_fts`
  -> DuckDB `projection_projects.description_word_count` & `has_list_markers`.
- **Normalized numeric budgets:** DuckDB `projection_projects` &
  `projection_observations` already store `budget_raw`, `budget_min`,
  `budget_max`, `budget_mid`, `budget_band`, `budget_shape`,
  `budget_currency_iso`, `budget_billing_unit`, `budget_quality_status`
  (populated via `ProjectionFactMapper` / `ISourceNormalizer`).
- **Time-series status & proposal history:** SQLite `project_snapshots` &
  `lifecycle_events` (`IngestionSchema.cs`) -> DuckDB `projection_observations`
  & `projection_lifecycle_events`. `awarded_at` is derived in
  `DashboardPageReader.cs` via `MIN(observed_at)` on award/in-progress
  transitions.
- **Bidders & performers:** SQLite `project_bidders` & `performers`
  (`CoreSchemaModule` v10) -> DuckDB `projection_bidders`,
  `projection_performers`, `projection_bids`. Active for **Nafezly**
  (`NafezlyBidderParser`); **Mostaql** public pages do not expose bidder lists
  (`MostaqlSource.CapabilityManifest`: `BidderProfiles = Unsupported`,
  `BidderPriceAndDuration = Unsupported`).
- **Storage history:** DuckDB `projection_storage_history` (`recorded_at`,
  `sqlite_mb`, `duckdb_mb`, `archive_mb`, `attachments_mb`) populated by
  `RecordStorageHistoryAsync` + Hangfire `HealthAndDiskGuardKey`.

### 2. Simple Schema / Extractor Additions (Direct Persistence)

| Gap                                                          | Target Layer & Table(s)                                                                                                                                           | Exact Columns / Types                                                                                                                                                       | Exact Rule / Boundary                                                                                                                                                                                                                                                                   |
| ------------------------------------------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Exact publish timestamp**                                  | SQLite `projects` + DuckDB `projection_projects`                                                                                                                  | `listed_at_utc TEXT` (`TIMESTAMP` in DuckDB), `listed_at_precision TEXT` (`'minute' \| 'hour' \| 'day'`)                                                                    | Compute at ingestion time as `discovered_at - parsed_relative_offset` from `publish_time_text` / `publish_time_number`; never compute at query time.                                                                                                                                    |
| **Normalized owner registration date**                       | SQLite `owners` + DuckDB `projection_owners`                                                                                                                      | `registered_at_utc TEXT` (`TIMESTAMP` in DuckDB)                                                                                                                            | Parse localized Arabic month strings (e.g. `"26 يوليو 2026"` -> `"2026-07-26T00:00:00Z"`) in `MostaqlK.Capabilities` (pure, zero-I/O); keep `null` if unparseable.                                                                                                                      |
| **Proposal count ranges**                                    | SQLite `projects` + DuckDB `projection_projects`                                                                                                                  | `proposal_lo INTEGER`, `proposal_hi INTEGER`, `proposal_shape TEXT`                                                                                                         | Persist `RangeMin` / `RangeMax` / `Shape` from `ISourceNormalizer.NormalizeProposalCount`. For exact sources (Mostaql/Nafezly), `proposal_lo = proposal_hi = proposal_count`; for range-only sources (Upwork), `proposal_count = NULL` and `proposal_lo`/`proposal_hi` hold the bounds. |
| **Client job title (`client_meta`)** — **implemented 1.0.6** | `sources/MostaqlK.Sources.Mostaql/Parsing/DetailParser.cs` + `sources/MostaqlK.Sources.Nafezly/Parsing/NafezlyDetailParser.cs` -> existing `projects.client_meta` | Existing `client_meta` column (already in SQLite & DuckDB)                                                                                                                  | Done: Mostaql extracts the owner card `meta_items` profession link; Nafezly extracts the owner person-block `fa-map-marker-alt` country line instead. `client_role_text` remains unimplemented — no such column exists.                                                                 |
| **Parser drift DB sink**                                     | SQLite `parser_drift_events` + DuckDB `projection_parser_drift`                                                                                                   | `observed_at_utc`, `source_id`, `site_project_id`, `field_key`, `extraction_source` (`structural`/`inference_fallback`/`failed`), `confidence`, `drift_code`, `raw_payload` | `FieldDriftLogger` currently writes JSONL (`field-drift-*.jsonl`) only. Add a DB sink (or ingestion reader) so `telemetry/parser-dom-drift` queries `FieldProvenance` and `RequiresDriftLog` via SQL.                                                                                   |

### 3. Domain Logic to Build in `MostaqlK.Capabilities` (Pure, Zero-I/O)

- **Canonical Skill Taxonomy (`project_skills` /
  `projection_project_skills`):**
  - Add `canonical_skill_id TEXT` and `skill_category TEXT` columns.
  - Build a pure mapping table in `MostaqlK.Capabilities` normalizing
    Arabic/English skill names & URL slugs (e.g., `ووردبريس`,
    `إنشاء مدونة ووردبريس`, `إنشاء موقع ووردبريس`, `/skill/wordpress` ->
    `canonical_skill_id = 'wordpress'`, `skill_category = 'CMS / Web'`), with
    keyword-rule fallback for unseen tags and `'Other'` for unmapped tags.
    Deduplicate per `(project_key, canonical_skill_id)` in skill aggregations.
- **AASE Abuse Scoring (`risk_projects`):**
  - Implement deterministic AASE scoring (`s_eco`, `s_ghost`, `s_acct`,
    `s_brief`, `description_specificity`, `aase_score`,
    `signal_confidence_pct`, `verdict`, `archetype`, `is_shield_protected`) in
    `MostaqlK.Capabilities` and persist snapshots in `risk_projects`
    (SQLite/DuckDB) at 48h maturity + latest evaluation.
- **Client Segmentation (`clients/segment-composition.md`):**
  - Because Mostaql project pages do not expose `completed_projects_count`,
    classify owners in strict order using `hiring_rate_percent` + activity
    counters (`open_projects_count`, `in_progress_projects_count`,
    `ongoing_communications_count`), all already in `owners` /
    `projection_owners`:
    1. `Repeat Whales`: `lifetime_spend_usd >= 10000` OR
       `completed_projects_count >= 5` OR (`hiring_rate_percent >= 60` AND
       `open + in_progress + comms >= 5`).
    2. `Agencies`: `open + in_progress >= 3` AND `hiring_rate_percent >= 45`.
    3. `Window Shoppers`: `hiring_rate_percent IS NOT NULL` AND
       `hiring_rate_percent < 25` AND (`open + in_progress >= 2` OR
       `comms >= 5`).
    4. `Serious Newcomers`: fallback (`ELSE`), including unverified owners
       where `hiring_rate_percent IS NULL` (never coalesce `null` to `0`).
