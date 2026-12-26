# Schema Version File Isolation

- **Description:** Names client application databases per schema version and
  isolates test data roots from production or canary user storage. Excludes
  internal table migration scripts and cross-version archive copying.
- **Ownership:** OoU — Layer 2 (Runtime & Site Sources) owns resolving
  schema-versioned database filenames and refusing test runs targeting live
  user data roots in Layer 0.
- **Reason:** Side-by-side canary and stable installs can run against
  overlapping local directories where opening a newer database with an older
  schema binary destroys integrity; isolating files by schema version
  eliminates downgrade corruption at the cost of cleanly migrating forward once
  per bump.

## References

- Channel Identity Isolation — provides the channel-specific root directory
  containing each versioned file.
- Schema Migration Ordering — upgrades tables sequentially within the active
  database file.
