# Secret and Session Protection

- **Description:** Seals per-source session cookies, WAF tokens, and host
  credentials at rest and forbids emitting secret material in logs, commits, or
  diagnostic snapshots. Excludes session expiry detection intervals and WAF
  minting transport logic.
- **Ownership:** OoU — Layer 2 (Runtime & Site Sources) owns encrypted secret
  partitioning per source and non-emission checks across storage, using OS
  cryptographic sealers supplied at startup by Layer 3 hosts.
- **Reason:** Multi-source sessions and WAF tokens cannot share plain-text jars
  without leaking across hosts or telemetry; keeping partitioning in Runtime
  while delegating native DPAPI/keystore primitives to Layer 3 balances OS
  security with shared persistence.

## References

- Source Module Isolation — keeps session keys partitioned cleanly per external
  source.
