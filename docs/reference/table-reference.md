# Table Reference — Core SQLite Schema (v16)

> Authoritative column-level reference for the shared `core` schema owned by
> `runtime/MostaqlK.Runtime` (`CoreSchemaModule`, `SchemaVersion = 16`). The
> bootstrap DDL lives in
> `runtime/MostaqlK.Runtime/Infrastructure/Database/Migrations/0000_bootstrap_v10.sql`
> (filename is historical — it mirrors the post-v16 shape); numbered upgrade
> steps
> live beside it (`0001`–`0016`). Admin-only tables (`admin_*`,
> `project_snapshots`,
> `project_bid_observations`, `ingestion_outbox`, …) are owned by
> `apps/admin`'s schema modules and documented with the Admin surface, not
> here.
> If this file and the migrations disagree, **the migrations win** — fix this
> file.

---

## Conventions

- **Types:** `INTEGER` for ids/counts/booleans (`0`/`1`), `REAL` for
  rates/scores,
  `TEXT` for strings, enums, and invariant UTC ISO-8601 timestamps
  (`CanonicalTimestamp` / `UtcInstant`, never epoch integers or local time).
- **Identity:** every scraped entity carries `source_id` plus a composite
  natural
  key (`ux_projects_source_site`, `PRIMARY KEY (source_id, owner_id)`, …) so a
  Mostaql row can never alias a Nafezly row (`ADR-0016` band-keyed identity).
- **Internal ids:** `projects.project_id` is the internal row id; mostaql keeps
  the
  site id (band 0), nafezly maps into band `1_000_000_000_000`.
- **Read state (v14):** personal UI state never lives on market entities. A
  `project_read_state` row exists **only** for projects the user marked read —
  unread is the *absence* of a row. Every reader LEFT JOINs via
  `ProjectReadStateSql`
  (`runtime/.../Infrastructure/Database/ProjectReadStateSql.cs`).
- **Medallion projection (v16, ADR-0023):** `projects` carries seven polymorphic
  shape columns — `budget_shape`, `budget_min`, `budget_max`,
  `budget_currency`, `duration_shape`, `client_identity_state`,
  `bronze_synced_at_utc` — written by `BronzeSilverCoordinator` from each
  source's Bronze store + pure projector. Honest states (`unset`,
  `anonymous`, `auth_gated`, `bucket`, `unknown`) are first-class CHECK
  values, never fabricated. Source-native facts live in per-source Bronze
  tables (see [Source-owned Bronze tables](#21-source-owned-bronze-tables-v16));
  the contract is
  [`../contract/medallion_bronze_silver_projection.md`](../contract/medallion_bronze_silver_projection.md).
- **Shape-consistent enriched contract (v16):** `trg_projects_enriched_contract_{ins,upd}`
  abort any write that leaves `enrichment_status = 'Enriched'` unless:
  `budget` is present or `budget_shape = 'unset'`; `project_status` is set;
  `client_name` is non-empty or `client_identity_state` is `anonymous` /
  `auth_gated`; `enriched_at` is set; and a duration fact exists as
  `delivery_days`, `renewal_period`, or `duration_shape` in
  `('recurring', 'bucket', 'unset')`. Companion triggers
  `trg_projects_budget_shape_{bounds,text}_{ins,upd}` keep bounds, currency,
  and `budget` text coherent with `budget_shape`. The rigid v11
  "non-empty client_name" rule is retired — withheld identity is an honest
  state.
- **URL shape (v16):** the v12 `trg_projects_url_shape_{ins,upd}` triggers on
  `projects` were dropped — canonical-URL knowledge is source-owned and now
  lives in each source's Bronze `ISchemaModule` CHECKs (ADR-0023).
- **Outbox triggers (Admin):** `trg_projects_outbox_*`,
  `trg_project_skills_outbox_*`,
  `trg_assets_outbox_*`, `trg_snapshots_outbox_*` feed `ingestion_outbox`; they
  are
  installed by `AnalyticsPersistenceSchema` on Admin databases only and are
  recreated on every Admin `EnsureSchema` pass (the v14 rebuild drops and lets
  them
  be recreated without `is_unread`).

---

## Table of Contents

| #  | Table                                                                       | Since            |
| -- | --------------------------------------------------------------------------- | ---------------- |
| 1  | [`schema_module_migrations`](#1-schema_module_migrations)                   | v14 runner       |
| 2  | [`app_secrets`](#2-app_secrets)                                             | v10              |
| 3  | [`projects`](#3-projects)                                                   | v1 (rebuilt v14) |
| 4  | [`project_read_state`](#4-project_read_state-new-in-v14)                    | v14              |
| 5  | [`owners`](#5-owners)                                                       | v1               |
| 6  | [`project_skills`](#6-project_skills-rebuilt-in-v14)                        | v1 (rebuilt v14) |
| 7  | [`assets`](#7-assets)                                                       | v2               |
| 8  | [`discovery_backlog`](#8-discovery_backlog)                                 | v1               |
| 9  | [`projects_fts`](#9-projects_fts)                                           | v2               |
| 10 | [`profile_snapshots`](#10-profile_snapshots)                                | v8               |
| 11 | [`user_profile`](#11-user_profile-rebuilt-in-v14)                           | v8 (rebuilt v14) |
| 12 | [`user_profile_missing_fields`](#12-user_profile_missing_fields-new-in-v14) | v14              |
| 13 | [`user_profile_tags`](#13-user_profile_tags)                                | v8               |
| 14 | [`saved_projects`](#14-saved_projects-v13)                                  | v13              |
| 15 | [`performers`](#15-performers)                                              | v8               |
| 16 | [`project_bidders`](#16-project_bidders-rebuilt-in-v14)                     | v8 (rebuilt v14) |
| 17 | [`user_bids`](#17-user_bids)                                                | v8 (rebuilt v14) |
| 18 | [`source_attribute_definitions`](#18-source_attribute_definitions-new-in-v15) | v15              |
| 19 | [`project_attributes`](#19-project_attributes-new-in-v15)                  | v15              |
| 20 | [`owner_attributes`](#20-owner_attributes-new-in-v15)                      | v15              |
| 21 | [Source-owned Bronze tables](#21-source-owned-bronze-tables-v16)            | v16              |

---

## 1. `schema_module_migrations`

Migration ledger written by `SchemaMigrationRunner` (one row per applied module
step; checksums detect drift). Not a domain table — never read by repositories.

```sql
CREATE TABLE schema_module_migrations (
    module_id TEXT NOT NULL,
    version INTEGER NOT NULL,
    name TEXT NOT NULL,
    checksum TEXT NOT NULL,
    applied_at_utc TEXT NOT NULL,
    PRIMARY KEY (module_id, version)
);
```

`PRAGMA user_version` mirrors the `core` module's applied version for legacy
`DetectLegacyVersion` upgrades.

## 2. `app_secrets`

Key/value store for per-source session secrets (cookies, tokens). Secrets never
appear in scraped tables or `fields_json`.

```sql
CREATE TABLE app_secrets (
    key TEXT PRIMARY KEY,
    value TEXT NOT NULL,
    updated_at TEXT NOT NULL
);
```

## 3. `projects`

The central market table — one row per scraped project, written once from the
listing scrape; enrichment columns fill in on the detail pass. **v14 removed
`is_unread`** (moved to `project_read_state`); **v16 added the seven
polymorphic shape columns** (ADR-0023) — 31 columns.

```sql
CREATE TABLE projects (
    project_id          INTEGER PRIMARY KEY,          -- internal id (source band applied)
    source_id           TEXT NOT NULL,                -- 'mostaql' | 'nafezly' | 'elharefa' | 'upwork'
    site_project_id     INTEGER NOT NULL,             -- the platform's own id
    title               TEXT NOT NULL,
    url                 TEXT NOT NULL,                -- canonical /project/{id}-{slug}
    client_name         TEXT,
    client_meta         TEXT,                         -- v5: extra listing-card client facts
    publish_time_number INTEGER,
    publish_time_text   TEXT,
    proposal_count      INTEGER,
    proposal_count_text TEXT,
    description         TEXT,
    budget              TEXT,
    project_type        TEXT,                         -- v9
    renewal_period      TEXT,                         -- v9: recurring-contract marker
    delivery_days       INTEGER,
    project_status      TEXT,
    executor_name       TEXT,                         -- v4
    owner_id            INTEGER,                      -- → owners(owner_id) within source
    enrichment_status   TEXT NOT NULL DEFAULT 'Pending',
    enrichment_error    TEXT,                         -- v10
    enrichment_error_at TEXT,                         -- v10
    discovered_at       TEXT NOT NULL,                -- UTC ISO-8601
    enriched_at         TEXT,
    -- v16 (ADR-0023): polymorphic canonical shape columns. 'unknown' is the
    -- honest default; 'unset'/'anonymous'/'auth_gated'/'bucket' are facts.
    budget_shape        TEXT NOT NULL DEFAULT 'unknown'
        CHECK (budget_shape IN ('exact','range','hourly_range','qualitative','unset','unknown')),
    budget_min          REAL,
    budget_max          REAL,
    budget_currency     TEXT,
    duration_shape      TEXT NOT NULL DEFAULT 'unknown'
        CHECK (duration_shape IN ('exact_days','range_days','recurring','bucket','unset','unknown')),
    client_identity_state TEXT NOT NULL DEFAULT 'unknown'
        CHECK (client_identity_state IN ('named','anonymous','auth_gated','unknown')),
    bronze_synced_at_utc TEXT
);
CREATE UNIQUE INDEX ux_projects_source_site ON projects(source_id, site_project_id);
CREATE INDEX ix_projects_source_id_project_id ON projects(source_id, project_id);  -- v14
```

| Column group     | Notes                                                                                                                                                                                                                         |
| ---------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Identity         | `(source_id, site_project_id)` is the natural key; `project_id` is the internal FK target for children.                                                                                                                       |
| Listing facts    | `title`, `url`, `publish_time_*`, `proposal_count*`, `client_name`, `client_meta`, `owner_id` — present from Tier-1 scrape.                                                                                                   |
| Enrichment facts | `description`, `budget`, `project_type`, `renewal_period`, `delivery_days`, `project_status`, `executor_name`, `enriched_at` — filled by the detail pass; the v16 shape-consistent contract trigger enforces completeness for `Enriched` rows. |
| Shape metadata (v16) | `budget_shape`, `budget_min`, `budget_max`, `budget_currency`, `duration_shape`, `client_identity_state`, `bronze_synced_at_utc` — polymorphic canonical facts projected from Bronze; `'unknown'` default, honest `unset`/`anonymous`/`auth_gated`/`bucket` states. |
| Diagnostics      | `enrichment_status` (`Pending`/`Enriched`/…), `enrichment_error(_at)` — never scraped content.                                                                                                                                |

**Normalization (v14):** `is_unread` removed — personal read state is per-user
UI
state, not a market fact. Reads compute `CASE WHEN prs.site_project_id IS NULL
THEN 1 ELSE 0 END AS is_unread` through `ProjectReadStateSql`.

## 4. `project_read_state` *(new in v14)*

Per-user read markers. **A row exists only for read projects** — absence means
unread. Keyed by the market natural key so it survives internal-id remapping.

```sql
CREATE TABLE project_read_state (
    source_id       TEXT NOT NULL,
    site_project_id INTEGER NOT NULL,
    read_at_utc     TEXT NOT NULL,
    PRIMARY KEY (source_id, site_project_id)
);
```

Writes: `MarkAsRead`/`MarkAllAsRead` → `INSERT OR IGNORE` (first read wins);
`MarkAsUnread` → `DELETE`. Backfilled at v14 from `projects.is_unread = 0` with
`read_at_utc = COALESCE(enriched_at, discovered_at)`.

## 5. `owners`

Client/owner profiles referenced by `projects.owner_id`. Composite key
`(source_id, owner_id)` — owner ids are only unique per source.

```sql
CREATE TABLE owners (
    source_id                   TEXT NOT NULL,
    owner_id                    INTEGER NOT NULL,
    name                        TEXT NOT NULL,
    profile_url                 TEXT,
    avatar_url                  TEXT,
    rating                      REAL,
    completed_projects_count    INTEGER,
    hiring_rate_percent         REAL,
    registered_at               TEXT,
    open_projects_count         INTEGER,
    in_progress_projects_count  INTEGER,
    ongoing_communications_count INTEGER,
    last_seen_at                TEXT NOT NULL,
    PRIMARY KEY (source_id, owner_id)
);
```

The only table with an explicit upsert exception: repeat encounters update
identity/stats columns (`WritePolicies`).

## 6. `project_skills` *(rebuilt in v14)*

Skill tags per project. **v14 added `PRIMARY KEY (project_id, name)`** (dedupes
legacy double-writes), `ON DELETE CASCADE`, and `ix_project_skills_project_id`.

```sql
CREATE TABLE project_skills (
    project_id INTEGER NOT NULL,
    name       TEXT NOT NULL,
    url        TEXT,
    PRIMARY KEY (project_id, name),
    FOREIGN KEY (project_id) REFERENCES projects(project_id) ON DELETE CASCADE
);
CREATE INDEX ix_project_skills_project_id ON project_skills(project_id);
```

Skill names concatenate into `projects_fts.skills` at FTS write time.

## 7. `assets`

Project attachments/images. A row exists as soon as the source URL is known;
`local_path` fills in when the download completes.

```sql
CREATE TABLE assets (
    asset_id      INTEGER PRIMARY KEY AUTOINCREMENT,
    project_id    INTEGER NOT NULL,
    file_name     TEXT NOT NULL,
    url           TEXT,
    raw_url       TEXT,
    local_path    TEXT,
    size_bytes    INTEGER,
    extension     TEXT,
    requires_auth INTEGER NOT NULL DEFAULT 0,
    size_text     TEXT,
    FOREIGN KEY (project_id) REFERENCES projects(project_id)
);
```

## 8. `discovery_backlog`

Durable work queue for projects awaiting detail enrichment (v6 added the
`status`/`last_error_*` outcome columns).

```sql
CREATE TABLE discovery_backlog (
    source_id    TEXT NOT NULL,
    project_id   INTEGER NOT NULL,               -- internal projects.project_id
    discovered_at DATETIME DEFAULT CURRENT_TIMESTAMP,
    retry_count  INTEGER DEFAULT 0,
    status       TEXT NOT NULL DEFAULT 'pending',
    last_error_code TEXT,
    last_error_at   TEXT,
    PRIMARY KEY (source_id, project_id)
);
```

## 9. `projects_fts`

FTS5 index over `title`, `description`, and concatenated skill names — a
controlled, intentional denormalization owned by `FtsQueryService` /
`CoreSchemaModule.RebuildFtsIndex` (full rebuild each schema pass).

```sql
CREATE VIRTUAL TABLE projects_fts USING fts5(
    project_id UNINDEXED,
    title,
    description,
    skills,
    tokenize = 'unicode61 remove_diacritics 2'
);
```

All writes pass through `fts_normalize()` (Arabic harakat/tatweel strip)
registered
by `SqliteConnectionFactory`.

## 10. `profile_snapshots`

Append-only record of every profile crawl (v4 R2.8): `ok = 0` rows are evidence
of
failure, never profile data. Read path returns newest `ok = 1` per source;
retention keeps the newest 20 per source.

```sql
CREATE TABLE profile_snapshots (
    id           INTEGER PRIMARY KEY AUTOINCREMENT,
    source_id    TEXT NOT NULL,
    crawled_at   TEXT NOT NULL DEFAULT (datetime('now')),
    ok           INTEGER NOT NULL,               -- 1 usable, 0 failed attempt
    fields_json  TEXT,                           -- NULL when ok = 0; public facts only
    error_kind   TEXT,                           -- session_expired | waf_challenge | not_found | network | parse_empty
    http_status  INTEGER,
    body_bytes   INTEGER,
    pages_read   INTEGER
);
CREATE INDEX ix_snapshots_source_ok_time ON profile_snapshots(source_id, ok, crawled_at DESC);
```

## 11. `user_profile` *(rebuilt in v14)*

Structured per-source profile facts — one row per `source_id`, never merged
across platforms. **v14 removed `completeness_missing_json`** (the JSON array
was
a 1NF violation → `user_profile_missing_fields`).

```sql
CREATE TABLE user_profile (
    source_id        TEXT NOT NULL,
    username         TEXT,
    display_name     TEXT,                       -- v13 (ProfilePage/Edit/Onboarding)
    headline         TEXT,                       -- v13
    bio              TEXT,                       -- v13
    target_band      TEXT,
    availability     TEXT,
    usual_speed_days INTEGER,
    updated_at       TEXT NOT NULL DEFAULT (datetime('now')),
    PRIMARY KEY (source_id)
);
```

## 12. `user_profile_missing_fields` *(new in v14)*

1NF child rows replacing the `completeness_missing_json` array. Replaced
atomically (`DELETE` + `INSERT OR IGNORE`) inside the same transaction as the
`user_profile` upsert; `ON DELETE CASCADE` cleans up with the profile.

```sql
CREATE TABLE user_profile_missing_fields (
    source_id TEXT NOT NULL,
    field_key TEXT NOT NULL,                     -- ProfileCanonKey slug
    PRIMARY KEY (source_id, field_key),
    FOREIGN KEY (source_id) REFERENCES user_profile(source_id) ON DELETE CASCADE
);
```

The v14 migration backfills via `json_each`, guarded by `json_valid` —
malformed
legacy JSON yields zero rows, never a crash.

## 13. `user_profile_tags`

Structured skills/interests as real rows (R2.1) — `kind` is `'skill'` or
`'interest'`; order is meaningful (entry order) so reads use `ORDER BY rowid`.

```sql
CREATE TABLE user_profile_tags (
    source_id TEXT NOT NULL,
    kind      TEXT NOT NULL,
    slug      TEXT NOT NULL,
    name      TEXT NOT NULL,
    PRIMARY KEY (source_id, kind, slug)
);
```

## 14. `saved_projects` *(v13)*

Bookmark set — deliberately its own table (not a column on `projects`) so the
shared market schema stays untouched and `SchemaParityGate` parity is
preserved.

```sql
CREATE TABLE saved_projects (
    source_id       TEXT NOT NULL,
    site_project_id INTEGER NOT NULL,
    saved_at        TEXT NOT NULL,
    PRIMARY KEY (source_id, site_project_id)
);
CREATE INDEX ix_saved_projects_saved_at ON saved_projects(saved_at DESC);
```

Reads join `projects` on `(source_id, site_project_id)`; pruned projects simply
disappear from the saved list.

## 15. `performers`

Competitor/rival profile files (R3.2/R3.3). `performer_key` is the numeric
avatar-prefix id on Nafezly and the username on anonymous Mostaql (D37). Sole
owner of `display_name` since v14.

```sql
CREATE TABLE performers (
    source_id                  TEXT NOT NULL,
    performer_key              TEXT NOT NULL,
    display_name               TEXT,
    profile_url                TEXT,
    avatar_url                 TEXT,
    rating                     REAL,
    completed_projects_count   INTEGER,
    completion_rate            REAL,
    live_presence              TEXT,
    last_seen_at               TEXT,
    fields_json                TEXT,             -- public facts only
    PRIMARY KEY (source_id, performer_key)
);
```

## 16. `project_bidders` *(rebuilt in v14)*

Per-project bidder offer rows stored as-is, including preview text (R3.1/R3.4).
**v14 removed `display_name`** (3NF — transitively determined by `performers`)
and added `FOREIGN KEY (source_id, performer_key) → performers` so every bidder
implies a performer row (repositories upsert `performers` first, same
transaction).

```sql
CREATE TABLE project_bidders (
    source_id       TEXT NOT NULL,
    site_project_id INTEGER NOT NULL,
    performer_key   TEXT NOT NULL,
    bid_amount      REAL,
    bid_text        TEXT,
    delivered_days  INTEGER,
    state           TEXT,
    seen_at         TEXT NOT NULL DEFAULT (datetime('now')),
    PRIMARY KEY (source_id, site_project_id, performer_key),
    FOREIGN KEY (source_id, performer_key)
        REFERENCES performers(source_id, performer_key)
);
```

Reads LEFT JOIN `performers` for `display_name` (`ProjectBidderRepository`).

## 17. `user_bids`

Own bid history (R2.3/D35/C13/D36): agreed price only when won; Mostaql carries
the site's five real outcome states. **v14 removed `project_title`/`category`**
(3NF — determined by `projects` via `(source_id, site_project_id)`); readers
LEFT JOIN `projects` and tolerate pruned projects with NULL fallbacks.

```sql
CREATE TABLE user_bids (
    source_id         TEXT NOT NULL,
    site_project_id   INTEGER NOT NULL,
    my_bid_amount     REAL,
    agreed_deal_price REAL,
    outcome           TEXT,
    delivered_days    INTEGER,
    bid_created_at    TEXT,
    awarded_at        TEXT,
    PRIMARY KEY (source_id, site_project_id)
);
```

---

## Summary: Normalization Notes (v14)

| Table                         | 1NF | 2NF | 3NF | Notes                                                                            |
| ----------------------------- | --- | --- | --- | -------------------------------------------------------------------------------- |
| `schema_module_migrations`    | ✅  | ✅  | ✅  | Ledger, not domain data                                                          |
| `app_secrets`                 | ✅  | ✅  | ✅  | Key-value store                                                                  |
| `projects`                    | ✅  | ✅  | ✅  | `is_unread` extracted to `project_read_state`; `(source_id, project_id)` indexed |
| `project_read_state`          | ✅  | ✅  | ✅  | Sparse row-per-read-fact table                                                   |
| `owners`                      | ✅  | ✅  | ✅  | Facts about the owner only                                                       |
| `project_skills`              | ✅  | ✅  | ✅  | `(project_id, name)` PK, cascade                                                 |
| `assets`                      | ✅  | ✅  | ✅  | Facts about the asset                                                            |
| `discovery_backlog`           | ✅  | ✅  | ✅  | Work-queue state                                                                 |
| `projects_fts`                | —   | —   | —   | FTS5 index: intentional denormalization                                          |
| `profile_snapshots`           | ✅  | ✅  | ✅  | Append-only evidence rows                                                        |
| `user_profile`                | ✅  | ✅  | ✅  | Missing-field JSON exploded to child table                                       |
| `user_profile_missing_fields` | ✅  | ✅  | ✅  | 1NF child of `user_profile`                                                      |
| `user_profile_tags`           | ✅  | ✅  | ✅  | Structured rows, not delimited lists                                             |
| `saved_projects`              | ✅  | ✅  | ✅  | Bookmark facts only                                                              |
| `performers`                  | ✅  | ✅  | ✅  | Sole owner of performer `display_name`                                           |
| `project_bidders`             | ✅  | ✅  | ✅  | `display_name` removed → `performers`                                            |
| `user_bids`                   | ✅  | ✅  | ✅  | `project_title`/`category` removed → `projects`                                  |

## 18. `source_attribute_definitions` *(new in v15)*

Per-(source, key) catalog of source-declared attribute facts (ADR-0022). Rows
self-heal: writers upsert with `INSERT OR IGNORE` alongside value rows, so the
catalog is defined by what parsers actually emit. `ON DELETE RESTRICT` semantics
— definitions are never removed by entity deletion.

```sql
CREATE TABLE source_attribute_definitions (
    source_id     TEXT NOT NULL,
    attribute_key TEXT NOT NULL,
    section       TEXT NOT NULL,   -- listing|budget|client|requirements|meta|detail|other
    label         TEXT,
    value_kind    TEXT NOT NULL,   -- text|money|count|decimal|date|boolean|reference
    unit          TEXT,
    PRIMARY KEY (source_id, attribute_key)
);
```

## 19. `project_attributes` *(new in v15)*

Lossless scraped facts for a project that have no canonical column — meta-row
extras, badges, screening items. `raw_value` preserves the verbatim display;
`normalized_value` is the comparison form; `ordinal` keeps display order for
repeated keys. Replaced (delete+insert) inside the same transaction as the
canonical project upsert; cascades with the project.

```sql
CREATE TABLE project_attributes (
    project_id       INTEGER NOT NULL REFERENCES projects(project_id) ON DELETE CASCADE,
    attribute_key    TEXT NOT NULL,
    section          TEXT NOT NULL,
    ordinal          INTEGER NOT NULL DEFAULT 0,
    raw_value        TEXT,
    normalized_value TEXT,
    value_kind       TEXT NOT NULL,
    unit             TEXT,
    captured_at_utc  TEXT NOT NULL,
    PRIMARY KEY (project_id, attribute_key, ordinal)
);
```

## 20. `owner_attributes` *(new in v15)*

Same shape as `project_attributes`, keyed by `owners(source_id, owner_id)` —
client-side facts beyond the canonical stat columns (verification badges,
extra counters). Written only when the owners row already exists.

## 21. Source-owned Bronze tables *(v16)*

Per-source strict-3NF Bronze schemas owned by each `sources/MostaqlK.Sources.*`
module's `*BronzeSchemaModule` (ADR-0023). Core never names these tables —
`MedallionBoundaryGate` enforces the boundary. Each source ships a jobs table
plus skill/attachment/attribute mirrors; authoritative DDL lives in the
module's schema file, summarized here:

| Source     | Jobs table            | Child tables                                                        |
| ---------- | --------------------- | ------------------------------------------------------------------- |
| `elharefa` | `elharefa_projects`   | `elharefa_project_skills`, `elharefa_project_attachments`, `elharefa_project_attributes`, `elharefa_owner_attributes` |
| `mostaql`  | `mostaql_jobs`        | `mostaql_project_skills`, `mostaql_project_attachments`, `mostaql_project_attributes`, `mostaql_owner_attributes`      |
| `nafezly`  | `nafezly_jobs`        | `nafezly_project_skills`, `nafezly_project_attachments`, `nafezly_project_attributes`, `nafezly_owner_attributes`      |
| `upwork`   | `upwork_jobs`         | `upwork_job_skills`, `upwork_project_attributes`, `upwork_owner_attributes`                                             |

Bronze keeps native source facts verbatim (raw enum codes, native currency
codes, payload hashes, `budget_state` ∈ `exact`/`range`/`unset`) so Silver can
be re-projected offline via `BronzeSilverCoordinator.ReprojectSourceAsync`
without any HTTP calls. Unmodeled T→T+1 attribute drift still lands in the
shared v15 `project_attributes`/`owner_attributes` overflow tables — Bronze
schemas model only known native columns.
