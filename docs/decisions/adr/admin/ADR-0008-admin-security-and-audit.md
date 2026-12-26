# ADR-0008 — Admin Authentication, Authorization, and Audit

| Field          | Value                                                                                                   |
| -------------- | ------------------------------------------------------------------------------------------------------- |
| Status         | Accepted                                                                                                |
| Date           | 2026-11-27                                                                                              |
| Deciders       | Owner confirmed a single-administrator deployment; implementation agent selected the security mechanism |
| Technical area | Security, privacy, operations                                                                           |
| Supersedes     | —                                                                                                       |
| Superseded by  | —                                                                                                       |

## Decision

Protect all Admin routes and APIs with ASP.NET Core Identity, cookie
authentication, antiforgery validation, HTTPS enforcement, secure headers,
login throttling, and a single-administrator policy. Provide no public
registration and no Viewer role in this delivery. Bootstrap the one
administrator only from explicitly supplied environment configuration; when it
is absent, the application exposes health checks but creates no account and
keeps Admin routes inaccessible.

Audit every pause/resume, poll, settings change, job run, session operation,
export, and lifecycle override with actor, action, target, outcome, timestamp,
and correlation ID. Never include secrets, cookie values, raw response bodies,
or personal database rows in logs or telemetry.

## Context

The mockup has no authentication even though it exposes pipeline controls,
settings, jobs, and cookie operations. Production deployment makes those
actions privileged. The requirements also forbid exposing secrets and require
honest production evidence.

A default password or a public sign-up path would make the first deployed
instance insecure. An environment-supplied bootstrap is compatible with Railway
and does not require committing credentials.

## Options considered

- **Leave the Admin open behind network obscurity.** This is incompatible with
  production security and was rejected.
- **Use a single hardcoded password hash.** This avoids Identity setup but
  lacks established password hashing, lockout, reset, and audit integration. It
  was rejected.
- **Use Identity with one administrator, no public registration, and explicit
  bootstrap.** This provides standard password hashing, lockout, cookie, and
  audit integration without introducing an unused role model. This is the
  chosen option.

## Rationale

Identity is already required by the selected stack and is the least surprising
way to secure both Blazor circuits and Minimal APIs. The owner explicitly
selected a single administrator, so the implementation creates exactly one
privileged account and does not add speculative roles.

## Consequences

- The single administrator can read, mutate, export, and manage the configured
  source session. No second account or public registration is created.
- Bootstrap variables are `AdminBootstrap__Email` and
  `AdminBootstrap__Password`; `ADMIN_EMAIL` and `ADMIN_PASSWORD` are accepted
  as equivalent deployment aliases. They are read at startup, validated, and
  never logged. Missing configuration starts a health-only host: `/health/live`
  remains available, `/health/ready` returns 503, and no Admin routes,
  ingestion workers, or recurring jobs are exposed.
- Login uses Identity lockout-on-failure plus a bounded per-IP-and-account
  throttle. Return URLs must remain on the Admin origin; backslash and
  scheme-relative forms are rejected.
- Interactive privileged commands fail closed when their required audit write
  fails. If business state was already committed before a later audit failure,
  the UI reports the partial outcome instead of claiming full success.
  Background audit failures are logged as critical and do not roll back
  committed business work.
- Authentication cookies use Secure, HttpOnly, SameSite, and a persistent
  DataProtection key ring.
- All state-changing API requests require antiforgery tokens and an idempotency
  key where retry is plausible.
- Exports are authorized, audited, streamed, and rate-limited.
  Client/freelancer views are aggregate-only unless an explicit authorized
  drill-through is implemented.
- Security-relevant responses use a safe error taxonomy and `ProblemDetails`;
  stack traces are not returned to browsers.
- Dependency scanning and secret scanning are part of the release gate.

## Reversal boundary

An external identity provider can replace the Identity configuration while
preserving the single-administrator policy and audit contracts. Adding users or
roles, or changing the public exposure model, requires a new security decision
rather than only a UI change.
