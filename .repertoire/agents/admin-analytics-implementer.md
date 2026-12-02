# Admin Analytics Implementer Report

## Goal

Implement the real Admin analytics projection, all 11 dashboard page queries, protected bounded streaming exports, verified Parquet archival, and the analytics/maintenance Hangfire job methods against the parent-frozen contracts. SQLite remains authoritative; DuckDB is rebuildable; unavailable lifecycle/bidder facts are never fabricated.

## Skills used

- `implement` (coding brief, toolchain grounding, exact API verification before use)
- `dtb` (bounded native projection chosen over live SQLite attachment; trade-offs recorded below)
- `using-agent-skills`
- `code-review-and-quality` (correctness, security, architecture, performance self-review)

## Work completed

### Projection and storage

- Added a singleton-style, gated DuckDB projection with `memory_limit=128MB`, `threads=2`, bounded temp storage, streaming readers, 500-row keyset source batches, and parameterized SQL.
- Projects only facts present in the Engine SQLite schema: current projects, skills, attachment metadata, owners, and backlog. Composite identity is always `(source_id, site_project_id)` / `source:siteProjectId`.
- Persists source watermarks, projection status, safe warning codes, content hashes, and changed-content observations.
- Repeated unchanged refreshes are idempotent. Mutable source rows are rescanned in bounded batches because the Engine schema has no reliable update/outbox timestamp; this favors correctness over skipping scans.
- Rebuild drops only derived DuckDB state and reloads SQLite plus manifested Parquet observations.
- Long text is bounded in the projection; full authoritative content still participates in the content hash. Invalid source timestamps produce `source_timestamp_invalid` instead of fabricated dates.

### Dashboard

- Implements `IDashboardQueryService` for every `AdminPages.All` key: overview, lifecycle, economics, skills, clients, freelancers, timing, content, scoring, telemetry, settings.
- Every envelope contains data, source, currency, `asOfUtc`, actual projection lag, actual sample count, cohort, definition, warnings, and status.
- Source/date/cohort/filter parameters are applied in SQL. Currency is never flattened across sources; multi-currency responses use per-source financial cards and `Currency="mixed"`.
- Minimum project sample is 10; minimum bid sample is 30. Suppressed/insufficient values render as unavailable, never estimates.
- Lifecycle observations are explicitly projection observations, not source event history. Time-to-hire, fill/ghost rates, bidder intelligence, parser drift, RPM, and HTTP health remain explicitly unavailable where the schema lacks facts.
- Scoring is a published deterministic evidence-completeness formula, not a predictive win/fill score.

### Exports and endpoints

- `ExportService` implements frozen `IExportService` plus `IStreamingExportService`.
- CSV uses CsvHelper 34 with UTF-8, invariant formatting, 64 KB buffers, and spreadsheet-formula escaping.
- Parquet uses real DuckDB `COPY ... FORMAT PARQUET, COMPRESSION ZSTD` and is read back for row-count verification.
- A singleton semaphore allows one export at a time; busy requests return `analytics.export_busy`. Memory/disk hard pressure and stale projections refuse optional exports.
- Server limits: 5,000 rows and 16 MiB. Estimation and final file size are checked; endpoint responses stream the bounded temporary file with a 64 KB pooled buffer and delete/release it in `finally`.
- `GET /api/v1/dashboard/{page}` and `GET /api/v1/exports/{page}` require the `Administrator` policy. Page/format/source/date/cohort/filter/row/byte inputs are validated. Failures return `ProblemDetails` with safe codes.
- These are GET/read routes only; no command endpoint was added. Any future POST/PUT/PATCH command must retain antiforgery validation.
- Operation audit JSONL records only operation metadata (page, format, source, range, counts, bytes, outcome, safe error code), never cookies, secrets, owner names, or project rows.

### Archive and jobs

- Monthly observation partitions use Parquet ZSTD, row-group sizing, temp-file write, readback count verification, SHA-256, atomic rename, flushed atomic manifest replacement, and exact-key derived-row cleanup only after manifest verification.
- SQLite source rows are never deleted by analytics/archive code.
- Archive ranges and verified Parquet files form `analytics_observations`; rebuild preserves them.
- `AnalyticsJobs.cs` provides Hangfire-compatible public methods: `ParquetArchiveAsync`, `MaintainDatabaseAsync`, `RefreshRollupsAsync`, `CheckHealthAndDiskAsync`, plus the frozen `IAnalyticsMaintenanceService` methods.
- Maintenance performs bounded SQLite WAL checkpoint/optimize/quick-check, DuckDB checkpoint, and stale-temp cleanup that excludes active exports. Rollup refresh also refreshes the projection. Health/disk records cgroup/disk pressure. No second timer/Cronos scheduler was added.
- Hangfire failures throw safe coded exceptions after audit so retries/failures remain visible; cancellation is rethrown.

## Files touched

All paths below are under `D:\.Private\MostaqlK-Canary-Blazor`.

- `src/MostaqlK.Admin/Analytics/AnalyticsErrors.cs`
- `src/MostaqlK.Admin/Analytics/AnalyticsLimits.cs`
- `src/MostaqlK.Admin/Analytics/AnalyticsModels.cs`
- `src/MostaqlK.Admin/Analytics/AnalyticsOperationLog.cs`
- `src/MostaqlK.Admin/Analytics/AnalyticsResourceProbe.cs`
- `src/MostaqlK.Admin/Analytics/AnalyticsScope.cs`
- `src/MostaqlK.Admin/Analytics/DashboardPageReader.cs`
- `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.cs`
- `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.Archive.cs`
- `src/MostaqlK.Admin/Analytics/ExportQueryCatalog.cs`
- `src/MostaqlK.Admin/Analytics/ProjectionFactMapper.cs`
- `src/MostaqlK.Admin/Services/DashboardQueryService.cs`
- `src/MostaqlK.Admin/Services/ExportService.cs`
- `src/MostaqlK.Admin/Api/DashboardEndpoints.cs`
- `src/MostaqlK.Admin/Jobs/AnalyticsJobs.cs`
- `tests/MostaqlK.Admin.Tests/AnalyticsTests.cs`
- `.repertoire/agents/admin-analytics-implementer.md`

No Engine, frozen contract, Persistence, Security, Program.cs, csproj, UI, Pages, Components, or wwwroot files were edited. No UI unit was introduced, so `docs/UNITS.md` did not require a new row.

## Decisions and accepted trade-offs

1. **Native DuckDB projection vs live SQLite attachment:** chose native projection for offline-safe archive rebuilds and no runtime extension dependency. Cost: bounded projection lag, exposed in every envelope.
2. **Observation history:** records changed-current-row observations made by the projector. Cost: not equivalent to source-authored lifecycle history; all affected pages say so.
3. **Cohorts:** supports `all`, `observed14`, and `observed21`, explicitly based on first observation. Publication-age `matured14/21` fill/ghost metrics are rejected/unavailable because exact publication/award facts do not exist.
4. **Export buffering:** generates a bounded temp file, then streams it. Cost: temporary disk I/O; benefit: no unbounded `byte[]`, `MemoryStream`, DataTable, or Blazor/SignalR payload.
5. **Privacy:** owner names/profile/avatar and descriptions are not projected/exported. Owner keys are source-scoped/pseudonymous; archives contain normalized observations only.

## Tests written

`AnalyticsTests.cs` uses only temporary synthetic SQLite/DuckDB data and covers:

- Empty database honest zero-sample envelope.
- All 11 page keys returning complete envelopes on empty data.
- Same numeric site ID isolated across Mostaql/Nafezly.
- Projection idempotency and watermark behavior.
- A real 10-project economics midpoint aggregate.
- Invalid page/format/source/date/filter export rejection before file creation.
- CSV headers/content and formula-injection escaping.
- Parquet `PAR1` signature and DuckDB readback.
- Exclusive export rejection while another export is prepared.
- Verified monthly Parquet archive and rebuild preservation.
- Maintenance, rollup, and health methods on a synthetic store.

## Verification performed

- Read all mandatory base/V1/V3 steering docs, listed ADRs, both analytics requirement documents, scheduled-jobs requirements, `docs/UNITS.md`, and applicable skills.
- Grounded DuckDB 2.0.1-preview.1 ADO.NET/appender/transaction/COPY APIs, CsvHelper 34 APIs, ASP.NET Core 10 streaming/ProblemDetails/authorization APIs, and Hangfire cancellation/retry APIs against current documentation/provider source.
- Static scans: no TODO/FIXME/placeholders, no `PeriodicTimer`/Cronos, no `AllowAnonymous` on analytics endpoints, no hardcoded source-band/source branch, no whole-table C# materialization, no secret/personal-row audit fields.
- Per parent instruction, **did not run dotnet build/test/publish** while other agents are integrating. Compilation and test execution remain parent validation gates.

## Parent integration required

### DI and endpoint mapping

Register the options instance and analytics services, then map endpoints after authorization middleware:

```csharp
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(_ => new AnalyticsOperationLog(options.DataRoot));
builder.Services.AddSingleton(_ => new AnalyticsResourceProbe(options.DataRoot));
builder.Services.AddSingleton<IAnalyticsProjection, DuckDbAnalyticsProjection>();
builder.Services.AddSingleton<IDashboardQueryService, DashboardQueryService>();
builder.Services.AddSingleton<IExportService, ExportService>();
builder.Services.AddSingleton<IAnalyticsMaintenanceService, AnalyticsJobs>();

app.MapAdminAnalyticsEndpoints();
```

`ExportService` also implements `IStreamingExportService`; the endpoint detects that at runtime even when registered as `IExportService`.

### Hangfire recurring keys

Register stable keys against `AnalyticsJobs.ParquetArchiveAsync`, `MaintainDatabaseAsync`, `RefreshRollupsAsync`, and `CheckHealthAndDiskAsync` using the ADR schedules/queues. No registration was added because Program.cs/job registration is parent-owned.

### Ignored endpoint file

`.gitignore:66` contains broad `api/`, so `src/MostaqlK.Admin/Api/DashboardEndpoints.cs` is ignored despite being required. Parent must either narrow that ignore rule or force-stage this exact file. `.gitignore` was not edited by this agent.

### Job-run schema note

The current Admin schema has no `job_runs` table/repository, and Persistence is outside this agent's write scope. Jobs therefore emit safe operation-log records and rely on Hangfire state. If strict ADR-0014 `job_runs` persistence is required, the parent must supply/register that repository and schema.

### Version bump

No version/tag bump was made because csproj/release files are parent-owned. Apply the repository's required rebuild tag during integration.

## Commands for parent validation

Run serially after integration:

```bash
dotnet build src/MostaqlK.Admin/MostaqlK.Admin.csproj
dotnet test tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj --filter FullyQualifiedName~AnalyticsTests
```

## Blockers

- No code blocker within owned paths.
- Parent integration items above remain: DI registration, endpoint mapping, recurring-job registration, ignored `Api/` file staging, optional `job_runs` repository, version bump, and actual build/test execution.
