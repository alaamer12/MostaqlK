# ADR-0004 — Source Scope, Settings, Currency, and Session Secrets

| Field          | Value                                                               |
| -------------- | ------------------------------------------------------------------- |
| Status         | Accepted                                                            |
| Date           | 2026-11-27                                                          |
| Deciders       | Implementation agent under the no-question continuation instruction |
| Technical area | Multi-source contracts, configuration, privacy                      |
| Supersedes     | —                                                                   |
| Superseded by  | —                                                                   |

## Decision

Make the Admin Mostaql-first while keeping every shared contract
source-neutral. Persist Admin settings through an `ISettingsRepository` adapter
backed by atomically written `/data/settings.json`, preserving global and
per-source namespaces. Extend source metadata with an explicit currency code
and never combine monetary values across currencies without a stored, dated
exchange-rate record.

Store session cookies through `ISecretRepository` and a DataProtection-backed
`ISecretProtector`. The UI reports only masked session metadata and status. It
never reveals a cookie value. Upload, replace, clear, and verify operations
require authorization, antiforgery protection, validation, and audit records.

## Context

The mockup assumes one global settings file, one cookie card, and USD
everywhere. The existing product already has per-source settings containers,
cookie jars, source-specific currency suffixes, and a composite identity
contract. Mostaql uses SAR; Nafezly uses a different currency suffix. A global
USD total would therefore be misleading.

The Admin runs on Linux, so Windows DPAPI is not available. DataProtection keys
must persist across restarts and redeploys.

## Options considered

- **Keep mockup-style global settings and one cookie.** This is simpler but
  violates the existing per-source architecture and would corrupt or confuse
  multi-source operation. It was rejected.
- **Use one normalized currency for every source.** This produces attractive
  totals but invents exchange rates and financial precision the sources do not
  provide. It was rejected.
- **Namespace settings and secrets by source, and aggregate money only within a
  currency.** This preserves source facts and makes unsupported sources visible
  without shared-code branches. This is the chosen option.

## Rationale

Source identity, cadence, currency, cookies, and capabilities are source facts.
Shared Admin code should ask registries and repositories rather than contain
Mostaql literals. Currency isolation is required for honest economics and GMV
reporting.

## Consequences

- The Admin settings adapter implements the existing `ISettingsRepository`
  contract. It does not read desktop `preferences.dat`.
- Settings writes use validate, write temp file, flush, atomic replace, and
  reload-on-failure semantics. Invalid values never replace the last valid
  file.
- Source descriptors gain currency metadata where the current suffix is
  insufficient. Old descriptors remain valid through an explicit
  migration/default.
- Every monetary DTO includes currency, sample count, and metric definition. UI
  labels replace mockup USD text with the active source currency.
- Secret environment inputs follow the existing `MOSTAQLK_COOKIE_{SOURCE}` and
  `MOSTAQLK_COOKIE_{SOURCE}_FILE` convention. Values are never logged,
  committed, or returned by an API.
- DataProtection keys live under `/data/keys` and are included in
  backup/restore procedures. Losing them makes stored cookies unreadable and
  requires re-upload.
- Session verification performs one authorized source request and reports
  status, latency, and timestamp without recording the cookie or response body.

## Reversal boundary

A future currency-conversion feature can add exchange-rate snapshots and
converted DTOs without changing source-currency facts. A future secret backend
can replace the protector adapter without changing source modules or Admin UI
contracts.
