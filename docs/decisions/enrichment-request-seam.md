# Decision record — Expedited Enrichment Request Seam (work-item priority)

- date: 2026-12-19 · commit: pending · app-version: admin 1.0.11
- decided by: test-architecture program Phase 4
  (`docs/architecture/testing/test-architecture-program.md`) · status: active ·
  supersedes / superseded by: none

## Decision

Per-project "enrich now" is a first-class queue concept, not a scheduler hack:
`admin_work_items.priority` (`WorkPriority.Normal=0` / `Expedited=1`,
`admin.ingestion` schema v7) ordered **intra-lane** ahead of the overdue score
in `AdminIngestionStore.ClaimNextAsync`. The single writer of expedited state
is the new port `AdminIngestionStore.RequestEnrichmentAsync`; the in-process
surface is `IPipelineCoordinator.RequestProjectEnrichmentAsync` (enablement →
store → `IngestionWorkSignal.Pulse` → `enrichment.request` audit row). Live
verification goes through the instrument's `--enqueue-live` mode against a
real `admin_live.db`.

### Context

- **Question:** How does an operator or test instrument ask for one specific
  project's enrichment to run ahead of the queue — without bypassing the
  pipeline's safety model?
- The only expressible "now" was hand-editing `due_at_utc` in
  `admin_work_items` (performed live for project 60254). That hack had three
  real defects: it silently cancelled any later auto-upsert's ordering intent,
  it could stomp a live lease, and it left no audit trail — exactly the class
  of gap `docs/architecture/testing/testing-architecture.md` exists to close (a
  capability with no
  port).

### Options considered

- **Priority lane / bypass queue** — a dedicated lane or side-channel that
  jumps DWRR and rate budgets. Rejected: "now" must still mean *next available
  slot*; nafezly's ~6 RPM is Cloudflare pacing and jumping it gets the IP
  banned. Priority is intra-lane only by design.
- **Hangfire one-off job per request** — reuses the manual-run machinery, but
  duplicates claim/lease/fencing logic outside `admin_work_items` and cannot
  express "this item, ahead of its siblings" ordering. Rejected.
- **`priority` column + ordered claim (chosen)** — one new column, one new
  port method, one ORDER BY term. The work item remains the single unit of
  scheduling truth; every existing gate (enablement, `IsPollingActive`, DWRR,
  rate limiter, lease fencing, `MaxAttempts`) applies unchanged.

### Rationale

`RequestEnrichmentAsync` encodes the honest outcomes as data
(`EnrichmentRequestOutcome.Requested | AlreadyRunning | ProjectUnknown`)
instead of exceptions or silent no-ops: undiscovered projects are rejected
(the FK to `admin_project_state` would reject them anyway — failing fast with
a named outcome beats a constraint violation), live leases are never stolen,
and `priority = MAX(existing, requested)` means an auto-upsert can never
silently cancel an expedite. Priority resets to 0 on terminal completion and
terminal failure but survives retryable failures — the mandate is scoped to
one pending/retryable cycle, bounded by `MaxAttempts`.

Trade-off accepted: priority is a scalar (two levels today). Adding levels is
cheap (`WorkPriority` is an enum; the column is INTEGER) but cross-source
global priority was deliberately not built — no requirement exists.

### Consequences

- `SchemaSql` (frozen v2 migration) must NOT carry `priority`; only
  `BootstrapSchemaSql` (fresh-install latest shape) and `V7MigrationSql`
  (upgrade path) do — `SchemaMigrationTests` legacy-replay caught the
  duplicate-column violation during development.
- The four `IPipelineCoordinator` test fakes gained the new member; future
  interface growth hits the same compile-time fan-out (acceptable — it is the
  contract-verified-fake pressure working as intended).
- UI surface deferred: the generic inspect dialog only exists on the Scoring
  analytics page and does not carry `source_id`+`site_project_id`; a projects
  admin surface is the right home for the button when one exists.
- Operator workflow today: `.debugging/instruments/nafezly-enrichment-e2e
  --enqueue-live <adminDb> <projectId> [source]`.
