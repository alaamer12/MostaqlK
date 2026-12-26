# Settings Catalog Authority

- **Description:** Defines built-in setting keys, default literals,
  system-versus-platform scope classifications, and per-source minimum polling
  safety floors. Excludes JSON container serialization, dirty-state batching,
  and OS file locking.
- **Ownership:** OoU — Layer 1 (Pure Domain & Capabilities) owns built-in keys,
  scope rules, and safety cadence clamps consumed across Layer 2 and Layer 3.
- **Reason:** Keeping setting metadata in one declarative catalog guarantees
  Admin panels, client forms, and background workers never disagree on whether
  a setting applies globally or per platform. Price paid: host UI rows render
  from descriptor contracts rather than standalone preferences logic.

## References

- Settings Container Persistence — executes physical container reads, writes,
  and deferred batching against these descriptors.
- Source Module Isolation — lets registered sources append module-local
  preferences without modifying shared catalogs.
