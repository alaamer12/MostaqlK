# Platform API v1 — Canonical Contract

> **Status:** `canary` (feat/telegram)
> **Owner surface:** `apps/admin` (`/api/v1/*`, consumer-key auth)
> **Consumers:** Telegram bot (`apps/telegram`, Consumer #1), future Discord
> bots, outbound webhooks, mobile/web companions, AI agents.
> **Machine-readable SSOT:**
> [`../../apps/admin/src/MostaqlK.Admin/Api/Contracts/platform-api-v1.openapi.yaml`](../../apps/admin/src/MostaqlK.Admin/Api/Contracts/platform-api-v1.openapi.yaml) (OpenAPI 3.1). <!-- markdownlint-disable-line MD013 -->

This document locks every cross-cutting decision for the consumer-agnostic
Platform API. When the OpenAPI
file and this document disagree, this document wins for semantics and the
OpenAPI file wins for wire shape —
reconcile both in the same change.

---

## 1. Scope

Platform API v1 exposes **read-only market data** harvested by the admin
ingestion pipeline plus
**operational discovery** (sources, categories). It is deliberately
consumer-agnostic: no endpoint knows
what a Telegram chat, a Discord channel, or a webhook subscriber is.

In scope for v1:

| Resource   | Endpoints                                                  | Scope required  |
| ---------- | ---------------------------------------------------------- | --------------- |
| Projects   | `GET /api/v1/projects`, `GET /api/v1/projects/{projectId}` | `projects:read` |
| Sources    | `GET /api/v1/sources`                                      | `sources:read`  |
| Categories | `GET /api/v1/categories`                                   | `sources:read`  |
| Skills     | `GET /api/v1/skills`                                       | `projects:read` |
| Queries    | `POST /api/v1/queries`, `POST /api/v1/queries/{queryId}/subscribers`, `GET /api/v1/queries/{queryId}/projects` | `queries:write` / `projects:read` |

Out of scope for v1 (contract-ready, zero premature tables): `consumers` CRUD,
outbound `webhooks`,
`operations` (LROs), mutable project resources. See §9.

The pre-existing admin analytics routes (`GET /api/v1/dashboard/{page}`,
`GET /api/v1/exports/{page}`)
remain cookie-authenticated (`"Administrator"` policy) and are **not** part of
Platform API v1. They share
the `/api/v1` URL prefix but a different authentication scheme; route names are
disjoint by construction
(`V1ApiRoutes` owns every Platform API literal).

---

## 2. Locked `T1`–`T4` Matrix

| Axis                         | Tier | Locked choice                                                                                                                                                                                                                                                                                                                                                   |
| ---------------------------- | ---- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Versioning strategy          | `T3` | **Perpetual Stability** — URL prefix `/api/v1`; additive-only changes inside v1; `/api/v2` reserved for breaking changes; `Deprecation` (`RFC 9745`) + `Sunset` (`RFC 8594`) headers on deprecated routes; `oasdiff breaking` CI gate.                                                                                                                          |
| Field / query casing         | `T4` | `camelCase` JSON fields and query parameters; `kebab-case` URL collection segments; American English canonical nouns.                                                                                                                                                                                                                                           |
| External resource ID         | `T4` | **Crockford Base32 + Base37 Mod-37 checksum** — 60-bit payload → 12 chars + 1 checksum = **13 chars canonical uppercase**. Forgiving decode maps `i/l → 1`, `o → 0`, strips `-`. Checksum is **never persisted**; invalid checksum → `400`, valid checksum but absent/unauthorized → `404`. Self-describing refs use `projects/{id}` form.                      |
| Wire numbers & nullability   | `T1` | `siteProjectId` and any `long` > 2^53, plus exact `decimal` values, serialize as JSON **strings**. Four-state semantics: concrete value / explicit `0` / explicit `null` / absent (`PatchValue<T>` on future PATCH surfaces). All IDs and map keys validated UTF-8 NFC on ingress (`400 NON_NFC_STRING`); over-bounds rejected `400`, never silently truncated. |
| Deduplication transport      | `T4` | `Idempotency-Key` HTTP header — CSPRNG format validated, `SHA-256` canonical request hash, `in_progress` lock → `409`, hash mismatch → `409`, cached response replay (status + body; custom headers are not persisted), fixed 24-hour expiry, ACID store `api_idempotency_keys`.                                                                                |
| Pagination                   | `T4` | `maxPageSize` default `25`, ceiling `100`; `< 0`, `0`, `> 100`, non-integer → `400`. AES-GCM encrypted opaque `pageToken` (purpose `"MostaqlK.PlatformApi.PageToken.v1"`), uniform 60-minute TTL, bound `filterDigest`. Sole termination signal: `nextPageToken == ""`. Intermediate empty pages with non-empty `nextPageToken` are legal.                      |
| Auth tier per consumer class | `T3` | Human admin UI → Identity cookie (`"Administrator"`). Internal/trusted machine consumers (Telegram Bot #1) → **scoped API key** (`api_consumers`, dual-key rotation, constant-time verify). Upgrade seam → asymmetric **`RFC 9421` + `RFC 9530 Content-Digest`** (Ed25519 / ECDSA P-256) for regulated/public B2B consumers via `IRequestSignatureVerifier`.    |
| Delete semantics             | `T3` | v1 resources are immutable/read-only → unsupported methods return `405` + `Allow: GET, HEAD`. Future mutable resources (webhooks, consumers) declare hard/soft delete per resource; purge-style endpoints default `force: false`.                                                                                                                               |

---

## 3. Domain Glossary

| Term                    | Meaning                                                                                                                                                                                                                                                                                  |
| ----------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Consumer**            | A machine client of Platform API v1, registered in `api_consumers` with scoped keys (`projects:read`, `sources:read`, `consumers:manage`, `webhooks:manage`). Telegram Bot is Consumer #1.                                                                                               |
| **Enriched project**    | A `projects` row whose enrichment pipeline completed (`enrichment_status = 'Enriched'`). Only enriched projects enter `api_enriched_feed`.                                                                                                                                               |
| **`api_enriched_feed`** | Append-only, immutable, strictly monotonic keyset feed (`seq INTEGER PRIMARY KEY AUTOINCREMENT`). Decouples API pagination from mutable `projects.enriched_at`. Populated by `INSERT OR IGNORE` inside the same SQLite transaction as enrichment commit, plus one-time ordered backfill. |
| **`pageToken`**         | Opaque AES-GCM-encrypted cursor `{ seq, filterDigest, issuedAtUtc }`. Never client-parseable; tamper/expiry/digest-mismatch → `400`.                                                                                                                                                     |
| **`fieldMask`**         | Repeated `?fieldMask=` params selecting response fields (AIP-160 style). Unknown fields resolve to absent (forward compatibility). `PATCH items.*.field` and `items[0]` banned globally.                                                                                                 |
| **`filter`**            | Hermetic AIP-160-subset DSL over allowlisted indexed fields only; compiles to parameterized SQL.                                                                                                                                                                                         |

### Abbreviation dictionary

`API` Platform API · `BOLA` Broken Object Level Authorization · `BFLA` Broken
Function Level
Authorization · `BOPLA` Broken Object Property Level Authorization · `LRO`
Long-Running Operation ·
`SSRF` Server-Side Request Forgery · `NFC` Unicode Normalization Form C.

---

## 4. Verb Semantics Matrix

| Verb                                     | Meaning                                                                           | Never means                                   |
| ---------------------------------------- | --------------------------------------------------------------------------------- | --------------------------------------------- |
| `GET`                                    | Read a resource or collection page.                                               | Mutation, enqueue, cache-bypass side effects. |
| `DELETE` (future)                        | Remove the resource per its declared delete semantics.                            | Archive, hide, or soft-flag.                  |
| `archive` (future)                       | Hide from default lists, retain data.                                             | Delete.                                       |
| `expunge` (future)                       | Purge derived/derived-only artifacts.                                             | Delete the canonical entity.                  |
| `purge` (future)                         | Irreversible hard delete; requires `force: true` semantics decision per resource. | Archive.                                      |
| `remove` (future, subscription contexts) | Detach a member/link, keep the resource.                                          | Delete the resource.                          |

v1 ships `GET`/`HEAD` only; the matrix exists so future modules never
re-litigate it.

---

## 5. Transport & Serialization Rules

1. **JSON only.** `application/json; charset=utf-8` requests/responses;
   `application/problem+json` for errors.
2. **Strict ingress.** `UnmappedMemberHandling.Disallow` —
   unknown/mass-assignment fields → `400`.
3. **UTF-8 NFC** on all IDs and map keys → `400 NON_NFC_STRING` otherwise.
4. **Exact numbers.** `long > 2^53-1` and `decimal` travel as strings both
   directions.
5. **Correlation.** Every response carries `X-Request-Id`; inbound
   `traceparent` (W3C) and
   `X-Correlation-Id` propagate to logs. Centralized sink redacts
   `Authorization`, `X-Api-Key`,
   `Cookie`, `Signature`, `Signature-Input`, bot tokens.
6. **Caching.** JSON reads emit `Cache-Control: private, no-store` (or
   `private, max-age=0,
   must-revalidate` + strong `ETag`); `Vary: Authorization, X-Api-Key,
   Accept-Language`.
   `ETag`/`If-None-Match` → `304`; `If-Match` precondition failure → `412`
   (future mutable resources).
7. **Rate limiting.** Partitioned per consumer-id hash (client IP fallback
   pre-auth) → `429` RFC 9457
   with **integer `Retry-After` seconds** (never HTTP-date) + `RateLimit` /
   `RateLimit-Policy` headers.
   Fixed one-minute window per consumer — a boundary burst can briefly exceed
   the nominal rate;
   clients must honor `Retry-After` rather than assume sliding-window
   smoothness.
8. **Body caps & timeouts.** Kestrel request timeouts + explicit
   `RequestSizeLimit` → `413`.
9. **Deprecation.** `Deprecation` (`RFC 9745`) + `Sunset` (`RFC 8594`) +
   `Link: rel="sunset"` helpers
   reserved for v1 deprecations.

---

## 6. Error Model — RFC 9457 Problem Details, 3 Audiences

Every `/api/*` error — including framework
`400`/`401`/`403`/`404`/`405`/`413`/`429`/`500`/`503` —
emits `application/problem+json` via the shared `PlatformApiProblemMapper`:

```json
{
  "type": "https://api.mostaqlk.dev/problems/invalid-filter",
  "title": "Invalid filter",
  "status": 400,
  "code": "API-004",
  "detail": "Filter field 'budget_min' is not allowlisted.",
  "instance": "/api/v1/projects",
  "traceId": "00-...-01",
  "errors": [
    { "field": "filter", "offset": 12, "token": "budget_min", "reason": "not_allowlisted", "suggestion": "budgetMin" }
  ]
}
```

**Golden Machine-First Rule:** deleting `detail` loses zero actionable
information — `code` +
`errors[]` carry everything a client needs.

### 3-audience mapping

| Audience                      | Sees                                                                                                        |
| ----------------------------- | ----------------------------------------------------------------------------------------------------------- |
| Machine (API consumer)        | Full `code`, `errors[]`, `type`, `instance`, `traceId`. Never stack traces, SQL, keys, or filesystem paths. |
| Operator (logs)               | `traceId` correlation → structured log with redacted payloads.                                              |
| Human (admin UI, cookie auth) | Existing Blazor error surfaces unchanged; shared mapper may be adopted later.                               |

### Module codes

`API-001` unauthenticated/missing credentials · `API-002`
invalid/expired/revoked consumer key ·
`API-003` insufficient scope (BFLA) · `API-004` invalid filter syntax/field ·
`API-005` invalid
`pageToken` (tampered/expired/digest-mismatch) · `API-006` invalid `fieldMask`
· `API-007` invalid
resource ID (bad checksum/format) · `API-008` resource not found or masked ·
`API-009` unsupported
method (`405` + `Allow`) · `API-010` rate limited (`429`) · `API-011` payload
too large (`413`) ·
`API-012` idempotency conflict (`409`) · `API-013` precondition failed (`412`)
· `API-014` upstream
store unavailable (`503`) · `API-015` internal error (`500`, sanitized) ·
`API-016` saved query
rejected by the source's live listing (`422`).

`TG-001`..`TG-010` are owned by `apps/telegram` — see
[`../features/telegram-bot.md`](../features/telegram-bot.md#error-codes).

---

## 7. Pagination & Filtering Contract

### `GET /api/v1/projects`

Query parameters:

| Param         | Rule                                                                                                                                                                                                                                                                          |
| ------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `maxPageSize` | int; default `25`, ceiling `100`; `0`, `<0`, `>100`, non-integer → `400`.                                                                                                                                                                                                     |
| `pageToken`   | opaque token from previous `nextPageToken`; absent = first page; invalid → `400 API-005`.                                                                                                                                                                                     |
| `filter`      | hermetic DSL, e.g. `sourceId = "mostaql" AND categorySlug = "design" AND publishedAtUtc >= "2026-01-01T00:00:00Z"`. Max 20 predicates, depth ≤ 4. Allowlisted fields only (below). Unknown field → `400` + `suggestion`; unindexed field, external join, `skills[0]` → `400`. |
| `fieldMask`   | repeated; selects response fields.                                                                                                                                                                                                                                            |

Allowlisted filter fields: `sourceId`, `categorySlug`, `publishedAtUtc`,
`proposalCount`, `budgetMin`, `budgetMax`. `publishedAtUtc` predicates evaluate
`COALESCE(projects.enriched_at, projects.discovered_at)` — identical semantics
to the wire
`publishedAtUtc` projection (`enriched_at ?? discovered_at`), so
discovered-but-not-yet-enriched
projects are filterable too.

Response:

```json
{ "results": [ { "projectId": "...", "title": "...", "...": "..." } ], "nextPageToken": "..." }
```

Termination: `nextPageToken == ""`. An intermediate page may legally return
`results: []` with a
non-empty `nextPageToken` — clients must keep paging until the empty token.

Ordering: `api_enriched_feed.seq ASC` — strictly monotonic, immune to
`projects.enriched_at`
mutability on re-enrichment. Feed rows are an **append-only first-enrichment
snapshot**
(`INSERT OR IGNORE` on `project_id`): budget/description fields reflect the
values at first
enrichment and do not mutate on re-enrichment — that immutability is what makes
keyset paging
and consumer caching safe.

### `GET /api/v1/projects/{projectId}`

- `{projectId}` = Crockford Base32 Mod-37 id. Bad checksum → `400 API-007`;
  valid but absent →
  `404 API-008`.
- Strong `ETag` over the canonical projection; `If-None-Match` → `304`.
- `?fieldMask=` supported.
- Detail-only extensions: `clientName`, `projectStatus`, `projectType`,
  `renewalPeriod`, `deliveryDays`, `executorName`, `discoveredAtUtc`,
  `enrichedAtUtc`, plus the ADR-0022 lossless attribute surfaces
  `attributes[]` and `ownerAttributes[]`. Each attribute row is
  `{ key, section, ordinal, valueKind, rawValue, normalizedValue, unit }` —
  `rawValue` is the verbatim scraped fact, `normalizedValue` its typed form;
  repeated keys (e.g. skill lists scraped as attributes) are distinguished by
  `ordinal`. Both fields are `fieldMask`-addressable.
- Unsupported methods → `405` + `Allow: GET, HEAD`.

### `GET /api/v1/sources` / `GET /api/v1/categories`

- `/sources` returns every registered `ISourceModule` descriptor: `sourceId`,
  `displayName`,
  `currencyIso`, `currencyPlacement`, full `/fc` `CapabilityManifest`, and
  `SourceLexicon`
  (`ar`/`en`). OCP discovery — a third source appears with zero API changes.
- `/categories` returns canonical `SharedFilterVocabulary` categories as
  `{ slug, labels: { ar, en } }`.
  The vocabulary currently carries Arabic captions only — `labels.en` mirrors
  `ar` until English
  captions ship; `Accept-Language` is accepted and reserved for that selection.
- `/skills` returns the distinct `project_skills` names present in
  `api_enriched_feed` as
  `{ slug, labels: { ar, en } }` (`labels` mirror `slug` — skill names are
  single-script). This is
  the **subscription/matching vocabulary**: project `skills[]`/`categorySlug`
  values are drawn
  from it, so a consumer picking a slug here can actually match projects.
  `/categories` is the
  query-filter facet axis — the two vocabularies are deliberately different.

### `POST /api/v1/queries` — saved-search registration

Scope: `queries:write`. `Idempotency-Key` honored like every mutating route.

Request body:
`{ "text": string (required, ≤4096 chars), "sourceId": string? }`.
`text` is either a full projects URL (`https://<source-domain>/…?<query>`) or a
bare query
string — consumers never parse query grammar themselves; the admin's
`SavedQueryCanonicalizer` is the single origin. Canonicalization collapses
cosmetic drift
(parameter order, key case, `True`/`true` boolean literals, `%d8`/`%D8`,
`+`/`%20`,
leading `?`) into one form; the dedup hash is
`SHA-256(sourceId + '\n' + canonical)`.
Comma-separated value lists keep internal order deliberately.

Guards, in order: shape/length → host must equal a registered
`ISourceDescriptor.Domain`
exactly (SSRF — foreign hosts and non-http(s) schemes never reach a fetch) →
`sourceId`
hint must agree with the URL's host-derived source → param keys must be
slug-like
(`IsValidKey`) → canonical ≤ 2048 chars.

Flow: dedup lookup by hash → an `active` row returns immediately
(`cached: true`, **no**
live ping) → otherwise the endpoint answers **`202`** with
`status: "validating"` and an
empty `queryId`, and ONE validation ping runs off the request path
(`SavedQueryValidationCoordinator` → `SourceAccessPolicy.PrepareAsync` +
`runtime.Rate.WaitForDiscoveryAsync` + `ISourceDiscovery.DiscoverAsync` — the
same
guards as discovery, but the ping can legitimately queue behind the source's
request
gate for minutes, far beyond any client timeout). Consumers **re-POST the same
body
with a FRESH `Idempotency-Key` per attempt** (a reused key replays the cached
202
forever) until the response is `200` (row materialized `active`) or
`422 API-016`
(the coordinator's refused cache — same hash, ~5 min TTL, so a transient site
failure self-heals). A successful validation upserts the row `active`; a
refused one
upserts nothing and leaves the hash refused until the TTL lapses.

Response (`200`/`202`):
`{ queryId, sourceId, query, status, projectCount, subscriberCount, validated,
cached }`.
`status` is `active` on 200, `validating` on 202; `queryId` is empty until
active.

### `POST /api/v1/queries/{queryId}/subscribers` — subscriber delta

Scope: `queries:write`. Body `{ "delta": int }` — non-zero, |delta| ≤ 100.
Adjusts the
query's global subscriber count (the P2 scheduler's "is this worth polling"
signal);
returns `{ queryId, subscriberCount }` or `404 API-008` for an unknown id.
Consumers
report attach/detach deltas; chat identity never reaches the admin store.

### `GET /api/v1/queries/{queryId}/projects` — per-query feed

Scope: `projects:read`. Returns the projects a saved query's listing surfaced
(`api_project_query_hits`) that have since reached the immutable enriched feed
—
the alert channel's data source. Ordering, pagination, `fieldMask`, and the
`nextPageToken == ""` termination rule are identical to `GET /api/v1/projects`;
`maxPageSize`/`pageToken`/`fieldMask` params apply, `filter` does not (the
query
IS the filter). Page tokens are digest-bound to `savedquery:{queryId}` — a
cursor
minted for one query or for `/projects` fails with `400 API-005` anywhere else.
Unknown `queryId` → `404 API-008`.

Poll-side contract (admin-internal, documented for operators): the
`mostaqlk-admin-query-discovery` Hangfire job ticks on `Admin:QueryPollCron`
(default `*/5 * * * *`) and claims up to 10 due rows per tick
(`status='active'`, `subscriber_count>0`, `last_polled_at_utc` older than the
5-minute poll floor, oldest-first). Each poll reuses the discovery guards —
`SourceAccessPolicy.PrepareAsync` + the shared `runtime.Rate` budget — then
`ISourceDiscovery.DiscoverAsync(canonicalQuery)`; surfaced projects flow
through
`SaveDiscoveryBatchAsync` (normal enrichment lane) and every hit is upserted
into `api_project_query_hits`. Consecutive failures are stamped per query and
auto-disable at the threshold; a disabled source skips without a failure stamp.

Transport diagnostics (admin-internal, cookie-auth): `GET /api/v1/admin/transports`
lists every registered source's ladder state (current tier, last
`TransportSignalKind`, probe timestamps) from `source_transport_state`;
`POST /api/v1/admin/transports/{sourceId}:resetLadder` (idempotency-keyed,
`validateOnly` supported) clears the persisted rung so the next fetch restarts
at the descriptor's declared `TransportRequirement`. See
[`docs/decisions/transport-tiers-plugin-architecture.md`](../decisions/transport-tiers-plugin-architecture.md)
for the tier model these endpoints observe.

---

## 8. Security Model — 4 Pillars

1. **Authentication.** `ApiConsumer` scheme: `X-Api-Key` (or
   `Authorization: Bearer`) matched against
   `api_consumers.key_hash` / `secondary_key_hash` via
   `CryptographicOperations.FixedTimeEquals`
   (dual-key rotation, zero downtime). Completely isolated from the
   `"Administrator"` cookie scheme
   (OWASP API5/BFLA).
2. **Authorization.** Scope policies `Scope:projects:read`,
   `Scope:sources:read`,
   `Scope:queries:write`, `Scope:consumers:manage`, `Scope:webhooks:manage`
   backed by
   `api_consumer_scopes` rows.
3. **Object/property safety.** BOLA: resources resolve only through the feed
   join; masked fields
   never serialize (`additionalProperties: false` response schemas). BOPLA:
   `fieldMask` allowlist.
   Strict OpenAPI response validation — zero leaked DB columns.
4. **Transport & abuse.** TLS terminated upstream; rate limits per consumer;
   request signing seam
   (`IRequestSignatureVerifier`, `RFC 9421` + `RFC 9530 Content-Digest`, 5-min
   replay window, strict
   `alg` allowlist, mandatory covered components) ready for Phase 6 public
   consumers; SSRF IP +
   redirect blocking reserved for future outbound webhooks.

Audit: **no audit rows are emitted for Platform API v1 today** — neither for
consumer-key lifecycle changes (provision, rotation, revocation via
`PlatformApiProvisioningCli`/`ApiConsumerStore`) nor per-request consumer
calls. Authentication, scope checks (BFLA), and rate-limit decisions are
enforced per request but write nothing to `admin_audit_log`. Consumer-call
auditing is a reserved extension (it needs a bounded, sampled, or async sink
to avoid doubling write volume on the hot read path); until it lands, operator
visibility into consumer traffic is limited to structured request logs keyed
by `X-Request-Id`/`traceId`.

---

## 9. Future Extension Modules (Contract-Ready)

| Module                | Routes                                            | Notes                                                                                      |
| --------------------- | ------------------------------------------------- | ------------------------------------------------------------------------------------------ |
| `ConsumersApiModule`  | `/api/v1/consumers` CRUD, `:rotateKey`, `:revoke` | `consumers:manage` scope; admin-only in practice.                                          |
| `WebhooksApiModule`   | `/api/v1/webhooks` subscriptions                  | HMAC-signed deliveries, 5-min replay window, DLQ + `:replay`, SSRF IP + redirect blocking. |
| `OperationsApiModule` | `/api/v1/operations/{id}`, `:wait`, `:cancel`     | LRO manager; `200 OK` + `OperationError` on failed jobs.                                   |

Each registers as one `IPlatformApiModule` class — zero edits to `Program.cs`
route blocks.

---

## 10. Temporal Types

| Type                 | Wire form                                            | Rule                                                                   |
| -------------------- | ---------------------------------------------------- | ---------------------------------------------------------------------- |
| Instant UTC          | ISO-8601 `"O"` (e.g. `2026-12-23T10:15:30.0000000Z`) | Always UTC; injected `TimeProvider` server-side; never `DateTime.Now`. |
| Civil date           | `YYYY-MM-DD`                                         | No timezone.                                                           |
| Wall-clock + IANA TZ | local time + zone id (e.g. `Africa/Cairo`)           | Display-layer only; never persisted as authority.                      |
| Legal cutoff         | date + jurisdiction note                             | Business-rule boundary, not a timestamp.                               |
| Duration             | integer + unit enum                                  | e.g. `deliveryDays`, never parsed from free text on the wire.          |

---

## 11. 5-Gray-Zone Compatibility Policy

Additive changes allowed inside v1 without a version bump: new optional
response fields, new
optional query params, new enum values consumers must tolerate, new endpoints.
Breaking changes
(required-field additions to requests, removed fields, semantic changes)
require `/api/v2`. Every
deprecation ships `Deprecation` + `Sunset` headers and a migration window
recorded in this document's
changelog section.
