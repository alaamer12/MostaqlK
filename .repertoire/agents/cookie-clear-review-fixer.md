# Cookie clear review fixer

## Goal

Fix Medium finding 11: a failed durable cookie deletion must not clear the active in-memory session or produce an Admin success message.

## Actions

- Changed `CookieStore.ClearAsync` to return `Result<bool>`.
- Propagated repository deletion errors and treated an unconfirmed `Ok(false)` deletion as failure.
- Cleared `_cookieHeader` and `UpdatedAtUtc` only after confirmed durable deletion, preserving the active session on every failure path.
- Updated `CookieVault` to show success only after confirmed deletion; failures now close the dialog, show a visible error, and expose a working `Retry clear` action.
- Added focused regression tests for repository failure, unconfirmed deletion, successful deletion, UI failure/retry, and UI success.

## Files touched

- `src/MostaqlK.Engine/Services/CookieStore.cs`
- `src/MostaqlK.Admin/Components/CookieVault.razor`
- `tests/MostaqlK.Engine.Tests/CookieStoreTests.cs`
- `tests/MostaqlK.Admin.Tests/CookieClearTests.cs`
- `.repertoire/agents/cookie-clear-review-fixer.md`

## Decisions

- Reused the existing `Result<bool>` and `DomainError` conventions.
- Used durable-first state publication rather than clear-then-restore, so failure cannot transiently expose an anonymous store.
- Kept the existing desktop `SettingsViewModel` await-only call site source-compatible; it now retains memory automatically when deletion fails. It was outside the owned file set.
- Did not touch unrelated Admin compile failures owned by other workstreams.

## Verification

- Red-first Engine regression reproduced the original defect (`HasCookie` became false while SQLite retained the row).
- `dotnet test tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj --no-restore`: **42 passed**.
- `dotnet test tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj --no-restore -c Release --filter FullyQualifiedName~CookieStoreTests`: **3 passed**.
- The normal Admin test project was blocked by unrelated compile errors in `src/MostaqlK.Admin/Program.cs` (and earlier concurrent errors in other Admin files).
- A temporary isolated Razor/bUnit harness linked the owned `CookieVault` component and its focused tests: **2 passed**, including failure → visible retry → success. The harness was deleted afterward.
- `git diff --check` passed for the scoped changes.

## Skills

Used the available `dbug`, `fix`, and `code-review` skills. The worktree does not contain the requested `.cursor/skills/fix/SKILL.md` or `.cursor/skills/code-review-and-quality/SKILL.md`.
