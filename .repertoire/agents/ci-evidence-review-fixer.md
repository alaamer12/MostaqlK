# CI Evidence Review Fixer

- **Agent:** `ci-evidence-review-fixer`
- **Worktree:** `D:\.Private\MostaqlK-Canary-Blazor`
- **Scope:** R01, R02, R11, R12 from `.repertoire/agents/final-test-readiness-reviewer-ro.md`
- **Skills used:** `fix`; `.junie/skills/code-review-and-quality/SKILL.md` (the worktree has no `.cursor/skills/` directory)

## Goal

Make release jobs depend on real quality evidence, prevent PowerShell gates from reporting false success, and make Admin browser E2E evidence self-validating without turning filtered or no-match runs green.

## Changes

### R01 - required CI quality gate

- Expanded `.github/workflows/build-and-release.yml`:
  - Added a Windows `quality` job that installs MAUI and runs `tools/quality-gate.ps1 -Build -AdminE2E -AdminE2EProductionLike`.
  - The gate now includes ParserTests, CrashPathTests, DbMigrationTests, EngineTests, AdminTests, format verification, Windows canary/stable builds, and offline browser E2E.
  - Windows release now needs both `quality` and the new Linux container build job.
  - Android, macOS, and iOS release jobs now need `quality`.
  - Added an Ubuntu Docker build job for the Linux Admin image.
  - Changed every artifact upload to `if-no-files-found: error`.
  - Uploads quality logs/TRX, E2E evidence, Linux build evidence, and platform artifacts; hidden `.repertoire` evidence is explicitly included.

### R02 - false-pass PowerShell failures

- Updated `tools/quality-gate.ps1`:
  - Sets `ErrorActionPreference=Stop` globally and per step.
  - Requires both `$?` and a real zero `$LASTEXITCODE`.
  - Preserves Windows `TargetFrameworks` format scoping, restore-before-format, and `--no-restore`.
  - Restores Windows/Engine assets before Windows builds and builds with `--no-restore`.
  - Writes a log for every step, including empty-output steps.
  - Emits Engine/Admin TRX files and a machine-readable `summary.json`.

### R11 - Production-like E2E profile

- Updated `tools/admin-e2e.ps1`:
  - Default remains `Development` over local HTTP.
  - `-ProductionLike` sets `ASPNETCORE_ENVIRONMENT=Production`, trusts only `127.0.0.1/32`, and starts a loopback header-injecting proxy that supplies `X-Forwarded-Proto: https`, `X-Forwarded-Host`, and `X-Forwarded-For`.
  - Readiness must return 200 without an HTTPS redirect and must include `Strict-Transport-Security`.
  - The proxy preserves WebSocket upgrades and forces one request per connection for ordinary HTTP so forwarded headers cannot be bypassed on keep-alive requests.
  - The manifest explicitly labels TLS termination as simulated by the trusted loopback proxy.

### R12 - complete, non-vacuous E2E evidence

- Updated `tools/admin-e2e.ps1`:
  - Requires fresh, empty data/evidence directories to prevent stale artifacts satisfying the gate.
  - Full offline suite expects exactly 7 passed and 1 intentional live Mostaql skip; full live suite expects 8 passed and 0 skipped.
  - Filtered runs require explicit expected counts and a positive total; no-match runs fail.
  - Emits TRX plus `passed-tests.txt`, `failed-tests.txt`, `skipped-tests.txt`, and `not-executed-tests.txt`.
  - Validates TRX counters and the identity of the intentional live skip.
  - Requires host/test/build logs as applicable, all desktop/mobile route screenshots, Hangfire/overview screenshots, CSV/Parquet exports, mockup/parity screenshots, and live screenshots when applicable.
  - Validates PNG, CSV, and Parquet signatures/content.
  - Writes `artifact-manifest.json` with expected/actual counts, test categories, artifact sizes/SHA-256 hashes, missing/invalid evidence, profile details, shutdown mode, and external limits.

## Files touched

- `.github/workflows/build-and-release.yml`
- `tools/quality-gate.ps1`
- `tools/admin-e2e.ps1`
- `.repertoire/agents/ci-evidence-review-fixer.md`

No application code, tests, versions, CHANGELOG, or UNITS files were changed.

## Verification performed

- Final Windows PowerShell 5.1 parse of both PowerShell scripts passed.
- Compiled and exercised the ProductionLike proxy against a local dummy backend; verified HTTPS/host forwarded headers and connection handling.
- Ran the quality gate in a temporary repository with `dotnet` absent; it exited nonzero with `QUALITY GATE FAILED`.
- Ran a filtered E2E invocation without expected counts; it failed before build/host startup.
- Parsed synthetic TRX data for passed/failed/skipped/not-executed counters and zero-test no-match data.
- Verified empty evidence category files are created as zero-byte files.
- Verified manifest-style ordered dictionaries serialize as JSON objects and UTF-8 writes have no BOM.
- `git diff --check` passed for tracked changes.

## Remaining external limits

- No full browser E2E host was started locally.
- No application build or test suite was run; validation was limited to focused script/gate checks.
- The Linux container build job was not run locally.
- Docker runtime, Railway deployment, container restart/persistence, resource soak, external TLS termination, SIGTERM, and authenticated Mostaql ingestion remain not executed.
