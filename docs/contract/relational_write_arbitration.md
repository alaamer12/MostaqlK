# Relational Write Arbitration

- **Description:** Serializes multi-step relational writes, ambient transaction
  sharing, explicit summary/performer upsert policies, and write-once client
  archive semantics across SQLite stores. Excludes schema DDL ordering and host
  analytics projections.
- **Ownership:** OoU — Layer 2 (Runtime & Site Sources) owns ambient
  transaction coordination, serialized write queuing, and core repository
  mutation semantics over Layer 0 storage.
- **Reason:** Ad-hoc UI writes or competing background writers cause SQLite
  busy locks and partial enrichment state; channeling mutations through one
  repository protocol ensures atomic enrichment commits at the cost of explicit
  write policies for any deliberate row update.

## References

- [Medallion Bronze/Silver Projection](medallion_bronze_silver_projection.md)
  — the `BronzeSilverCoordinator` commits Bronze upsert → Silver projection →
  drift overflow → FTS/outbox inside the single `DbWriteContext` transaction
  this contract serializes.
- Schema Migration Ordering — installs the relational tables and constraints
  governed during writes.
- Schema Version File Isolation — ensures writes target only the active schema
  version file.
