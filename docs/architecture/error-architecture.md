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
| **`Code`**            | Immutable `{DOMAIN}-{NNN}` identifier (`CORE`, `DB`, `HTTP`, `PARSE`, `POLL`, `ENRICH`, `DIFF`, `SCORE`, `PROFILE`, `UI`, `API`, `TG`) — never reused once retired | Logs, Sentry digests, metrics, tests          |

- **`/ff` × `/fc` families:** The feature-flag/capability matrix adds the
  `FF-NNN` and `FC-NNN` families — expected failures only (e.g. malformed flag
  payload `FF-001`, flag-store unavailable `FF-002`, flag-definitions
  self-inconsistent `FF-003`, undefined capability key `FC-001`, ancestor
  cycle `FC-002`, manifest missing lexicon/schema pointer `FC-003`, manifest
  producing required-key collisions `FC-004`, behavior without
  declaration `FC-005`, unsafe environment assignment `FC-006`, and
  ops/fallback/expired read unavailable `FC-007`). All carry structured
  `DomainError` payloads; no `throw` for expected cases.
| **`InternalMessage`** | Diagnostic context containing dynamic identifiers (URL, selector, source ID, row count) — never leaks raw cookies or tokens                                        | `InteractionLogger`, `crash.log`, developers  |
| **`ExternalMessage`** | Safe, clear Arabic user message bound directly to UI surfaces                                                                                                      | End users (`LabelWithSubText`, Admin banners) |
| **`FixMessage`**      | Nullable actionable Arabic guidance (`null` when self-healing, e.g., automatic 429 rate-limit backoff)                                                             | End users (`LabelWithSubText.SubText`)        |
| **`Cause`**           | Full original `Exception?` preserved intact — log the full tree (`.Flatten()` on `AggregateException`), never `ex.Message` alone                                   | `CrashReporter`, `InteractionLogger.Fault`    |

---

## 3. Native & WinUI Stowed-Exception Guardrails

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

## 4. Static Audit Rules (`apps/desktop/tools/ErrorHandlingAudit`)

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
