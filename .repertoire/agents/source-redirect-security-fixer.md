# Source redirect security fixer

## Goal

Fix critical finding (1) from `admin-security-analytics-reviewer.md`: authenticated Mostaql and Nafezly page fetches could forward source session cookies through automatic cross-host redirects.

## Actions

- Disabled automatic redirects and enabled public-network destination enforcement through `IHttpClientPolicyFactory` for both source fetchers.
- Added bounded manual redirect handling (maximum three redirects) for HTTP 301/302/303/307/308 responses.
- Validated initial and redirected URLs as approved HTTP(S) URLs for the exact source host with no user info.
- Rejected cross-host, HTTPS-to-HTTP, malformed, user-info, and over-limit redirects before issuing another request.
- Kept cookies restricted to approved HTTPS requests; authenticated HTTP page requests are rejected before sending.
- Preserved readiness waits, caller cancellation, timeout handling, bounded HTML reads, and Nafezly 429 retry/backoff behavior.
- Changed `MostaqlFetcher` to own a policy-created `HttpClient` and dispose it with the singleton fetcher.

## Files touched

- `src/MostaqlK.Engine/Sources/Mostaql/MostaqlFetcher.cs`
- `src/MostaqlK.Engine/Sources/Nafezly/NafezlyFetcher.cs`
- `tests/MostaqlK.Engine.Tests/SourceRedirectTests.cs`
- `.repertoire/agents/source-redirect-security-fixer.md`

## Decisions

- Reused `SourceHttpClientOptions`, `IHttpClientPolicyFactory`, and each descriptor's `IsSameSiteUrl` validation rather than introducing parallel HTTP infrastructure.
- Rejected all cross-host and scheme-downgrade redirects, which is stricter than silently dropping the cookie and satisfies the authenticated-fetch requirement.
- Kept redirect limits and validation local to the two owned fetchers because shared-file edits were outside the assigned ownership boundary.

## Verification

- Focused redirect tests: **12 passed, 0 failed**.
- Full Engine test suite: **39 passed, 0 failed**.
- `git diff --check` for the owned files: **passed**.

## Skills

- `fix`
- `code-review-and-quality`
