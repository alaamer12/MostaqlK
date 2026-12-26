# Opaque Page Token Cursors

- **Description:** Mints, validates, and expires the AES-GCM-encrypted
  `pageToken` cursors that carry `{ seq, filterDigest, issuedAtUtc }` across
  paged Platform API reads — tamper/expiry/digest-mismatch all collapse to
  `400 API-005`. Excludes feed `seq` allocation (Enriched Feed Keyset
  Authority) and generic pagination math.
- **Ownership:** OoU — Layer 3 (App Hosts) owns `EncryptedPageTokenService` and
  its key custody inside `apps/admin`.
- **Reason:** The token is a self-contained encrypted envelope — clients must
  never parse it, so the encryption boundary and the digest binding to `filter`
  must live in exactly one place. Binding `filterDigest` into the ciphertext is
  what makes "same filter, continued paging" enforceable without server-side
  cursor state. Price paid: key rotation invalidates all in-flight tokens —
  acceptable under the 60-minute TTL contract.

## References

- Secret and Session Protection — the AES key is a secret; it never appears in
  config dumps or diagnostics.
- Platform API Error Envelope — every token failure surfaces as `API-005`,
  never a distinct leakable reason.
- Enriched Feed Keyset Authority — `seq` inside the token is only meaningful
  because feed ordering is append-only.
