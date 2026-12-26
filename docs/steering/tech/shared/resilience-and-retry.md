# Resilience, Retry & Failure Isolation

> Error boundaries, parser schema-sanity guards, and retry policies across
> scraping, parsing, and persistence.
> Structural error contracts (`Result<T>`, `DomainError`):
> [`../../../architecture/error-architecture.md`](../../../architecture/error-architecture.md).

## 1. Stage Failure Semantics

| Stage                 | Failure Signal                                                                        | Isolation & Recovery                                                                                                                                                                                          |
| --------------------- | ------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Listing Poll**      | Network timeout, HTTP 429/5xx, or **0 valid cards** (schema-sanity alarm)             | Never corrupts `InFlightTracker` or `DiscoveryQueue`; logs fault, sets pipeline error state, retries on next scheduled tick                                                                                   |
| **Detail Enrichment** | HTTP 429 (`Retry-After`), 403/session gate, AWS WAF 202 challenge, or parse exception | Isolated per `EnrichmentWorkItem` via `try/finally`; `202` triggers single-flight `IWafTokenProvider` refresh & 1 retry; hard failures store summary row with `enrichment_status = 'failed'` for manual retry |
| **DB Commit**         | `SqliteException` or schema mismatch (`DatabaseSchemaException`)                      | Migration mismatches halt startup cleanly (`mostaqlk.sv{N}.db`); runtime write faults roll back transaction and convert to `Result<T>.Err`                                                                    |

## 2. Retry & Backoff Policy

- Transient failures use per-item exponential backoff (1m -> 2m -> 4m -> 8m,
  capped at 15m, max 5 attempts).
- Nafezly honors server `Retry-After` headers on HTTP 429 / Cloudflare 1015 and
  stops retrying hard 403s immediately.
- Every retry still consumes a token from that source's
  `TokenBucketRateLimiter` — retries never bypass rate limits.
