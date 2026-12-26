# Input: `proposal-bidder` (clean entity)

Competing freelancer bid cards observed on a project detail page.

**Basis:** `observed` in `CoreSchemaModule` v10 (`project_bidders` +
`performers` -> DuckDB `projection_bidders` + `projection_performers`) for
**Nafezly** (`NafezlyBidderParser`); **`Unsupported`** on **Mostaql** public
project pages (`MostaqlSource.CapabilityManifest`:
`BidderProfiles = Unsupported`, `BidderPriceAndDuration = Unsupported`) and
Upwork.

> **Implementation margin (remove once shipped):** Do not build a Mostaql
> bidder scraper for public pages—the table `project_bidders` already exists,
> and `freelancers/*` + `BCQI` should gate gracefully on
> `SourceCapabilityManifest.BidderProfiles` (active on Nafezly, `UNSUPPORTED`
> banner on Mostaql/Upwork).

## Raw

Individual proposal cards exposed on Mostaql and Nafezly detail pages: bidder
identifier, star rating (`0.0..5.0`), completed project count, submission
timestamp (relative or absolute), and optional bid amount/duration.

## Clean (canonical row)

| field                    | type                                                                                                                                      | null when                              |
| ------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------- |
| `proposal_id`            | unique `(source_id, site_proposal_id)`                                                                                                    | never                                  |
| `project_key`            | link to `project`                                                                                                                         | never                                  |
| `source_id`              | platform registry id                                                                                                                      | never                                  |
| `bidder_id`              | bounded stable hash                                                                                                                       | never                                  |
| `submitted_at`           | UTC ISO-8601 timestamp                                                                                                                    | unparseable                            |
| `minutes_since_publish`  | `(submitted_at - project.listed_at) / 60s`                                                                                                | `submitted_at` null                    |
| `bidder_rating`          | decimal `0.0..5.0`                                                                                                                        | unrated newcomer (`null`, never `0.0`) |
| `bidder_tier`            | `specialist_5_0` (`rating == 5.0` and `completed >= 3`) · `rated_4_5_plus` (`4.5 <= rating < 5.0`) · `unrated_or_low` (`null` or `< 4.5`) | never                                  |
| `bidder_completed_count` | integer                                                                                                                                   | hidden                                 |

## Cleaning rules

| #  | rule                                                                                                                                                          | surfaced as          |
| -- | ------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------- |
| B1 | **Unrated vs zero:** a bidder with no reviews has `bidder_rating = null` and enters `unrated_or_low`, never averaged as `0.0`                                 | unrated share %      |
| B2 | **Negative elapsed time guard:** if relative-time rounding yields `minutes_since_publish < 0`, clamp to `0` if `>= -5 min`, else exclude from speed quantiles | timestamp-skew count |
| B3 | **Capability gate:** platforms with `bidderProfiles = false` produce zero rows and trigger `UNSUPPORTED` rather than `NO_DATA`                                | capability banner    |
