# Input: `project` (clean entity)

One canonical row per discovered freelance project across any registered
platform.

**Basis:** `observed` for Mostaql (verified end-to-end on live project
`1295093` through `ListingParser`, `DetailParser`, `ISourceNormalizer`, and
SQLite `CoreSchemaModule` v10 `projects` table); `stated` for Nafezly, Upwork,
and future platforms mapping into the same canonical schema.

## Raw (forms delivered per source)

| concept                | Mostaql (`observed`)                                                                                                                                                                                     | Nafezly (`stated`)                            | Upwork (`stated`)                                                 |
| ---------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------- | ----------------------------------------------------------------- |
| identifier             | integer `site_project_id` (`1295093`) + canonical URL (`<link rel="canonical">` / `og:url`)                                                                                                              | integer id + detail URL                       | alphanumeric job id + URL                                         |
| publish time           | Arabic relative text (`منذ 38 دقيقة` on listing, `منذ 42 دقيقة` on detail -> `publish_time_number = 42`) + `discovered_at` UTC                                                                           | Arabic relative text + detail timestamp       | relative feed timestamp                                           |
| budget                 | range string or exact fixed scalar (`"$1,000.00"` when `project_type = "مبلغ ثابت"`); `ISourceNormalizer.NormalizeBudget` flags `DRIFT_SHAPE_CHANGED` when exact scalar arrives against expected `Range` | USD range or fixed scalar                     | fixed amount (`$2,500 Fixed`) or hourly range (`$25-$50/hr`)      |
| delivery duration      | Arabic text (`"30 يوما"`) -> integer `delivery_days = 30`                                                                                                                                                | days integer on detail page                   | categorical duration bucket (`<1 mo`, `1-3 mo`, `3-6 mo`) or null |
| proposal count         | listing card vs detail page text (`"58 عرض"` vs `"50 عروض"` -> integer `50` on detail)                                                                                                                   | exact integer                                 | coarse range text (`"5 to 10"`, `"20 to 50"`) or hidden           |
| project status         | Arabic status (`"مفتوح"`, awarded, closed, auto-closed) + `executor_name`                                                                                                                                | Arabic status + award state                   | open / closed (final award outcome hidden publicly)               |
| project type / renewal | `project_type` (`"مبلغ ثابت"` or recurring), `renewal_period` (nullable)                                                                                                                                 | fixed / supervised escrow tag (`"مشرف عليه"`) | fixed / hourly + `connects_cost` (4..16)                          |
| brief text             | `title` + full `description` (`DetailParser.ExtractDescription` -> SQLite `projects.description` -> DuckDB `description_word_count`)                                                                     | title + description                           | title + description                                               |
| provenance             | `FieldProvenance` per field (`Source: structural` vs `inference`, `Confidence: 0..1`) + `enrichment_status` (`Enriched`, `Pending`, `Failed`)                                                            | same provenance contract                      | same provenance contract                                          |

## Clean (canonical row)

| field                              | type                                                                                    | null when                                          |
| ---------------------------------- | --------------------------------------------------------------------------------------- | -------------------------------------------------- |
| `project_key`                      | stable composite `(source_id, site_project_id)` -> internal `project_id`                | never                                              |
| `source_id`                        | platform registry id (`mostaql`, `nafezly`, `upwork`, ...)                              | never                                              |
| `title`                            | UTF-8 text (may be RTL Arabic)                                                          | never                                              |
| `canonical_url`                    | absolute HTTPS URL                                                                      | never (extracted via canonical/og fallback)        |
| `owner_id`                         | bounded stable hash modulo `InternalIdCapacity` (`<= 10^12`)                            | never                                              |
| `listed_at`                        | UTC ISO-8601 timestamp                                                                  | never (derived at capture time)                    |
| `listed_at_precision`              | `minute` · `hour` · `day`                                                               | never                                              |
| `discovered_at`, `enriched_at`     | UTC ISO-8601 timestamp                                                                  | `enriched_at` null until enriched                  |
| `budget_shape`                     | `exact` · `range` · `hourly` · `unknown`                                                | never                                              |
| `budget_min_usd`, `budget_max_usd` | decimal USD                                                                             | unparseable                                        |
| `budget_point_usd`                 | exact amount if `exact`, else geometric mean `sqrt(min * max)`                          | budget null                                        |
| `is_recurring`                     | boolean (from `project_type` / `renewal_period`)                                        | never                                              |
| `delivery_days`                    | positive integer                                                                        | not stated or `<= 0`                               |
| `proposal_count`                   | non-negative integer                                                                    | platform masks exact count (`bidVelocity = false`) |
| `proposal_lo`, `proposal_hi`       | non-negative integers                                                                   | exact count known                                  |
| `status`                           | `open` · `awarded` · `in_progress` · `completed` · `closed` · `auto_closed` · `unknown` | never                                              |
| `awarded_at`                       | UTC ISO-8601 timestamp                                                                  | not awarded or `awardOutcomes = false`             |
| `description_text`                 | UTF-8 text (`observed`: persisted in SQLite `projects.description`)                     | `description` null/empty                           |
| `description_word_count`           | whole number (`observed`: computed in DuckDB `projection_projects`)                     | `description_text` null                            |
| `is_supervised_escrow`             | boolean (Nafezly exclusive `"مشرف عليه"`)                                               | non-Nafezly platforms                              |
| `connects_cost`                    | whole number (Upwork exclusive)                                                         | non-Upwork platforms                               |
| `enrichment_status`                | `pending` · `enriched` · `failed`                                                       | never                                              |
| `budget_drift_flag`                | boolean (`RequiresDriftLog` from `ISourceNormalizer`)                                   | never                                              |
| `is_duplicate_of`                  | `project_key`                                                                           | not a duplicate                                    |

## Cleaning rules

| #  | rule                                                                                                                                                                                                                                                                                                                                                                                                                                 | surfaced as                       |
| -- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | --------------------------------- |
| P1 | **`listed_at` anchoring:** compute `discovered_at - parsed_relative_offset` at ingestion time (never at query time); prefer detail-page relative/absolute timestamp over listing card when both exist. Record `listed_at_precision` (`minute` for دقائق, `hour` for ساعات, `day` for أيام)                                                                                                                                           | share of rows by precision        |
| P2 | **UTC storage:** all timestamps normalized to UTC ISO-8601 before persistence                                                                                                                                                                                                                                                                                                                                                        | n/a                               |
| P3 | **Canonical budget normalization (`NormalizeBudget`):** strip currency symbols and thousands separators, convert Arabic-Indic digits, handle both `Range` and `Exact` (`مبلغ ثابت`) shapes, convert to USD using listing-date FX rate. When `ObservedShape != ExpectedShape`, recover value cleanly and set `budget_drift_flag = true` for telemetry without dropping the row                                                        | drift rate & unparseable count    |
| P4 | **Budget sanity bounds:** values `<= 0` or `> 1,000,000 USD` are excluded from statistical aggregates and baselines (retained in raw/audit queues)                                                                                                                                                                                                                                                                                   | budget-outlier count              |
| P5 | **Proposal count reconciliation:** when listing card and detail page disagree (observed on `1295093`: listing `"58 عرض"` vs detail `"50 عروض"`), prefer the detail page count (`50`) because listing counts can include withdrawn/filtered bids; record delta in telemetry if `\| delta \| > 20%`. For range-only platforms (Upwork), populate`proposal_lo`/`proposal_hi` and keep `proposal_count = null` (never midpoint silently) | capability note / discrepancy log |
| P6 | **Duration validation:** `delivery_days <= 0` -> `null` (never coerced to `1`, which would inflate implied daily rates)                                                                                                                                                                                                                                                                                                              | bad-duration count                |
| P7 | **Deduplication:** same `(source_id, owner_id, normalized_title)` within 10 minutes -> mark later row `is_duplicate_of` earliest; exclude duplicates from volume and rate aggregates                                                                                                                                                                                                                                                 | duplicates removed count          |
| P8 | **Un-enriched rows:** keep `enriched_at` and detail-only fields `null` (never `0`) so partial enrichment never pollutes zero counts                                                                                                                                                                                                                                                                                                  | enrichment coverage %             |
| P9 | **Hourly budget conversion (Upwork):** hourly jobs convert to fixed equivalent only when explicit weekly hours & duration exist; otherwise `budget_point_usd` stays `null` for fixed-GMV totals and is excluded with a surfaced count                                                                                                                                                                                                | hourly-excluded count             |

> **Implementation margin (remove once shipped):**
>
> - **Already in DuckDB (`projection_projects`):** `budget_min`, `budget_max`,
> `budget_mid`, `budget_shape`, `budget_currency_iso`, `budget_band`,
> `budget_billing_unit`, `budget_quality_status`, `description_word_count`, and
> `has_list_markers` are already projected; `awarded_at` is computed in
> `DashboardPageReader.cs` from `MIN(observed_at)` in
> `projection_lifecycle_events`.
> - **Needs migration:** add `listed_at_utc` + `listed_at_precision` (computed
> at ingestion from `discovered_at - publish_time_number`) and `proposal_lo` /
> `proposal_hi` (from `NormalizeProposalCount`) to `CoreSchemaModule` and
> `DuckDbAnalyticsProjection`.
