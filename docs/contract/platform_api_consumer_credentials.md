# Platform API Consumer Credentials

- **Description:** Issues, verifies, rotates, and revokes machine-consumer
  credentials (`api_consumers` keys, scopes, dual-key rotation) for Platform
  API v1. Excludes human admin cookie auth, consumer CRUD routes
  (`consumers:manage`, future module), and secret sealing at rest (see Secret
  and Session Protection).
- **Ownership:** OoU — Layer 3 (App Hosts) owns the `ApiConsumer`
  authentication handler, scope policies, `ApiConsumerStore`, and the
  provisioning CLI inside `apps/admin`.
- **Reason:** Credential lifecycle is host infrastructure — it must sit next to
  the authentication scheme and audit sink, never inside pure domain types that
  consumers of `packages/` would inherit. Scoped keys (not user identities)
  keep B2B consumers decoupled from admin accounts. Price paid: scope
  vocabulary (`projects:read`, `sources:read`, …) is contract-frozen in
  `docs/api/API-CONTRACT.md` §8, so adding a scope is a contract change, not a
  code change.

## References

- Secret and Session Protection — key hashes and secrets never appear in
  diagnostics or logs.
- Typed Domain Primitives — consumer ids and key material cross boundaries only
  as validated brands/primitives.
- HTTP Failure Classification — `401`/`403` outcomes map onto
  `API-001`/`API-002`/`API-003` problem codes.
