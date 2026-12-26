# Decision record — Relocate MostaqlK.Engine to packages/MostaqlK.Engine

- date: 2026-12-07 · commit: b9c5771 · app-version: maui 1.0.4.dev121 / admin
  1.0.2
- decided by: engineering architecture update · status: active · supersedes /
  superseded by: none

## Decision

We move the shared `MostaqlK.Engine` (`net10.0`) library out of
`apps/admin/src/MostaqlK.Engine/` into `packages/MostaqlK.Engine/` and
introduce a root solution `MostaqlK.slnx` alongside
`apps/admin/MostaqlK.Web.slnx`.

### Context

- **Question:** Where should the host-neutral `MostaqlK.Engine` assembly live
  in the multi-app repository, and how should cross-app solutions, Docker
  builds, and contract tests reference it?
- After the `apps/` split (`apps/maui`, `apps/admin`, `apps/web`),
  `MostaqlK.Engine` remained nested under `apps/admin/src/MostaqlK.Engine/`
  even though `apps/maui/MostaqlK.csproj`, `apps/maui/tools/*`,
  `apps/admin/src/MostaqlK.Admin/MostaqlK.Admin.csproj`, and
  `apps/admin/tools/*` all compile against it.
- Keeping a shared library inside one host's `src/` directory misled both
  readers and container/CI tooling into treating Engine code as Admin-owned and
  obscured the boundary between shared engine contracts and Blazor Admin host
  code.

### Options considered

- **Keep `MostaqlK.Engine` at `apps/admin/src/MostaqlK.Engine/`** — zero file
  moves, but `apps/maui` and MAUI tools must reach inside `apps/admin/src/`,
  reinforcing false Admin ownership.
- **Publish `MostaqlK.Engine` as a separate NuGet feed package** — decouples
  folders, but adds pack/restore/version-lockstep overhead for a single-repo
  solution where both hosts ship from the same commit.
- **Move `MostaqlK.Engine` to `packages/MostaqlK.Engine/` with root
  `MostaqlK.slnx` (chosen)** — expresses true shared-package ownership via a
  single `ProjectReference` move and keeps solution-wide builds unified without
  NuGet packaging friction.

### Rationale

Moving `MostaqlK.Engine` to `packages/MostaqlK.Engine/` aligns filesystem
layout with dependency direction: `apps/maui` and `apps/admin` sit at the same
tier as peers depending on `packages/MostaqlK.Engine/`, while `apps/web/`
remains a separate Bun/Astro surface. Adding root `MostaqlK.slnx` gives IDE and
CLI tooling a repo-level solution entry point while preserving
`apps/admin/MostaqlK.Web.slnx` for non-MAUI Linux container builds and CI
`dotnet format`.

Trade-off accepted: `apps/admin/Dockerfile` (whose build context is repo root
`.`) must explicitly `COPY` both `packages/MostaqlK.Engine/` and
`apps/admin/src/MostaqlK.Admin/`, and every `.csproj`/`.slnx` path and
`ParserTests` repo path helper had to be updated together.

### Consequences

- All `.NET` project references to Engine now target
  `packages/MostaqlK.Engine/MostaqlK.Engine.csproj`
  (`apps/maui/MostaqlK.csproj`,
  `apps/admin/src/MostaqlK.Admin/MostaqlK.Admin.csproj`,
  `apps/admin/tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj`,
  `apps/admin/tools/{ParserTests,StressTest}`,
  `apps/maui/tools/{CrashPathTests,DbMigrationTests,ToastLab}`).
- `apps/admin/tools/ParserTests/RepoPaths.cs` centralizes
  `EngineRoot = "packages/MostaqlK.Engine"` so source-scan contract tests no
  longer hardcode `apps/admin/src/MostaqlK.Engine`.
- `apps/admin/Dockerfile` copies `packages/MostaqlK.Engine/` before
  `dotnet restore` so Linux container builds succeed without copying
  `apps/maui`.
- Versioning remains coupled per `AGENTS.md`: `MostaqlK.Engine` has no separate
  release version and continues to version implicitly with `apps/admin`
  (`1.0.2`) and `apps/maui` (`1.0.4.dev121`).

### Reversal boundary

Reversible by moving `packages/MostaqlK.Engine/` and updating the project paths
in `MostaqlK.slnx`, `apps/admin/MostaqlK.Web.slnx`, `apps/admin/Dockerfile`,
`apps/admin/tools/ParserTests/RepoPaths.cs`, `tools/quality-gate.ps1`, the
referencing `.csproj` files, and repository docs (`AGENTS.md`,
`.repertoire/.steering/base/structure.md`). No database schema, runtime API, or
namespace (`MostaqlK.*`) changed.
