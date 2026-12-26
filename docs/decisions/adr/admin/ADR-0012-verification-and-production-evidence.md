# ADR-0012 — Verification and Production Evidence Rules

| Field          | Value                                                                              |
| -------------- | ---------------------------------------------------------------------------------- |
| Status         | Accepted                                                                           |
| Date           | 2026-11-27                                                                         |
| Deciders       | Owner's execution brief; implementation agent selected the verification mechanisms |
| Technical area | Testing, acceptance, delivery                                                      |
| Supersedes     | —                                                                                  |
| Superseded by  | —                                                                                  |

## Decision

Use automated unit, integration, component, end-to-end, persistence/restart,
visual-regression, and resource-bound tests. Production values must come from
real ingestion or an explicitly labeled development harness; Bogus and mockup
arrays are confined to tests. Delivery evidence must separate passed, failed,
not-executed, and simulated tests. A real Mostaql or Railway test is reported
as successful only when that operation actually ran and its result was
verified.

## Context

The user's brief explicitly forbids fake tests and superficial completion. The
current environment has no Railway connector or Railway-related environment
variables, Docker is unavailable, and no authorized Mostaql session is
configured. A header-less anonymous probe returned HTTP 403, while the
production request headers returned HTTP 200 with 174,655 bytes on 2026-11-27;
authenticated end-to-end ingestion remains unexecuted. The built-in browser can
inspect structure but its visual viewport is unavailable. These are execution
limitations, not successful validations.

## Options considered

- **Treat fixture tests as production validation.** This would overstate
  evidence and was rejected.
- **Block all implementation until every external environment is available.**
  This would prevent useful local work and was rejected.
- **Implement and test locally with real stores, while keeping external-service
  gates explicit.** This maximizes verifiable progress without fabricating
  production results. This is the chosen option.

## Rationale

The delivery report must let the owner distinguish code correctness from
live-service proof. Local integration tests can execute real SQLite, DuckDB,
parsers, repositories, and HTTP handlers without pretending that Mostaql or
Railway was reached.

## Consequences

- Every route and chart has fixture-backed component tests plus populated,
  empty, loading, error, stale, and unavailable-state tests.
- Integration tests use temporary real SQLite and DuckDB files, verify restart
  persistence, and exercise archive/rebuild and lease fencing.
- Production-reference tests use xUnit; Blazor component tests use bUnit;
  browser tests use Microsoft.Playwright with a project-local browser
  installation when available. Screenshots are captured at desktop and mobile
  breakpoints and compared with the mockup using structural, computed-style,
  and pixel evidence.
- Resource tests measure 1x and 4x workload growth and require a ratio below
  1.30 where the test can observe managed residency. Container cgroup tests
  remain separately required.
- Desktop regression requires ParserTests, CrashPathTests, DbMigrationTests,
  formatting, and Windows canary/stable builds before the Engine extraction is
  accepted.
- Existing Windows UI tests must be made hermetic before reuse: temporary
  profile/database, deterministic fixtures, blocked external network,
  PID-scoped cleanup, restored settings, and no user rows or unredacted UIA
  dumps in artifacts.
- A check that reports violations must return nonzero. Release jobs depend on
  quality, and required artifact upload fails when its output is missing.
- No test may read or modify an existing user database, cookie, or production
  environment.
- Missing Docker, Railway access, authorized Mostaql credentials, authenticated
  Mostaql ingestion, or visual tooling is reported as not executed with the
  exact blocker and the next required evidence. Anonymous HTTP reachability is
  not reported as successful ingestion.

## Delivered evidence mechanics (dev100)

- `tools/admin-e2e.ps1` publishes and starts a real Admin host on a loopback
  port and drives it with
  system Chrome through Playwright. `-ProductionLike` adds a trusted loopback
  proxy that injects
  `X-Forwarded-Proto: https` and issues the readiness probe with a non-loopback
  `Host`, so the HSTS and
  forwarded-header middleware actually executes; it does not claim a real TLS
  terminator.
- Blazor Server issues dashboard queries inside the circuit, so Playwright
  cannot intercept them. The
  offline profile therefore sets `MOSTAQLK_E2E_FIXTURE_PATH` and the host
  registers
  `E2EFixtureDashboardQueryService` instead of `DashboardQueryService`
  (`Program.cs`). This is a labeled
  fixture seam, never a production path: live runs and normal startup use the
  real analytics service,
  and the fixture mirrors the real per-page status, warning and missing-value
  contract (pinned by
  `FixtureContractTests` and `PopulatedDashboardComponentTests` against the
  same mapping the service
  computes).
- The visual gate compares every route at desktop and mobile against two
  baselines: the mockup capture
  (loose regression thresholds, geometry advisory because dynamic filters and
  tables differ from static
  mockup markup) and the approved implementation baselines (strict regression
  thresholds, geometry
  enforced). Both scores and diff heatmaps land in the evidence folder.
  Approved baselines are hash-locked
  to the fixture they were captured from, so a fixture or CSS change fails
  until they are deliberately
  recaptured with `-CaptureVisualBaselines`.
- Harness runs take a named mutex and refuse a busy backend port, writing a
  `blocked` manifest instead of
  an empty evidence directory, because two drivers sharing one host produce
  evidence that looks like
  product failures.
- The suite is 14 tests: 13 offline passes plus an intentionally skipped live
  Mostaql test, or 14 passes
  with `-LiveIngestion`. The script asserts those exact counts, so a test that
  silently stops running
  cannot pass the gate.

## Reversal boundary

Test tools and thresholds can evolve, but the evidence categories and
prohibition on fabricated production results are permanent delivery rules.
