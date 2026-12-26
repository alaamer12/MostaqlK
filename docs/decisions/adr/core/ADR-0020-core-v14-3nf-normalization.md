# ADR-0020 — Core v14: 3NF Normalization of the Shared SQLite Schema

| Field          | Value                                                                              |
| -------------- | ---------------------------------------------------------------------------------- |
| Status         | Accepted                                                                           |
| Date           | 2026-12-23                                                                         |
| Deciders       | Owner (delegated full implementation autonomy, `/full-access-mode` session)        |
| Technical area | Database, core schema (`CoreSchemaModule` v13 → v14)                               |
| Supersedes     | —                                                                                  |
| Superseded by  | —                                                                                  |
| Plan           | `core-3nf-migration-plan.md` (repo root, removed after execution)                  |

## Question the work asked

The `core` schema had drifted out of third normal form: personal UI state lived
on the shared
market entity `projects`, JSON arrays stood in for relational rows, and
transitively-determined
columns were duplicated across tables. Should the schema be normalized, and if
so, how do read
paths, write paths, the Admin DuckDB projection, and live databases absorb the
change without
data loss?

## Context

Audit findings driving the change:

- `projects.is_unread` mixed a per-user UI flag into a table every host treats
  as shared market
  truth — the same class of mistake `saved_projects` (v13) was extracted to
  avoid.
- `project_skills` had no primary key: duplicate `(project_id, name)` rows were
  representable and
  occurred in the wild.
- `project_bidders.display_name` duplicated `performers.display_name` (same
  `(source_id,
  performer_key)` determines it); `user_bids.project_title`/`category`
  duplicated `projects`.
- `user_profile.completeness_missing_json` stored a JSON string array — a 1NF
  violation that
  forced every consumer through `JsonSerializer` and made the missing-field set
  unqueryable.
- `projects` lacked a `(source_id, project_id)` read index used by
  source-scoped lookups.

Constraints: zero data loss on upgrade; fresh installs and upgraded installs
must converge to
one shape (`SchemaParityGate` enforces); Admin's DuckDB analytics projection
consumes the same
`projects` table; table-rebuild migrations cannot run under
`PRAGMA foreign_keys = ON`.

## Options considered

- **Keep the denormalized columns, add comments.** Rejected: leaves the
  anomalies permanent and
  every new reader copying the workaround.
- **Normalize in place with `ALTER TABLE … DROP COLUMN`.** Rejected for
  `projects`: SQLite
  cannot drop a column that participates in triggers/indexes cleanly across the
  trigger set, and
  the read-state extraction needs a *new* table anyway — a rebuild keeps one
  canonical shape.
- **Versioned file isolation only (`sv14`) without migration.** Rejected:
  `SchemaVersionedDatabasePath`
  moves `sv13 → sv14` and `EnsureSchema` must still transform the data inside
  it; there is no
  "old file preserved" path.
- **Normalize via numbered rebuild migration `0014` + matching bootstrap
  rewrite.** Chosen.

## Decision

1. **`project_read_state(source_id, site_project_id, read_at_utc)`** replaces
   `projects.is_unread`.
   Sparse by design: a row exists only for read projects; unread is absence.
   Backfill copies
   `is_unread = 0` rows with
   `read_at_utc = COALESCE(enriched_at, discovered_at)`. All readers go
   through the single-origin fragments in `ProjectReadStateSql` (`LEFT JOIN` +
   computed
   `is_unread` alias) so the DTO surface (`RowMaps`, `ProjectSummary.IsUnread`)
   is unchanged.
   Writes are `INSERT OR IGNORE` (read) / `DELETE` (unread) — first-read
   timestamp wins.
2. **`project_skills` gains `PRIMARY KEY (project_id, name)`** with
   `ON DELETE CASCADE` and
   `ix_project_skills_project_id`; legacy duplicates collapse via
   `INSERT OR IGNORE`.
3. **`project_bidders.display_name` is dropped**; the migration backfills
   `performers` first
   (latest `seen_at` wins for NULL names) so the new
   `FOREIGN KEY (source_id, performer_key)`
   never orphans a bidder. `ProjectBidderRepository` upserts `performers`
   inside the same
   transaction before writing bidders.
4. **`user_bids.project_title`/`category` are dropped**; display reads LEFT
   JOIN `projects` on
   `(source_id, site_project_id)` with NULL tolerance for pruned projects.
5. **`user_profile.completeness_missing_json` explodes into
   `user_profile_missing_fields(source_id, field_key)`** via `json_each`
   guarded by `json_valid`
   (malformed payloads yield zero rows, never a crash). `UserProfileRepository`
   replaces rows
   (`DELETE` + `INSERT OR IGNORE`) inside the profile's transaction; the C#
   model surface is
   unchanged.
6. **`ix_projects_source_id_project_id`** added for source-scoped internal-id
   reads.
7. **Runner contract for rebuild migrations:**
   `SchemaMigrationRunner.ExecuteStep` disables
   `PRAGMA foreign_keys` *outside* the step transaction (the pragma is a no-op
   inside one),
   runs `PRAGMA foreign_key_check` before commit, and restores
   `foreign_keys = ON` in `finally`.
   Any violation rolls the whole step back.
8. **Bootstrap parity:** `0000_bootstrap_v10.sql` (historical filename) is
   rewritten to the v14
   shape so fresh installs land identically — including the previously-missing
   `trg_projects_url_shape_*` triggers (pre-existing drift this change also
   repairs).
9. **Admin DuckDB projection keeps `is_unread`:**
   `projection_projects.is_unread` stays as a
   stable analytics column, fed by the same `project_read_state` LEFT JOIN
   (constant `1` on
   Admin DBs where nothing writes read state). The outbox trigger drops
   `is_unread` from its
   `WHEN` clause; `AnalyticsPersistenceSchema.EnsureAsync` recreates triggers
   on every pass.
10. **`sv{N}` file isolation is a MOVE, not a copy:**
    `SchemaVersionedDatabasePath.Resolve`
    renames `mostaqlk.sv13.db → mostaqlk.sv14.db` before migrating. Rollback is
    a manual rename
    back; docs state this explicitly.

## Consequences

- Mobile/Desktop read paths gain one `LEFT JOIN` per summary query — covered by
  the new index
  pair and measured negligible at current table sizes.
- `project_bidders` writes now require the performer upsert first — enforced
  transactionally in
  the repository; raw-SQL writers outside `Infrastructure/Database/` are
  already forbidden by
  `RepositoryOwnershipGate` (extended with both new tables).
- Admin analytics schema is unchanged; only the projection's source SQL
  changed.
- `DbMigrationTests` proves v1/v3/v5/v13 → v14 upgrades, fresh-install parity,
  FK cleanliness,
  and trigger recreation; `SchemaMigrationTests` asserts the FK pragma is
  restored.
- Older binaries cannot open `sv14` files (filename isolation) — downgrade
  requires restoring a
  pre-upgrade database copy.
