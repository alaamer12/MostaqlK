# Relational Write Arbitration

- **Description:** Serializes multi-step relational writes through a
  per-database-path `SqliteWriteBarrier` (`SemaphoreSlim(1,1)` + `BEGIN
  IMMEDIATE` + optional micro-batch coalescing with single-row rollback
  replay), enforces connection PRAGMA ordering (`PRAGMA busy_timeout = 5000`
  before one-time per-path `PRAGMA journal_mode = WAL`), ambient transaction
  sharing, explicit summary/performer upsert policies, and write-once client
  archive semantics across SQLite stores. Excludes schema DDL ordering and host
  analytics projections.
- **Ownership:** OoU — Layer 2 (Runtime & Site Sources) owns
  `SqliteWriteBarrier`, ambient transaction coordination, serialized write
  queuing, `BEGIN IMMEDIATE` enforcement, and core repository mutation
  semantics over Layer 0 storage.
- **Reason:** Ad-hoc UI writes, `DEFERRED` read-to-write transaction upgrades
  (which bypass `busy_timeout` with immediate `SQLITE_BUSY`), or competing
  background writers cause SQLite lock failures and partial enrichment state;
  channeling every mutation through one `SqliteWriteBarrier` with `BEGIN
  IMMEDIATE` and `busy_timeout`-before-`WAL` initialization guarantees atomic
  commits and zero intra-process lock deadlocks at the cost of forbidding any
  network I/O or `Task.Delay` inside the barrier.

## References

- [Staged Flow Control](staged_flow_control.md) — Stage 4 of
  `FlowExecutionKernel` drains into `SqliteWriteBarrier` and releases Flink
  backpressure credits strictly after durable commit.
- [Medallion Bronze/Silver Projection](medallion_bronze_silver_projection.md)
  — the `BronzeSilverCoordinator` commits Bronze upsert → Silver projection →
  drift overflow → FTS/outbox inside the single `DbWriteContext` transaction
  this contract serializes.
- [Schema Migration Ordering](schema_migration_ordering.md) — installs the
  relational tables and constraints governed during writes.
- [Schema Version File Isolation](schema_version_file_isolation.md) — ensures
  writes target only the active schema version file.
