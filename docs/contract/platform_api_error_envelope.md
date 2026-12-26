# Platform API Error Envelope

- **Description:** Projects every `/api/*` failure — framework and module alike
  — into the RFC 9457 `application/problem+json` envelope with the
  `API-001`..`API-015` code vocabulary, `errors[]` field diagnostics, and the
  machine-first golden rule (no `detail`-only information). Excludes bot-side
  `TG-*` codes and Blazor human error surfaces.
- **Ownership:** OoU — Layer 3 (App Hosts) owns `PlatformApiProblemMapper` and
  the per-module problem factories inside `apps/admin`; the code registry
  itself is frozen by `docs/api/API-CONTRACT.md` §6.
- **Reason:** One mapper guarantees identical shape for framework
  `400`/`401`/`429`/`500` and module errors, so consumers never branch on which
  layer failed. Keeping codes in the contract doc (not scattered literals)
  makes additions reviewable. Price paid: every new failure mode must register
  a code in the contract before shipping.

## References

- HTTP Failure Classification — pure classification/jitter rules the mapper
  consumes for `429` semantics.
- Typed Domain Primitives — `DomainError` carries
  `Code`/`InternalMessage`/`ExternalMessage` into the envelope without
  stringly-typed leaks.
