# ADR-0010 — Analytics Projection, Archive, and Export Contracts

| Field          | Value                                                               |
| -------------- | ------------------------------------------------------------------- |
| Status         | Accepted                                                            |
| Date           | 2026-11-27                                                          |
| Deciders       | Implementation agent under the no-question continuation instruction |
| Technical area | Analytics, durability, exports                                      |
| Supersedes     | —                                                                   |
| Superseded by  | —                                                                   |

## Decision

Project committed SQLite changes into DuckDB through a durable outbox and an
idempotent watermark consumer. Archive normalized snapshots older than 90 days
into monthly Parquet ZSTD partitions only after a temporary file is flushed,
verified, atomically renamed, and recorded in an archive manifest. DuckDB views
union live SQLite data with verified Parquet partitions. SQLite plus the
manifest and Parquet files are sufficient to rebuild analytics.

Stream CSV and Parquet exports through authenticated Minimal APIs. Never send
bulk exports over a Blazor circuit or SignalR. Return 429 while another
exclusive export is active and 503 when the memory governor is in hard-pressure
state.

## Context

The supplied DuckDB architecture requires SQLite/DuckDB/Parquet but leaves
cross-store atomicity, archive recovery, and export ownership unresolved.
DuckDB upserts with update/delete triggers, huge integer casts, fractional
values, and transaction rollback have documented hazards. The hardening
playbook requires bounded-memory streaming exports.

## Options considered

- **Write SQLite and DuckDB in one distributed transaction.** Neither embedded
  database provides a reliable two-store transaction with the other. This was
  rejected.
- **Treat DuckDB as authoritative and export it.** This makes archive and crash
  recovery harder and conflicts with the operational lease design. It was
  rejected.
- **Use a transactional outbox, idempotent projection, and verified archive
  manifest.** This accepts temporary analytical lag in exchange for
  recoverability and bounded memory. This is the chosen option.

## Rationale

The system can rebuild derived analytics; it cannot safely reconstruct lost
authoritative snapshots. The outbox makes every committed operational change
visible to the projector. The manifest makes an archive verifiable before
source rows are removed.

## Consequences

- Projection lag, last watermark, failed-event count, and rebuild status are
  visible in telemetry.
- Snapshot event IDs are stable and idempotent. DuckDB MERGE sources are
  deduplicated before writing. Transactions roll back fully on failure.
- Unchanged discovery/detail observations do not append duplicate authoritative
  snapshots: the last content hash is compared before insert, while
  `admin_project_state.last_observed_at_utc` still records every sighting.
  Changed content, including a return to a prior state, remains append-only.
- Freshness uses per-source monotonic watermarks or normalized per-source
  watermark-plus-count comparisons. DuckDB timestamp precision is normalized so
  a sub-microsecond SQLite value cannot force a full refresh on every request.
- Each dashboard/export operation holds one projection read lease for its full
  query/prepare/stream sequence. Refresh, rebuild, and archive maintenance
  cannot interleave with that operation.
- The Blazor UI downloads directly from the authenticated
  `/api/v1/exports/{page}` streaming endpoint with the active filters; bulk
  export bytes are never base64-sent over the SignalR circuit.
- Every manifested Parquet partition is checksum-, schema-, row-count-, and
  readability-verified before archive views are trusted or live rows are
  excluded/deleted. Any mismatch fails closed and retains live data.
- Archive exclusion uses exact archived observation keys
  `(source_id, site_project_id, observed_at, content_hash)`, never date ranges
  alone, so late historical rows remain visible.
- Authoritative snapshots carry immutable normalized facts (title, URL, client,
  description, delivery, owner, skills, assets, and counts) so later
  current-row changes cannot rewrite historical observations.
- Archive manifests record partition name, source row range, row count, schema
  version, content checksum, creation time, and verification result.
- Source rows are deleted only after the manifest commit and verification.
  Failed archives leave source rows and temporary files quarantined for
  diagnosis.
- Analytics queries use explicit `HUGEINT`/`Int128` handling and
  fractional-safe reads. Division guards, anchored regexes, and query timeouts
  are mandatory.
- Export endpoints enforce authorization, row limits, cancellation, sequential
  access, 64 KB buffers, and audit logging.
- Temporary export files are owned by the active export operation and are not
  eligible for generic temp cleanup until the operation releases them.
- Backup/restore includes `identity.db`, `admin_live.db`, `hangfire.db` when
  job continuity is required, `settings.json`, `keys/`, archive manifests, and
  Parquet files. DuckDB is restored by rebuild.

## Reversal boundary

A different archive format or analytical engine can replace the projector/read
side without changing SQLite authority. Removing the 90-day cutoff requires a
retention decision and migration of existing manifests.
