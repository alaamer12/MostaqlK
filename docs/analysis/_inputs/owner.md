# Input: `owner` (clean entity)

One canonical row per project owner (client) per platform.

**Basis:** `observed` for Mostaql (SQLite `owners` table verified on live owner
`Ibrahim A.`, `owner_id = 901342945353`); `stated` for Nafezly and Upwork
extensions.

## Raw (forms delivered per source)

| concept            | Mostaql (`observed`)                                                                                                                                | Nafezly (`stated`)              | Upwork (`stated`)                                               |
| ------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------- | --------------------------------------------------------------- |
| identity           | `name` (`"Ibrahim A."`), optional profile URL (`null` when unexposed); deterministic `StableOwnerHash` modulo `InternalIdCapacity` (`901342945353`) | username / display name hash    | anonymized client profile key per job                           |
| registration date  | Arabic date string (`"26 يوليو 2026"`)                                                                                                              | Arabic date string              | member-since date                                               |
| hiring rate        | percentage string (`"33.33%"`) -> `33.33`                                                                                                           | percentage string               | hire rate % on job detail                                       |
| activity counters  | `open_projects_count` (`2`), `in_progress_projects_count` (`0`), `ongoing_communications_count` (`20`)                                              | open / completed / comms counts | open jobs, total jobs posted                                    |
| reputation / spend | `rating`, `completed_projects_count` (not exposed on Mostaql project pages; use `hiring_rate_percent` + activity counters instead)                  | completed count, match score %  | `payment_verified`, `lifetime_spend_usd` ($0 to $100k+), rating |
| self-declared role | `client_role` / job title (displayed in Mostaql owner card; `DetailParser` selector needed to populate existing `projects.client_meta` column)      | role title                      | client company size / industry                                  |

## Clean (canonical row)

| field                          | type                                                    | null when                      |
| ------------------------------ | ------------------------------------------------------- | ------------------------------ |
| `owner_key`                    | composite `(source_id, owner_id)`                       | never                          |
| `source_id`                    | platform registry id                                    | never                          |
| `owner_id`                     | 64-bit bounded integer (`0 <= id < InternalIdCapacity`) | never                          |
| `display_name`                 | UTF-8 text (may be RTL)                                 | anonymized (Upwork)            |
| `registered_at_utc`            | UTC date parsed from localized date string              | not shown                      |
| `account_age_days`             | `floor((reference_ts - registered_at_utc) / 86400s)`    | `registered_at_utc` null       |
| `hiring_rate_percent`          | decimal `0..100`                                        | no hiring history / unverified |
| `open_projects_count`          | integer                                                 | hidden                         |
| `in_progress_projects_count`   | integer                                                 | hidden                         |
| `ongoing_communications_count` | integer                                                 | `bidVelocity = false` (Upwork) |
| `completed_projects_count`     | integer                                                 | hidden on page                 |
| `rating`                       | decimal `0..5`                                          | unrated / hidden               |
| `client_role_text`             | UTF-8 text (`planned`)                                  | not exposed                    |
| `is_peer_developer_role`       | boolean (derived from bilingual developer-role lexicon) | `client_role_text` null        |
| `payment_verified`             | boolean (Upwork exclusive)                              | non-Upwork                     |
| `lifetime_spend_usd`           | decimal USD (Upwork exclusive)                          | non-Upwork or hidden           |
| `last_seen_at`                 | UTC ISO-8601 timestamp                                  | never                          |

## Cleaning rules

| #  | rule                                                                                                                                                                                                                | surfaced as            |
| -- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------- |
| O1 | **Bounded deterministic hashing:** when no numeric platform ID or profile URL is exposed, compute `StableOwnerHash(normalized_name) mod InternalIdCapacity` so upserts never overflow `SourceRegistry.ToInternalId` | hash-fallback share    |
| O2 | **Arabic/localized date parsing:** parse Arabic month names (e.g., `26 يوليو 2026` -> `2026-07-26T00:00:00Z`) using explicit month maps; unparseable dates stay `null`                                              | unparseable-date count |
| O3 | **Null vs zero distinction:** an owner with no past projects has `hiring_rate_percent = null` (unverified newcomer), distinct from `0.0%` (posted multiple projects and hired none). Never coalesce `null` to `0`   | unverified owner share |
| O4 | **Account age clamping:** if clock skew produces `account_age_days < 0`, clamp to `0` and log skew telemetry                                                                                                        | clock-skew count       |

> **Implementation margin (remove once shipped):**
>
> - `hiring_rate_percent` is already persisted in SQLite `owners` and DuckDB
> `projection_owners`; client segmentation (`clients/segment-composition.md`)
> uses it directly instead of `completed_projects_count`.
> - `registered_at_utc` requires adding an Arabic date parser in
> `MostaqlK.Capabilities` + migration column on `owners` and
> `projection_owners`.
> - `client_meta` / `client_role_text` is already a column in `projects` and
> `projection_projects`; add the owner-card job-title selector in
> `sources/MostaqlK.Sources.Mostaql/Parsing/DetailParser.cs` so it no longer
> stores `null`.
