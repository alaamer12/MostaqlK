# Test Topology Manifest — Ring Classification

> **Generated-by note:** Manual Phase-1 manifest (decision **D2** — hand-maintained for now;
> a generator is the recommended end-state). Authored 2026-12-12 against
> `docs/testing-architecture.md` §2 (ring definitions) and §6 (lanes).
> **Spec pointer:** `docs/testing-architecture.md` — binding spec; this file is the
> per-file inventory that gate **G1** (ring budget) will scan.
>
> **Verification:** 102 `.cs` files inventoried (bin/obj excluded) — earlier recon said
> 92; the filesystem wins. Per-project: ParserTests 17, Engine.Tests 33, Admin.Tests 30,
> E2E 6, DbMigrationTests 2, CrashPathTests 1, StressTest 1, UITests 12.
>
> **STALE — superseded by `docs/parity/test-ring-manifest.json` (2026-12-19, 144 files).**
> The machine-readable manifest is now the G1 authority; this doc remains the
> human-readable rationale + findings F1–F9. Counts below predate Phase 2/3
> (TestSupport project, contract tests, new gates).

## Summary

| Ring / class | File count | Projects |
|---|---|---|
| R1 Pure Core | 16 | Engine.Tests (15), Admin.Tests (1) |
| R2 Sociable | 19 | Engine.Tests (12), Admin.Tests (7) |
| R3 Port Contract / Edge | 26 | Engine.Tests (4), Admin.Tests (22) |
| R4 Journey | 16 | E2E (4 incl. helpers counted separately below), UITests (10 tests + 2 helpers) |
| GATES (not a ring) | 17 | ParserTests |
| TOOL (console harnesses) | 3 | DbMigrationTests, CrashPathTests, StressTest |
| SUPPORT (fixtures/helpers/stubs, not tests) | 5 | E2E helpers ×3, UITests helpers ×2 — see notes; Engine.Tests `FilePreferencesTestStubs.cs` counted under SUPPORT too (6 total) |

Notes on counting: "R4" above counts only files containing tests/fixtures that execute
journeys; pure helper files (`VisualParity.cs`, `PopulatedAdminFixture.cs`,
`DuckDbParquetReader.cs`, `AppiumSetup.cs`, `Utils/UiDebugger.cs`,
`FilePreferencesTestStubs.cs`) are classified **SUPPORT** in the tables below and are
excluded from ring budgets. `LiveMostaqlTests.cs` is R4 + live-lane.

---

## apps/admin/tools/ParserTests — GATES (17 files)

Not a ring: this console harness scans source and runs fixture contracts. All files are
**GATES**. Several are *behavioral* contracts that execute real parsers/pipelines against
the fixture corpus rather than pure source scans — see Findings F5.

| File | Ring | Coverage | Flags |
|---|---|---|---|
| BrandIconContract.cs | GATES | Per-module brand-artwork contract verification (scan + check API) | F5 behavioral contract |
| BugfreeLayerAndGuardGate.cs | GATES | Bugfree layer direction + guard drift gate | — |
| CapabilityAndLexiconGate.cs | GATES | Source-module capability/lexicon/schema-pointer completeness | — |
| CurrencyPlacementContract.cs | GATES | Currency-marker placement proven on two measured raw strings | F5 behavioral contract |
| EnrichmentQueueContract.cs | GATES | Enrichment queue rewire driven for real (channels + SourceProjectId only) | F5 behavioral contract |
| FeatureFlagGate.cs | GATES | FeatureFlags/ff.config.json/README/caller alignment | — |
| ProfileCrawlContract.cs | GATES | v4 read-path load-bearing rules; enforces test-data-root isolation | F5 behavioral contract |
| Program.cs | GATES | Harness entry point; parser fixture runner (test_analyzer.py counterpart) | — |
| RepoPaths.cs | GATES | Shared repo-layout path constants for all gates | SUPPORT-ish (no checks) |
| RepositoryOwnershipGate.cs | GATES | Core SQLite tables mutated only inside Runtime repositories | — |
| SchemaParityGate.cs | GATES | Structural parity: CoreSchemaModule vs catalog vs admin consumers | — |
| SessionProbeContract.cs | GATES | D10 session-failure rule proven per site on fixture responses | F5 behavioral contract |
| TopologyBoundaryGate.cs | GATES | 5-tier topology + acyclic project/package DAG enforcement | — |
| TypingTiersGate.cs | GATES | /typing tier enforcement + docstring coverage | — |
| V4Completeness.cs | GATES | v4 اكتمال count-over-reference-field-set gates (D62) | — |
| V4ProfileParse.cs | GATES | Mostaql /u/ profile parser vs scrubbed live capture fixtures | F5 behavioral contract |
| VersionContract.cs | GATES | csproj version quadruple + changelog heading agreement | — |
| WafMintContract.cs | GATES | Windows WAF mint invariants (R1.10/D53) | F5 behavioral contract |

## apps/admin/tests/MostaqlK.Engine.Tests — R1 + R2 (+ misplaced R3/GATES/SUPPORT)

§3 assigns this project R1+R2 only. Four files assert persisted rows on real SQLite →
**R3 by the §2 classification rule** and are flagged (F1). `BrandIconContractTests.cs`
is a source-scan gate living in a test project (F4).

| File | Ring | Coverage | Flags |
|---|---|---|---|
| AuthorityBusTests.cs | R2 | InProcessAuthorityBus ordering/timestamps/subscribe semantics | — |
| BacklogPersistenceTests.cs | R3 | Backlog store failure atomicity via SQLite triggers | F1 ring placement |
| BrandIconContractTests.cs | GATES | Runs ParserTests BrandIconContract scan as xUnit | F4 gate-in-tests |
| BugfreeTests.cs | R1 | Bugfree conventions/normalizer/digit-loop pure algorithms (StubTimeProvider) | — |
| CanonicalNormalizerAndDriftTests.cs | R1 | Canonical normalizers, snippet sanitize, drift vocabulary | clock seam ok |
| CapabilityOrchestratorTests.cs | R1 | CapabilityId hierarchy/normalization, feature micro-columns | — |
| ChannelIdentityHostTests.cs | R1 | Channel-suffixed persistent identity names (canary/stable) | — |
| CookieStoreTests.cs | R3 | CookieStore persistence/failure semantics on real SQLite | F1 ring placement |
| EngineCrashReporterSinkTests.cs | R2 | CrashReporter sink install/deliver-once semantics | — |
| EnrichmentNullPreservationTests.cs | R3 | Repository upsert preserves known fields on degraded re-enrichment | F1 ring placement |
| FeatureFlagsTests.cs | R1 | FeatureFlagEvaluator defaults/overrides/env precedence per surface | — |
| FieldDriftLoggerTests.cs | R1 | Field drift lineage logging with MutableTimeProvider | — |
| FilePreferencesDurabilityTests.cs | R2 | FilePreferences failed-write atomicity on temp files | — |
| FilePreferencesRecoveryTests.cs | R2 | Unreadable store blocks writes until readable again | — |
| FilePreferencesTestStubs.cs | SUPPORT | MAUI `IPreferences`/`Preferences` test doubles (boundary mirrors) | F3 fake-debt → TestSupport |
| HardeningTests.cs | R2 | HTTP handler stubs (redirect/UA/permit), headless identity, one SQLite probe | mixed ports ok (unmanaged faked) |
| InteractionLoggerRotationTests.cs | R2 | Interaction log size-bound rotation in temp dir | — |
| LanguageAndMultiscriptStressTests.cs | R1 | LanguagePack normalization across Czech/DE/JP scripts | — |
| LanguageDictionaryTests.cs | R1 | TextNormalization digit scripts, zero-alloc ASCII path | — |
| ParityGateEvaluatorTests.cs | R1 | Parity gate math: coverage/witness thresholds | — |
| ParityMetricsObserverTests.cs | R1 | Parity metrics observer with MutableTimeProvider | — |
| PlatformEnablementConcurrencyTests.cs | R2 | Concurrent disable can't kill last source; SlowSettingsRepository | F3 hand-rolled fake |
| PlatformIdentityTests.cs | R1 | CurrentPlatform headless/init swap semantics | — |
| PollServiceMaintenanceSchedulingTests.cs | R2 | Poll loop not held by maintenance (real SQLite temp) | borderline R3 — asserts scheduling, not rows |
| SchemaModuleTests.cs | R3 | Schema module install/parity on real SQLite temp DB | F1 ring placement (schema=R3 per §2) |
| SourceHttpRequestBoundaryTests.cs | R2 | Per-redirect request permit acquisition (stub handler) | — |
| SourceIdWindowTests.cs | R1 | Disjoint internal ID bands across shipped sources | — |
| SourceRateCeilingTests.cs | R1 | Per-source RPM ceiling/clamp policy | — |
| SourceReadinessRecoveryTests.cs | R2 | Readiness init fault surfaced once, next wait retries | — |
| SourceRedirectTests.cs | R2 | Cross-host redirect rejected pre-second-request, cookie isolation | stub handler ok |
| TypingBrandsTests.cs | R1 | Brand JSON round-trips, LanguageTag validation/fallbacks | — |
| TypingPrimitivesTests.cs | R1 | Plain/NonEmpty/Lowercase string refinement rules | — |
| WorkerPoolRetentionTests.cs | R2 | Worker pool slot retention after reconfigure (real SQLite) | borderline R3 |

## apps/admin/tests/MostaqlK.Admin.Tests — R2 (use cases) + R3 (store/migrations/edge)

| File | Ring | Coverage | Flags |
|---|---|---|---|
| AdminHostSmokeTests.cs | R3 | Production host resolves analytics deps, reports live (WebApplicationFactory) | — |
| AdminSecurityTests.cs | R2 | JsonSettingsRepository round-trip/corruption, options isolation, Hangfire lock serialization, memory governor config | F2 grab-bag: mixes settings repo + options + Hangfire storage + governor in one file |
| AnalyticsMaintenanceDispatchTests.cs | R3 | Manual maintenance durably queued + Hangfire-bound; unsupported op rejected | — |
| AnalyticsPersistenceTests.cs | R3 | Legacy outbox migration lossless, snapshot+outbox rollback, incremental projection | No-String debt (URLs) per §7 |
| AnalyticsTests.cs | R3 | Dashboard/export/projection/watermark/archive contracts on real SQLite+DuckDB (22 tests) | borderline: heavy use-case permutations inside store-level file — acceptable R3, note for G1 band |
| ArchiveLateRowTests.cs | R3 | Late observation in archived month stays visible | — |
| AuditTests.cs | R3 | Privileged/system audit record content + failure surfacing (real SQLite) | — |
| ComponentTests.cs | R3 | bUnit component permutations: nav routes, dashboard states, filters, dialogs, settings editor (21 tests) | F6 component-permutation band undefined in spec; FakeDashboardService/FakeAdminInterop hand-rolled |
| CookieClearTests.cs | R3 | CookieVault clear success/failure via bUnit + StubSecretRepository | F3 hand-rolled fake |
| EngineRuntimeArchitectureTests.cs | R2 | Rate-controller permit/spacing semantics, runtime collection registration | — |
| ExportFaultTests.cs | R3 | CSV/Parquet export caps, cancellation, disk-failure recovery, param dedup (real SQLite fixture) | — |
| HangfireExecutionTests.cs | R3 | Real Hangfire SQLite storage: durable job across worker restart, retry-then-succeed | — |
| HealthTests.cs | R3 | Readiness health checks: missing/empty/corrupt/locked/read-only stores, shutdown | — |
| HostSecurityTests.cs | R3 | Forwarded-headers trusted-proxy configuration | — |
| IngestionTests.cs | R3 | Ingestion store claims/leases/commits/enabled-source behavior on real SQLite (31 tests) | F7 borderline: use-case orchestration asserted via store — §2 rule says R3; consider R2 twin split |
| LoginSecurityTests.cs | R3 | LoginThrottle + return-url policy (pure) AND bUnit login component tests | F2 mixed ring: pure policy + component edge in one file |
| MemoryGovernorTests.cs | R1 | Memory snapshot thresholds/hysteresis math | — |
| MultiSourceLineageTests.cs | R3 | AnalyticsScope validation + store lineage/drift + DuckDB v5 projection across sources | — |
| OcpContractFreezeTests.cs | R2 | OCP contract: synthetic platform registers with zero catalog edits; gate notices | MockPlatformXDescriptor is the sanctioned pattern |
| PageRouteAuthorizationTests.cs | R3 | Reflection: every component route admin-only except sign-in set | — |
| PopulatedDashboardComponentTests.cs | R3 | Populated fixture renders terminal cards/every chart/table across 11 routes | F6 borderline component-vs-fixture-contract; Fake* services hand-rolled (F3) |
| ResourceBoundTests.cs | R2 | DiscoveryQueue bounded under stalled consumers; export/host limit constants | — |
| RuntimeRecoveryTests.cs | R3 | Recovery keeps unbound manual runs queued, fails only stale running runs | — |
| RuntimeSettingsTests.cs | R2 | AdminRuntimeSettings blob → workers/rate/lifecycle policy consumers; P1 floor, jitter bounds | F2 mixed: 11 pure/policy tests + 1 bUnit SettingsEditor test |
| SchemaMigrationTests.cs | R3 | Install idempotent/versioned, failed-migration rollback, newer-schema reject, v4→v5 lossless | explicit R3 per §2 |
| SettingsPersistenceTests.cs | R2 | JsonSettingsRepository atomic-write failure semantics on temp files | — |
| SnapshotFactsTests.cs | R3 | Snapshot trigger captures immutable project/relation facts | — |
| SourceCadenceSchedulingTests.cs | R2 | Recurring cron from source floor, per-source dispatcher pairs, RPM ceiling; MemorySettingsRepository + RecordingRecurringJobManager fakes | F3 hand-rolled fakes |
| StoreRestartTests.cs | R3 | Operational settings + data-protection survive new store instances | — |
| UiDisplayTests.cs | R3 | bUnit display permutations: tokens/contrast, drawer a11y, table sort, status labels, interop (12 tests) | F6 component-permutation band undefined; ScoringProjection/AllowAuthorizationService hand-rolled |

## apps/admin/tests/MostaqlK.E2E — R4 journeys (+ live lane)

| File | Ring | Coverage | Flags |
|---|---|---|---|
| AdminBrowserTests.cs | R4 | Playwright admin journeys: sign-in, all routes desktop+mobile, charts, drawer a11y, exports, filters, maintenance job, pixel/structural visual parity, circuit-loss banner, Hangfire auth | ui lane; sparse-budget candidate per §2 (10 tests) |
| FixtureContractTests.cs | R4 | Static contract: populated fixture JSON covers all routes/cards/series/rows | borderline — not a journey; could be R1/gate; keep in E2E as fixture guard |
| LiveMostaqlTests.cs | R4 (live) | End-to-end anonymous Mostaql ingestion → persistence → projection → UI over real network | F8 see Findings — already `[Trait("Lane","live")]` + `MOSTAQLK_LIVE_INGESTION=1` env gate; spec §6 text is stale |
| DuckDbParquetReader.cs | SUPPORT | DuckDB.NET assembly resolver + parquet row counter for E2E export assertions | — |
| PopulatedAdminFixture.cs | SUPPORT | Route expectation catalog + seed/clear/projection-empty helpers over admin API | — |
| VisualParity.cs | SUPPORT | Visual threshold/structure records + pixel/structural comparison math | — |

## apps/maui/MostaqlK.UITests — R4 (MAUI UI lane, NUnit + WinAppDriver)

| File | Ring | Coverage | Flags |
|---|---|---|---|
| AboutPageTests.cs | R4 | About page navigation/render via AutomationIds | fixed `NavigationSettleDelay` sleeps — flake policy §10 |
| AppLaunchTests.cs | R4 | App launches, window handle present | — |
| AppiumSetup.cs | SUPPORT | SetUpFixture: WinAppDriver process + WindowsDriver bootstrap | — |
| DataSyncTests.cs | R4 | Data sync UI ↔ real app SQLite (`AppPaths.DatabasePath`) assertions | journey w/ DB read — acceptable R4 |
| FeedBackNavigationRegressionTests.cs | R4 | Projects list card-count regression after navigation | — |
| ProjectDetailsPageTests.cs | R4 | Details page nav + interaction-log assertions | `Thread.Sleep(200)` retry — §10 violation |
| ProjectsPageTests.cs | R4 | Projects page rendering + interaction-log assertions | — |
| SettingsPageTests.cs | R4 | Settings page nav/save via AutomationIds | — |
| SidebarNavigationTests.cs | R4 | Sidebar nav across all destinations, flyout, notifications | — |
| SidebarPersistenceTests.cs | R4 | Sidebar stat persists across navigation | inherits AppiumSetup (unusual but works) |
| UiDebuggerTests.cs | R4 | WaitAndFind failure dumps page source + informative exception | meta-test of the debug helper |
| Utils/UiDebugger.cs | SUPPORT | WaitAndFind/WaitAndClick/PageSource-dump helpers | — |

## TOOL — console harnesses (not xUnit rings)

| File | Class | Coverage | Ring-equivalent served |
|---|---|---|---|
| apps/maui/tools/DbMigrationTests/Program.cs | TOOL | Real-DB-copy upgrade verification + schema-version checks on SQLite | R3 (migration verification) |
| apps/maui/tools/DbMigrationTests/AppPathsShim.cs | SUPPORT | Empty `AppPaths` shim for headless tool TFM | — |
| apps/maui/tools/CrashPathTests/Program.cs | TOOL | Crash-path checks: store reopen, lease recovery, corruption handling | R3-equivalent (persistence crash semantics) |
| apps/admin/tools/StressTest/Program.cs | TOOL | Fixture-corpus parser stress: listing rows, detail parses, anomaly histogram; `--live` mode reaches real sites | R1-equivalent bulk (parser correctness at scale); live mode → live lane per §6 |

---

## Findings

- **F1 — R3 tests living in Engine.Tests (ring-placement violation of §3).**
  `BacklogPersistenceTests.cs`, `CookieStoreTests.cs`,
  `EnrichmentNullPreservationTests.cs`, `SchemaModuleTests.cs` construct
  `SqliteConnectionFactory` + repositories and assert persisted rows → R3 per §2 rule,
  but §3 gives Engine.Tests only R1+R2. Options: move to Admin.Tests, or amend §3 to
  allow an R3 band in Engine.Tests for store-adjacent files. Phase-1 decision needed.
- **F2 — Mixed-ring files.**
  - `LoginSecurityTests.cs`: 7 pure policy tests (throttle, return-url) + 2 bUnit
    component tests → split R1/R3 or declare dominant ring.
  - `RuntimeSettingsTests.cs`: 11 policy tests + 1 bUnit `SettingsEditor` test.
  - `AdminSecurityTests.cs`: grab-bag spanning settings repo, options, Hangfire
    storage serialization, memory governor — consider splitting by subject.
- **F3 — Hand-rolled fakes that should move to `MostaqlK.TestSupport` (Phase 2, D1).**
  `SlowSettingsRepository`/`MemorySettingsRepository`/`RecordingRecurringJobManager`/
  `RecordingDispatcher` (PlatformEnablementConcurrencyTests, SourceCadenceSchedulingTests,
  RuntimeSettingsTests), `StubSecretRepository` (CookieClearTests),
  `FakeDashboardService`/`FakeExportService`/`FakePipelineCoordinator`/`FakeAuditService`/
  `FakeSettingsRepository` (PopulatedDashboardComponentTests), `FakeDashboardService`/
  `FakeAdminInterop` (ComponentTests), `ScoringProjection`/`AllowAuthorizationService`
  (UiDisplayTests), `StubTimeProvider`/`MutableTimeProvider` copies in BugfreeTests,
  CanonicalNormalizerAndDriftTests, FieldDriftLoggerTests, ParityMetricsObserverTests,
  AnalyticsTests, MultiSourceLineageTests, UiDisplayTests → all collapse to one
  `StubClock`/`TimeProvider` fake.
- **F4 — Gate executing inside a test project.** `BrandIconContractTests.cs` (Engine.Tests)
  invokes the ParserTests source-scan as xUnit. Either relocate to ParserTests or accept
  it as the documented exception; today it double-counts the gate.
- **F5 — ParserTests is not purely a source scanner.** `CurrencyPlacementContract`,
  `EnrichmentQueueContract`, `ProfileCrawlContract`, `SessionProbeContract`,
  `V4ProfileParse`, `WafMintContract`, `BrandIconContract` execute real code against the
  fixture corpus inside the gates harness. Spec §2 says "it scans source; it does not
  test behavior" — these are behavioral contracts. Recommend spec amendment: ParserTests
  = gates *and* fixture-contract harness; they remain outside the rings but should be
  named in G1's scan scope.
- **F6 — Component-test band undefined.** `ComponentTests` (21), `UiDisplayTests` (12),
  `PopulatedDashboardComponentTests` (2), `CookieClearTests` (2), plus bUnit usage in
  `LoginSecurityTests`/`RuntimeSettingsTests` are Blazor component tests. §2 R3 covers
  only "auth/parse/status mapping" edge tests; pure UI-permutation component tests have
  no declared ring. Proposal: treat bUnit component tests as **R3-edge** with their own
  G1 sub-band, or create a "component" class between R2 and R3. `ComponentTests`'s
  business-permutation density (filter re-invocation, dialog flows) is the closest
  thing to the §2 "misplaced permutations" example — but there is no R2 Blazor host to
  move them to, so relocation is impossible without new infrastructure; document as
  accepted edge debt.
- **F7 — Borderline R2/R3 store-behavior files.** `IngestionTests` (31 tests, real
  SQLite store), `AnalyticsTests` (22), `MultiSourceLineageTests`, `PollServiceMaintenanceSchedulingTests`,
  `WorkerPoolRetentionTests` sit on the R2/R3 boundary. Classified R3 where persisted
  rows are asserted, R2 where orchestration/scheduling is the subject. G1 bands must
  tolerate this judgment — recommend the manifest (this file) be the authority.
- **F8 — Live-lane: spec text is stale, code is compliant.** `LiveMostaqlTests.cs`
  already carries `[Trait("Lane","live")]` and skips unless `MOSTAQLK_LIVE_INGESTION=1`
  (lines 9–21), satisfying §6's "trait it live-lane" alternative — yet §6 still says it
  "currently violates this." Update §6/D4: resolved by trait, relocation optional.
  `StressTest --live` likewise needs the same trait/lane documentation.
- **F9 — Flake-policy violations in UITests.** Fixed `NavigationSettleDelay` sleeps
  (AboutPageTests, SettingsPageTests, SidebarNavigationTests, etc.) and
  `Thread.Sleep(200)` retry loop (ProjectDetailsPageTests.cs ~line 20) violate §10's
  no-sleep rule; WinAppDriver has no clock seam, so quarantine/trait or poll-based waits
  are the fix.
- **F10 — E2E helpers are fine but FixtureContractTests is not a journey.** It statically
  validates fixture JSON — arguably belongs in GATES or R1. Keeping it in E2E is
  defensible (fixture guard co-located with consumers); flag for spec clarity.

## Ring budget proposal (for gate G1)

Per-project file-count bands, sized to current manifest ±~30% headroom. SUPPORT files
excluded; GATES/TOOL tracked separately.

| Project | Ring | Current | Proposed band | Rationale |
|---|---|---|---|---|
| Engine.Tests | R1 | 15 | 12–20 | pure domain grows with capabilities |
| Engine.Tests | R2 | 12 | 9–17 | orchestration + port-fake tests |
| Engine.Tests | R3 | 4 | 0–6 | only if F1 resolved by allowing R3 here; else 0 after move |
| Engine.Tests | GATES/SUPPORT | 2 | ≤2 | BrandIconContractTests decision pending |
| Admin.Tests | R1 | 1 | 0–4 | occasional pure policy (e.g. MemoryGovernor) |
| Admin.Tests | R2 | 7 | 5–12 | use-case orchestration |
| Admin.Tests | R3 | 22 | 16–30 | store/migration/edge is this project's core |
| Admin.Tests | component-edge (F6) | ~5 files' worth | counted inside R3 until spec rules | if component band created: 3–8 |
| E2E | R4 | 4 (3 journeys+fixture+live) | 4–8 | §2 sparse budget: 3–5 journeys/surface |
| E2E | live-lane | 1 | ≤2 | opt-in only |
| UITests | R4 | 10 | 8–14 | MAUI UI lane, own budget |
| ParserTests | GATES | 17 | 15–25 | gate count grows with drift rules |
| Tools | TOOL | 3 (+1 shim) | ≤5 | harnesses, not rings |

G1 enforcement note: bands above count **files**, not `[Fact]`s — `IngestionTests`'s 31
tests count once. Ratchet direction: bands may only shrink after a deliberate manifest
update (same convention as G2's baseline).
