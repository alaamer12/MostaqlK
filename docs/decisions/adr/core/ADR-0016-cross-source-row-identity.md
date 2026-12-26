# ADR-0016 — Cross-Source Row Identity and Owner Composite Key

| Field          | Value                                                                                                                            |
| -------------- | -------------------------------------------------------------------------------------------------------------------------------- |
| Status         | Accepted                                                                                                                         |
| Date           | 2026-11-30                                                                                                                       |
| Deciders       | Owner delegated architecture to the agent (execution brief §4, "work anonymously"); platform-abstraction audit raised the defect |
| Technical area | Persistence, multi-platform source neutrality                                                                                    |
| Supersedes     | —                                                                                                                                |
| Superseded by  | —                                                                                                                                |
| Version        | 1.0.4.dev100 / build 105                                                                                                         |

## Question the work asked

What makes an `owners` row, a `projects` row, or a backlog entry belong to one
platform and not another — and what stops a second source from silently
overwriting the first source's rows?

## Context

Internal row ids are `descriptor.InternalIdBand + site id` (ADR-0002's
source-neutral identity). Mostaql keeps band 0 so pre-v2 rows, child references
and FTS rowids stay valid untouched; Nafezly uses band 1e12, and because
Nafezly publishes no numeric owner id, its owner ids are a hash of the client
name.

The abstraction audit found two holes in that scheme. `owners` still had
`owner_id INTEGER PRIMARY KEY`, so band disjointness was the only thing
preventing a cross-source overwrite, while both writers
(`OwnerRepository.UpsertAsync`, `AdminIngestionStore.UpsertOwnerAsync`) claimed
to arbitrate `ON CONFLICT(owner_id)`. And Nafezly's name hash was an unbounded
`hash * 31 + c` wrapped in `Math.Abs`, which overflows — a negative result
lands inside Mostaql's id space. `DbMigrationTests` proved coexistence with a
toy id (`band + 900`), never with the real generator, so the hazard had no
failing test.

## Options considered

- **Band discipline only** (document the ranges, trust parsers). Rejected: it
  is the status quo that produced the bug, and it makes correctness a property
  of code in a different module than the one that writes the row.
- **Key owners by name for sources with no numeric id.** Rejected: it splits
  owner identity into two mechanisms, cannot express a renamed client, and
  forces every consumer of `owner_id` to branch on source — the opposite of
  source-neutral.
- **Composite storage key plus a declared id window.** Chosen: the storage
  layer enforces what the contract already promises, and the contract becomes
  checkable.

## Decision

1. Migration 0007 rebuilds `owners` with `PRIMARY KEY (source_id, owner_id)`
   and drops the now-redundant `ux_owners_source_owner`; no row changes
   identity, so `projects.owner_id` keeps resolving. Both writers upsert
   `ON CONFLICT(source_id, owner_id)`, and `ProjectRepository`'s owner joins
   carry `AND o.source_id = p.source_id` because `owner_id` alone is no longer
   storage-unique.
2. `ISourceDescriptor` gains `InternalIdCapacity` (default: everything above
   the band). `SourceRegistry` rejects a registration whose window overlaps an
   already-registered source, and `ToInternalId` refuses a site id outside its
   own window instead of letting it wrap.
3. Mostaql declares `[0, 1e12)`; Nafezly declares `[1e12, 1e12 + 2^48)` and
   masks its name hash into that window. `Math.Abs` is gone.

## Consequences

- A numeric collision between sources stores two rows. It can no longer
  overwrite one.
- Adding a third source is a registration failure, not a data corruption, if
  its band was picked carelessly — the check runs before any database is
  opened.
- Nafezly owner rows written before this change keep their old ids and would be
  re-created under the folded hash. Nafezly has never been ingested into an
  authoritative store in this delivery, so nothing is migrated; if that
  changes, a backfill mapping is required.
- The DuckDB projection already keyed owners as `(source_id, owner_key)`, so
  the analytics side needed no change.

## Reversal boundary

Reverting means dropping the composite key and re-pointing the upserts and
joins at `owner_id` alone — a schema migration in the opposite direction. It is
only defensible if internal ids are simultaneously guaranteed unique across
sources by construction, which is what this decision stopped relying on.
