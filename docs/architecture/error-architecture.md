# Error & Failure Contract Architecture

> Unambiguous failure contracts (`Throw` / `Result<T>` / `Neither`), module
> error codes, WinUI stowed-exception guardrails, and static error-handling
> audit enforcement.
> UI error presentation: [`ui-architecture.md`](ui-architecture.md) · Gate
> wiring: [`gates-architecture.md`](gates-architecture.md) · Postmortem
> evidence: [`../postmortems/index.md`](../postmortems/index.md).

---

## 1. The Three Error Contracts

Every C# method declares **one** unambiguous error contract — never mix
returning `Result<T>` and throwing for expected conditions in the same method:

| Contract    | Return Shape                    | When Used                                                                                                                   | Binding Rule                                                                                             |
| ----------- | ------------------------------- | --------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------- |
| **Throw**   | `T` / `Task<T>`                 | Programming bugs, startup invariants, unrecoverable schema/startup faults (`DatabaseSchemaException`, `MigrationException`) | Document with `<exception>`; let invariant failures fail fast                                            |
| **Result**  | `Result<T>` / `Task<Result<T>>` | Expected operational or domain failures (HTTP 4xx/5xx/429, timeouts, HTML parse drift, validation failure, invalid cookies) | Never throws for expected cases; constructs `DomainError` strictly via the module's `*Errors.cs` factory |
| **Neither** | `void` / `Task`                 | Non-critical fire-and-forget telemetry (`InteractionLogger`, field drift logs)                                              | Tagged with `[NeitherContract]` or `[ErrorOutcome]`; always logs `Warning+` before discarding            |

- **`OperationCanceledException` invariant:** Never catch and convert
  cancellation into `Result<T>.Fail(...)`. Always use
  `catch (Exception ex) when (ex is not OperationCanceledException)` or rethrow
  cancellation directly.
- **Batch aggregation:** Multi-item pipeline loops collect per-item errors into
  `BatchResult<T>` so one malformed listing never aborts an entire enrichment
  batch.

---

## 2. `DomainError` Payload & Module `*Errors.cs`

`packages/MostaqlK.Foundation/Core/DomainError.cs` and `Result.cs` enforce a
single structured error payload across all layers:

| Field                 | Contract                                                                                                                                                           | Audience                                      |
| --------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------ | --------------------------------------------- |
| **`Code`**            | Immutable `{DOMAIN}-{NNN}` identifier (`CORE`, `DB`, `HTTP`, `PARSE`, `POLL`, `ENRICH`, `DIFF`, `SCORE`, `PROFILE`, `UI`, `API`, `TG`, `TR`, `FLW`) — never reused once retired | Logs, Sentry digests, metrics, tests          |
| **`InternalMessage`** | Diagnostic context containing dynamic identifiers (URL, selector, source ID, row count) — never leaks raw cookies or tokens                                        | `InteractionLogger`, `crash.log`, developers  |
| **`ExternalMessage`** | Safe, clear Arabic user message bound directly to UI surfaces                                                                                                      | End users (`LabelWithSubText`, Admin banners) |
| **`FixMessage`**      | Nullable actionable Arabic guidance (`null` when self-healing, e.g., automatic 429 rate-limit backoff)                                                             | End users (`LabelWithSubText.SubText`)        |
| **`Cause`**           | Full original `Exception?` preserved intact — log the full tree (`.Flatten()` on `AggregateException`), never `ex.Message` alone                                   | `CrashReporter`, `InteractionLogger.Fault`    |

- **`/ff` × `/fc` families:** The feature-flag/capability matrix adds the
  `FF-NNN` and `FC-NNN` families — expected failures only (e.g. malformed flag
  payload `FF-001`, flag-store unavailable `FF-002`, flag-definitions
  self-inconsistent `FF-003`, remote snapshot fetch failed `FF-004`, corrupt
  snapshot `FF-005`, flag override rejected `FF-006`, optimistic-
  concurrency precondition failed `FF-007`, idempotency conflict `FF-008`,
  undefined capability key `FC-001`, ancestor
  cycle `FC-002`, manifest missing lexicon/schema pointer `FC-003`, manifest
  producing required-key collisions `FC-004`, behavior without
  declaration `FC-005`, unsafe environment assignment `FC-006`, and
  ops/fallback/expired read unavailable `FC-007`). All carry structured
  `DomainError` payloads; no `throw` for expected cases.
- **`ACC-NNN` access-snapshot family (ADR-0021):** the entitlement/quota
  snapshot ports behind the access vessel return `ACC-001` snapshot store
  unreachable, `ACC-002` snapshot corrupt, `ACC-003` plan unknown,
  `ACC-004` quota window invalid, `ACC-005` subject unknown,
  `ACC-006` provider unreachable, `ACC-007` snapshot stale, `ACC-008`
  internal. Same contract: structured `DomainError`, never `throw` for
  expected unavailability — souls map them to fail-closed verdicts.

---

## 3. Transport Error Domain (`TR-001`..`TR-009`)

`packages/MostaqlK.Foundation/Infrastructure/Http/TransportErrors.cs` owns the
transport plugin contract failures; `capabilities/.../Business/HttpFailurePolicy`
classifies runtime outcomes into `TransportSignalKind` (which the pure
`TransportLadderDecider` maps to retry/escalate/abort — see
[`plugin-architecture.md`](plugin-architecture.md)):

| Code | Contract | Meaning |
|---|---|---|
| `TR-001` | Throw | Missing/invalid `TransportPluginKey` on a `Custom` requirement |
| `TR-002` | Throw | Duplicate custom plugin key registered for one source |
| `TR-003` | Neither (Warning) | `Cffi` unavailable under `Auto` — stays on `Requests`, metric emitted |
| `TR-004` | `Result.Err` | Mandatory `Cffi` tier unavailable on this host |
| `TR-005` | `Result.Err` | TLS/WAF block exhausted the ladder (`TlsOrWafBlocked`) |
| `TR-006` | `Result.Err` | `ICffiHttpEngine` failure |
| `TR-007` | `Result.Err` | SSRF / redirect-cap / HTTPS-downgrade security block — **never retried, never escalated** |
| `TR-008` | `Result.Err` | Response body exceeds `HttpContentLimits.MaximumHtmlBytes` (8 MiB) |
| `TR-009` | `Result.Err` | Transport ladder budget guard denied the attempt (`BudgetExhausted`) |

Retry eligibility follows the 3-tier matrix (always / never / maybe-idempotent);
`403` feeds Ladder B escalation, `429` aborts with `Retry-After` (Delta **and**
HTTP-Date), and `500`/`502`/`504` retry only for `GET` or `Idempotency-Key`
requests.

---

## 3.1 Flow Control & Mobile Dual-Mode Error Domain (`FLW-001`..`FLW-010`)

`packages/MostaqlK.Foundation/Core/FlowControl/FlowControlErrors.cs` owns all
unified flow-control, write-barrier, and Mobile Dual-Mode errors (see
[`flow-control-architecture.md`](flow-control-architecture.md)). **Zero inline
Arabic literals** exist inside `FlowControlErrors.cs` — `ExternalMessageKey`
and `FixMessageKey` resolve through `Core/Languages/LanguageDictionaryService`.

| Code | Contract | `[ErrorOutcome]` | `InternalMessage` (Redacted Safe Diagnostic) | `ExternalMessageKey` (`Core/Languages/`) | `FixMessageKey` (`Core/Languages/`) | RFC 9457 HTTP Status | Structured Log / Metric Fields |
| --- | --- | --- | --- | --- | --- | --- | --- |
| **`FLW-001`** | `Throw` | `Propagate` | `Invalid flow bound: {field} min={min} max={max}` | `flow.err.invalid_bound` | `flow.fix.check_config_range` | `400 Bad Request` | `StageId`, `Field`, `Min`, `Max` |
| **`FLW-002`** | `Throw` | `Propagate` | `Duplicate tributary key registered` | `flow.err.duplicate_tributary` | `flow.fix.verify_di_registration` | `500 Internal` | `SourceId` / `TributaryHash` |
| **`FLW-003`** | `Result.Err` | `Handled` | `Credit pool exhausted; yield until {wakeAtUtc}` | `flow.err.credits_exhausted` | `flow.fix.auto_retry` | `503 Service Unavailable` | `SourceId`, `StageId`, `PressureLevel`, `RetryAfterMs` |
| **`FLW-004`** | `Result.Err` | `Handled` | `Cold lane item shed by CoDel; sojournMs={sojourn}` | `flow.err.codel_shed` | `flow.fix.defer_cold_work` | `202` / suppressed | `SourceId`, `Lane=Cold`, `SojournMs` |
| **`FLW-005`** | `Result.Err` | `Handled` | `Write barrier queue full or flush timeout` | `flow.err.write_barrier_timeout` | `flow.fix.retry_commit` | `503 Service Unavailable` | `DbRole`, `QueueDepth`, `BatchSize`, `ElapsedMs` |
| **`FLW-006`** | `Result.Err` | `Handled` | `Tributary backing off until {retryAtUtc}` | `flow.err.rate_limited_backoff` | `flow.fix.wait_retry_after` | `429 Too Many Requests` | `SourceId`, `ReasonCode`, `RetryAfterMs` |
| **`FLW-007`** | `Result.Err` | `Handled` | `TransportTier={tier} disallowed by surface envelope` | `flow.err.transport_disallowed` | `flow.fix.switch_surface_or_mode` | `403` / `422` | `Surface`, `RequestedTier`, `AllowedTiers` |
| **`FLW-008`** | `Result.Err` | `Handled` | `DelayWheel capacity={cap} reached; persisted to DB` | `flow.err.delay_wheel_full` | `flow.fix.db_fallback_active` | N/A (internal) | `WheelCount`, `WheelCap`, `SourceId` |
| **`FLW-009`** | `Result.Err` | `Handled` | `OS background quota reached; checkpointed ({reason})` | `flow.err.mobile_quota_exhausted` | `flow.fix.enable_cloud_push_or_wait` | N/A (device) | `Platform`, `Track`, `QuotaUsedSec`, `RemainingSec` |
| **`FLW-010`** | `Result.Err` | `Handled` | `Cloud push channel unreachable or token revoked` | `flow.err.cloud_push_unavailable` | `flow.fix.retry_or_temp_local_scan` | `502` / `503` | `Platform`, `PushOutcome`, `TokenState` |

### Boundary-Crossing Mapping (`FLW-*`)

| Raw External Fault | Mapped `FLW-*` Code | Action & Surface Representation |
| --- | --- | --- |
| HTTP `429` (+ `Retry-After` delta/date) | `FLW-006` | Updates `GcraValve.EnforceExternalFloor`; Admin `AdminStatePanel` / `FlowTelemetryStrip` badge `Backoff` + countdown; MAUI calm inline chip |
| HTTP `403` / WAF JS challenge / `503` | `FLW-006` | Multiplicative decrease (`× 0.5`); single-flight `ITokenMint` on `WafTokenRequired`; never exposes response body/cookies |
| `SqliteException` (`SQLITE_BUSY` / `LOCKED`) | `FLW-005` | Bounded-jitter retry inside `SqliteWriteBarrier` (expected `0` intra-process); surfaces `FLW-005` only after `busy_timeout` + retry cap exhausted |
| `SqliteException` (`CONSTRAINT` inside coalesced batch) | Per-row `Result.Err` (`BatchResult<T>`) | Batch rollback + single-row `BEGIN IMMEDIATE` replay: offending row fails isolated without rolling back valid sibling rows |
| Android `Service.OnTimeout(startId, fgsType)` / `ForegroundServiceStartNotAllowedException` | `FLW-009` | Checkpoint state via `SqliteWriteBarrier`, call `StopSelf()` within seconds, record quota alert on More/Status screen offering `CloudPush` (if flag enabled) |
| FCM `UNREGISTERED` / APNs `410 Gone` | `FLW-010` | Server transitions token → `PRUNED_STALE` and deletes immediately; Mobile re-registers on next foreground launch |
| Platform API unreachable / `HttpRequestException` in `CloudPush` | `FLW-010` | Retain cached SQLite rows; display calm localized offline banner + explicit opt-in temporary local scan button (zero silent fallback) |

- **Redaction Invariant:** `DevicePushToken.ToString()` unconditionally returns `"[REDACTED]"`; `Cookie`, `Authorization`, and query tokens are stripped before populating `InternalMessage`, `ProblemDetails`, or `InteractionLogger`.

---

## 4. Native & WinUI Stowed-Exception Guardrails

1. **Dispatcher & Animation Fail-Fasts (`0xC000027B` / `0xC0000409`):** Managed
   exceptions escaping a `DispatcherQueueTimer` or WinUI composition callback
   are stowed by combase and kill the process without triggering
   `Application.UnhandledException`. Every timer tick and animation callback
   routes through
   [`TickerGuard.Run`](../../packages/MostaqlK.Maui.Shared/UI/PlatformComponents/TickerGuard.cs)
   (`TestTickerCallbacksAreGuarded`).
2. **Deterministic Native Resource Ownership:** Composition objects in
   `*.Windows.cs` are owned before risky calls, disposed cleanly in `catch`,
   reset caller flags, and logged via `InteractionLogger.Fault`
   (`TestNativeObjectCatchesAreBoundAndLogged`).
3. **Single Crash & Fault Funnel:**
   - `EngineCrashReporter.Sink` routes Runtime pipeline crashes to
     `CrashReporter.Report` on desktop/mobile (`crash.log` + minidump + Sentry
     governed by `HandledReportingPolicy` and `FirstChanceStormPolicy`) and
     degrades safely to `InteractionLogger.Fault` on Admin/headless hosts.
   - `InteractionLogger` never depends on Sentry directly
     (`TestCaughtFaultsReachSentryThroughOneFunnel`).
   - `AppWatchdog` monitors Desktop native exits while ignoring intentional
     shutdowns (`ExitIntent`).
4. **Web & Admin Boundaries:**
   - `apps/admin`: Unhandled circuit/prerender errors surface through
     `AdminStatePanel` without leaking stack traces; `ExportService` returns
     explicit `503` during DuckDB rebuilds (`ADR-0019`).
   - `apps/web`: PocketBase SDK exceptions normalize inside `lib/repositories/`
     via `normalizePocketBaseError` into typed domain errors; `zod` validation
     errors map to Arabic field messages.

---

## 5. Static Audit Rules (`apps/desktop/tools/ErrorHandlingAudit`)

Four structural syntax rules prevent silent error decay:

- **Rule A (Factory Bypass):** Ban bare `Result<T>.Err(...)` or ad-hoc
  exception construction outside `*Errors.cs`.
- **Rule B (Swallowed Catch):** Ban empty `catch` blocks unless returning
  `Result.Err` or explicitly marked `[ErrorOutcome]`.
- **Rule C (Unread Messages):** Ensure `ExternalMessage` / `FixMessage`
  actually surface through ViewModels (`LabelWithSubText`).
- **Rule D (Missing Tag):** Require `[ErrorCode]` or
  `[ErrorOutcome(Handled|Ignored|Rethrown)]` on error handlers.
- **Wave-2 Gate Closure:** Wire `ErrorHandlingAudit` directly into
  `tools/quality-gate.ps1` (T1) per
  [`gates-architecture.md`](gates-architecture.md) so regressions block merges
  automatically.
