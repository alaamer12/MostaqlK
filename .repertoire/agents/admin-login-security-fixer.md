# Admin login security fixer

## Goal

Fix review findings (2) and (15) in the Canary Blazor worktree: enable Identity lockout-on-failure, add bounded per-remote-IP/normalized-account login throttling with HTTP 429 handling, and reject non-local or browser-normalizable return URLs.

## Actions taken

- Updated `src/MostaqlK.Admin/Pages/Account/Login.razor`:
  - Passes `lockoutOnFailure: true` to `PasswordSignInAsync`.
  - Calls the injected `LoginThrottle` before password verification.
  - Returns HTTP 429 with `Retry-After` and a generic message when throttled.
  - Resets the throttle after successful authentication.
  - Accepts return URLs only when they are root-relative, begin with exactly one slash, contain no backslash/control characters, and resolve to the same origin as `Navigation.BaseUri`.
  - Keeps sign-in logging free of submitted email, password, and cookie values.
- Added `src/MostaqlK.Admin/Security/LoginThrottle.cs`:
  - Uses `TimeProvider`.
  - Keys counters by remote IP plus trimmed, upper-invariant account; only fixed-size SHA-256 fingerprints are retained.
  - Defaults to 5 attempts per fixed 5-minute window.
  - Bounds storage to 1024 counters and fails closed for new keys while full.
  - Is thread-safe and supports reset after success.
- Added `tests/MostaqlK.Admin.Tests/LoginSecurityTests.cs`:
  - Covers limit/window boundaries, fixed-window behavior, account normalization, IP isolation, concurrency, capacity bounds, reset behavior, local URL acceptance/rejection (including `/\attacker.example` and `//evil.example`), Identity lockout argument propagation, and HTTP 429 before password verification.

## Files touched

- `src/MostaqlK.Admin/Pages/Account/Login.razor`
- `src/MostaqlK.Admin/Security/LoginThrottle.cs`
- `tests/MostaqlK.Admin.Tests/LoginSecurityTests.cs`
- `.repertoire/agents/admin-login-security-fixer.md`

## Decisions

- The throttle counts attempts before password verification and clears the counter after success. This prevents concurrent requests from overshooting the limit while avoiding a permanent penalty after a legitimate login.
- Expired entries are pruned when capacity is reached; no timer or unbounded background cleanup is required.
- Return URLs remain root-relative only. Same-origin absolute URLs are intentionally rejected because the login flow only needs local paths.

## Required Program.cs registration

Add immediately after the existing `TimeProvider` registration:

```csharp
builder.Services.AddSingleton<LoginThrottle>();
```

`MostaqlK.Admin.Security` is already imported by `Program.cs`.

## Verification

- Whitespace checks for the owned files passed.
- An isolated temporary Razor/xUnit harness compiled the current `Login.razor`, `LoginThrottle.cs`, and `LoginSecurityTests.cs` together: **20 passed, 0 failed**. The temporary harness was removed afterward.
- The real worktree focused-test command was attempted repeatedly:

  ```text
  dotnet test tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~LoginSecurityTests"
  ```

- The real worktree build is currently blocked by unrelated concurrent edits in `Api/DashboardEndpoints.cs`, `Program.cs`, and `Security/AdminAuditService.cs` (named-argument ordering and ambiguous `IPNetwork` errors). No login-security compile errors remained in the final attempt.
