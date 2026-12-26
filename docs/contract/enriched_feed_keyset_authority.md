# Enriched Feed Keyset Authority

- **Description:** Owns what enters `api_enriched_feed`, its strictly monotonic
  `seq` ordering, and the single-transaction append inside the enrichment
  commit path — including the one-time ordered backfill. Excludes `projects`
  row mutability, which the feed deliberately decouples from.
- **Ownership:** OoU — Layer 3 (App Hosts) owns the append hook in
  `AdminIngestionStore.CommitAsync` and the `AdminPlatformApiSchemaModule`
  table definition inside `apps/admin`; Layer 0 stores the physical rows only.
- **Reason:** Feed membership is an ingestion-pipeline decision (only
  `Enriched` rows, at commit time, atomically) — splitting it across layers
  would let the API observe projects the pipeline never certified. The keyset
  `seq` makes pagination immune to `enriched_at` rewrites on re-enrichment.
  Price paid: every future enrichment path must route through the same commit
  seam or the feed silently diverges.

## References

- Schema Migration Ordering — the feed table arrives via the
  `admin.platform_api` schema module like every other admin table.
- Relational Write Arbitration — `INSERT OR IGNORE` inside the commit
  transaction is the arbitration policy for duplicate feed entries.
- UTC Timestamp Representation — cursor and feed timestamps share the invariant
  UTC ISO form.
