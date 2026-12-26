# Platform API Idempotency Ledger

- **Description:** Claims, replays, and expires `Idempotency-Key` requests for
  mutating Platform API calls — `SHA-256` canonical request hash, `in_progress`
  lock → `409`, hash mismatch → `409`, 5-minute sliding TTL, ACID storage in
  `api_idempotency_keys`. v1 is read-only, so the seam is contract-ready but
  exercised only by future modules.
- **Ownership:** OoU — Layer 3 (App Hosts) owns `IdempotencyMiddleware` +
  `ApiConsumerStore` idempotency methods inside `apps/admin`.
- **Reason:** Idempotency is a transport concern of the HTTP host — it must
  wrap the endpoint pipeline atomically with the response write, which pure
  domain code cannot see. Centralizing it prevents each future module
  (`ConsumersApiModule`, `WebhooksApiModule`) re-implementing replay semantics
  differently. Price paid: the middleware buffers responses, so it must stay
  off the hot read path (`GET` never enters it).

## References

- Relational Write Arbitration — the ledger participates in the same
  single-writer SQLite discipline as other admin stores.
- Platform API Error Envelope — `409` conflicts surface as `API-012` problem
  details.
