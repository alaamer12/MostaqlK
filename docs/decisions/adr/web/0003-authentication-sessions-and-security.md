# ADR 0003 — Authentication, Sessions, and Security Boundaries

Status: Accepted. Date: 2026-11-27.

## Context

The site has public content, learner-owned cloud data, separate editorial
staff, contact intake, password changes, and destructive account deletion.
Superuser credentials must never reach browser code. Hiding UI controls is not
authorization.

## Decision

1. Use separate PocketBase auth collections: `users` for learners and `staff`
   for editors. No public role field or staff self-registration.
2. Perform password authentication server-side through the PocketBase SDK.
3. Store the PocketBase auth token only in an HttpOnly, Secure, SameSite=Lax
   (or stricter justified policy) cookie. Do not use
   localStorage/sessionStorage for auth tokens.
4. Sign cookies if the implementation requires application-level integrity
   beyond PocketBase token validation; never store plaintext privileged
   credentials.
5. Validate session on protected requests and refresh through proven PocketBase
   0.40.6 APIs. Expired sessions clear cookies and route to
   session-expired/sign-in with a safe local return path.
6. Protect mutations with origin checks and CSRF tokens appropriate to the
   cookie/Action design.
7. Validate all input with boundary schemas before repository use. Return safe
   Arabic field errors without stack traces or secrets.
8. Apply rate limits to sign-in, sign-up, contact, recovery guidance, and
   sensitive account operations. Use a honeypot for contact spam.
9. Enforce authorization in Actions/repositories and independently in
   PocketBase collection rules.
10. Keep SMTP and any bootstrap/superuser operations server-only. Public
    environment values contain no privileged secrets.
11. Require current password for password change and account deletion. Delete
    learner-owned data through a controlled server workflow and invalidate the
    session.
12. Escape/sanitize CMS Markdown and all user content. Apply a restrictive
    Content Security Policy compatible with Astro/PocketBase media.
13. Treat contact messages and staff provisioning as superuser-only. Staff
    cannot access them.
14. Production admin access is private/restricted; use strong unique superuser
    credentials, optional MFA/IP restrictions, and no default public admin
    exposure.

## Session Flow

```text
form POST → Astro Action → validate origin/CSRF/input → AuthRepository
          → PocketBase authWithPassword(collection)
          → token + record → server session service
          → HttpOnly cookie → safe redirect

protected request → middleware/sessionFact → validate/refresh token
          → attach identity to request context
          → repository uses least-privilege scoped client/rules
          → View renders authorized data only
```

PocketBase token contents are never serialized into Astro props, Devalue
payloads, HTML, logs, analytics, or client islands.

## Error Mapping

| Condition                          | User outcome                | Data rule                |
| ---------------------------------- | --------------------------- | ------------------------ |
| Missing/invalid session            | 401/sign-in/session-expired | No protected data        |
| Authenticated but wrong role/owner | 403                         | No record-existence leak |
| Missing/unpublished resource       | 404                         | No draft metadata        |
| Validation failure                 | Form field errors           | Preserve safe input      |
| Rate limit                         | Retry guidance              | No account enumeration   |
| Backend/SMTP failure               | Safe failure/retry          | No internal details      |

## Alternatives Considered

| Option                             | Benefit                                       | Cost                                                                       | Verdict  |
| ---------------------------------- | --------------------------------------------- | -------------------------------------------------------------------------- | -------- |
| Browser-held PocketBase token      | Direct SDK access                             | XSS token theft, public rule pressure                                      | Rejected |
| Shared users table with role field | One identity                                  | User-editable privilege risk, mixed rules                                  | Rejected |
| Server cookie session              | Keeps tokens out of JS, central authorization | Requires server runtime and CSRF/refresh handling                          | Selected |
| Third-party auth provider          | Offloads identity                             | New dependency/scope, conflicts with confirmed email/password-only product | Rejected |

## Consequences

- SSR is mandatory for authenticated operations.
- Logout, refresh, password change, and deletion need explicit integration
  tests.
- Cookie security depends on HTTPS in production; local development uses an
  explicit exception only for localhost.
- Collection rules remain necessary even though Actions authorize.
- SMTP credentials and superuser bootstrap are deployment secrets, not client
  configuration.

## Verification

- Browser shows HttpOnly/Secure/SameSite cookie and no auth token in web
  storage.
- Anonymous/learner A/learner B/staff/superuser matrix passes.
- CSRF/origin, rate-limit, honeypot, and open-redirect tests pass.
- Password change/deletion reauthentication works.
- Client bundle and HTML scans find no privileged secrets.
- XSS/CSP and safe error-response tests pass.
- Production docs restrict admin and document secret rotation/backups.
