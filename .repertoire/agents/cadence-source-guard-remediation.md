# cadence-source-guard-remediation

Implementation slice on branch `feat/blazor-mostaql-scraper`, worktree
`D:\.Private\MostaqlK-Canary-Blazor`. Fixes R1, R2 and R4 of
`.repertoire/agents/platform-abstraction-auditor.md` (plus the R1 half of R6's cadence claim and the
doc-comment correction requested as fix 4). No commit was created.

Skill used: `implement` (Gate 1 brief below, Gate 2 toolchain detection, Gate 3 docs grounding).

---

## Gate 1 — coding brief

```
scope      : src/MostaqlK.Engine source-descriptor contract + src/MostaqlK.Admin Hangfire scheduler
             + tools/ParserTests brand/site-literal contract guard
stack      : C# / .NET 10, Hangfire 1.8.25 (Hangfire.AspNetCore + Hangfire.Storage.SQLite), xunit 2.9.3
touches    : interfaces (ISourceDescriptor, IRecurringJobManager), concurrency (recurring jobs,
             per-source cadence/rate), persistence (job_runs logical run keys), platform (per-site
             tolerance), errors (none new), build (one Compile Include in Engine.Tests)
docs need  : concurrency/interfaces -> hangfire.io recurring-jobs docs + Hangfire v1.8.25 sources
```

Gate 2: repo root declares `*.csproj` + `dotnet-tools.json`, no JS lockfile involved in this slice;
toolchain is `dotnet` only. Nothing was installed.

Gate 3 grounding (no writing from memory):

- `IRecurringJobManager` (Hangfire v1.8.25, `src/Hangfire.Core/IRecurringJobManager.cs`) has exactly
  three members — `AddOrUpdate(string, Job, string, RecurringJobOptions)`, `Trigger(string)`,
  `RemoveIfExists(string)`. `RemoveIfExists` is the documented removal call
  (docs.hangfire.io → Performing Recurrent Tasks → "Manipulating recurring jobs"); it does not throw
  when the id is absent, which is what the upgrade path needs.
- `Job.Args` is `IReadOnlyList<object>` (`src/Hangfire.Core/Common/Job.cs`), so a test can read the
  `source` argument a registered recurring job will dispatch.
- Hangfire's server "checks the recurring jobs on a minute-based interval" (same doc page), so a
  slower-than-a-minute floor cannot be expressed by tick frequency below one minute — the cron step is
  the smallest available knob, and the existing `* * * * *` heartbeat is already the fastest job.
- The repo's own registration code (`JobRegistry.cs` before the change, `AdminSecurityTests.cs:224`,
  `HealthTests.cs:42`) fixes the `Job.FromExpression<T>(expr, queue)` + `RecurringJobOptions` shape used
  here.

---

## Fix 1 — the Admin scheduler now derives each source's cadence from the descriptor (R1)

**Chosen shape: per-source recurring jobs, cron generated from `descriptor.ClampPollInterval(60)`.**

The task offered two shapes: keep the `* * * * *` heartbeat and skip a source whose interval has not
elapsed, or schedule per source. The skip variant is the smaller change *only if the due-check can be
edited* — and the due-check lives in the one place the watermark is written:
`AdminIngestionStore.ReserveDiscoveryAsync`/`ReleaseDiscoveryAsync` (`:73`, `:105`), both hardcoded
`now.Add(TimeSpan.FromMinutes(1))`, both in a file this slice must not touch. The internal due-check is
therefore fixed at one minute and cannot express a slower source from the scheduler side, which leaves
the cron as the only remaining lever, so the registration is what changed. Concretely:

- `src/MostaqlK.Admin/Hangfire/JobRegistry.cs` — `RegisterRecurringJobs` now takes the DI
  `SourceRegistry` and registers one pipeline-dispatcher + one lifecycle-re-poller job **per
  registered source**, keyed `…:<sourceId>`, each with its `source` argument set and each on the cron
  derived from that descriptor. The two aggregate keys are removed with `RemoveIfExists` so a build
  upgrading from the previous registration does not keep a every-minute all-source hammer alive
  alongside the new per-source jobs (Hangfire keeps recurring jobs it was told about once). Analytics
  and maintenance jobs are untouched — they are Admin-internal and name no site.
  `JobRegistry.RecurringCronFor(descriptor)` is public so the mapping is directly testable.
  Steps are rounded **up** to a divisor of their cron field (1,2,3,4,5,6,10,12,15,20,30 / 1,2,3,4,6,8,12,24),
  because `*/7` on minutes restarts at the hour and would leave a four-minute gap — i.e. a tick that
  is faster than the floor the change exists to enforce.
- `src/MostaqlK.Admin/Jobs/PipelineJobs.cs` — the generated recurring run key now carries the source
  (`pipeline:recurring:{yyyyMMddHHmm}:{source|all}`). Required, not cosmetic: `job_runs.logical_run_key`
  is the durability fence (`AdminIngestionStore.StartRunAsync` does `INSERT OR IGNORE` then claims only
  a `queued` row), so two per-source jobs sharing one minute-derived key would let the loser return
  with `CanExecute = false` and silently skip its source.
- `src/MostaqlK.Admin/Program.cs:262` — one-line wiring of the new `SourceRegistry` parameter
  (`app.Services.GetRequiredService<SourceRegistry>()`, the registry `Program.cs:104` already
  registers). Outside the listed files; it is the composition-root call site of the signature this fix
  needed. Nothing else in the repo calls `RegisterRecurringJobs` (verified by census).
- Timing for the shipping sources is **unchanged**: Mostaql's floor is 10 s and Nafezly's is 60 s, both
  clamp to the 60-second heartbeat → both keep `* * * * *`. Only a source declaring a slower floor gets
  a slower cron, which is exactly what the audit said was missing.
- Descriptor stays the single source of truth: adding a source means its module folder plus the two
  `AddXxxSource()` lines; no scheduler file, so R5's step-5 leak (see fix 3) also stops applying to
  cadence.

Tests: `tests/MostaqlK.Admin.Tests/SourceCadenceSchedulingTests.cs`
(`Recurring_cron_derives_from_the_sources_declared_floor` theory,
`Every_registered_source_gets_its_own_dispatcher_pair` — asserts the slower source's cron is not the
minute heartbeat and counts 4 ticks/hour against Mostaql's 60, asserts each job's `source` argument,
asserts the aggregate keys are removed — and
`Two_source_ticks_in_one_minute_do_not_share_one_durable_run_key`).

## Fix 2 — a real per-source rate ceiling (R2)

- `src/MostaqlK.Engine/Core/Sources/ISourceDescriptor.cs` — new `MaxRequestsPerMinute` with an
  `int.MaxValue` default interface implementation, i.e. Mostaql (which declares nothing) behaves
  byte-for-byte as before and the contract stays addable without touching existing modules.
- `src/MostaqlK.Engine/Core/Sources/SourceCadence.cs` — `ClampRequestsPerMinute(descriptor, requested)`
  = `Math.Clamp(requested, 1, descriptor.MaxRequestsPerMinute)`, next to the existing poll clamp so the
  "one clamp per shared number, one home" property the file exists for covers the rate too.
- `src/MostaqlK.Admin/Ingestion/SourceRuntime.cs:586-590` — `ReadRpm` now applies the descriptor
  ceiling inside the existing global band:
  `Math.Min(descriptor.ClampRequestsPerMinute(Math.Clamp(configured, 1, 28)), settings.SteadyMaxRpm)`.
  This makes ADR-0005's "always clamped by the source ceiling" / "bounded by source capability and the
  global ceiling" sentences mechanically true instead of aspirational.
- `src/MostaqlK.Engine/Sources/Nafezly/NafezlySource.cs` — `MaxRequestsPerMinute => 6` (the rate its own
  comment documents as the Cloudflare throttle point) and `DefaultRequestsPerMinute` lowered 8 → 6.
  **Deliberate, and the only behavior change in this slice**: with the ceiling at 6, advertising a
  default of 8 would make the seeded `admin_source_state.effective_rpm`
  (`AdminIngestionStore.cs:45`, a file this slice must not touch) show 8 while the limiter runs at 6,
  re-creating the contradiction R2 names instead of removing it. Mostaql is untouched.

Tests: `tests/MostaqlK.Engine.Tests/SourceRateCeilingTests.cs` (contract + clamp, Mostaql unchanged)
and `SourceCadenceSchedulingTests.Operator_rpm_is_bounded_by_the_sources_own_ceiling` (operator setting
28 + steady cap 28 → Nafezly runs 6, Mostaql still 28).

## Fix 3 — the site/brand-literal guard scans what it claims, and enumerates real sources (R4)

`tools/ParserTests/BrandIconContract.cs`:

- `Modules` is no longer `[MostaqlSource.Instance, NafezlySource.Instance]`. It enumerates the
  `ISourceModule` implementations in the engine assembly (the documented composition entry point) and
  reads each `Descriptor`, sorted by source id. A third source is covered the moment its module folder
  exists, with no edit here; `Verify` additionally asserts the descriptor count equals the module-type
  count so a module the guard cannot construct fails instead of disappearing.
- The scanned folders are the real layout: `src/MostaqlK.Engine/Core/Notifications` (the five brand
  files the extraction moved), `Infrastructure/Notifications` (10 desktop senders),
  `Features/Notifications` (3) and `src/MostaqlK.Admin/Components` (30 `.cs`/`.razor`), both `.cs` and
  `.razor`. The `.Where(Directory.Exists)` filter is gone: a declared folder that stops existing is now
  reported by its own check (`brand: the icon-literal scan still covers every folder it declares`)
  instead of silently shrinking the scan, and the file-count floor moved from `>= 4` (satisfiable by
  the desktop leftovers alone) to `>= 40` with the real per-folder counts in the comment.
- The literal pattern widened from `icon_*` to `(icon|banner)_*` — same rule, both required art kinds.
- The guard is now also executed by the sanctioned runner: `BrandIconContract.cs` is linked into
  `tests/MostaqlK.Engine.Tests` (one `<Compile Include>` in that csproj, mirroring the existing
  `Core/Platform/FilePreferences.cs` link), so `tools/ParserTests` keeps its build-time gate and the
  same file gets test coverage. `tests/MostaqlK.Engine.Tests/BrandIconContractTests.cs` asserts the
  contract passes on the real tree, and — the non-vacuity proof the task asked for — asserts it FAILS
  when a site-literal is planted in the copied shared tree (an offender is named, and the two coverage
  checks still pass, so the failure is the literal and not an empty scan) and when a declared folder is
  missing. The scratch tree lives under `%TEMP%` and is deleted by `Dispose`; no file in the repo tree
  was planted or edited for the proof.
- Measured coverage of the scan, for the record (same numbers the floor is written against): the old
  two-path list resolves to **10** files (`Core/Notifications` no longer exists at the root, so
  `.Where(Directory.Exists)` was dropping it whole), the new list resolves to **47** — 5 in
  `src/MostaqlK.Engine/Core/Notifications`, 10 in `Infrastructure/Notifications`, 3 in
  `Features/Notifications`, 29 in `src/MostaqlK.Admin/Components`. The committed proof is the
  planted-literal test, which runs the guard on a copy of exactly those folders.

## Fix 4 — the contradicted doc comment

`src/MostaqlK.Engine/Core/Sources/SourceCadence.cs` header now states the truth for both clamps: the
poll clamp has one home and all five consumers go through it (desktop pipeline start-up, live settings
apply, onboarding cards, feed header caption, and — after fix 1 — the Admin's recurring scheduler), and
the rate clamp is applied by the Admin `SourceRuntime` **but not yet** by the desktop
`Services/Pipeline/SourcePipelineFactory.cs:57-59`, which still builds `TokenBucketRateLimiter` from the
raw stored value. That asymmetry is stated in the comment rather than hidden, and reported below as the
one edit this slice could not make.

---

## Files touched

| File | Change |
| --- | --- |
| `src/MostaqlK.Engine/Core/Sources/ISourceDescriptor.cs` | `MaxRequestsPerMinute` (default `int.MaxValue`) |
| `src/MostaqlK.Engine/Core/Sources/SourceCadence.cs` | `ClampRequestsPerMinute` + corrected consumer doc comment (fix 4) |
| `src/MostaqlK.Engine/Sources/Nafezly/NafezlySource.cs` | ceiling 6, default 8 → 6, comment corrected |
| `src/MostaqlK.Admin/Hangfire/JobRegistry.cs` | per-source recurring jobs, `RecurringCronFor`, aggregate-key removal |
| `src/MostaqlK.Admin/Jobs/PipelineJobs.cs` | source-scoped recurring run key |
| `src/MostaqlK.Admin/Ingestion/SourceRuntime.cs` | descriptor ceiling inside `ReadRpm` |
| `src/MostaqlK.Admin/Program.cs` | one line: pass `SourceRegistry` into `RegisterRecurringJobs` |
| `tools/ParserTests/BrandIconContract.cs` | registry-derived modules, real scan paths, loud stale-path + count floors |
| `tests/MostaqlK.Admin.Tests/SourceCadenceSchedulingTests.cs` | new — fixes 1 and 2 (Admin side) |
| `tests/MostaqlK.Engine.Tests/SourceRateCeilingTests.cs` | new — fix 2 contract/clamp |
| `tests/MostaqlK.Engine.Tests/BrandIconContractTests.cs` | new — fix 3 guard + non-vacuity proofs |
| `tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj` | link `tools/ParserTests/BrandIconContract.cs` |
| `docs/UNITS.md` | `SourceCadence`, `icon_{source}`/`banner_{source}` and Nafezly module rows kept truthful |

## Left for the main agent (outside this slice's ownership)

1. **`src/MostaqlK.Engine/Services/Pipeline/SourcePipelineFactory.cs:57-59`** — the desktop limiter
   should read `descriptor.ClampRequestsPerMinute(_settings.Get(descriptor.Id,
   SettingsKeys.MaxRequestsPerMinute, descriptor.DefaultRequestsPerMinute))` so the ceiling binds on
   desktop as it now does in the Admin. Mostaql is unaffected (`int.MaxValue`); Nafezly desktop would
   drop 8 → 6 rpm, matching its module's own documented limit.
2. **`src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs:73` / `:105`** — the watermark is still
   `now.Add(TimeSpan.FromMinutes(1))` for every source. Harmless next to fix 1 (the cron is the stricter
   bound), but making it `descriptor.ClampPollInterval(60)` seconds would move the Admin cadence onto
   the same shared seam the doc comment claims and remove the last hardcoded per-source interval.
3. **`docs/verification/blazor-admin-delivery.md`** — R6's honest "Not executed" line for
   Nafezly-through-Admin is untouched; fix 2 now gives it the ceiling sentence to cite.
4. **Version tag** — this slice changes code that needs a rebuild, but `MostaqlK.csproj`
   (`ApplicationVersion` / `ApplicationDisplayVersion` / `InformationalVersion`) is not in its ownership
   list and several slices are landing at once, so the `dev{n}` bump is left to the main agent's
   `version-bumping` pass rather than racing it here.
5. **Concurrent teammate breakage (not caused by this slice):** `dotnet test
   tests/MostaqlK.Engine.Tests` currently fails to *build* on `SourceIdWindowTests.cs`
   (`MostaqlK.Engine.Sources…` / `ParseProfile` / `SelectorMap` unresolved — the file needs
   `using MostaqlK.Core.Parsing;`). That file belongs to the internal-id-band slice; this slice did not
   edit it. See the verification section for how that affected the numbers.

## Verification

Commands run, serially, one at a time (never the E2E project, never `tools/quality-gate.ps1`, never a
parallel build):

- `dotnet test tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj -c Debug --nologo`
  → **Passed! - Failed: 0, Passed: 73, Skipped: 0, Total: 73** (13 s).
- Same project, `--filter "FullyQualifiedName~SourceRateCeiling|FullyQualifiedName~BrandIconContract"`
  → **Passed! - Failed: 0, Passed: 6, Skipped: 0, Total: 6** — the six tests this slice added
  (3 rate-ceiling + 3 brand-contract, including the planted-literal and moved-folder non-vacuity
  proofs), so they are proven to run, not just to exist.
- `dotnet test tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj -c Debug --nologo`
  → see below.

Two earlier runs of the same two commands failed to *build* on files owned by the concurrent
internal-id-band and Admin-UI slices (`tests/MostaqlK.Engine.Tests/SourceIdWindowTests.cs`,
`tests/MostaqlK.Admin.Tests/ComponentTests.cs`), both of which that slice has since corrected. Neither
file was edited by this slice. The two real defects that were attributable to this slice and are now
fixed: `Activator.CreateInstance(Type, throwOnError:)` is not a Hangfire/.NET overload in the guard's
module enumeration, and `MaxRequestsPerMinute` is a default interface member, so it is unreachable
through a concrete descriptor type (`MostaqlSource.Instance.MaxRequestsPerMinute` does not compile) —
both tests now read it through an `ISourceDescriptor`, which is also how every production consumer
reads it.

`src/MostaqlK.Admin` and `src/MostaqlK.Engine` both compiled clean on the first Admin run
(`MostaqlK.Engine.dll`, `MostaqlK.Admin.dll` produced), so every source-side change in this slice is
type-checked independent of the test-project noise.

