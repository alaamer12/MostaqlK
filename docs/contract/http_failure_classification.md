# HTTP Failure Classification

- **Description:** Classifies HTTP and domain transport errors into
  rate-limited versus missing-resource outcomes and calculates symmetric
  multiplicative jitter for polling intervals. Excludes cooldown scheduling
  state, retry queues, and HTTP client execution.
- **Ownership:** OoU — Layer 1 (Pure Domain & Capabilities) owns transport
  outcome classification and pure jitter math over error metadata produced by
  Layer 2 fetchers.
- **Reason:** Consistent classification keeps rate-limit backoff distinct from
  gone-resource eviction across every source pipeline without injecting
  transport dependencies into domain logic. Price paid: Layer 2 fetchers must
  preserve HTTP status codes inside structured domain errors.

## References

- Source Module Isolation — fetchers translate raw HTTP responses into
  transport errors without hardcoding shared classification heuristics.
