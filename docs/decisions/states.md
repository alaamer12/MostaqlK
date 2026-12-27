# iwts state — objective: deliver the complete MostaqlK shared Engine, preserved desktop, production-oriented Blazor Admin, verified tests/browser/container evidence, and professional commits

status: running

remaining:

- [x] Repository, requirements, mockup, architecture, and toolchain discovery
- [x] Owner interrogation and architecture decisions
- [x] Full-project implementation plan and ADRs
- [x] Phase 0 baseline and package compatibility
- [x] ADR-0013 canary hardening
- [x] Physical MostaqlK.Engine extraction and desktop project-reference
  migration
- [x] Admin Identity, security, operational persistence, health, and
  configuration
- [x] Admin analytics, DuckDB projection, archive, exports, and analytics jobs
- [x] Admin ingestion, DWRR, lifecycle leases, pipeline jobs, and registry
- [x] Complete Admin UI: 11 routes, 20 charts, states, filters, settings,
  telemetry
- [x] Integrate all Admin services/endpoints/jobs into Program and DI
- [x] Independent review remediation for desktop identity, HTTP
  redirects/cookies, backlog durability, ingestion transitions, login,
  settings/schema, cookie clear, and Hangfire SQLite concurrency
- [x] Finish analytics history/watermark/archive/read-lease remediation and
  verify its tests
- [x] Four orthogonal final sweeps: UI states/resources, platform abstraction,
  Railway readiness, docs accuracy (reports under `.repertoire/agents/`)
- [x] Remediate the cross-source identity defect (ADR-0016, schema step 7) and
  the source cadence/rate/guard defects
- [x] Remediate the Railway first-boot, container, disk-probe and worker-count
  defects
- [x] UI states/interop remediation (prerender failure banner, circuit
  disconnect, live staleness, verified exports) landed by its agent —
  integrated, and extended this wave with the inert-rule, storage-scan,
  audit-append and Index-authorization corrections
- [x] Closing traceability sweep of the brief clause-by-clause
  (`.repertoire/agents/delivery-traceability-auditor.md`) and remediation of
  what it found: live-test selector, timing IANA subtitle, six→four jobs,
  ADR-0009 palette and keyset wording, `SourceId.Default` →
  `LegacyDefaultSource` across 26 sites, shared-model cref
- [x] Requirement interrogation record written
  (`docs/verification/requirement-interrogation.md`) as the artifact for brief
  §2 and DoD item 2
- [x] Windows desktop canary build re-verified on the final tree (0 warnings /
  0 errors)
- [~] Final validation cycle running (`scratch/final-validation.ps1` →
  `dev100-final-chain6.log`): baseline recapture → offline Production-like
  suite → linux-x64 publish → live anonymous Mostaql →
  `quality-gate.ps1 -Build -AdminE2E -AdminE2EProductionLike`. Two earlier
  chains were superseded: one interrupted by the machine sleeping overnight,
  one stopped deliberately once the recaptured `freelancers-mobile` baseline
  showed the unavailable page's state panel starting ~1000px down (i.e. the run
  could only fail on the case just fixed).
- [x] Mobile fold closed for the remaining surfaces: an unavailable page now
  leads with its state panel and an empty result with its empty state, both
  ahead of the scope band on compact layouts only (desktop keeps ADR-0009
  order); Admin project rebuilt clean after the change.
- [ ] Offline browser suite green: 14 passed + 1 intentional live skip, with
  the telemetry/freelancers fold cases closed
- [ ] Live anonymous Mostaql re-run green on this tree (the previous dev100
  attempt failed on the stale label; the claim may not be restated until this
  run passes)
- [ ] `ParserTests` re-banked after the `rpm 6` correction, and the gate step
  count quoted from the recorded `summary.json` rather than from memory
- [ ] Delivery report numbers and "Final gate" section filled from the recorded
  dev100 artifacts, replacing the dev99 figures
- [ ] Completeness-sweeper findings folded in (still running)
- [ ] Linux container build/run and memory/shutdown/persistence validation —
  Docker is not installed and the owner has confirmed it stays out of scope;
  the `linux-x64` publish payload plus the CI `build-linux-container` job
  definition are the substitute evidence, and container *runtime* is reported
  as not executed
- [ ] Railway deployment only if authorized access appears; otherwise
  production-like configuration validation (already the delivered state)
- [ ] Professional atomic commits in repository convention (5 units planned; no
  push). Trap to resolve while staging commit 1: the index holds
  `src/MostaqlK.Engine/Infrastructure/Database/DesignDataSeeder.cs` (blob
  963acd9) as a rename target that no longer exists on disk, while the real
  file is the untracked root `Infrastructure/Database/DesignDataSeeder.cs`.
  Committing naively would ship the Engine copy and lose the desktop file. Fix:
  `git rm --cached` the Engine path, `git add` the root path, then prove with
  `git ls-files` that only the root path is tracked.

decisions:

- ADR-0002 through ADR-0020 are split across the unified `docs/decisions/adr/`
  tree (`core/`, `maui/`, `admin/`, `web/`) and define the active architecture
  and supersessions.
- The `dev` tag identifies a verified build, not an edit: the whole dev100
  audit wave (four orthogonal sweeps plus the remediation they produced) stays
  under 1.0.4.dev100 / build 105 because the tree has never been committed or
  shipped at any intermediate state, and bumping per change would repeatedly
  invalidate the visual baselines that only the final tree can recapture.
  History precedent is the same shape (`fix: dev83 — …`, `fix: dev85 — …` each
  bundle several related repairs). The next user-visible feature batch starts
  at dev101.
- Engine owns platform-neutral domain/source/parser/HTTP/SQLite/pipeline code;
  MAUI owns UI/platform lifecycle; Admin owns
  Identity/web/analytics/scheduling.
- SQLite admin_live.db is authoritative; DuckDB is a rebuildable projection;
  Hangfire is the sole recurring scheduler.
- One administrator, one replica, fresh isolated /data store, dynamic PORT,
  persisted Data Protection keys.
- Desktop version advanced from 1.0.4.dev85/build 90 to 1.0.4.dev100/build 105
  for rebuild-producing changes.
- ADR-0016: `owners` is keyed by the composite `(source_id, owner_id)`, each
  source declares an internal-id window that `SourceRegistry` proves disjoint
  at registration, out-of-window site ids are refused, and Nafezly's
  name-derived owner id is masked into its own window instead of overflowing
  through `Math.Abs`. Owner joins carry `source_id`.
- The Admin derives each source's recurring cron from
  `ISourceDescriptor.MinSafePollIntervalSeconds` and clamps requests-per-minute
  to the descriptor's `MaxRequestsPerMinute`, so a slower or throttling site is
  no longer driven by one global minute tick.
- The Admin awaits schema installation before source readiness starts
  (first-boot `SQLITE_BUSY` race against the outbox's own self-install),
  publishes `linux-x64` framework-dependent, sets `RAILWAY_RUN_UID=1000` so the
  mounted volume belongs to the running user, and gates `UseStaticWebAssets` to
  Development. `docs/deployment/railway.md` lists only what the code reads.
- The mobile fold is a composition rule, not a scaling rule: on compact layouts
  the metric grid renders before the freshness band, the shared scope filters
  collapse into a disclosure that opens only when a scope is active, and each
  page's own filter panel (`AdminPageFilters`) collapses the same way, because
  six economics inputs alone are taller than a 390×844 screen. The browser gate
  now records every fold offender instead of failing on the first.
- Interactive chrome follows the mockup rather than the component library's
  defaults: `.mud-dialog` is styled as the mockup's `.modal-card` (18px radius,
  1px surface border, 28px padding, 640px cap, its shadow) over the mockup
  backdrop color, toasts animate in with `toastIn`, and pressed states use the
  already-declared `--rail-pressed-bg` and `--accent-pressed` tokens that
  previously had no rule.
- The offline E2E fixture states the same per-page status, warnings and
  missing-value cells the real `DashboardQueryService` computes (`partial` for
  overview/lifecycle/scoring, `unavailable` for freelancers), and the browser
  gate asserts chart population against that status. The visual gate compares
  against both the mockup reference and the approved implementation baselines,
  and `tools/admin-e2e.ps1` holds a named mutex because runs share one backend
  port.
- The shared Engine targets plain net10.0, so CurrentPlatform is
  host-initialized once: MAUI selects its real target and Admin selects
  Headless. This fixed the critical Windows-as-Headless regression.
- Hangfire SQLite connections use FullMutex because the provider shares
  connections between distributed-lock heartbeats and schedulers; the default
  NoMutex corrupted fresh databases. Because Railway runs one replica,
  SingleReplicaSQLiteStorage bypasses only the unreliable provider distributed
  lock while retaining the durable queue/recurring schema. Regression tests
  cover FullMutex heartbeat/writes and recurring registration through the
  single-replica storage.
- Source page and attachment redirects are manual, bounded, exact-host,
  public-network validated, and never forward cookies over HTTP or across
  hosts/scheme downgrades. Attachment requests consume the per-source limiter.
- Admin login uses Identity lockout plus a bounded per-IP/account throttle and
  strict same-origin return URLs.
- Interactive privileged operations use IAdminAuditService and fail closed on
  required audit failure; post-mutation audit failures are reported as partial
  outcomes. Background audit failures are critical logs without rollback.
- Live anonymous Mostaql validation passed on an earlier tree (evidence
  `.repertoire/progress/admin-live-runtime-20261130-011949/`): 25 real projects
  and 25 immutable snapshots persisted, the run recorded 25 items processed,
  all 25 detail attempts surfaced INGEST-SESSION-001, and the UI projection
  rendered a populated chart. It must be re-run on the final dev100 tree before
  delivery. Update (admin 1.0.5): Mostaql detail pages are public — budget,
  status, delivery days, owner stats and skills render without cookies — so
  `SourceAccessPolicy` no longer hard-fails enrichment with INGEST-SESSION-001;
  anonymous mode now enriches public fields live. The session cookie remains
  required only for gated content (project attachments resolve to a register
  stub for anonymous visitors), so `NeedsSessionForFullEnrichment` stays true
  and authenticated ingestion is still unexecuted for that slice.
- Engine regression suite passed 73/73 on dev100 including the new source-id
  window and rate-ceiling tests; `apps/maui/tools/DbMigrationTests` reports ALL
  DB MIGRATION CHECKS PASSED including the cross-source owner collision cases.
- Admin operational schema migration is consolidated under
  AdminDatabaseMigrator and one admin_schema_migrations history; Admin
  connections no longer invoke desktop migrations automatically.
- Archive exclusion uses exact verified observation keys rather than date
  ranges, preserving late historical rows.
- Manual analytics maintenance is queued through Hangfire with durable job_runs
  evidence instead of executing inside Blazor circuits.
- The Admin UI downloads exports directly from the authenticated streaming API;
  bulk bytes no longer cross the Blazor circuit. Exports are single-flight: a
  concurrent request is refused with 429 and the browser test waits for the
  gate instead of asserting on a busy moment.
- Admin runtime settings are validated state shared by rate/lifecycle
  consumers; an explicitly configured `Admin:HangfireWorkerCount` now outranks
  the persisted settings value.
- Completed projects transition through PostCloseAudit and CompletionWatcher
  before Day-60 Settled, using the reopen anchor.

uncertainties:

- Docker is not installed and Railway access/connector is absent; container and
  real deployment evidence remain blocked until an alternative or access is
  available. The Railway statements in docs come from reading the code that
  reads those settings, not from a run container.
- No authorized Mostaql credentials are configured; authenticated ingestion
  cannot be claimed.
- Playwright browser download timed out; system Chrome is available and is used
  for real browser E2E instead.
- Data Protection keys are persisted without XML encryption; production volume
  permissions and at-rest encryption remain deployment responsibilities.
- Admin unit/integration/component suites last ran green at 235/235 on dev100
  before the compact-filter-disclosure, interaction-chrome and readiness
  changes; the closing quality-gate run must re-establish that number before it
  is quoted as current.
- The visual gate's approved baselines are regenerated by the chain's first
  step (`-CaptureVisualBaselines`), so any mobile composition change
  invalidates them; a run that compares against baselines captured before the
  change fails by design, not by defect.
- The two E2E runs launched side by side at 16:10 local on Nov 30 produced
  unusable evidence (shared port, cross-run requests); they are superseded, not
  counted.
- The final chain was interrupted by the machine sleeping overnight (Dec 1
  ~16:40 → Dec 2 06:24 local) and resumed with a fresh build and a new evidence
  directory. Any earlier same-day evidence directory whose run did not complete
  is superseded, not counted; each claim in the delivery report must cite the
  artifact from the completed run only.

findings:

- Original-workspace baseline probes were invalid for the canary worktree and
  are preserved as explicitly invalid evidence.
- The vulnerable SQLitePCLRaw 2.1.11 transitive library is overridden with
  3.50.3 in Admin.
- Built-in browser visual viewport was unavailable; project-local Playwright
  plus system Chrome is the active visual path.
- Unchanged Admin observations deduplicate authoritative snapshots by the last
  content hash while last_observed_at records every sighting.
- The completeness sweep was run by the parent after its auditor died in the
  overnight sleep (no report file was ever written). Result: no trivially-true
  assertions in the Admin suite, no `TODO`/placeholder/stub in `src/**`, no
  empty `catch` in the Admin, and the two engine-side swallows are defensible
  where they are — `AssetDownloadService.cs:227` deletes a temp file
  best-effort, and `EnrichmentWorker.cs:145` updates a worker-status tile from
  a detached delay whose store may already be disposed. `CookieVault.razor:95`
  is `async void` but only awaits `InvokeAsync(StateHasChanged)`, so converting
  it is cosmetic and was deliberately not done; the four `async void`
  shell-refresh subscribers each wrap their work in try/catch, which is why
  they can stay.
- Disposition of the UI/resource audit's parked items, now all closed: the
  frozen staleness stamp, the unverified export, the missing circuit-loss
  banner, the prerendered failure bar, the unused `AdminLoadingState.PageKey`,
  the circuit-thread storage scan, the monitor-held audit append and the
  prerendered `inert` rail are fixed and covered by tests. `AdminChartPanel`
  recomputing its handful of in-memory series per render was reviewed and
  deliberately left alone, since caching it would add an invalidation path for
  no measurable gain. The mockup's `.cell-truncate` + `data-tooltip` pattern is
  served by the `.long-value` disclosure over 220 characters instead, which
  keeps long values readable rather than clipped. See
  `.repertoire/agents/ui-states-resource-auditor.md`.

## 2026-12-27 — /ff scale × /fc matrix + ADR-0021 access vessel landed

- `feat/access-vessel` branch delivered both plans end to end: the scale-tier
  `/ff` core (Foundation engine, Runtime shell, Admin 3NF flag authority +
  FlagsApiModule), the full `/fc` matrix (Partial state, ancestor ceiling,
  artifact/flag bindings, degradation profiles, EffectiveSourceCatalog),
  Ring 1–4 test coverage with contract-verified fakes and hostile API tests,
  G1–G10 mechanical gates, 15 flag dossiers with ff_check --drift --strict
  clean, and ops governance docs (monthly audit, kill-switch drills,
  LegacyAliases Step-B hold rule).
- ADR-0021 access vessel + 6-layer config bounds: Dunet unions in
  Foundation, ten Tier-2 brands, six souls, surface envelopes, contributors,
  EffectiveConfigResolver enforcement in SourcePipelineFactory/SourceRuntime,
  admin 3NF entitlement store + AccessApiModule, MAUI AccessGateView /
  ClampProvenanceBadge, Telegram TelegramAccessRenderer, golden matrices and
  contract fakes. quality-gate -Quick 8/8 PASS; ParserTests 1349/0;
  Engine.Tests 641/0; Admin.Tests 383/0; Telegram.Tests 125/0.
- Real defects the rings caught and fixed: missing ff_*/entitlement schema
  modules in AdminDatabaseMigrator, snake_case FlagStatus/FlagMode parse
  bypass, unclamped limiter, fail-open pipeline arm, subject-mismatch souls,
  dishonest IntMin-only catalog bounds, unconsumed CanOverrideFeatureFlags
  capability, LegacyDefaultSource startup crash coupling (CreateNeutral
  fallback), TimeProvider bypass in AccessHttpProblemMapper.
- Deferred by design: LegacyAliases removal (one release cycle + min-version
  hold), DormantFF tombstones (no hard-off flags yet), Upwork parser fidelity
  (pending live capture), ff_audit monthly cadence (operator-run).

## 2026-12-27 — deep-audit reconciliation + residual verification

- 3-agent docs census drove four committed correction waves (`9b178a5`,
  `a779baa`, `c5d6573`): flag-docs safe-default rule, states.md ledger entry,
  units catalogs for the access-vessel surface, configuration-reference
  bound cells, G1–G10 marked active in gates-architecture, FF-004..008 +
  ACC-001..008 registered in error-architecture, 16 dossier plan links
  linkified.
- Doctrine re-audits on post-vessel code: `SharedSourceHttpClient` extracted
  as the single owner of the shared-HttpClient fallback (`75b64cd`);
  `EnvelopeBoundsFor` rebranded to `(PlainInt, PlainInt)` (`b52b655`);
  `TelegramCallbackCodec.Category` rebranded to `NonNegativeInt` (`0e98f70`).
- Residuals verified to ground truth: `ff_check.py --drift --strict` re-run
  clean (0/0, all 15 dossier anchors); `ff_audit.py --age` executed — only
  heuristic false positives; zero `FlagMode.HardOff` flags exist (DormantFF
  vacuous); `git tag --contains` proves the scale tier is in zero tags so
  LegacyAliases Step B stays correctly held; live fetch confirms upwork.com
  returns 403/DataDome so parser fidelity still needs a real browser capture.
- Full `quality-gate.ps1` (16 steps, not -Quick): initial run caught
  IMPORTS-ordering drift → `dotnet format style` fix (`211d6d1`); analyzer
  warnings in new test files cleared (`cab1f57`); final run 16/16 PASS.
  Mobile `net11.0-android` build verified 0/0 under JDK 21.
