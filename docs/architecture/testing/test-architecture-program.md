# Test Architecture Program — Master Plan

> Working program document. Each phase below is executed as its own plan →
> research → implementation cycle. Phase 0 produces
> `docs/architecture/testing/testing-architecture.md`
> (the binding spec); later phases implement against it.
> Doctrines: `/clean-arch-testing` (4-ring portfolio), `/architecture` testing
> pillar (fixtures/generators/No-String Rule/conformance tests), `/bugfree`
> (rules without gates are preferences).

## Status snapshot — resume here (2026-12-19)

**Done:** Phase 0 spec · **Phase 1 ✅** (ring classification + E2E xunit.v3 +
G1/G5 gates) · **Phase 2 ✅** (`MostaqlK.TestSupport`: `TestDatabase`,
`StubClock`, `ProjectGenerator`, `EnrichmentDetailsGenerator`,
`WorkItemGenerator`+seeder, `SourceFixture`, canonical `Fakes/`; ~35 private
fakes deleted; G2 No-String ratchet — baseline 101 literals/20 files; DB
isolation audit + `DatabaseIsolationGate`) · **Phase 3 ✅**
(`FakeSourceEnrichment`/`FakeSourceDiscovery` canonical fakes +
`SourcePortContractTests` shared contract suite vs real enrichments/discovery
on fixture HTML, offline via stub transport; live-lane variants gated on
`MOSTAQLK_LIVE_INGESTION`; `FakeEnrichment`/`FakeDiscovery`/`StubDiscovery`/
`StubEnrichment`/`EmptyDiscovery` migrated) · **Phase 4 ✅** Enrich-Now seam
(schema v7 `priority`, `RequestEnrichmentAsync`,
`IPipelineCoordinator` surface, instrument `--enqueue-live`,
`EnrichmentRequestTests` 9/9; ADR `docs/decisions/enrichment-request-seam.md`;
admin 1.0.11) · **Phase 5 ✅** all gates live — G1 `RingBudgetGate` +
machine-readable `docs/architecture/testing/test-ring-manifest.json` (144
files), G2
`TestDataLiteralGate`, G3 `MockFreeCoreGate`, G4 `FakeDriftGate`, G5
`LiveLaneGate`, G6 `tools/test_harness.py` vendored + wired into
`.githooks/pre-commit` (`audit-diff` PASS on working diff).

**Verified green (2026-12-19):** ParserTests 1205 · Admin.Tests 266+3
live-skipped · Engine.Tests 279 · literal baseline burned 101→16 ·
OrphanFakeGate G4b live · audit wave 2 landed (seeders, polling, clock
seams, python SSOT).

**Remaining:** Phase 6 burn-down continues (clock seam opportunistic) +
deferred items:

1. **Phase 6 burn-down** — literal baseline ratchets down as tests adopt
   generators; opportunistic `Func<UtcTimestamp>` clock adoption (D5).
2. **Deferred items (documented, not forgotten):**
   - Operator UI "Enrich now" button — needs a projects admin surface carrying
     `source_id`+`site_project_id` (ADR §Consequences).
   - UITests flake fixes (topology F9: fixed-sleep violations) + MAUI UI
     automation stack is unmaintained (WinAppDriver dead; FlaUI 6 candidate —
     `docs/analysis/dotnet-testing-tools-2026.md`). New violations are now
     blocked by the G6b `check` ratchet; the 36 legacy fingerprints (incl.
     these sleeps) are frozen in `.test-arch-baseline.json`.
   - ~~bUnit component tests ring classification (topology F6)~~ — RESOLVED:
     manifest classifies `ComponentTests`/`PopulatedDashboardComponentTests`/
     `UiDisplayTests` as R3.
   - `test_harness.py lock`/`verify-lock` (cryptographic test-hash freeze) —
     available but NOT enabled: it would break the normal edit-test loop on
     every test change; revisit if reward-hacking incidents appear.
   - `LiveMostaqlTests` already traited `Lane=live` (F8 resolved).
   - Clock seam: opportunistic `Func<UtcTimestamp>` adoption (D5 ruling).

**Rule for resuming:** read `docs/architecture/testing/testing-architecture.md`
(binding spec) +
this file + `docs/architecture/testing/test-ring-manifest.json` (file→ring
manifest) before touching
test infrastructure; check off items here as they land.

## Measured baseline (2026-12-12, `test_harness.py map`)

- 985 source files, 92 test files across 7 test projects/tools.
- Ring distribution: R1=10, R2=0, R3=0, R4=7, unclassified=75.
- Testing APIs: 0 · Builders: 0 · In-memory fakes: 0 · Contract suites: 3.
- Structural-mirror ratio: 18% (17/92).

## Test projects inventory

| Project                   | Path                                     | Role today                                                   |
| ------------------------- | ---------------------------------------- | ------------------------------------------------------------ |
| ParserTests               | `apps/admin/tools/ParserTests`           | 1188 source-scan invariant gates (gates, not behavior tests) |
| Engine.Tests              | `apps/admin/tests/MostaqlK.Engine.Tests` | 279 — domain/repo behavior (R1/R2 de facto)                  |
| Admin.Tests               | `apps/admin/tests/MostaqlK.Admin.Tests`  | 247 — mixed R2/R3/journey in one suite                       |
| MostaqlK.E2E              | `apps/admin/tests/MostaqlK.E2E`          | fixture contract + host smoke                                |
| DbMigrationTests          | `apps/desktop/tools/DbMigrationTests`    | schema migration verification                                |
| CrashPathTests            | `apps/desktop/tools/CrashPathTests`      | crash-path invariants                                        |
| UITests                   | `apps/desktop/MostaqlK.UITests`          | MAUI UI tests (own world — deferred?)                        |
| StressTest                | `apps/admin/tools/StressTest`            | ad-hoc stress harness                                        |
| `.debugging/instruments/` | repo root                                | live opt-in instruments (nafezly-enrichment-e2e)             |

## Phases

### Phase 0 — Recon & binding spec ✅ DONE 2026-12-12

Produce `docs/architecture/testing/testing-architecture.md` from evidence, not
defaults:

- [x] 0.1 Codebase recon (subagent): classify all 92 test files into rings;
      inventory helpers/fixtures/mocks per suite; find every inline
      world-builder.
- [x] 0.2 Seam recon (subagent): map ports/interfaces tests must fake
      (`ISourceEnrichment`, HTTP handlers, clock, settings), DI composition
      roots, existing test doubles.
- [x] 0.3 External research (subagent, web): current best practice for
      Clean-Architecture test boundaries in .NET — Khorikov ports/adapters,
      Testcontainers-lite for SQLite, contract-test fakes, PBT/mutation tooling
      for C# (FsCheck, Stryker.NET), Uncle Bob Ch. 28/23.
- [x] 0.4 Synthesize: ring→project map, directory/naming contract, fixture
      lifecycle, generator registry, suite profiles/lanes, flake policy,
      conformance tests, open decisions. →
      `docs/architecture/testing/testing-architecture.md`
- [x] 0.5 Tooling research: full .NET testing-tools landscape survey +
      focused time-faking/UI-automation pass →
      `docs/analysis/dotnet-testing-tools-2026.md` (verdict table mapped to
      actual csproj state).

**Phase 0 output:** `docs/architecture/testing/testing-architecture.md`
(binding spec; owner
approved all D1–D6 recommendations on 2026-12-19 — see spec §11).

### Phase 1 — Ring classification & topology doc ✅ DONE 2026-12-19

- [x] `docs/parity/test-topology.md` generated (102 files classified;
      findings F1–F9 recorded — F1/F5/F8 resolved via spec amendments).
- [x] E2E project migrated xunit 2.9.3 → xunit.v3 4.0.3 (MTP mode, mirrors
      siblings; live trait confirmed).
- [x] Gate G1 ring-budget ParserTests scan — DONE (`RingBudgetGate` +
      `test-ring-manifest.json`).
- [x] Gate G5 live-lane literal scan — DONE (`LiveLaneGate`).

### Phase 2 — Testing API & generators ✅ DONE 2026-12-19

- [x] `MostaqlK.TestSupport` project created: `TestDatabase` (real schema
      modules, Core/Admin presets), `StubClock` (official FakeTimeProvider
      11.0.1), `ProjectGenerator`, `SourceFixture`; referenced by
      Engine.Tests + Admin.Tests; builds clean.
- [x] `WorkItemGenerator` + `AdminWorkItemSeeder` (PRAGMA-probed `priority`
      column; auto-seeds `admin_project_state`, documents the
      `projects` FK precondition).
- [x] `EnrichmentDetailsGenerator` special states
  (Failed/EnrichedMissingBudget/
      EnrichedMissingOwner/WithBidders/WithSkills/WithProvenance).
- [x] Fake consolidation (F3): 6 canonical fakes in `TestSupport/Fakes`
      (`MemorySettingsRepository` + optional read-delay,
      `RecordingAuditService`,
      `InMemorySecretRepository`, `MutableTimeProvider`,
      `FakePipelineCoordinator`,
      `FakeDashboardService`, `FakeExportService`); ~35 private duplicates
      deleted
      across 20 test files; deliberate keeps documented (single-copy fakes,
      `ThrowingSettingsRepository`, divergent `RecordingDispatcher` APIs).
- [x] No-String-Rule gate: `TestDataLiteralGate` (ParserTests) — per-file
      URL/email literal ratchet, baseline 101 literals/20 files measured
      2026-12-19; TestSupport is the sanctioned literal home; shrink-only.
- [x] DB isolation audit + `DatabaseIsolationGate` (ParserTests): file-backed
      temp DBs confirmed correct (in-memory rejected — pooling/WAL
      fidelity); 8 latent leaks fixed (7 `AdminOptions` without `DataRoot`,
      4 CWD-relative `test-data` paths); gate bans `.data` literals,
      `DataRoot`-less options, and relative `GetFullPath` in test/tool code.

### Phase 3 — Contract-verified fakes ✅ DONE 2026-12-19

- [x] `FakeSourceEnrichment` + `FakeSourceDiscovery` canonical fakes in
      `TestSupport/Fakes` (scriptable `Handler` delegates defaulting to
      `EnrichmentDetailsGenerator.Enriched` / `ProjectGenerator.Summary`).
- [x] `SourcePortContractTests` (Admin.Tests, Ring-3): shared assert helpers
      run the same contract against fakes AND real `NafezlyEnrichment`,
      `MostaqlEnrichment`, `NafezlyDiscovery` over fixture HTML with only the
      socket stubbed — plus drift-guard tests proving the checker fails on
      contract violations. `MostaqlDiscovery` exempted (no listing fixture;
      live lane covers it).
- [x] Private copies migrated: `IngestionTests`
  `FakeEnrichment`/`FakeDiscovery`,
      `BacklogPersistenceTests.StubDiscovery`, `HardeningTests.StubEnrichment`,
      `PollServiceMaintenanceSchedulingTests.EmptyDiscovery`.
- [x] Live-lane contract variants (`MOSTAQLK_LIVE_INGESTION=1`, 3 tests
      skipped by default).
- [x] HTTP fakes stay at the unmanaged port only (stub `HttpMessageHandler`);
      rule enforced going forward by G4 `FakeDriftGate` (fake ⇒ contract
      suite pair, justified exemptions only).

### Phase 4 — Enrich-Now seam (first consumer, test-first) ✅ DONE

- [x] Conformance tests landed with the seam (Ring-3, real migrated SQLite):
      `EnrichmentRequestTests` — 9 tests covering schema v7 column, expedited
      claim order vs. overdue score, no-downgrade (`MAX`), in-flight
      `AlreadyRunning` lease preservation, `ProjectUnknown` no-write,
      priority reset on terminal failure / preserved on retryable / reset on
      successful `CommitAsync`.
- [x] Schema v7 `priority` column (`IngestionSchema.V7MigrationSql` +
      `BootstrapSchemaSql`; `SchemaSql` kept frozen at v2 shape — caught by
      `SchemaMigrationTests` legacy-replay) + `RequestEnrichmentAsync` port +
      `WorkPriority`/`EnrichmentRequestOutcome` in `IngestionModels` +
      `IPipelineCoordinator.RequestProjectEnrichmentAsync` (enablement → store
      → `signal.Pulse()` → `enrichment.request` audit).
- [x] Claim ordering: `priority DESC` before overdue-score in `ClaimNextAsync`
      (intra-lane only; DWRR/rate budgets untouched).
- [x] Live lane: instrument `--enqueue-live <adminDb> <projectId> [source]`
      drives the real store port against `admin_live.db` and polls to
      `Enriched` — manual `due_at_utc` surgery retired.
- [ ] Follow-up (not blocking): operator UI button — needs a projects surface
      carrying `source_id`+`site_project_id`; the generic inspect dialog only
      exists on the Scoring analytics page today.

### Phase 5 — Gates (ParserTests family + hooks) ✅ DONE 2026-12-19

- [x] Ring-budget gate (per-project ring counts, floors+ceilings) — G1
      (`RingBudgetGate` + machine-readable
      `docs/architecture/testing/test-ring-manifest.json`,
      144 files; stale-manifest detection included).
- [x] No-String-Rule scan (ratcheted baseline) — `TestDataLiteralGate`.
- [x] DB-isolation scan — `DatabaseIsolationGate`.
- [x] Mock-of-owned-type scan for R1/R2 files — G3 (`MockFreeCoreGate`,
      per-file ratchet baselines for pre-existing shared-clock refs).
- [x] Fake-drift gate (fake ⇒ contract suite pair) — G4 (`FakeDriftGate`,
      justified `Exempt` ledger).
- [x] Live-lane exclusion from default test runs — G5 (`LiveLaneGate`,
      host-literal scan; inert test-data literals exempted per-file).
- [x] `test_harness.py audit-diff` in pre-commit hook (opt-in hooksPath) —
      G6: harness vendored to `tools/test_harness.py` (Windows UTF-8 decode
      fix applied); `.githooks/pre-commit` runs it when python is on PATH;
      verified PASS on the full working diff 2026-12-19.
- [x] `test_harness.py check` ratchet wired into the same hook —
      `--changed-only --baseline .test-arch-baseline.json` blocks NEW
      boundary/hygiene violations (empty catches, nondeterministic sleeps,
      prod→test imports) while 36 legacy fingerprints stay frozen;
      burn-down = fix + `--write-baseline`.

### Phase 6 — Migration & burn-down 🔄 CONTINUOUS

- [x] Literal burn-down wave 1 (2026-12-19): **101 → 16 literals**. New
      generators `UrlFixtureGenerator`, `InertUrlGenerator`,
      `AccountGenerator`; 18 test files migrated; baselines lowered in
      `TestDataLiteralGate` (only kept-subject literals remain: 8 malformed
      brand-rejection inputs in `TypingBrandsTests`, 4 attack/config
      InlineData constants in `LoginSecurityTests`, 4 E2E env-var defaults).
- [x] **Full-program audit (2026-12-19, 3 parallel audits + skill re-read):**
      - Schema SSOT: CLEAN — `TestDatabase`/`SchemaFixture` use production
        schema modules; no current-schema DDL duplicated in tests; raw
        INSERT column-lists are loud-fail (rename breaks loudly). One real
        gap: `seed_populated_admin.py` (Python, 9+ tables) — column constants
        extraction in flight.
      - Fakes: G4 blind spot found — 4 project-owned private doubles
        (`FakeProjection`, `RecordingDispatcher`×2, `RecordingGate`) escaped
        contract policy → **`OrphanFakeGate` (G4b) created**: every private
        test double must be ledger-registered (unmanaged-boundary /
        contract-shell / contract-gap). 7 contract-gap ports documented
        (settings/secrets/audit/HTTP-policy/cookie-store/dispatcher/dashboard
        shells — recording shells whose contract is the interface; real-path
        coverage exists for each).
      - Literals beyond URL/email (~150 seed literals: status strings,
        dates, magic IDs, JSON) + 14 inline `ProjectSummary`/`Details`
        bypassing `ProjectGenerator` + missing Snapshot/state seeders →
        burn-down wave 2 in flight (3 agents).
      - Clock seam quantified: 13 production files with direct
        `UtcTimestamp.Now()`/`DateTime.UtcNow` → systematic adoption in
        flight (optional-param pattern, zero behavior change).
      - 6 remaining test sleep-polls → `PollUntilAsync` helper migration.
- [x] Burn-down wave 2 (2026-12-19): `Polling.PollUntilAsync` created; all 5
      sleep-poll sites converted (one fully de-flaked via TCS gate);
      `SnapshotSeeder`/`ProjectStateSeeder`/`ProjectRelationsSeeder` added and
      ~50 hand-written INSERT sites migrated; `seed_populated_admin.py`
      column lists centralized into `COLUMNS` dict (verified byte-identical
      seed output vs HEAD); clock seam adopted across runtime+sources+admin
      (ctor/method optional `TimeProvider?`/`Func<UtcTimestamp>?` params,
      zero behavior change).
- [ ] Clock-seam remainder (D5 continued): `AdminIngestionStore` (~15
      `DateTimeOffset.UtcNow`), `SourceRuntime`, `TokenBucketRateLimiter`,
      `WorkerTelemetry`, `NotificationGrouper`, `InProcessAuthorityBus`,
      `DwrrScheduler`, `AnalyticsJobs`, `PipelineJobs`,
      `EnrichmentBacklogHealthCheck`, `E2EFixtureDashboardQueryService`,
      capabilities `ISourceProfileRead`/`Performer`/`ArabicRelativeTime`/
      `LastScanText`; parser interface threading (`IListingStrategy`/
      `IDetailStrategy` don't carry clock yet — invasive, deferred).
- [ ] ~150 non-URL/email seed literals (status strings, dates, magic IDs,
      JSON blobs) — documented debt; brand-ID literals (`SiteProjectId.From`)
      assessed as acceptable typed inputs, SQL-embedded magic IDs are the
      real residual.
- [x] **Deep audit wave 2 (2026-12-19, 4 parallel audits):**
      - Clock-seam refactor verified SAFE (12/12 files, DI resolves
        `TimeProvider.System`, zero behavior change); `AdminIngestionStore`
        priority logic edge cases verified correct.
      - Infra audit: apps/web isolation/secrets EXCELLENT; no real
        credentials anywhere; `.test-arch-baseline.json` intentionally
        tracked (ratchet state — do NOT gitignore).
      - Docs audit: 6 stale claims fixed (SettingsKeys location in
        reference/sync-blocks.md, `DatabaseIsolationGate` name ×2, manifest
        count
        144, OrphanFakeGate in AGENTS.md, TestSupport in admin README).
      - Skill-compliance audit: Testing-API isolation CLEAN (zero prod→
        TestSupport refs, no IVT tricks); found 4 Blazor view-logic
        extractions (DashboardPage/SettingsEditor) + ZERO PBT coverage.
- [x] **PBT (Zone 3) landed:** CsCheck 5.0.2 pinned in Engine.Tests;
      `SlugGeneratorPropertyTests` (4 properties: totality/charset,
      determinism, ASCII idempotence, punctuation-only rejection —
      discovered the real `%XX` UTF-8 slug contract, not `[a-z0-9-]`) and
      `CanonicalNormalizerPropertyTests` (4 properties: budget ordering,
      default/explicit currency, unicode-digit metamorphic equivalence).
      Registered R1 in the ring manifest. Next candidates if wanted:
      DwrrScheduler > Jitter > LifecyclePolicy.
- [x] **Blazor humble-object extractions landed:** `DashboardPageHelpers.cs`
      (`DashboardSourceParameter.Parse`, `DashboardUrlBuilder.QueryValues` +
      `IsDefaultFilter`, `InsightRouteResolver.Resolve`) — pure statics,
      verbatim semantics, 21 unit tests in `DashboardPageHelpersTests` (R1).
      `SettingsEditor` needed nothing (`AdminRuntimeSettings.Validate` was
      already a pure model method).
- [ ] Clock-seam remainder noted above + factory wiring
      (`SourcePipelineFactory`/`CookieStoreProvider` construct with
      defaults — seam exists per-class, not yet threaded through factories).
- [x] **`ExportFaultTests` flake root-caused and fixed (2026-12-19):**
      `Cancellation_after_the_first_exported_row...` raced — `FirstRow`
      fired *before* `consume`, so the 2-row export could legitimately
      complete before `Assert.False(request.IsCompleted)` ran. Fix:
      `FaultProjection.RowGate` TCS now blocks inside the consume wrapper
      until released (or canceled), making mid-stream cancellation
      deterministic; recovery exports release it explicitly. Verified
      9/9 × 3 consecutive runs.
- [ ] Opportunistic generator adoption continues; literal baseline is now a
      hard floor of 16 — any new literal anywhere fails the gate.
- [ ] Clock seam (`Func<UtcTimestamp>` / `TimeProvider`) adoption —
      opportunistic per D5 ruling.
- [ ] Commits + version bumps + CHANGELOG per repo rules — deferred until
      owner requests a commit (standing rule: no commits without request).

## Standing rules

- No commits without explicit owner request.
- Live/network tests are opt-in lanes, never default CI.
- Every new binding rule ships with its conformance test or it is a preference.
- Subagent research outputs land in this file's appendix or `docs/analysis/`.

---

## Appendix A — Phase 0 research findings (condensed)

### Recon: test topology (subagent, 2026-12-12)

- ParserTests: ~180 source-scan checks, zero mocks, console harness — gates
  layer.
- Engine.Tests: 186 tests; heavy hand-rolled fakes (StubTimeProvider,
  FakeSettingsRepository, FakeHttpClient, FakeEnrichment,
  FakeCookieJarProvider,
  FakePreferences, FakeLanguagePack). No Moq/NSubstitute anywhere in repo.
- Admin.Tests: 186 tests; fixture-per-file pattern — IngestionFixture wires
  15+ deps (Store, Processor, FakeEnrichment×2, FakeDiscovery[], Settings,
  Enablement, Runtimes, Access, Signal, Jobs, Audit, Coordinator).
  SchemaFixture/AnalyticsFixture/RuntimeFixture similar. WebApplicationFactory
  used only for host/security/health edge tests.
- E2E: 14 tests — Playwright journeys + FixtureContractTests + live Mostaql
  test.
- DbMigrationTests/CrashPathTests: console harnesses, temp SQLite/temp files.
- UITests: NUnit + WinAppDriver, ~30 tests, own lane.
- ~50–70 hardcoded domain literals across test bodies (emails, URLs, statuses).
- No Testing API, no builders, no shared fakes — every file builds its own
  world.

### Recon: ports & seams (subagent, 2026-12-12)

- ~30 port interfaces mapped (repositories, ISourceEnrichment/Discovery,
  ISettingsRepository, IHttpClientPolicyFactory, ICookieStoreProvider,
  ISecretProtector, ILanguagePack, IPlatformDescriptor, admin services).
- AdminIngestionStore/IngestionProcessor: mostly concrete ctor deps —
  secondary ctors + real SQLite is the current (working) test path.
- PURE & directly testable: DwrrScheduler, IngestionWorkSignal,
  HttpFailureClassifier/Policy, LifecyclePolicy, all parsers, brands.
- IO-bound needing doubles: SourceAccessPolicy (cookie store, readiness,
  store), HTTP layer, notifications.
- Clock: NO injectable seam except `SourceFeedStore(Func<UtcTimestamp>? clock)`
  — the existing house pattern to generalize. 50+ direct `UtcTimestamp.Now()`
  / `DateTimeOffset.UtcNow` call sites.

### External research (subagent, web, 2026-12)

- xUnit remains standard (v3 current); repo already on xUnit — stay.
- Moq/NSubstitute/FakeItEasy all viable; repo's hand-rolled fakes are
  equivalent — formalize them into TestSupport instead of adopting a mock lib.
- SQLite: temp-file-per-test is the recommended pattern (Testcontainers
  overkill); `:memory:` only for schema verification; WAL for live app DB.
- Contract tests for fakes: shared base suite run against fake AND real impl —
  matches repo's existing contract-suite pattern; Pact overkill internally.
- PBT: FsCheck 3.6 / CsCheck 5.0 both active — candidate for parser/brand
  invariants later, not Phase 2.
- Mutation: Stryker.NET 5.2 + MTP runner — weekly/on-demand lane, not per-PR.
- Flaky policy (Google/Fuchsia): detect → track → remove → fix; quarantine
  with owner+expiry — adopted into §10.
- 2025-26 note: component/integration tests are the sweet spot for modular
  monoliths — validates the R2/R3 emphasis over E2E.
