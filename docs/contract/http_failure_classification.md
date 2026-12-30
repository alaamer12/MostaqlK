# HTTP Failure Classification

- **Description:** Classifies HTTP and domain transport errors into the closed
  `TransportSignalKind` outcome set (`Clean`, `RateLimited429`,
  `TlsOrWafBlocked`, `WafTokenRequired`, `Missing`, `ClientError4xx`,
  `ServerError5xx`, `TransientNetwork`, `SecurityViolation`) that the transport
  ladder decider consumes, and calculates symmetric multiplicative jitter for
  polling intervals. Excludes ladder state, rung selection, retry scheduling,
  and HTTP client execution.
- **Ownership:** OoU — Layer 1 (Pure Domain & Capabilities) owns transport
  outcome classification and pure jitter math over error metadata produced by
  Layer 2 fetchers and the Runtime transport pipeline.
- **Reason:** One total classification keeps deny/escalate/retry decisions
  consistent across every source and every transport tier (`Requests`/`Cffi`/
  `Custom`/`Auto`) without injecting transport dependencies into domain logic.
  Price paid: Layer 2 fetchers and `SourceTransportPipeline` must preserve HTTP
  status codes and typed `TR-*`/`HTTP-*` error codes inside structured domain
  errors — `HttpFailurePolicy.ClassifyTransport` is the single mapping point.

## Contract

`HttpFailurePolicy.ClassifyTransport(DomainError)` returns
`TransportFailureAssessment(Signal, Is403Block)`:

| Input | Signal |
| --- | --- |
| `TR-007` / `TR-008` (SSRF/redirect/downgrade/body-cap) | `SecurityViolation` — terminal, never retried or escalated |
| `TR-004` / `TR-009` (mandatory CFFI unavailable / budget exhausted) | Terminal — never retried |
| `TR-005` (TLS/WAF block) | `TlsOrWafBlocked` — escalation candidate |
| `HTTP-007` (WAF challenge / `gokuProps` / HTTP 202) | `WafTokenRequired` — mint-and-retry-once signal |
| `HTTP-004` / `HTTP-404` family / not-found code | `Missing` — terminal |
| HTTP 429 | `RateLimited429` — abort ladder, honor `Retry-After` (delta and HTTP-date) |
| Other 4xx | `ClientError4xx` (`Is403Block` set on 403) |
| 5xx | `ServerError5xx` — retryable only for idempotent requests |
| Timeout/DNS/TLS cause | `TransientNetwork` — retryable when idempotent |

The legacy `Classify` two-outcome view (`RateLimited`/`Missing`) is retained
for callers that only need the polling backoff distinction; new transport code
must use `ClassifyTransport`.

`TransportSignalKindExtensions.IsTerminal()` marks the unconditional-terminal
subset (`Missing`, `SecurityViolation`, `WafTokenRequired`) so shared services
(e.g. `EnrichmentWorker` smart retries) never name bot-filter vocabulary.

## References

- [`transport-tiers-plugin-architecture.md`](../decisions/transport-tiers-plugin-architecture.md)
  — the 4-tier ladder ADR this classification feeds.
- [`transport-ladder-rules.json`](../architecture/transport-ladder-rules.json)
  — the audited rule table keyed on these signals.
- [`plugin-architecture.md`](../architecture/plugin-architecture.md) — seam
  inventory (`ITransportPlugin`, `ICffiHttpEngine`, `ISourceTransportContribution`).
- Source Module Isolation — fetchers translate raw HTTP responses into
  transport errors without hardcoding shared classification heuristics.
