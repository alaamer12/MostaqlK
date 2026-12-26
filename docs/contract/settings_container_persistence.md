# Settings Container Persistence

- **Description:** Persists scoped settings into partitioned configuration
  containers, buffers user form edits until explicit save, and notifies live
  subscribers after commit. Excludes default setting values, scope definitions,
  and UI validation layouts.
- **Ownership:** OoU — Layer 2 (Runtime & Site Sources) owns atomic container
  reading/writing into Layer 0 files and deferred save orchestration for Layer
  3 views.
- **Reason:** Direct preference writes from UI frames scatter race conditions
  across per-platform containers; funneling reads and deferred saves through
  one runtime layer keeps persistence atomic and observable at the cost of
  explicit dirty-flush wiring in settings hosts.

## References

- Settings Catalog Authority — dictates container scope placement and safe
  defaults for every key.
- Authority Bus Mutations — delivers committed live setting updates to running
  background workers.
