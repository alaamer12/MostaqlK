# Authority Bus Mutations

- **Description:** Propagates live intra-process operational changes from
  settings writers and vault updates to running background workers without
  direct object references. Excludes persisted database state and cross-app
  network synchronization between Admin and client hosts.
- **Ownership:** AoU — Layer 1 (Pure Domain & Capabilities), Layer 2 (Runtime &
  Site Sources), and Layer 3 (App Hosts) share the signal contract; Layer 1
  defines signal shapes, Layer 2 dispatches and reconciles on workers, and
  Layer 3 triggers user mutations.
- **Reason:** Both static UI surfaces and autonomous workers participate in
  live changes; wiring them directly couples startup lifetimes and creates race
  conditions. Price paid: signal subscribers must isolate handler faults and
  reconcile snapshots at startup to avoid missing pre-mount events.

## References

- Settings Container Persistence — deferred saves emit authority signals only
  after durable persistence succeeds.
