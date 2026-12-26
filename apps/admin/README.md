# MostaqlK Admin Workbench (`apps/admin`)

The `.NET 11` Blazor Admin dashboard (`MostaqlK.Admin`) composing the shared
5-tier `.NET` assemblies (`packages/`, `capabilities/`, `runtime/`, `sources/`)
used across both the Admin web portal and the MAUI app.

**Version:** `<Version>` in `src/MostaqlK.Admin/MostaqlK.Admin.csproj`. Release
history: [`CHANGELOG.md`](CHANGELOG.md) (this directory). Admin docs:
[`../../docs/steering/tech/admin/index.md`](../../docs/steering/tech/admin/index.md)
· ADRs:
[`../../docs/decisions/adr/admin/index.md`](../../docs/decisions/adr/admin/index.md)
· Railway runbook:
[`../../docs/steering/tech/admin/railway-deployment.md`](../../docs/steering/tech/admin/railway-deployment.md)
· Decision ledger:
[`../../docs/decisions/states.md`](../../docs/decisions/states.md).

## Quick Start

From the repository root (requires `ADMIN_EMAIL` and `ADMIN_PASSWORD`
environment variables):

```powershell
.\start.ps1 admin
```

Or directly via `apps/admin/scripts/run-admin.ps1`:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File apps\admin\scripts\run-admin.ps1
```

## Directory Layout

- `MostaqlK.Web.slnx` — Solution covering `MostaqlK.Admin`, the shared 5-tier
  `.NET` assemblies (`packages/`, `capabilities/`, `runtime/`, `sources/`),
  test suites, and verification tools
- `src/MostaqlK.Admin/` — Blazor Server Admin UI, DuckDB analytics projection,
  Hangfire jobs, and ASP.NET Core Identity
- `tests/` — `MostaqlK.Engine.Tests`, `MostaqlK.Admin.Tests`, `MostaqlK.E2E`,
  `MostaqlK.TestSupport` (shared testing API: generators, seeders, fakes), and
  `Fixtures/`
- `tools/` — `ParserTests` (1200+ headless parser, gate & contract checks),
  `StressTest`, and `admin-e2e.ps1`
- `scripts/` — `run-admin.ps1`
- `Dockerfile`, `.dockerignore`, `railway.json` — Linux container build and
  Railway deployment config

## Build, Test & Container

```powershell
dotnet test apps\admin\tests\MostaqlK.Engine.Tests\MostaqlK.Engine.Tests.csproj
dotnet test apps\admin\tests\MostaqlK.Admin.Tests\MostaqlK.Admin.Tests.csproj
dotnet run --project apps\admin\tools\ParserTests
```

```sh
docker build -f apps/admin/Dockerfile apps/admin
```
