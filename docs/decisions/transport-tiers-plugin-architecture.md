# ADR — 4-Tier Transport Plugin Architecture (`Requests` / `Cffi` / `Custom` / `Auto`)

> **Status:** Accepted (implementation in progress on `refactor/ladder`)
> **Date:** 2026-12-21
> **Scope:** All outbound source HTTP traffic — `apps/admin` ingestion,
> `apps/desktop`, `apps/mobile`, `apps/telegram` (via Platform API), and
> `sources/MostaqlK.Sources.*` fetchers.
> **Machine-auditable spec:**
> [`../architecture/transport-ladder-rules.json`](../architecture/transport-ladder-rules.json)
> (validated by `ladder_audit.py`, zero findings).
> **Plugin doctrine:** [`../architecture/plugin-architecture.md`](../architecture/plugin-architecture.md)
> · Enforcement: [`../architecture/gates-architecture.md`](../architecture/gates-architecture.md).

---

## 1. Context — verified defects in the current HTTP stack

The pre-ladder stack (`runtime/MostaqlK.Runtime/Infrastructure/Http/` +
`sources/*/*Fetcher.cs` + `EnrichmentWorker`) had eight structural defects:

1. Stock `SocketsHttpHandler` with no `PooledConnectionLifetime`, no
   `AutomaticDecompression`, HTTP/1.1-only executor, and a stale
   `Chrome/126` UA lacking `Sec-CH-UA*`/`Sec-Fetch-*` headers.
2. `MostaqlFetcher` always sent `wafToken: null` on attempt 1 even with a
   valid cached token — a wasted doomed hop on every request.
3. `HttpFailurePolicy` returned only `(RateLimited, Missing)` — it conflated
   TLS/WAF blocks with 429s and detected zero Cloudflare challenges, so no
   layer could decide retry-vs-escalate-vs-abort.
4. Three uncoordinated retry ladders (Mostaql single WAF retry, Nafezly
   `Max429Retries = 3` ignoring `Retry-After.Date`, `EnrichmentWorker`
   blindly retrying every error 5× including 404/403) — a retry storm.
5. `AssetDownloadService` created a fresh `HttpClient`+handler per file.
6. No audit trail: nothing recorded which rungs were tried or why.
7. `GET`-only executor with per-call allocation — no room for `Custom`.
8. Desktop/Mobile never registered `ISourceRequestGate`; Admin/MacCatalyst
   bound `UnavailableTokenMint` with zero WAF solving.

## 2. Decision — one guarantee, two separated ladders

> **Guarantee:** Every outbound source HTTP request passes through one total,
> budgeted, SSRF-safe, rate-gated transport ladder that selects the cheapest
> working tier, escalates deterministically on TLS/WAF friction without
> silent downgrades or retry storms, and returns a structured audit trail
> naming every rung tried and why it won or failed.

**Ladder A — Fixed-Tier Security & Budget Guard Ladder** (`tiers outside,
scopes inside`, deny-overrides). Engine-owned tiers execute BEFORE any
source preference or `Custom` plugin — **no source or plugin can override
Tier 1 or Tier 2**:

| Tier | Rungs (cost-ascending) | Owner |
|---|---|---|
| **1. Deny/Security** | `sec.approved_uri` → `sec.https_cookies` → `sec.no_downgrade` → `sec.public_ip_only` (per redirect hop) → `sec.max_redirects` (≤3) → `sec.max_body_bytes` (≤8 MiB `TR-008`) | Engine, un-overridable |
| **2. Budget/Rate** | `budget.cancelled` → `budget.deadline` (sliced, no `N×timeout` stacking) → `budget.cost` → `budget.retry_budget` (≤10%) → `budget.rate_gate` (`ISourceRequestGate` per hop on ALL hosts) | Engine, caps only tighten |
| **3. Dispatch** | Closed-set switch over `TransportTier`: `Requests`→`RequestsTransportPlugin`, `Cffi`→`CffiTransportPlugin` (or `TR-004`), `Custom`→`ISourceTransportContribution`, `Auto`→Ladder B | Source declares at compile time |

**Ladder B — `Auto` Attempt & Escalation Ladder** (`Requests` cost 1 →
`Cffi` cost 3, `first-applicable`, 7 slots locked): ordering key
(cost-ascending + persisted `active_tier`/`next_probe_at_utc` hysteresis),
matching mode, 3-way error-class combining (`Clean`→win;
`TransientNetwork`/`Http5xx`→retry same rung when idempotent;
`WafTokenRequired`→mint & retry once; `TlsOrWafBlocked`→escalate;
`RateLimited429`→abort with `Retry-After` Delta **and** HTTP-Date;
`Missing`/`ClientError`/`SecurityViolation`/budget/cancel→abort terminal),
per-source scoping, total terminal rung (`TransportAttemptOutcome.
Exhausted`), pure `decide`/thin `interpret` split, and
`TransportAuditTrail` witness metrics (`transport_escalation_total`).

## 3. Type placement (`/typing` 3-tier)

- **Tier 2 Brands** (`packages/MostaqlK.Types/Brands/TransportBrands.cs`):
  `TransportTier`, `EffectiveTransportTier` (compiler proves `Auto` never
  reaches concrete plugins), `ImpersonationProfile`, `TransportPluginKey`,
  `LadderRuleId`, `TransportCostUnits`, `DeadlineBudgetMs`,
  `EscalationThreshold`, `TransportSignalKind`, `RungOutcomeKind`,
  `TransportTransitionReason`.
- **Tier 3 Shapes** (`Shapes/TransportShapes.cs`, Brands-only composition):
  `RungWitness`, `TransportAuditTrail`, `TransportRequirement`.
- **Capabilities (pure, zero I/O):** `TransportLadderDecider` +
  `AutoTransportLadderPolicy` — `(Facts) → (Verdict + WinningRuleId +
  NextAction)`, zero clocks/RNG/HTTP/logs; upgraded `HttpFailurePolicy`
  emits every `TransportSignalKind` (Cloudflare `cf-mitigated`,
  `Just a moment...`, `503` JS challenge, WAF `202`/`gokuProps`).
- **Runtime (thin `interpret` boundary):** `SourceTransportPipeline` is the
  SOLE place network calls, rate gates, SQLite persistence, and telemetry
  happen.

## 4. `ICffiHttpEngine` per-host strategy (zero native binaries in Runtime)

| Host | Strategy |
|---|---|
| `apps/admin` (linux-x64 container, 160 MiB GC cap) | **Spike-locked:** `Loxifi.CurlImpersonate` 2.0.3 in-process `.so` (curl-impersonate; +13 MiB WS over 500-request burst on win-x64; `libcurl-impersonate.so` + `cacert.pem` publish flat into the linux-x64 output for the Dockerfile `COPY`). Loopback sidecar remains the documented 1-file swap if container RSS ever proves tight — no Docker runtime was available on the spike host, so the 160 MiB container measurement is a CI follow-up, not a blocker |
| `apps/desktop` Windows | `Loxifi.CurlImpersonate` `CurlClient` verified under `PublishSingleFile` + `EnableTrimAnalyzer`; **caveat:** the package's `.targets` copies `libcurl-impersonate.dll` + `cacert.pem` as loose content beside the exe (not self-extracted) — the installer/package step must ship them, or the adapter sets `IncludeNativeLibrariesForSelfExtract` after repackaging the native as a RID asset |
| `apps/desktop` MacCatalyst | `NSUrlSessionHandler` (authentic WebKit TLS) or `UnavailableCffiHttpEngine` |
| `apps/mobile` iOS | `NSUrlSessionHandler` — Safari/WebKit fingerprint, 0 native binaries, AOT-safe |
| `apps/mobile` Android | `AndroidMessageHandler` default; optional 16 KB-aligned NDK swap slot |

`ITransportPlugin`, `ICffiHttpEngine`, `ISourceTransportContribution`,
`ITransportLadderStateStore` are the four extension seams (OCP gate in
`plugin-architecture.md` §3): adding a source = one descriptor property;
adding a `Custom` transport = one contribution inside its source module;
swapping the Cffi vendor = one adapter file; adding an
`ImpersonationProfile` = one allowlist row.

### 4.1 Phase-2 spike evidence (`scratch/cffi-spike`, throwaway)

`Loxifi.CurlImpersonate` 2.0.3 (curl-impersonate wrapper, `CurlClient` +
`BrowserProfile` enum, `AllowAutoRedirect=false`, `CookieContainer`) was
benchmark against the alternatives on `win-x64`; `linux-x64` was verified by
self-contained publish layout (no container runtime on the spike host):

- **JA3/JA4 echo** (`tls.peet.ws/api/all`): `Chrome131` → `t13d1516h2_…`,
  `Firefox135` → `t13d1717h2_…`, `Safari180` → `t13d2014h2_…` — genuine browser
  fingerprints over HTTP/2, versus stock `SocketsHttpHandler` `t12d217_…`
  (TLS 1.2, .NET signature). Impersonation is real, not cosmetic.
- **Burst**: 500 concurrent loopback GETs → 500/500 OK in ~7.6 s; process peak
  `WorkingSet64` 52 MiB vs 39 MiB baseline (**+13 MiB** incl. native curl heap)
  — comfortably inside the Admin 160 MiB GC-cap envelope per-request; the
  container-level measurement remains a CI follow-up.
- **Redirect fidelity**: `AllowAutoRedirect=false` returns the raw `302` +
  `Location` (relative locations must be absolutized by the caller — the
  pipeline already owns redirect policy); manual follow returns `200`.
- **Publish**: `win-x64` single-file + `EnableTrimAnalyzer` builds clean and
  the exe runs standalone **with** `libcurl-impersonate.dll`/`cacert.pem`
  beside it; `linux-x64` self-contained publish emits `libcurl-impersonate.so`
  + `cacert.pem` flat at the publish root — a one-line Dockerfile `COPY`.
- **Mapping**: `CurlException`/`Curl error *` → `TR-006`; non-2xx →
  `HttpFailurePolicy.ClassifyTransport`; `ImpersonationProfile` allowlist rows
  map 1:1 onto `BrowserProfile` (`chrome_latest`→`Chrome131`-track,
  `chrome_131`, `safari_ios`→`Safari180`-track).

## 5. State, errors, API

- **`runtime.transport_state` v1** (`TransportStateSchemaModule`):
  `source_transport_state(source_id PK, active_tier CHECK IN
  ('requests','cffi'), consecutive_blocks, escalation_count,
  escalated_at_utc, next_probe_at_utc, last_signal_kind, updated_at_utc)` —
  dumb-store law, unknown `source_id` rows inert.
- **`TransportErrors.cs` `TR-001`..`TR-008`**: invalid/duplicate custom key
  (Throw), `Cffi` unavailable under `Auto` (Neither warning → stays
  `Requests`), mandatory `Cffi` unavailable (`TR-004`), TLS/WAF block
  (`TR-005`), engine failure (`TR-006`), SSRF/downgrade security block
  (`TR-007`, never retried), body >8 MiB (`TR-008`).
- **Admin API** (`TransportsApiModule`, Administrator policy, RFC 9457,
  `Idempotency-Key` + `validateOnly` dry-run):
  `GET /api/v1/admin/transports`,
  `POST /api/v1/admin/transports/{sourceId}:resetLadder`.

## 6. Rejected alternatives

| Option | Why rejected |
|---|---|
| Flat single `if/else` ladder | Severity inversion + retry storms; audit cannot prove order (`ladder` ref 13) |
| `??`/`or_else` chains | Drop error class, budget, and witnesses (`ladder` ref 11) |
| Cffi for every request | 3× cost, defeats "cheapest working tier"; `Requests` stays default |
| Playwright/WebView2 as transport | Heaviest tier, UI-bound, banned outside mint seams (`WafMintContract`) |
| Retry classification inside fetchers | Three uncoordinated ladders already proven harmful — bound once, at the pipeline |
| Native binaries inside `MostaqlK.Runtime` | `TopologyBoundaryGate` platform-neutrality; per-host adapters keep RID packages out |

## 7. Consequences

- `ISourceDescriptor` gains `TransportRequirement Transport { get; }`
  (additive; `MostaqlSource`→`Requests`, `NafezlySource`→`Auto`).
- Fetchers migrate to `SourceTransportPipeline`; WAF mint moves to
  pre-attach-on-attempt-1; `EnrichmentWorker` stops blind retries.
- `AssetDownloadService` reuses the pooled pipeline (no per-file handler).
- `apps/admin/Dockerfile` corrected `sdk:10.0`→`11.0`.
- Every result carries `TransportAuditTrail`; escalations emit
  `transport_escalation_total{source,from,to,reason}` metrics — no silent
  downgrades.
