# Schema Migration Ordering

- **Description:** Registers and executes composable relational schema modules
  in topological dependency order, recording applied versions and checksums
  while maintaining strict foreign-key enforcement. Excludes per-row repository
  mutations and host operational dashboards.
- **Ownership:** OoU — Layer 2 (Runtime & Site Sources) owns schema module
  dependency resolution and migration runner execution over Layer 0 storage;
  hosts register additional host-specific modules through that same seam.
- **Reason:** Shared client and Admin hosts compose subsets of tables over one
  core schema; topological ordering prevents incompatible schema drift across
  hosts while requiring every DDL change to enter a versioned module script.

## References

- Relational Write Arbitration — owns runtime data reads and writes over
  migrated schemas.
- Schema Version File Isolation — isolates client database filenames per schema
  version.
