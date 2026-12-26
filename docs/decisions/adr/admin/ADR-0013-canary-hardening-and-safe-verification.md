# ADR-0013 — Canary Hardening and Safe Verification Before Extraction

| Field          | Value                                                                                          |
| -------------- | ---------------------------------------------------------------------------------------------- |
| Status         | Accepted                                                                                       |
| Date           | 2026-11-27                                                                                     |
| Deciders       | Owner's production-readiness requirement; implementation agent selected the hardening approach |
| Technical area | Security, data durability, platform adapters, test safety                                      |
| Supersedes     | —                                                                                              |
| Superseded by  | —                                                                                              |

## Decision

Fix the verified canary defects that would become security, data-loss, or
portability regressions when shared with the Linux Admin. Preserve intended
desktop behavior while making these corrections mandatory before the Engine
extraction exit gate:

1. Validate attachment URIs before sending any request or cookie. Permit
   HTTP(S) only to the source's exact approved hosts, reject
   loopback/private/link-local destinations and unapproved redirects, and never
   forward a source cookie cross-host. Sanitize the filename, enforce a
   configurable byte cap with a 25 MB default, stream to a temporary file, and
   rename atomically.
2. Remove a discovery-backlog item only after enrichment and the required
   project/owner writes durably succeed. Exhausted retries and write failures
   persist a terminal or retryable failure state instead of disappearing.
   Notification failure does not undo a successful commit.
3. Complete settings, database, secret-store, and cookie initialization before
   any source network operation in both hosts.
4. Add an explicit headless/Linux platform identity and an injectable Admin
   secret protector backed by persisted DataProtection keys. Desktop and Admin
   ciphertext remain independent.
5. Replace whole-table known-state/backlog materialization with source-scoped
   paged or set-based operations whose memory is bounded by configured work
   limits.
6. Keep one authoritative deferred-settings persistence path. Surface
   corrupt-state and write failures instead of silently replacing or dropping
   them.
7. Make worker reconfiguration bounded and observable for the configured count;
   reducing concurrency stops excess workers after their current item, and
   status no longer assumes exactly three workers.
8. Correct the mobile secret-protection contract: use an OS-backed secure-store
   mechanism where available or stop claiming hardware backing and record the
   residual risk. Machine/user-derived key material is not treated as a
   hardware keystore.

## Context

Read-only audits at canary commit `e5f71ae` verified concrete defects rather
than hypothetical concerns. `AssetDownloadService` attaches a cookie before
host validation, buffers the entire response, and combines an untrusted
filename directly with the attachment directory. `EnrichmentWorker` returns
after exhausted retries or failed upserts, after which `RunAsync` removes the
durable backlog item. Cookie initialization is fire-and-forget.
`CurrentPlatform` falls back to Windows, no Linux secret protector exists,
known-state/backlog queries are unbounded, and worker status is fixed at three
entries.

The quality audit also found that Windows UI tests can use real user
data/settings and globally terminate app processes, while several audit/release
mechanisms report success despite findings or missing artifacts. Moving these
behaviors into a multi-user server or automated release path would increase
their impact.

## Options considered

- **Move the existing code unchanged and harden only new Admin code.** This
  minimizes initial churn but exports known cookie leakage, traversal,
  backlog-loss, startup-race, and test-safety defects into the shared boundary.
  It was rejected.
- **Rewrite the desktop around the Admin pipeline.** This confuses two
  intentionally different persistence and lifecycle policies and risks
  unrelated desktop regressions. It was rejected.
- **Make narrowly scoped correctness/security fixes before extraction, with
  regression tests.** This preserves the desktop product and source invariants
  while preventing inherited defects. This is the chosen option.

## Rationale

These are boundary prerequisites, not unrelated cleanup. The Admin will reuse
source modules, repositories, settings, cookies, HTTP policy, and pipeline
behavior; a project move cannot make unsafe implementations safe. Fixing them
with focused tests also gives the extraction a measurable baseline.

## Consequences

- Phase 1 includes a hardening stage before moved code is accepted; the
  previous "fix only extraction-induced issues" restriction no longer applies
  to these enumerated defects.
- Attachment tests cover cross-host cookies, redirects, private-network
  targets, traversal filenames, oversized streams, cancellation, and atomic
  writes without using real cookies.
- Pipeline tests prove failed enrichment/upsert retains durable work and
  records failure, while successful commit permits removal exactly once.
- Startup tests prove the first network call cannot precede cookie/settings
  readiness.
- Linux/headless tests prove platform identity and secret round trips; no
  Windows DPAPI blob is imported into Admin.
- Known-state/backlog tests assert source scoping and bounded batch behavior at
  representative row counts.
- Existing UI tests are isolated before they are used as release evidence:
  temporary profile/database, synthetic fixtures, network denial, PID-scoped
  teardown, settings restoration, and redacted artifacts.
- `DbMigrationTests` and enforceable error/visual checks join the quality path.
  Release jobs depend on quality, and missing required artifacts fail the job.
- The live user database, cookies, and production environment remain off limits
  to ordinary tests and subagents.

## Reversal boundary

Individual limits and batching sizes are configurable and test-driven. The
requirements for pre-request host validation, durable backlog outcomes,
readiness-before-network, isolated test data, and truthful gate results cannot
be reversed without a new security and data-durability decision.
