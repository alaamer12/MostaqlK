# Error Architecture

> Structured error contracts (`Throw` / `Result<T>` / `Neither`), module error codes, WinUI stowed-exception fail-fasts, and error audit rules.
> Cross-layer UI presentation binding: [`ui-architecture.md`](ui-architecture.md). Postmortem evidence: [`../postmortems/index.md`](../postmortems/index.md).

## 1. The Three Error Contracts

Every C# method has **one** unambiguous error contract — never mix contracts in one method or module:

| Contract | Return Type | When Used | Rule |
|---|---|---|---|
| **Throw** | `T` / `Task<T>` | Programming bugs, startup invariants, unexpected infrastructure faults (`DatabaseSchemaException`, `MigrationException`) | Document with `<exception>`; let invariant failures halt cleanly |
| **Result** | `Result<T>` / `Task<Result<T>>` | Expected operational/business failures (HTTP failure, timeout, 429/403, HTML parse failure, validation error) | **Never** throws for expected cases; returns `Result<T>.Fail(DomainError)` constructed only via the module's `*Errors.cs` |
| **Neither** | `void` / `Task` | Non-critical fire-and-forget telemetry (`InteractionLogger`, analytics tracking) | Marked `[NeitherContract]` or `[ErrorOutcome]`; always log before discarding (`Warning`+) |

`OperationCanceledException` is **never** caught or converted into a `Result<T>.Err` — it always propagates (`catch (Exception ex) when (ex is not OperationCanceledException)`).

## 2. `DomainError` & Module `*Errors.cs`

`packages/MostaqlK.Foundation/Core/DomainError.cs` and `Result.cs` enforce four fields on every failure:

- **`Code` (`{DOMAIN}-{NNN}`):** Sequential, immutable, never reused (`CORE`, `DB`, `HTTP`, `PARSE`, `POLL`, `ENRICH`, `DIFF`, `SCORE`, `PROFILE`, `UI`).
- **`InternalMessage`:** Developer/log context with dynamic identifiers (URL, project ID, selector).
- **`ExternalMessage`:** User-facing Arabic message safe to render directly in UI.
- **`FixMessage`:** Nullable actionable Arabic hint (`null` when self-healing, e.g. rate limit backoff).
- **`Cause`:** Original `Exception?` preserved in full (never dropped; log full `ex`, never `ex.Message` alone; call `.Flatten()` on `AggregateException`).

Batch pipeline operations aggregate failures into `BatchResult<T>` rather than failing fast on the first item.

## 3. Native & WinUI Stowed-Exception Guardrails

- **WinUI dispatcher/animation fail-fasts (`0xC000027B` / `0xC0000409`):** Managed exceptions escaping a `DispatcherQueueTimer` or composition callback are stowed by WinUI combase and terminate the process without consulting `Application.UnhandledException`. Every tick/animation callback routes through [`TickerGuard.Run`](../../apps/maui/UI/PlatformComponents/TickerGuard.cs) (`TestTickerCallbacksAreGuarded` enforces it).
- **Native object ownership in catch blocks:** Take ownership before risky composition calls, dispose in `catch`, reset caller flags, and report via `InteractionLogger.Fault` (`TestNativeObjectCatchesAreBoundAndLogged`).
- **Diagnostics pipeline:** `EngineCrashReporter.Sink` wires Runtime pipeline crashes to `CrashReporter.Report` on desktop (`crash.log` + minidump + Sentry via `HandledReportingPolicy` and `FirstChanceStormPolicy`), and degrades safely to `InteractionLogger.Fault` on Admin/headless hosts. `AppWatchdog` supervises Windows native exits and ignores intentional exits (`ExitIntent`).

## 4. Static Audit Rules (`apps/maui/tools/ErrorHandlingAudit`)

Four structural syntax rules prevent silent error decay:
- **A (Factory bypass):** No bare `Result<T>.Err(...)` or custom exceptions outside `*Errors.cs`.
- **B (Swallowed catch):** No empty `catch` unless returning `Result.Err` or explicitly tagged with `[ErrorOutcome]`.
- **C (Unread messages):** `ExternalMessage` / `FixMessage` surfaced through ViewModels (`LabelWithSubText`).
- **D (Missing tag):** Catch/error handlers tagged with `[ErrorCode]` or `[ErrorOutcome(Handled|Ignored|Rethrown)]`.
