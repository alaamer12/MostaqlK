# Engine HTTP Review Fixer

## Goal
Fix verified review findings 4 and 10 in the shared Engine without changing composition roots or unrelated files.

## Changes
- `AssetDownloadService` no longer loads or attaches source cookies for HTTP URLs.
- Authenticated HTTP assets are rejected before cookie access, client creation, or network I/O.
- HTTPS-to-HTTP redirects are rejected before a second request or rate-limit token.
- Added a rate-limited `ResolveAsync` overload; `EnrichmentService` passes its existing per-source `TokenBucketRateLimiter`.
- The limiter is awaited immediately before every `SendAsync`, including each approved redirect, with the caller's cancellation token.
- Added four focused regression tests covering HTTP cookie suppression, authenticated HTTP rejection, downgrade rejection, and token consumption across an enrichment attachment redirect.

## Files
- `src/MostaqlK.Engine/Infrastructure/Http/AssetDownloadService.cs`
- `src/MostaqlK.Engine/Services/Pipeline/EnrichmentService.cs`
- `tests/MostaqlK.Engine.Tests/HardeningTests.cs`
- `.repertoire/agents/engine-http-review-fixer.md`

## Decisions
- Passed the limiter per download call rather than storing one in the singleton downloader, preserving source isolation and avoiding changes to `MauiProgram.cs`, Admin `Program.cs`, or other composition roots.
- Kept the existing unthrottled overload for direct/manual callers outside the enrichment pipeline; pipeline attachment downloads use the rate-limited overload.
- Rejected authenticated HTTP assets instead of silently downgrading them to anonymous downloads.

## Skills
- `fix`
- `code-review-and-quality`

## Verification
- `git diff --check` passed for the three changed source/test files.
- `dotnet test tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj --no-restore --verbosity minimal` — **27 passed, 0 failed, 0 skipped**.
