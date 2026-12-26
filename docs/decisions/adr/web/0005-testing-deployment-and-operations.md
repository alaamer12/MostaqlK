# ADR 0005 — Testing, Deployment, and Operations

Status: Accepted. Date: 2026-11-27.

## Context

The delivery must prove real database behavior, authorization, UI journeys,
SEO, persistence, and production readiness. Docker and live SMTP credentials
are unavailable locally, and no production host/domain was supplied.

## Decision

1. Use Bun for package management and scripts. Record actual Node/Bun versions
   used.
2. Maintain isolated test PocketBase data directories. Never point tests at
   real user data.
3. Test layers:
   - Unit: validation, domain transforms, progress, metadata, session helpers.
   - Database: migrations, indexes, rules, constraints, seed idempotency,
     restart persistence.
   - Integration: Actions, repositories, auth, uploads/media validation, SMTP
     boundary.
   - Component: Renditions, adaptive primitives, labels/status/focus behavior.
   - E2E: public, guest, learner, staff, authorization-failure, contact,
     download journeys.
   - Visual/a11y/SEO: key routes at mobile/tablet/desktop, keyboard, contrast,
     raw-HTML audits.
4. Use a local SMTP catcher for delivery verification. Do not claim live
   external email delivery without credentials/evidence.
5. Production topology: Node Astro server behind HTTPS reverse proxy;
   PocketBase on a private/service network; persistent `pb_data` and
   uploaded-file storage; restricted admin.
6. Deploy in order: validate environment → install locked dependencies →
   restore/place persistent PocketBase data → run migrations → generate types →
   build Astro → run smoke checks → switch traffic.
7. Generate types in CI from a clean migrated DB and fail on drift. Never
   require superuser API credentials for `--db` typegen.
8. Back up `pb_data` while PocketBase is stopped for transactional safety; test
   restore into an isolated directory.
9. Expose minimal web/PocketBase health checks. Keep detailed diagnostics and
   logs server-only.
10. Document environment variables, persistent paths,
    migration/typegen/build/start commands, HTTPS headers, admin restrictions,
    SMTP, backup/restore, logging, and incident recovery.
11. Provide production configuration without claiming Docker validation,
    because Docker is unavailable here.
12. Do not commit or push unless the user explicitly requests it.

## Alternatives Considered

| Option                                  | Benefit                | Cost                          | Verdict                |
| --------------------------------------- | ---------------------- | ----------------------------- | ---------------------- |
| Mock-only tests                         | Fast                   | Cannot prove DB/auth/security | Rejected               |
| Single end-to-end suite                 | User-level confidence  | Slow, poor fault isolation    | Rejected as only layer |
| Temporary PocketBase filesystem         | Easy local demo        | Data loss in production       | Rejected               |
| Persistent volume + explicit migrations | Durable and repeatable | Operational steps required    | Selected               |
| Public admin behind same domain         | Convenient             | Unnecessary attack surface    | Rejected               |

## Consequences

- CI needs a PocketBase 0.40.6 binary or verified download step; the binary
  itself is not committed.
- Some tests require starting local processes and using deterministic test
  accounts.
- Production domain, TLS certificates, SMTP credentials, and hosting provider
  remain deployment inputs.
- Local success does not prove a specific cloud provider; final docs must state
  that limitation.
- Final report includes exact commands, measured outcomes, and unresolved
  external blockers.

## Verification

- All test commands exit zero or failures are disclosed and fixed.
- Production build and built-server smoke test pass.
- Health, persistence, backup, and restore procedures are exercised locally
  where possible.
- Browser console/network checks are clean on golden paths.
- No secret, platform binary, `pb_data`, or real user data is committed.
- Delivery report distinguishes verified facts, estimates, and unavailable
  infrastructure.
