# admin-security-final-reviewer

## Goal

Read-only security review of `src/MostaqlK.Admin` (Blazor Server, single-admin, Railway container)
in worktree `D:\.Private\MostaqlK-Canary-Blazor` (branch `feat/blazor-mostaql-scraper`), answering
five fixed questions against the current tree and scoring the dev100 changes for security impact.

No files were edited except this report. Nothing was built, run, or tested.

Docs consulted: `docs/adr/ADR-0008-admin-security-and-audit.md`, `docs/adr/ADR-0004-source-settings-currency-and-secrets.md`,
`docs/adr/ADR-0011-deployment-memory-and-health.md`, `src/MostaqlK.Admin/appsettings.json`.

## Verdict

**No Critical defect found.** The current tree is safe to deploy as a single-admin Railway container.
Two Required items and five Nits are listed below; both Required items are defense-in-depth gaps, not
reachable anonymous data leaks.

---

## Q1 — Protected-surface enumeration

Pipeline order (`src/MostaqlK.Admin/Program.cs:274-298`): `UseForwardedHeaders` → security headers →
`UseHttpsRedirection` → `UseStaticFiles` → `UseHsts` (non-dev) → `UseAuthentication` → `UseAuthorization`
→ `UseAntiforgery` → endpoints. **There is no `FallbackPolicy`, so the routing default is ALLOW**; every
surface is protected by an explicit attribute or by its own guard.

| Surface | Guard | Default | Anonymous reachable? |
|---|---|---|---|
| `/admin/overview` | `Pages/Overview.razor:2` `[Authorize(Policy="Administrator")]` + `Components/AdminRoutes.razor:9` `AuthorizeView Policy="Administrator"` | deny-by-attribute | No |
| `/admin/lifecycle` | `Pages/Lifecycle.razor:2` | same | No |
| `/admin/economics` | `Pages/Economics.razor:2` | same | No |
| `/admin/skills` | `Pages/Skills.razor:2` | same | No |
| `/admin/clients` | `Pages/Clients.razor:2` | same | No |
| `/admin/freelancers` | `Pages/Freelancers.razor:2` | same | No |
| `/admin/timing` | `Pages/Timing.razor:2` | same | No |
| `/admin/content` | `Pages/Content.razor:2` | same | No |
| `/admin/scoring` | `Pages/Scoring.razor:2` | same | No |
| `/admin/telemetry` | `Pages/Telemetry.razor:2` | same | No |
| `/admin/settings` | `Pages/Settings.razor:2` | same | No |
| `/` | `Pages/Index.razor:1-9` — no attribute, only `Navigation.NavigateTo("/admin/overview")`; carries no data | allow | Harmless (redirect only) |
| `/admin/account/login` | `Pages/Account/Login.razor:3` `[AllowAnonymous]` — intended | allow | Yes, by design |
| `/admin/hangfire` | `Program.cs:294-297` `DashboardOptions.Authorization = [AdministratorDashboardAuthorizationFilter]`; filter at `Security/AdministratorDashboardAuthorizationFilter.cs:10-11` checks `IsAuthenticated && IsInRole("Administrator")` | deny | No |
| `/api/v1/dashboard/{page}` | `Api/DashboardEndpoints.cs:18-21` group `.RequireAuthorization("Administrator")` | deny | No |
| `/api/v1/exports/{page}` | `Api/DashboardEndpoints.cs:18-22` same group | deny | No |
| `/health/live` | `Program.cs:292` — `MapHealthChecks`, no authorization | **allow** | Yes — sanctioned by ADR-0008 line 37; returns only a liveness token (`Program.cs:226`) |
| `/health/ready` | `Program.cs:293` — no authorization | **allow** | Yes by design. `Health/AdminDatabaseHealthCheck.cs` builds rich descriptions (missing table names, file paths at lines 54/70/85/99/105), but no custom `HealthCheckOptions.Formatter`/`ResultStatusCodes` writer is configured, so the default responder emits status only — the descriptions stay server-side. |
| Static files | `Program.cs:283` `UseStaticFiles()` **before** `UseAuthentication()` | **allow** | Yes. Inspected `wwwroot/`: only `admin-interop.js`, `css/app.css`, and `.ttf`/`OFL.txt` font assets. No data, keys, `.db`, `settings.json`, or `.env` under the web root. All databases live under `options.DataRoot` (`Configuration/AdminOptions.cs:19-26`), outside `wwwroot`. Clean. |
| `_blazor` circuit | `Program.cs:298` + `Components/AdminRoutes.razor:9` `AuthorizeView` gates which components render | deny | An anonymous user can open a circuit but no page component renders inside it. |

Nothing reachable anonymously returns protected data.

## Q2 — Antiforgery and point-of-execution authorization on mutations

**Mechanism: Blazor Server interactive-Server circuit antiforgery, plus a fail-closed actor check in the audit writer.** No page or handler calls `IAntiforgery` directly — the only antiforgery call site in the project is `Program.cs:290` `app.UseAntiforgery()` (verified by grep across all `.cs`/`.razor`). That is correct for this architecture: `AddInteractiveServerComponents()` + `UseAntiforgery()` makes the Blazor circuit negotiate POSTs antiforgery-validated, and all mutations below are circuit event handlers, not raw HTTP POST endpoints. Cookie is `SameSite=Strict` (`Program.cs:173`), which is the second half of the CSRF defense.

| Mutation | Site | Antiforgery | Authorization at execution |
|---|---|---|---|
| Settings save | `Components/SettingsEditor.razor:15` `EditForm FormName="AdminRuntimeSettings"` + `SaveAsync` (102-154) | Blazor static-SSR/enhanced-form mapping (form-name antiforgery) **and** circuit | `Audit.RecordAsync` at line 116 throws unless the HttpContext user is authenticated (`Security/AdminAuditService.cs:42-45`) |
| Cookie upload | `Components/CookieVault.razor:28,131-192` `InputFile` → `UploadAsync` | circuit | `Audit.RecordAsync` line 156 (authenticated actor enforced); source re-resolved via `SourceId.TryFrom` line 147/108 and `CookieStores.For` throws `KeyNotFoundException` for unregistered sources (114-117) |
| Cookie clear | `Components/CookieVault.razor:232-288` | circuit | `Audit.RecordAsync` line 247; fails closed on audit error (269-274) |
| Job Run Now (pipeline) | `Components/TelemetryControls.razor:184-206` → `Services/PipelineCoordinator.cs:183-196,198+` | circuit | `EnsureManualRunScheduledAsync` `Audit.RecordAsync` (`PipelineCoordinator.cs:256,299`); source allowlisted at `PipelineCoordinator.cs:755-758` |
| Pause / resume | `Components/TelemetryControls.razor:208-231` → `PipelineCoordinator.cs:333-374` | circuit | `Audit.RecordAsync("pipeline.running", …)` line 337 **before** the state write, success record at 359 |
| Source enable/disable | `Components/TelemetryControls.razor:233-255` → `PipelineCoordinator.cs:376-426` | circuit | `SourceId.TryFrom` + `_registry.Contains` gate at line 381, then `Audit.RecordAsync` line 388 |
| Analytics rebuild / archive / maintain / rollups | `Components/MaintenanceJobs.razor:42-76` → `Services/AnalyticsMaintenanceDispatcher.cs:28-90` | circuit | operation allowlisted at `AnalyticsMaintenanceDispatcher.cs:21-24,32-38`; `Audit.RecordAsync` line 52 is **fail-closed** — an audit failure aborts the enqueue and marks the run failed (54-59) |
| Export | `Components/DashboardPage.razor:521-595` → `Api/DashboardEndpoints.cs:61-161` (browser `GET`) | GET, read-only for business state; `credentials: 'same-origin'` at `wwwroot/admin-interop.js:225` | `RequireAuthorization("Administrator")` on the endpoint group; export audit is fail-closed (`DashboardEndpoints.cs:111-127`) |

`Security/AdminAuditService.cs:42-49` is the load-bearing line: an interactive audit row cannot be written without an authenticated principal carrying a stable identifier, so every mutation above refuses to claim success anonymously.

## Q3 — SQL injection on the export/dashboard path

**Clean. Everything attacker-controlled is either allowlisted or bound as a named parameter.**

Guards, quoted:

- Page key — allowlist, never interpolated. `Analytics/AnalyticsScope.cs:266-272`:
  `return AdminPages.All.Any(definition => definition.Key == normalized) ? Result<string>.Ok(normalized) : Result<string>.Err(AnalyticsErrors.InvalidPage(...))`.
  It then only reaches a `switch` on the constant: `Analytics/ExportQueryCatalog.cs:21` `return scope.Page switch { "overview" => … }`, with the default arm `ExportQueryCatalog.cs:129` `_ => Result<ExportQueryDefinition>.Err(AnalyticsErrors.InvalidPage(scope.Page))`. The same key pattern guards the sample-count switch at `Services/DashboardQueryService.cs:150-169`.
- Source — registry allowlist, bound as `$source`. `AnalyticsScope.cs:274-287`:
  `if (!SourceId.TryFrom(source, out var sourceId) || !registry.Contains(sourceId)) { return … InvalidSource(source); }`, then `AnalyticsScope.cs:29-32` `parameters.Add(new("$source", source.Value))`.
- Filter keys — hard allowlist. `AnalyticsScope.cs:168-174` (`FilterKeys` set) enforced at `AnalyticsScope.cs:336-340`:
  `if (key.Length == 0 || … || !FilterKeys.Contains(key)) { return …($"Filter '{rawKey}' is not allowlisted."); }`. This matters because the key is concatenated into a parameter *name* at `AnalyticsScope.cs:41` (`var name = "$filter_" + key;`) — the allowlist is what makes that safe.
- Filter values — typed and bounded. `AnalyticsScope.cs:42-49` parses ints/decimals/bools per key, `AnalyticsScope.cs:383-440` range-checks each (`hour` 0-23, `weekday` 0-6, `budget_band` in a 4-value set, ints 0-1_000_000, decimals 0-1e12), then the values are bound, not concatenated: `AnalyticsScope.cs:97-163` emits only fixed column names with `$filter_*` placeholders, e.g. line 101 `clauses.Add($"lower({alias}.project_status) = lower($filter_status)")`.
- Table alias — literal at every call site: `DashboardPageReader.cs:118,199,270,336,393,448,498,562` and `:623`, `ExportQueryCatalog.cs:12,108`, `DashboardQueryService.cs:149,161`. Only `"p"`, `"o"`, `"b"`.
- Dates — parsed to `DateTimeOffset` UTC (`Api/DashboardEndpoints.cs:186-194`) and bound as `$from`/`$to`/`$cohort_cutoff` (`AnalyticsScope.cs:24-37`).
- Bind mechanism — real prepared parameters: `Analytics/AnalyticsModels.cs:8` `public DuckDBParameter ToDuckDbParameter() => new(Name.TrimStart('$'), Value);`, attached at `Analytics/DuckDbAnalyticsProjection.cs:1356-1366` (`command.CommandText = sql; … command.Parameters.Add(parameter.ToDuckDbParameter());`).
- `Analytics/DashboardPageReader.cs` interpolates **only** `{predicate}` / `{backlogPredicate}` / `{scoreExpression}` into its `$"""` SQL (verified across all interpolation sites at lines 128, 150, 157, 204, 222, 231, 278, 298, 305, 345, 354, 402, 409, 454, 467, 505, 524, 531, 575, 587, 627); every other `{…}` in that file is inside a display string (`MetricCard` label, insight text), not SQL.
- `Analytics/DuckDbAnalyticsProjection.Incremental.cs` builds `IN (…)` and compound `DELETE` predicates from **generated** placeholder names only: lines 284-291 (`"(source_id = {sourceName} AND project_key = {keyName})"` with `parameters.Add(new AnalyticsParameter(sourceName, …))`), 303-315, 367-381.
- Sort columns are **not** attacker-controlled at SQL level. Rows are sorted client-side over pre-computed `sort:*` cell values (`DashboardPageReader.cs:182-186,256-257,321-324,380-382,433-436,485-486,544-545,608-610,648`, produced by `SortValue` at 741-743). Every `ORDER BY` in the catalog is a literal (`ExportQueryCatalog.cs:31,38,47,59,72,85,96,103`).
- Only raw literal interpolation anywhere in the analytics SQL is `Analytics/DuckDbAnalyticsProjection.Archive.cs:785` (`read_parquet([{string.Join(", ", partitionPaths.Select(QuoteSqlLiteral))}])`) with `Archive.cs:873` `private static string QuoteSqlLiteral(string value) => "'" + value.Replace("'", "''") + "'";` — doubled-quote escaped, and the paths come from `AnalyticsArchiveCatalog` derived from `AdminOptions.DataRoot` (`AdminOptions.cs:23`), never from a request.
- Export filename/path: `ExportQueryCatalog.cs:149-155` sanitizes the source part character-by-character (`char.IsAsciiLetterOrDigit(character) || character is '-' or '_' ? character : '_'`) and pins the extension to `csv`/`parquet` after `AnalyticsScope.cs:241-245` already rejected anything else; the temp path is a GUID (`Services/ExportService.cs:207`). No traversal.
- Cookie/`rows`/`maxBytes` are parsed with `NumberStyles.Integer` + `InvariantCulture` and bounds-checked twice (`Api/DashboardEndpoints.cs:102-109`, `AnalyticsScope.cs:251-264`, `AnalyticsLimits.cs:8-9`).

## Q4 — dev100 changes, security impact

| Change | Evidence | Impact |
|---|---|---|
| (a) `Program.cs:236` awaits `AdminDatabaseMigrator.InstallAsync` before readiness; `Program.cs:47-50` gates `UseStaticWebAssets` to Development; `Program.cs:102-105` lets an explicit `Admin:HangfireWorkerCount` outrank the persisted setting | Awaiting the schema install removes a background writer racing `/health/ready` (`Program.cs:260-267`), so Railway can no longer route traffic to a half-migrated store that would surface raw SQLite errors through `Health/AdminDatabaseHealthCheck.cs:128-131`. **Neutral-to-slightly-positive.** The Development gate is **neutral for confidentiality**: published assets ship in `wwwroot` and are still served anonymously by `Program.cs:283` regardless of the gate; the runtime manifest it disables is a dev-only facility and was never reachable in prod. The worker-count precedence is **neutral**: `AdminOptions.Validate()` clamps to 1..4 (`AdminOptions.cs:35`), the settings UI enforces the same range (`SettingsEditor.razor:19`), and worker count is not a security control. |
| (b) `DashboardPage` fetches exports through JS and reports the real status | `Components/DashboardPage.razor:562-577` builds the URL with `QueryHelpers.AddQueryString` (correct encoding), calls `JS.DownloadExportAsync`, and surfaces `download.StatusCode`/`title` instead of assuming success; `wwwroot/admin-interop.js:224-247` does `fetch(url, { credentials: 'same-origin' })` and only falls back to `response.status` when the body is not ProblemDetails. **Strengthens** — the browser now hits the same authorization + validation + fail-closed-audit path as an explicit API call (`Api/DashboardEndpoints.cs:18-19,111-127`), removing the earlier server-side shortcut, and the admin is told the truth about a denied/failed export rather than being shown a false success. `credentials: 'same-origin'` keeps it on the `SameSite=Strict` cookie (`Program.cs:173`), so no cross-site replay. |
| (c) `App.razor:23-27` gained the `#blazor-error-ui` block | **Neutral, and correct.** It is a static, Razor-encoded English string with no exception, stack, or payload content, and it is a *browser-side* handler — the server-side unhandled-exception path is still `Services/DashboardQueryService.cs:125-136`, which converts to `AnalyticsErrors.ProjectionUnavailable` and never surfaces a trace. ADR-0008 line 43 ("stack traces are not returned to browsers") holds. One line is enough: it is honest about circuit death, which is a small integrity win. |
| (d) `AdminQueryStatus` / `TelemetryControls` print UTC instead of server-local | `Components/AdminTimestampFormat.cs:14-21` (`DateTimeOffset.UtcNow`-style `"O"`-free `yyyy-MM-dd HH:mm` + `" UTC"`, with `AdminTimestampFormat.cs:20` forcing `DateTimeKind.Utc`), consumed at `Components/AdminQueryStatus.razor:13`. **Strengthens (audit integrity).** A wall-clock value was ambiguous evidence: Railway containers carry no `TZ`, so a local rendering could silently disagree with the UTC the analytics contract stores and with the audit timestamps at `Security/AdminAuditService.cs:89` (`DateTimeOffset.UtcNow.ToString("O")`). Timestamps used to reason about rate-limit or lifecycle decisions are now comparable with the audit log. |
| (e) `SourceRegistry` refuses overlapping internal-id windows | `src/MostaqlK.Engine/Core/Sources/SourceRegistry.cs:17-34` validates `InternalIdBand`/`InternalIdCapacity` and rejects any pair whose `[band, band+capacity)` ranges intersect, and `SourceRegistry.cs:65-75` `ToInternalId` throws `ArgumentOutOfRangeException` for a site id outside its own window instead of letting it wrap. **Strengthens.** `internal_id = band + site_project_id` is the primary key that `ProjectOwnersForIdsAsync` and `RewriteProjectRelationsForProjectsAsync` (`DuckDbAnalyticsProjection.Incremental.cs:284-291,360-381`) delete and re-insert on. Before the guard, a second source whose site ids fell inside the first source's band would have overwritten the first source's rows — a silent cross-source data-integrity failure that could also expose one source's owner/project rows under the other's identity. It is now a startup crash, not a corrupt database. |
| (f) `owners` uses a composite key with source-scoped joins | `Analytics/ExportQueryCatalog.cs:68` and `Analytics/DashboardPageReader.cs:401`: `LEFT JOIN projection_owners o ON o.source_id = p.source_id AND o.owner_key = p.owner_key`. **Strengthens (privacy + correctness).** `owner_key` is the pseudonymous owner identity; unqualified, it collides across sources, so a Mostaql client aggregate could have attached a Nafezly `hiring_rate_percent` / `completed_projects` fact to the same bucket — a cross-source disclosure of the wrong subject's attributes (`DashboardPageReader.cs:438` explicitly promises "identity remains pseudonymous"). The source-scoped join is what makes that promise true. |

Net: two strengthen (b, e, f — and (d) is a smaller integrity win), (a) is neutral-to-positive, (c) is neutral. **Nothing in dev100 weakened the posture.**

## Q5 — Offline E2E fixture seam in production

**Enabled by:** `Program.cs:137-145` — `var e2eDashboardFixture = builder.Configuration["MOSTAQLK_E2E_FIXTURE_PATH"]; if (!string.IsNullOrWhiteSpace(e2eDashboardFixture)) { … new E2EFixtureDashboardQueryService(e2eDashboardFixture) } else { … DashboardQueryService }`. Because it is read from `IConfiguration`, an environment variable of that exact name turns it on, as would a top-level JSON key in any configuration source.

**Can it be reached in a production deployment?** Only if an operator sets that variable. I verified:
- `src/MostaqlK.Admin/appsettings.json` (all 15 lines) contains no `MOSTAQLK_E2E_FIXTURE_PATH` key and no `Development`/`Staging`/`Production` transform exists — `appsettings.json` is the only appsettings file in the project. **No default turns it on.**
- `Program.cs:138` requires a non-blank value; the empty/absent case takes the real `DashboardQueryService` branch at line 144.
- The only substitute is `IDashboardQueryService` (`Services/IDashboardQueryService.cs`); `IExportService` is registered unconditionally at `Program.cs:146`, so `/api/v1/exports/{page}` keeps hitting the real DuckDB projection even with the seam active.

**What it would expose if active in production:** no confidentiality defect. The seam is behind the same authorization gate — `/api/v1/dashboard/{page}` inherits `.RequireAuthorization("Administrator")` (`Api/DashboardEndpoints.cs:18-21`) and the dashboard pages carry `[Authorize(Policy = "Administrator")]` — so only the single signed-in administrator can observe it. What that administrator sees is fabricated dashboard payloads (integrity failure: wrong numbers presented as real analytics) instead of live data. Two secondary notes: the file path is operator-supplied, not request-supplied, so it is not a path-traversal vector (`Services/E2EFixtureDashboardQueryService.cs:16` `File.ReadAllText(fixturePath)`); and `E2EFixtureDashboardQueryService.cs:26-31` skips `AnalyticsQueryValidator` entirely, so `query.Page` is echoed unvalidated into `DomainError` text — reflected only to the authenticated administrator through Razor-encoded markup or ProblemDetails JSON, so it is not XSS, but it is an inconsistency worth closing.

---

## Findings

### Critical

**None.** What I inspected to conclude that: the full endpoint list (`grep Map*/RequireAuthorization/AllowAnonymous` over the project — only `/api/v1/*`, `/health/*`, `/admin/hangfire`, `MapRazorComponents`), the `[Authorize]` attribute on all 11 pages, the absence of any anonymous data-returning route, the parameterization and allowlisting on the whole dashboard/export SQL path (Q3), and the fail-closed authenticated-actor check at `Security/AdminAuditService.cs:42-49`.

### Required

1. **Routing defaults to ALLOW; protection lives only on the pages.**
   `src/MostaqlK.Admin/Program.cs:203-204` registers only the named `"Administrator"` policy, and `Program.cs:298` maps Razor components with no endpoint-level authorization. All 11 current pages carry `[Authorize(Policy = "Administrator")]`, so today's tree is fine — but a 12th page added without the attribute is anonymously prerendered, and `grep` shows no automated guard. ADR-0008 line 14 says "Protect **all** Admin routes and APIs"; the code enforces that by convention rather than by default.
   *Smallest fix:* add a default-deny with explicit exceptions — in the `AddAuthorization` configure lambda at `Program.cs:204`, also set `policy.FallbackPolicy = new AuthorizationPolicyBuilder().AddRequirements(new DenyAnonymousAuthorizationRequirement()).Build();` (or `configure.AddPolicy("Administrator", …)` and set `FallbackPolicy` to the same role requirement), then annotate `/health/live`, `/health/ready` (`Program.cs:292-293`) and `Pages/Index.razor` with `.AllowAnonymous()` / `[AllowAnonymous]`. Health must stay anonymous per ADR-0008 line 37, so it needs the explicit exception.

2. **Trusted-proxy CIDR set is far wider than the Railway proxy, which weakens the per-IP half of the login throttle.**
   `src/MostaqlK.Admin/Configuration/AdminOptions.cs:14-17` defaults `TrustedProxyCidrs` to `10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `100.64.0.0/10`, `fc00::/7`, and `Program.cs:78-88` feeds them into `KnownIPNetworks` with `XForwardedFor` enabled and `ForwardLimit = 1`. Any peer the container can reach inside those ranges can set `X-Forwarded-For`, and `Pages/Account/Login.razor:59` reads `Connection.RemoteIpAddress` as the throttle key, so `Security/LoginThrottle.cs:51-95` per-IP limiting becomes bypassable by rotating a spoofed header.
   *Smallest fix:* pin the default to the actual Railway/private-network source instead of the whole RFC1918 space — narrow `AdminOptions.cs:16` to the single mesh subnet (e.g. `10.0.0.0/32` or the documented Railway gateway) and let deployments widen it via `Admin:TrustedProxyCidrs`. The residual risk is already bounded by Identity's per-account lockout (`Program.cs:158-161`, 5 attempts / 15 min), which spoofing does not defeat, so this is hardening rather than a live hole.

### Nit

1. **`/api/v1/dashboard/{page}` accepts arbitrary extra query keys as filters before validation.** `Api/DashboardEndpoints.cs:210-234` folds every non-excluded query key into `filters`, and the allowlist rejection happens later in `Analytics/AnalyticsScope.cs:336-340`. The end result is correct (rejected with `InvalidFilter`), so this is only a note that the allowlist is the single line of defense — do not add a filter path that bypasses `AnalyticsQueryValidator`.

2. **The E2E fixture seam has no environment guard.** `Program.cs:137-145` trusts a bare configuration key. *Smallest fix:* require `&& !builder.Environment.IsProduction()`, or at minimum log a warning at startup so a misconfigured Railway service can be diagnosed without reading code.

3. **The fixture path skips page validation and echoes `query.Page` verbatim.** `Services/E2EFixtureDashboardQueryService.cs:26-31`. Not exploitable (authenticated admin only, encoded on render), but calling `AnalyticsQueryValidator.ValidatePage` first would make the seam behave like the real service.

4. **`appsettings.json:14` sets `"AllowedHosts": "*"`.** Harmless for the deployment as designed — the authentication cookie carries no `Domain` (`Program.cs:168`), so a spoofed host cannot receive it, and `Pages/Account/Login.razor:109-129` re-checks the return URL's scheme-and-authority. Worth pinning only if `XForwardedHost` trust from Required #2 is kept broad.

5. **No `Content-Security-Policy` header.** `Program.cs:275-281` sets `X-Content-Type-Options`, `Referrer-Policy`, and `X-Frame-Options` only; there is no CSP anywhere in the project (grep). Blazor encodes all rendered values, so I found no injection sink to pair with it — this is a missing layer, not an open hole.

6. **No global exception-to-ProblemDetails middleware.** `Program.cs:274-300` registers no `UseExceptionHandler`. Unhandled exceptions outside the `try` in `Services/DashboardQueryService.cs:121-136` (e.g. `Api/DashboardEndpoints.cs:57`) fall through to the framework default 500 with an empty body — which does not leak a trace, but it does bypass the safe error taxonomy in ADR-0008 line 43.

## Areas inspected for the "clean" verdicts

- **Authorization:** `Program.cs` (all 302 lines), `App.razor`, `Routes.razor`, `Components/AdminRoutes.razor`, all 12 `Pages/*.razor`, `Api/DashboardEndpoints.cs`, `Security/AdministratorBootstrap.cs`, `Security/AdministratorDashboardAuthorizationFilter.cs`, `Security/LoginThrottle.cs`, `Components/AdminPageCatalog.cs`, `Contracts/AdminPages.cs`.
- **Mutation paths:** `Components/SettingsEditor.razor`, `Components/CookieVault.razor`, `Components/TelemetryControls.razor`, `Components/MaintenanceJobs.razor`, `Components/DashboardPage.razor`, `Components/AdminInterop.cs`, `wwwroot/admin-interop.js`, `Services/PipelineCoordinator.cs`, `Services/AnalyticsMaintenanceDispatcher.cs`, `Security/AdminAuditService.cs`.
- **SQL:** `Analytics/AnalyticsScope.cs`, `Analytics/ExportQueryCatalog.cs`, `Analytics/DashboardPageReader.cs` (interpolation-site sweep), `Analytics/DuckDbAnalyticsProjection.cs` / `.Archive.cs` / `.Incremental.cs`, `Analytics/AnalyticsModels.cs`, `Analytics/AnalyticsLimits.cs`, `Services/ExportService.cs`, `Services/DashboardQueryService.cs`.
- **Secrets / exposure:** `Configuration/AdminOptions.cs`, `appsettings.json`, `Security/DataProtectionSecretProtector.cs`, `Health/AdminDatabaseHealthCheck.cs`, `wwwroot/` file listing, a project-wide grep for logging calls (all structured, code-bearing, no cookie or password values) and for hardcoded credentials (no hits).

## Verification performed

Static reading only. No build, no test run, no server started — the main agent and a second agent are executing on this machine.
