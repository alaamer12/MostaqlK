# ADR-0003 — Admin Storage, Identity, and Lifecycle History

| Field          | Value                                                               |
| -------------- | ------------------------------------------------------------------- |
| Status         | Accepted                                                            |
| Date           | 2026-11-27                                                          |
| Deciders       | Implementation agent under the no-question continuation instruction |
| Technical area | Data model, analytics, lifecycle                                    |
| Supersedes     | —                                                                   |
| Superseded by  | —                                                                   |

## Decision

Use SQLite as the Admin's authoritative operational store, DuckDB as a
rebuildable analytical projection, and Parquet ZSTD as the long-term snapshot
archive. Represent project identity with the existing
`SourceProjectId(SourceId, long)` contract and a canonical text key
`source:siteProjectId`. Store immutable normalized project snapshots with
observation timestamps and content hashes.

Use two explicitly named maturity rules: standard fill and ghost metrics
require a cohort at least 14 days old; the Overview may also show a clearly
labeled 21-day cohort fill rate. Lifecycle observation continues beyond metric
maturity through DormantTail, a post-close audit, and a final Day-60 settled
check.

## Context

The current desktop schema is version 5 and stores write-once project
summaries/details. The Admin catalog requires longitudinal snapshots, proposal
velocity, awards, close/reopen history, bidder data, and cohort analytics. The
imported documents disagree between 14-day and 21-day maturity, and several
proposed tables use bare integer project IDs even though the current product's
identity is composite.

DuckDB is appropriate for analytical scans and rollups but is not the authority
for scheduling leases or transactional ingestion. Archive atomicity and
recovery are not defined adequately in the supplied documents.

## Options considered

- **Use DuckDB as the primary database.** This simplifies some analytical
  queries but makes frequent transactional writes, leases, migrations, and
  crash recovery harder. It was rejected.
- **Keep one mutable project row and overwrite it on each poll.** This is
  compact but destroys the history required for survival, velocity, and
  point-in-time analysis. It was rejected.
- **SQLite authority plus immutable snapshots, DuckDB projection, and verified
  Parquet archive.** This costs storage and a projection pipeline, but provides
  recoverability and separates OLTP from OLAP. This is the chosen option.

## Rationale

Operational correctness depends on transactions and durable leases, which
SQLite provides. Analytical correctness depends on immutable observations and
reproducible aggregates, which snapshots and a rebuildable DuckDB projection
provide. Separate maturity labels remove the 14-versus-21-day ambiguity without
discarding either analytical view.

## Consequences

- `projects` holds current state and first/last observation metadata.
  `project_snapshots` holds each distinct normalized observation. Duplicate
  content within a poll is deduplicated by content hash.
- Snapshot tables reference an internal `project_pk`; the unique business key
  remains `(source_id, site_project_id)`. All external DTOs expose the
  composite key.
- `observed_at_utc` records when the application saw a fact. It is never
  presented as the source's exact event time unless the source supplies that
  timestamp.
- `lifecycle_events` is append-only and records the evidence and lease fencing
  token for each transition.
- Reopened projects return to an open/warm state and increment
  `reopened_count`. Two consecutive definitive 404/410 observations are
  required before marking a project Deleted. Listing absence alone is not proof
  of deletion.
- A project may be marked Settled after the Day-60 watcher only when no later
  reopen or award evidence exists.
- Bidder and freelancer facts are stored only when a source capability actually
  exposes them. Missing capability produces an explicit unavailable state,
  never synthetic production rows.
- DuckDB can be deleted and rebuilt from SQLite plus verified Parquet archives
  without losing authoritative data.

## Reversal boundary

Changing the analytical engine affects the projection and archive readers, not
the SQLite authority or Engine contracts. Changing lifecycle policy affects the
scheduler, lifecycle event reducer, metric definitions, and their tests; it
must not alter the desktop's write-once repository.
