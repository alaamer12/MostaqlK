# Admin Backend Build Fixer Report

## Goal

Fix the C# compilation errors in the delegated Admin analytics/ingestion backend without changing behavior, removing checks, introducing stubs, or touching parent-owned Engine, UI, Program, Contracts, Persistence, package, or project files. The parent will run the shared build and tests serially.

## Skills and context used

- `using-agent-skills`
- `implement` (coding brief, toolchain detection, API grounding before edits)
- Read the worktree `AGENTS.md`, `docs/decisions/states.md`, `docs/UNITS.md`, ADR-0003, ADR-0007, ADR-0010, ADR-0014, the DuckDB analytics architecture, the complete analytics catalog, the anti-starvation/DWRR/lifecycle specification, and the scheduled-background-jobs requirements.

No reusable UI unit was introduced, so `docs/UNITS.md` did not need a new entry.

## API grounding

- DuckDB.NET.Data.Full `2.0.1-preview.1`: read the installed README and nuspec release notes, then inspected the installed assembly with F# Interactive reflection. Confirmed that `ExecuteReaderAsync(CommandBehavior, CancellationToken)` is inherited from `DbCommand` and returns `DbDataReader`, while `DuckDBAppender.AppendRow<TState>(TState, Action<IDuckDBAppenderRow, TState>)` is the mapped append overload.
- Hangfire `1.8.25`: read the installed XML documentation for retry, queue, and misfire behavior and reflected the exact `RecurringJob.AddOrUpdate<T>(string, string, Expression<Func<T, Task>>, string, RecurringJobOptions)` and `Enqueue<T>` overloads. Existing job registry and enqueue calls match those signatures.
- ASP.NET Core 10: confirmed `IHeaderDictionary.ContentDisposition` and `ContentDispositionHeaderValue` constructor/`FileNameStar`/`ToString` APIs in the installed reference XML.
- .NET 10: confirmed `Process.GetCurrentProcess()`, `Process.WorkingSet64`, `Stream.FlushAsync(CancellationToken)`, and `FileStream.Flush(bool flushToDisk)` in the installed reference XML.

The DuckDB package does not ship XML documentation, so its installed README/nuspec plus reflection of the exact installed assembly were used rather than memory-based API guesses.

## Changes made

All paths below are under `D:\.Private\MostaqlK-Canary-Blazor`.

### Analytics

- `src/MostaqlK.Admin/Analytics/ProjectionFactMapper.cs`
  - Made the nullable word-count conditional explicitly `(int?)null`, fixing CS0173 without changing the computed count.
- `src/MostaqlK.Admin/Analytics/AnalyticsResourceProbe.cs`
  - Reads `WorkingSet64` from a disposed `Process.GetCurrentProcess()` wrapper, fixing CS0120 and avoiding a leaked process component on repeated probes.
- `src/MostaqlK.Admin/Analytics/AnalyticsScope.cs`
  - Made `AddNumeric` an instance method so it can read the scope's `Filters`, fixing CS0120.
- `src/MostaqlK.Admin/Analytics/DashboardPageReader.cs`
  - Moved the `extensions` query before its first use, fixing CS0841 while preserving both category series.
- `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.cs`
  - Cast the inherited `ExecuteReaderAsync(CommandBehavior.SequentialAccess, ...)` result to `DuckDBDataReader`, matching the streaming callback contract and fixing CS1503.
  - Awaited `RefreshAsync` before calling `Match` in `RebuildAsync`, fixing CS1061 and preserving error propagation.
  - Passed `(source, key, skill)` as the appender state instead of deconstructing a single source string, fixing CS0411/CS8129/CS8130 and preserving all three projected values.
- `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.Archive.cs`
  - Replaced the unsupported `FlushAsync(flushToDisk: true, ...)` call with `await FlushAsync(...)` followed by the verified `FileStream.Flush(flushToDisk: true)`, retaining durable manifest flushing.
- `src/MostaqlK.Admin/Services/DashboardQueryService.cs`
  - Uses the canonical string `scope.SourceValue` when resolving a selected source's currency, fixing the `SourceId`/`string` mismatch.
- `src/MostaqlK.Admin/Services/ExportService.cs`
  - Moved `scope` assignment immediately after successful query validation so pressure/busy/stale audit paths can use it, fixing CS0841.

`src/MostaqlK.Admin/Api/DashboardEndpoints.cs` already contains `using System.Net.Mime;` in the current worktree, so the stale build-log error for `ContentDispositionHeaderValue` required no edit.

### Ingestion and pipeline

- `src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs`
  - Converted `UpsertSummaryAsync`, `UpsertOwnerAsync`, `UpsertDetailsProjectAsync`, `ReplaceSkillsAndAssetsAsync`, `InsertSnapshotAsync`, and `InsertLifecycleEventAsync` from static to instance methods. They can now call the registry-backed `InternalId` helper consistently, fixing all listed CS0120 errors.
- `src/MostaqlK.Admin/Ingestion/IngestionProcessor.cs`
  - Uses `IReadOnlyList<SourceId>.Count` instead of array-only `Length` in `NextSource`.
- `src/MostaqlK.Admin/Services/PipelineCoordinator.cs`
  - Constructs `SourcePipelineStatus` with named arguments and supplies the missing `ActiveWorkers` value, preventing positional shifts and fixing CS7036.
  - Converts `DiffResult.NewProjectIds` to a hash set at the `IReadOnlySet<SourceProjectId>` boundary, fixing CS1503 and preserving set semantics.

### Tests

- `tests/MostaqlK.Admin.Tests/AnalyticsTests.cs`
  - `RebuildAsync` returns `Result<bool>`, so the archive-partition assertion now reads the projection status instead of treating the rebuild result as a status object.
- `tests/MostaqlK.Admin.Tests/IngestionTests.cs`
  - Passes an explicit `HashSet<SourceProjectId>` to `SaveDiscoveryBatchAsync`, avoiding an invalid collection-expression conversion to `IReadOnlySet<T>`.

## Verification performed

- Roslyn syntax parse of all 32 owned C# files: **0 syntax errors**.
- Owned-file whitespace/final-newline check: passed.
- Targeted scans confirm the old invalid patterns are gone: no static `InternalId` callers, no unsupported `FlushAsync(flushToDisk:)`, no array-only `Length` on `IReadOnlyList`, no use-before-declaration for `scope` or `extensions`, and no `Task<Result<...>>.Match` call in `RebuildAsync`.
- Exact DuckDB and Hangfire signatures were reflected from the installed assemblies; ASP.NET/.NET APIs were checked against installed XML documentation.
- Per instruction, **did not run `dotnet build`, `dotnet test`, or `dotnet publish`**. No package, csproj, Engine, UI, Program, Contracts, or Persistence files were edited. No real data, network source, cookie, credential, or user database was used.

## Residual risks / parent follow-up

- Parent-owned Razor syntax/type errors, `Program.cs` usings/health/header errors, and the `AdminSchemaInstaller` versus `IngestionSchema` ownership conflict remain untouched.
- The parent must run the serial Admin build and both Admin test classes to confirm semantic compilation and runtime behavior.
- Non-compile observation left unchanged to preserve build-fixer scope: `ExportService`'s Parquet verification callback calls `reader.Read()` even though `StreamRowsAsync` has already positioned the reader on the aggregate row. This can skip the intended row-count comparison and should be reviewed separately.
