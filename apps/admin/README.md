# MostaqlK Admin & Scraper Engine (`apps/admin`)

The `.NET 10` Blazor Admin dashboard (`MostaqlK.Admin`) and shared scraping/parsing engine (`MostaqlK.Engine`) used by both the Admin web portal and the MAUI app.

**Version:** `<Version>` in `src/MostaqlK.Admin/MostaqlK.Admin.csproj`; `MostaqlK.Engine` versions implicitly with the Admin. Release history: [`CHANGELOG.md`](CHANGELOG.md) (this directory). ADRs: [`docs/adr/`](docs/adr/); deployment runbook: [`docs/deployment/railway.md`](docs/deployment/railway.md); decision log: [`docs/decisions/states.md`](docs/decisions/states.md).

## Quick Start

From the repository root (requires `ADMIN_EMAIL` and `ADMIN_PASSWORD` environment variables):

```powershell
.\start.ps1 admin
```

Or directly via `apps/admin/scripts/run-admin.ps1`:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File apps\admin\scripts\run-admin.ps1
```

## Directory Layout

- `MostaqlK.Web.slnx` — Solution covering `MostaqlK.Admin`, `MostaqlK.Engine`, their test suites, and engine/MAUI verification tools
- `src/MostaqlK.Admin/` — Blazor Server Admin UI, DuckDB analytics projection, Hangfire jobs, and ASP.NET Core Identity
- `src/MostaqlK.Engine/` — Shared multi-source scraping, parsing, normalization, rate-limiting, and SQLite domain engine
- `tests/` — `MostaqlK.Engine.Tests`, `MostaqlK.Admin.Tests`, `MostaqlK.E2E`, and `Fixtures/`
- `tools/` — `ParserTests` (668+ headless parser & contract checks), `StressTest`, and `admin-e2e.ps1`
- `scripts/` — `run-admin.ps1`
- `Dockerfile`, `.dockerignore`, `railway.json` — Linux container build and Railway deployment config

## Build, Test & Container

```powershell
dotnet test apps\admin\tests\MostaqlK.Engine.Tests\MostaqlK.Engine.Tests.csproj
dotnet test apps\admin\tests\MostaqlK.Admin.Tests\MostaqlK.Admin.Tests.csproj
dotnet run --project apps\admin\tools\ParserTests
```

```sh
docker build -f apps/admin/Dockerfile apps/admin
```

