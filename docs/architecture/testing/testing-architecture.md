# Testing Architecture

> Binding specification for every test in this repository. Authored under
> `/architecture` testing pillar + `/clean-arch-testing` 4-ring portfolio,
> grounded in the 2026-12-12 topology recon
> (`docs/architecture/testing/test-architecture-program.md`).
> A rule here that no gate enforces is a preference — see §9.

## 1. Doctrine

- **Test invariants, not counts.** Every test names the invariant it protects
  and fails with a message a stranger can act on. Coverage is never evidence.
- **Behavior-sensitive, structure-insensitive.** Refactoring must not turn the
  suite red; a behavior change must. Tests couple to ports and observable
  state, never to private call graphs.
- **Tests are the outermost circle.** Production code never references test
  code, fixtures, or testing-API superpowers. Superpowers live in
  `tests/TestSupport` (or per-tool equivalents) and are wired only by test
  composition roots.
- **Mock at the boundary you do not own.** Unmanaged dependencies (source
  sites over HTTP, wall clock, OS toast, browser) get fakes/stubs at their
  port. Managed dependencies (our SQLite schema, repositories, scheduler,
  parser pipeline) run **real** — SQLite temp files are cheap and already the
  house pattern.
- **Determinism is constructed.** Clock, IDs, ordering, locale, filesystem,
  and network are seams. No `sleep`, no retry-to-green, no wall-clock dates.
- **Test data has one home.** Domain values come from generators
  (`TestSupport`), never from literals scattered in test bodies — the
  **No-String Rule** (§7).

## 2. The four rings → this repo

| Ring   | Name                 | Contents                                                                                                                                                         | Budget                        | Home                                                                  |
| ------ | -------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------- | --------------------------------------------------------------------- |
| **R1** | Pure Core            | Brands, primitives, parsers on fixture HTML, `SlugGenerator`, `LifecyclePolicy`, `DwrrScheduler` math, canonical normalizers, `HttpFailurePolicy`, formatting    | µs–ms, zero I/O, zero doubles | `Engine.Tests` (domain files)                                         |
| **R2** | Sociable             | Use-case orchestration: `IngestionProcessor`, `EnrichmentService`, `PollService`, stores' behavior — real Circle-1 collaborators + fakes only at unmanaged ports | ms, in-memory or temp SQLite  | `Engine.Tests`, `Admin.Tests`                                         |
| **R3** | Port Contract / Edge | Repository contract suites on real SQLite; migration verification; Blazor edge tests (auth mapping, parsing); humble-adapter tests                               | 100ms–s                       | `Admin.Tests` store files, `DbMigrationTests`, `SchemaMigrationTests` |
| **R4** | Journey              | `MostaqlK.E2E` Playwright admin journeys, `.debugging/instruments` live probes, `UITests` (MAUI, own lane)                                                       | sparse — 3–5 per surface      | `MostaqlK.E2E`, `.debugging/instruments`, `MostaqlK.UITests`          |

**ParserTests is not a ring** — it is the *gates* layer (§9). Most of it scans
source, but several contract files (`CurrencyPlacementContract`,
`EnrichmentQueueContract`, `ProfileCrawlContract`, `SessionProbeContract`,
`V4ProfileParse`, `WafMintContract`, `BrandIconContract`) execute real code on
fixtures — executable-contract checks, still gates-layer, not behavior tests.

**Ring is per file, not per project.** The manifest
(`docs/architecture/testing/test-ring-manifest.json`) declares each file's
ring; projects are homes,
not cages. A few R3-style persistence tests legitimately live in `Engine.Tests`
(`BacklogPersistenceTests`, `CookieStoreTests`,
`EnrichmentNullPreservationTests`, `SchemaModuleTests`) because they exercise
runtime-layer stores — the manifest records them rather than forcing churn.
New tests still land in the ring's preferred home; exceptions carry a Flags
note.

### Ring classification rules

- A test that constructs `SqliteConnectionFactory` + repositories and asserts
  persisted rows is **R3**, even if it also exercises use-case logic — split
  the logic assertions into an R2 twin on the same fixture where cheap.
- A test that renders a Blazor component or hits `WebApplicationFactory`
  asserting business permutations is misplaced → move permutations to R2,
  keep only auth/parse/status-mapping assertions at the edge.
- A test hitting the network is **live-lane only** (§6), never default.
- `StressTest`, `CrashPathTests`, `DbMigrationTests` are tool harnesses, not
  xUnit rings — they keep their console shape but follow the same fixture and
  determinism rules.

## 3. Directory & naming contract

```text
apps/admin/tests/
├── MostaqlK.TestSupport/            # NEW — shared testing API + generators + fakes
│   ├── TestDatabase.cs              # migrated temp SQLite (all schema modules)
│   ├── Generators/                  # ProjectGenerator, WorkItemGenerator, …
│   ├── Fakes/                       # FakeSourceEnrichment, StubClock, …
│   └── Fixtures/                    # SourceFixture (HTML corpus loader)
├── MostaqlK.Engine.Tests/           # R1 + R2 (domain & pipeline)
├── MostaqlK.Admin.Tests/            # R2 (use cases) + R3 (store/migrations/edge)
└── MostaqlK.E2E/                    # R4 journeys + visual parity
```

Naming: `*Tests.cs` per subject; ring is declared by **folder or file
suffix**, not by convention alone — `*.ContractTests.cs` for shared port
suites, `*.MigrationTests.cs` for schema. A file may not mix R1 and R4
concerns.

MAUI tools (`DbMigrationTests`, `CrashPathTests`) may reference
`MostaqlK.TestSupport` if TFM-compatible; otherwise they keep local shims
(current state) — recorded as open decision D3.

## 4. Fixture lifecycle & isolation

Four layers, one home each:

| Layer         | This repo                                                                                                           | Rule                                                     |
| ------------- | ------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------- |
| **Harness**   | temp dir per fixture (`Path.GetTempPath()/mostaqlk-*`), `SqliteConnectionFactory`, Playwright browser, WinAppDriver | session/file-scoped, expensive, read-only where possible |
| **Fixture**   | migrated schema at current version, seeded reference rows, `FixedClock`                                             | function-scoped; never shared mutable                    |
| **Generator** | `ProjectGenerator`, `WorkItemGenerator`, `SnapshotGenerator`, `EnrichmentDetailsGenerator`                          | per call; valid defaults + named special states          |
| **Scenario**  | `EnrichedProjectWithAttachments()`, `ExpiredLeaseWorkItem()`                                                        | named business situations in `TestSupport/Scenarios`     |

Rules:

- **Fresh DB per test** (current de-facto pattern — formalize it). WAL mode is
  for the live app DB only; tests use default journal on temp files.
- **File-backed temp DBs are deliberate, not a fallback.** SQLite in-memory
  (`:memory:`/shared-cache) does not survive connection pooling semantics,
  `SqliteConnection.ClearAllPools`, or journal-mode differences — an
  in-memory test DB would exercise a different database than production.
  Every fixture uses `Path.GetTempPath()/mostaqlk-*-{guid}/` (TestDatabase,
  IngestionFixture, SchemaFixture, DbMigrationTests all follow it).
- **Isolation is gate-enforced** (`DatabaseIsolationGate`, ParserTests):
  no `.data` path literals, every `new AdminOptions` initializer sets
  `DataRoot` (the production default is a container path), and no relative
  `Path.GetFullPath("…")` in test/tool sources. Audit 2026-12-19: zero test
  touched `apps/admin/.data`; 8 latent `AdminOptions`/`GetFullPath` leaks
  fixed (options-only usages + CWD-relative `test-data` paths).
- One temp root per fixture instance, deleted on `Dispose`. No test writes
  outside its temp root (ParserTests `ProfileCrawlContract` already enforces
  test-data-root isolation — extend the same rule).
- Fixture HTML corpus has one root: `apps/admin/tools/ParserTests/Fixtures/`
  today; generators/`SourceFixture` reference it read-only. New captures
  land there with `.meta.json` provenance (existing convention).
- No shared mutable statics. `IngestionWorkSignal`, `DwrrScheduler`,
  `SourceRuntimeCollection` are per-fixture instances.

## 5. Ports & doubles policy

### Unmanaged (fake/stub allowed, at the port only)

| Port                                                      | Double                                                                                                                                                                 | Contract suite                                                                                               |
| --------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------ |
| `ISourceEnrichment` / `ISourceDiscovery` (site over HTTP) | `FakeSourceEnrichment` (scriptable), `StubHttpMessageHandler`                                                                                                          | shared suite: same `ProjectDetails` invariants asserted on fake output AND real enrichment over fixture HTML |
| `IHttpClientPolicyFactory` / `HttpMessageHandler`         | handler stubs (existing pattern in `HardeningTests`)                                                                                                                   | redirect/approval/UA contract tests                                                                          |
| Wall clock                                                | `StubClock : Func<UtcTimestamp>` — **the existing `SourceFeedStore` pattern** (`Func<UtcTimestamp>? clock = null`) is the house seam; adopt it, do not invent `IClock` | n/a (determinism, not behavior)                                                                              |
| `IPreferences` / OS toast / WinAppDriver                  | existing `FakePreferences`, `FakeAuditService` patterns                                                                                                                | thin                                                                                                         |
| `ILanguagePack`, `ISourceDescriptor` test instances       | `MockPlatformXDescriptor` pattern (OCP contract)                                                                                                                       | `OcpContractFreezeTests` already proves the pattern                                                          |

### Managed (real instances — no fakes)

`SqliteConnectionFactory` + all schema modules, `AdminIngestionStore`,
repositories, `IngestionProcessor`, `DwrrScheduler`, `LifecyclePolicy`,
parsers, `SlugGenerator`, brand coercion. These are cheap and real; faking
them tests the fake, not the system (Khorikov's managed-dependency rule).

### Constructor-debt note

`AdminIngestionStore`/`IngestionProcessor` take mostly concrete types —
acceptable today because tests use the **secondary constructors** and real
SQLite. If a future feature needs to isolate a concrete collaborator, the
fix is extracting an interface at that boundary **in the same change** —
never a test-only subclass of production code.

## 6. Suite profiles & lanes

| Profile       | Contents                                                                                   | Default?                          |
| ------------- | ------------------------------------------------------------------------------------------ | --------------------------------- |
| `fast`        | R1 + R2 (Engine.Tests, Admin.Tests non-DB-light files)                                     | yes — quality gate                |
| `integration` | R3 real-SQLite + migration suites                                                          | yes — quality gate                |
| `ui`          | E2E Playwright, visual parity                                                              | on-demand / release               |
| `live`        | `.debugging/instruments/*`, `LiveMostaqlTests`, `StressTest --live`, any real-network test | **opt-in only, never CI default** |

Live-lane rule: a test that can reach `mostaql.com`, `nafezly.com`, or any
non-localhost host MUST live under `.debugging/instruments/` or carry an
explicit `[Trait("Lane","live")]`/category excluded from default runs.
`LiveMostaqlTests` already carries `[Trait("Lane","live")]` and an
`MOSTAQLK_LIVE_INGESTION=1` env gate (verified in Phase-1 recon) — it conforms;
the E2E project simply isn't in the default quality-gate lane at all.

## 7. The No-String Rule

A test body may not contain a literal carrying domain meaning: project ids,
URLs, statuses, budgets, filenames, emails, dates. Legal literals: the value
under test (`0`, `-1`, `""`, max), the deliberately-malformed value (named
constant), structural syntax (route template, regex).

Enforcement (ratcheted, per bugfree): `TestDataLiteralGate` (ParserTests,
live since 2026-12-19) counts URL+email literals in `apps/admin/tests/**/*.cs`
outside `MostaqlK.TestSupport` (the sanctioned literal home) and enforces a
per-file baseline — measured **101 literals across 20 files**; any file may
only shrink, new literals or new files with literals fail. Burn-down lowers
the baseline dictionary inside the gate. Domain-entity literals beyond
URL/email (titles, budgets, statuses) remain a review concern until the
generator-adoption burn-down makes them rare enough to scan mechanically.

## 8. Generators (the test vocabulary)

Registry as built (grow as needed — one file per aggregate, all under
`MostaqlK.TestSupport`):

- `ProjectGenerator` — `Summary()`, `Details()`, `Enriched()`,
  `EnrichedWithAttachments(n)`, `CanonicalUrl()`, `NextId()`
- `WorkItemGenerator` — `Pending()`, `Expedited()`, `Processing(lease)`,
  `Retryable()` seeds for `admin_work_items`
- `EnrichmentDetailsGenerator` — `Pending()`, `Enriched()`, `Failed(diag)`,
  `EnrichedMissingBudget()`, `EnrichedMissingOwner()`, `WithBidders(n)`,
  `WithSkills(n)`, `WithProvenance(...)`
- `AdminWorkItemSeeder` (`TestSupport/Seeding`) — persists `WorkItemSeed`s
  against `TestDatabase`, auto-seeding `admin_project_state` (documents the
  `projects` FK precondition)
- `SnapshotSeeder` / `ProjectStateSeeder` / `ProjectRelationsSeeder`
  (`TestSupport/Seeding`) — `project_snapshots`, `admin_project_state`,
  `project_skills`/`assets` rows; dynamic column lists omit null optionals,
  canonical `CanonicalTimestamp` formatting (same pattern as
  `AdminWorkItemSeeder`). `seed_populated_admin.py` keeps a `COLUMNS` dict
  mirroring the same tables — update it in the same change as schema modules.
- `Polling.PollUntilAsync` (`TestSupport/Polling.cs`) — the sanctioned
  poll-with-timeout helper; replaces fixed `Task.Delay` waits in tests.
- `SourceFixture` — named fixture HTML loader over the ParserTests corpus
- `UrlFixtureGenerator` — named URL fixtures for redirect/hardening/boundary
  inputs (`MostaqlFileUrl`, `AttackerSubdomainStartUrl`, `ExampleInvalidUrl`,
  canonical-project-URL builders, …)
- `InertUrlGenerator` — `example.invalid` (RFC 2606) URLs for seed data that
  must never dial out (`Project`, `SiteProject`, `Asset`, `DetailPage`)
- `AccountGenerator` — reserved non-routable admin/user email fixtures
- `FlowProfileGenerator` (`ADR-0024`) — deterministic source traffic profiles (`mostaqlLike()`, `nafezlyLike()`, `upworkLike()`, `elharefaLike()`) for `DST-1..DST-9`
- `PushWakeGenerator` (`ADR-0024`) — deterministic `PushEventId` + redacted `DevicePushToken` wake envelopes for Mobile Dual-Mode and dedup tests
- `PressureSnapshotGenerator` (`ADR-0024`) — deterministic Loop B snapshots (`normal()`, `softRam()`, `hardRam()`, `mobileLowPowerThermal()`, `mobileMetered()`)
- `StubClock`/`FakeTimeProvider` — fixed/`Advance()`able clock
  (`Microsoft.Extensions.TimeProvider.Testing` is the canonical implementation)

### Deterministic Simulation & Hostile Mobile Test Suites (`DST-1`..`DST-9`, `ADR-0024`)

All 9 suites run deterministically via `FakeTimeProvider` + `CsCheck` using the
No-String Rule generators above (`FlowProfileGenerator`, `WorkItemGenerator`,
`PushWakeGenerator`, `PressureSnapshotGenerator`) and `TempSqliteWalHarness` /
`DeterministicFlowKernelHarness`:

| Suite | Ring | Invariant Verified |
| --- | --- | --- |
| **`DST-1`** | R1/R2 | **4-Source 10,000-Tick Zero-Starvation & Fairness:** `Mostaql` (2 RPM, 3s RTT), `Nafezly` (6 RPM, flaky 429s), `Upwork` (6 RPM, CFFI cost=3), `Elharefa` (20 RPM, 150ms JSON) over simulated hours in `< 500ms`; zero starvation, Discovery never blocks Work past `MinWireSpacingMs` |
| **`DST-2`** | R1 | **Dual-Loop Anti-Oscillation & Mostaql Non-Zero Floor:** `0` flips inside `[0.85, 1.15]` deadband, Mostaql single-429 retains `EffectiveWorkRpm >= 0.5`, `Retry-After` overrides GCRA |
| **`DST-3`** | R1/R2 | **Flink Credit & Crawlee Loop B (Server + Mobile):** `Soft` (`75%→70%`), `Hard` (`88%→80%`), `DiskFree <= 10%`, `PowerSaveMode`, `ThermalStatus.Severe`, `IsActiveNetworkMetered`, `OnTrimMemory`; `Cold` freezes at `Soft`, `minShare = 1` continues, `0` dispatches at `Hard`, deterministic `5s` wake recovery |
| **`DST-4`** | R3 | **SQLite WAL Single-Writer Torture & Single-Row Fault Isolation:** `16` concurrent writers + `8` readers against real temp WAL DB with injected constraint violation inside a coalesced micro-batch; `0` `SQLITE_BUSY`, `0` lost valid rows, isolated `Result.Err`, clean `PRAGMA foreign_key_check` |
| **`DST-5`** | R2 | **Telegram Multi-Chat Head-of-Line Elimination:** `50` msgs (`10` chats × `5` msgs); `>= 10` chats served in first 10 sends, global spacing `>= 33.3ms` across batches, per-chat `>= 1000ms`, LRU cap `<= 10_000` |
| **`DST-6`** | R2 | **Mobile Warm-Process Double `BoundedBackgroundCycle`:** Back-to-back `BoundedBackgroundCycle.RunAsync` on the same `SourcePipelineOrchestrator`; zero `ChannelClosedException`, parallel discovery |
| **`DST-7`** | R2/R3 | **Mobile Dual-Mode, Push & Lifecycle Torture:** `LocalStandalone → CloudPush → LocalStandalone` (`0 RPM` local scraping in `CloudPush`), `mobile_offline_outbox` idempotent replay after kill, 500-ID `PushEventId` dedup, Android `OnTimeout()` checkpoint + `StopSelf()`, atomic logout token revocation, non-silent Cloud-unreachable degradation |
| **`DST-8`** | R1 | **Display BiDi, Worst-Case Magnitude × Arabic RTL & Zero Inline Arabic:** Verifies `\u2068...\u2069` isolation (`999.9 RPM`, `3,600s`, `429`, `99.9% RAM` at `320dp` / `200%` scale), `tnum` stability, zero inline Arabic in notification/channel/core files |
| **`DST-9`** | R2 | **Library Trio Resilience, RFC 9111 Caching, Pooled Memory & Handler Reuse:** `FakeTimeProvider` proof of `Meziantou` `If-None-Match`/`304`/TTL/bounded eviction, `Polly v8` transient `503` retry (zero Hedging), `PooledStreamFactory` bounded 1 MB & over-limit rejection without LOH growth, `HandlerBackedCffiHttpEngine` single-invoker reuse |

Generators never call the code under test (no tautological oracles) and
never share mutable instances.

## 9. Gates (rules without gates are preferences)

| #   | Gate                                                                                                                                                    | Mechanism                                                                            | Phase     |
| --- | ------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------ | --------- |
| G1  | Ring budget: per-project ring file counts within declared bands                                                                                         | `RingBudgetGate` over `docs/architecture/testing/test-ring-manifest.json` — ✅ live  | 1         |
| G2  | No-String Rule literal budget (ratchet)                                                                                                                 | `TestDataLiteralGate` — ✅ live, baseline burned 101→16 (kept-subject only)          | burn-down |
| G3  | Mock-of-owned-type: no mocking/faking project-owned interfaces in R1 files                                                                              | `MockFreeCoreGate` — ✅ live, per-file ratchet baselines                             | 2         |
| G4  | Fake-drift: every `Fake*`/`Stub*` in TestSupport has a `*ContractTests` pair or documented exemption                                                    | `FakeDriftGate` — ✅ live, `Exempt` ledger                                           | 3         |
| G4b | Orphan-fake: every private test double outside TestSupport is ledger-registered with justification (unmanaged-boundary / contract-shell / contract-gap) | `OrphanFakeGate` — ✅ live, closes the private-double blind spot G4 can't see        | 6         |
| G5  | Live-lane exclusion: no non-localhost literals in default-lane test projects                                                                            | `LiveLaneGate` — ✅ live, per-file exemption ledger                                  | 1         |
| G6  | Reward-hacking: `tools/test_harness.py audit-diff` blocks deleted tests/weakened asserts/skips                                                          | vendored harness; `.githooks/pre-commit` (opt-in `core.hooksPath`) — ✅ wired        | 5         |
| G6b | Boundary/hygiene ratchet: `test_harness.py check` blocks NEW violations (empty catches, sleeps, prod→test imports) in changed files                     | same hook step; `.test-arch-baseline.json` freezes 36 legacy fingerprints — ✅ wired | 5         |
| G7  | Conformance floor: every gate asserts `scanned >= N`                                                                                                    | existing ParserTests convention — all new gates carry floors                         | always    |
| G8  | DB isolation: no test/tool code touches `.data` roots, `DataRoot`-less options, or CWD-relative paths                                                   | `DatabaseIsolationGate` — ✅ live                                                    | 2         |

## 10. Flake & quarantine policy

- No `Task.Delay`/`sleep` waits — poll a condition with timeout or advance
  `StubClock`. (Existing `heartbeatInterval: 25ms` test hooks are the
  sanctioned pattern.)
- A flaky test is quarantined with `[Trait("Quarantine","<reason>")]` + owner
  - expiry in the test-topology manifest — never silently skipped, never
  retried-to-green.
- Live-lane tests are inherently non-deterministic; they assert pipeline
  shape (status transitions, artifact existence), never exact remote content.

## 11. Open decisions

- **D1 — TestSupport project**: one shared `MostaqlK.TestSupport` classlib
  referenced by all .NET test projects (recommended: single vocabulary) vs
  per-project copies. Blocks: §3 directory contract.
- **D2 — Ring manifest authority**: hand-maintained `test-topology.md` vs
  generated by a small tool (recommend generated; ParserTests-adjacent).
- **D3 — MAUI tools**: may `DbMigrationTests`/`CrashPathTests` reference
  TestSupport (TFM check needed), or keep local shims?
- **D4 — `LiveMostaqlTests`**: ~~relocate vs trait~~ — **resolved**: already
  traited `Lane=live` + env-gated; E2E is outside the default quality gate.
- **D5 — Clock seam breadth**: adopt `Func<UtcTimestamp>` injection only
  where tests need determinism (opportunistic), vs systematic sweep of the
  50+ `UtcTimestamp.Now()` call sites (large diff, defer?).
- **D6 — E2E visual baselines**: keep pixel-parity lane as-is (works) —
  confirm budget (currently unbounded runtime?).

---

## 12. Cross-Pillar Reconciliation

- **Seams ([`../seams-architecture.md`](../seams-architecture.md)):** Every
  external vendor or native SDK seam (`ITokenMint`, `ISecretProtector`,
  `IAuthorityBus`, `ISourceModule`, Web `lib/repositories/`) acts as the
  sanctioned determinism point for `MostaqlK.TestSupport` fakes and contract
  tests (`G4`).
- **Cross-Platform
  ([`../cross-platform-architecture.md`](../cross-platform-architecture.md)):**
  Host-specific UI and OS integration tests (`apps/desktop` vs. `apps/mobile`
  once split in Wave 2) run in platform-scoped lanes without forcing
  Windows-only harnesses onto mobile targets.
- **Gates ([`../gates-architecture.md`](../gates-architecture.md)):**
  `testing-architecture.md` owns test ring design, fixtures, and conformance
  invariants; `gates-architecture.md` owns execution tiers (`T0`–`T4`), latency
  budgets, fail-closed CI policy, and the master gate register.
