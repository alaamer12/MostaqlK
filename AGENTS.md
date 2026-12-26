# MostaqlK - Agent Rulebook

Instructions for AI agents working in this repository. Follow them on every
task, including work delegated to
subagents. This file is a rulebook: it states what you must do and what you
must read. It does not describe
the system — the files it points to do that.

> **Reconciled with the filesystem on 2026-10-28, 2026-12-06, 2026-12-07,
> 2026-12-10, and 2026-12-16** (5-tier `/topology` split retiring the legacy
> Engine monolith + `packages/MostaqlK.Types` three-tier `/typing` assembly +
> unified map-first `docs/` & interactive `design/` studio retiring
> `.repertoire/` + separate MAUI `DesktopVersion`/`MobileVersion` tracks): the
> repo follows a 5-tier root layout — `apps/` (`apps/desktop` & `apps/mobile`
> `.NET 11 MAUI` clients, `apps/admin` Blazor admin, `apps/telegram` headless
> Telegram bot, `apps/web` Astro + bun + PocketBase),
> `capabilities/MostaqlK.Capabilities` (pure zero-I/O, zero-NuGet domain
> capabilities), `sources/MostaqlK.Sources.{Mostaql,Nafezly,Upwork,Elharefa}` (isolated
> per-site modules), `runtime/MostaqlK.Runtime` (stateful
> persistence/HTTP/pipelines/`InProcessAuthorityBus`), and `packages/`
> (`packages/MostaqlK.Types` `/typing` Primitives/Brands/Shapes +
> `packages/MostaqlK.Foundation` Bugfree/contracts/`IAuthorityBus` +
> `packages/MostaqlK.Maui.Shared` shared MAUI UI/ViewModel library) — anchored
> by root `MostaqlK.slnx`.
> **If a path or rule in this file does not exist or contradicts the code, the
> filesystem wins — fix
> this file and say so, rather than following the stale instruction.**

---

## 1. Agent Instructions

Stable behavioral rules, independent of version, channel, or phase.

- **Filesystem wins.** A path that does not exist or a rule the code
  contradicts is a defect in this file:
  fix it in the same change and report it, never follow the stale instruction.
- **Do not contradict the unified docs**
  ([`docs/steering/index.md`](docs/steering/index.md),
  [`docs/index.md`](docs/index.md)) without verifying the codebase first;
  when shipped vs canary or planned specs differ,
  [`docs/releases.md`](docs/releases.md) + the higher active scope win for the
  feature covered and any
  disagreement is reported, not silently resolved.
- **Use at least ONE skill** for any work that changes code, runs audits, or
  executes a workflow; read its
  `SKILL.md` in full. Not required for pure questions or read-only work. The
  per-skill table is section 10.
- **State which skill(s) you used** when reporting results, so the claim is
  checkable.
- **Minimal diffs.** Restrict edits to the lines being changed; preserve
  incumbent formatting; do not
  reformat files nobody asked you to touch.
- **Ask before deleting** standalone files or directories you did not create in
  this session.

---

## 2. Mandatory Context

**Read these at the start of every conversation, regardless of the task, and
keep them in mind for every
decision.** Each index file is a router, not the answer — follow its links to
the specific document that
answers your question.

**Docs root:** the repository root (`.`). Documentation is unified cleanly
under `docs/` (every directory carries an `index.md` map) and visual
prototypes/assets live under `design/`. Every pointer in this file is
repo-root-relative.

### 2.1 Active context

| Dimension | Active                                                                                                                                                                                                                    | Recognized by — what the value governs                                                                                                                                                                                                                       | Out of scope — do not read or apply                                                                                                                               |
| --------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Wave      | **v4** (personalization + competitor analysis)                                                                                                                                                                            | Status badges in `docs/releases.md`, `docs/pages/`, `docs/features/`, and `design/surfaces/` (`shipped (main)` / `canary` / `planned`); active v4 requirements live in `docs/features/personalization-and-competitor-analysis.md`                            | `planned` future items in `docs/features/planned-roadmap.md` unless explicitly requested                                                                          |
| Channel   | **canary** (integration branch; stable ships from `main`)                                                                                                                                                                 | `-p:Channel=canary` build flag → `CHANNEL_CANARY` → `.Canary` suffix on every persistent OS identity and a separate `%LocalAppData%\MostaqlK.Canary` data root                                                                                               | stable-only assumptions (e.g. expecting a `dev` tag on a `main` build)                                                                                            |
| App       | the surface the task touches: `apps/desktop` (**Desktop**), `apps/mobile` (**Mobile**), `packages/MostaqlK.Maui.Shared` (shared MAUI library), `apps/admin`, `apps/telegram`, `apps/web`, or a shared 5-tier core library | File paths; Desktop (`DesktopVersion` in `apps/desktop/MostaqlK.Desktop.csproj`) and Mobile (`MobileVersion` in `apps/mobile/MostaqlK.Mobile.csproj`) track independently; Admin, Telegram, and Web track in their own project/package manifests (section 3) | rules of a sibling app or platform surface that do not apply (e.g. bun tooling inside `apps/desktop`/`apps/mobile`, Windows compositor APIs inside `apps/mobile`) |

Never mix documentation, requirements, or rules across dimensions. If a file
belongs to an excluded context,
treat it as absent. Named exception, recorded not hidden: v4 *claims* the
chrome reversal (rail
physical-right, radar physical-left) that `MainWindowWindowsLayout.xaml` does
not yet render — the gap is
documented in
[`docs/features/personalization-and-competitor-analysis.md`](docs/features/personalization-and-competitor-analysis.md) and [`design/surfaces/desktop/index.md`](design/surfaces/desktop/index.md). <!-- markdownlint-disable-line MD013 -->

### 2.2 Files to read

| File                                                                                                                                                                                                                        | Purpose                                                                                                                                                                                                                                                                                                            |
| --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| [`docs/index.md`](docs/index.md)                                                                                                                                                                                            | **Master documentation router** — Surface × Version × Channel matrix and map of every `docs/` subtree.                                                                                                                                                                                                             |
| [`docs/steering/perception/idea.md`](docs/steering/perception/idea.md)                                                                                                                                                      | Product vision, target freelance platforms, core workflow, and explicit non-goals.                                                                                                                                                                                                                                 |
| [`docs/releases.md`](docs/releases.md)                                                                                                                                                                                      | Branching (`main` vs `canary`), channel isolation, and independent Desktop/Mobile/Admin/Web versions.                                                                                                                                                                                                              |
| [`docs/steering/index.md`](docs/steering/index.md)                                                                                                                                                                          | Two-tier `perception/` (product domain) & `tech/` (repo layout, stack, concurrency, playbooks) partitioned by Shared, Desktop, Mobile, Admin, and Web.                                                                                                                                                             |
| [`docs/architecture/index.md`](docs/architecture/index.md)                                                                                                                                                                  | 12 evergreen cross-cutting technical pillars (language, typing, errors, UI/animation, DB, settings, cross-platform, seams, styling, display, media, testing).                                                                                                                                                      |
| [`docs/contract/index.md`](docs/contract/index.md)                                                                                                                                                                          | Cross-layer ownership contracts (`OoU` / `AoU`), including [`docs/contract/animation_safety.md`](docs/contract/animation_safety.md) and [`docs/steering/tech/shared/backend-ui-contract.md`](docs/steering/tech/shared/backend-ui-contract.md).                                                                    |
| [`docs/pages/index.md`](docs/pages/index.md)                                                                                                                                                                                | Complete route & screen universe across Desktop, Mobile, Admin, and Web with `main`/`canary` lifecycle status.                                                                                                                                                                                                     |
| [`docs/features/personalization-and-competitor-analysis.md`](docs/features/personalization-and-competitor-analysis.md)                                                                                                      | Active v4 record: personalization and competitor analysis, requirements R1–R6, factors A–F, decisions **D1–D67**, corrections **C1–C20**. Read before any v4 code.                                                                                                                                                 |
| [`docs/reference/configuration-reference.md`](docs/reference/configuration-reference.md)                                                                                                                                    | Settings table with **Storage** column and scope rulings — readable mirror of `SettingsCatalog.Builtin`, checked by `ParserTests` (section 19).                                                                                                                                                                    |
| [`docs/UNITS.md`](docs/UNITS.md)                                                                                                                                                                                            | Router for the per-app unit catalogs under [`docs/units/`](docs/units/index.md) (`maui.md`, `shared.md`, `admin.md`, `web.md`). **Read before any implementation or planning** — the router plus the catalog for the active app surface; reuse/extend, and add a row in the same task if a new unit is introduced. |
| [`docs/contract/index.md`](docs/contract/index.md)                                                                                                                                                                          | Cross-layer ownership contracts (`/contract`, 25 files) across Storage, Pure Domain, Runtime/Sources, and App Hosts.                                                                                                                                                                                               |
| [`docs/TYPES_CATALOG.md`](docs/TYPES_CATALOG.md)                                                                                                                                                                            | Authoritative `/typing` Tier-1/2/3 registry (`Primitives`, `Brands`, `Shapes`) and explicit Boundary Classification Table enforced by `TypingTiersGate`.                                                                                                                                                           |
| [`docs/decisions/repository-topology.md`](docs/decisions/repository-topology.md)                                                                                                                                            | **Active 5-tier Topology ADR:** binary placement rules, dependency DAG matrix, `IAuthorityBus` seam, and `TopologyBoundaryGate` enforcement.                                                                                                                                                                       |
| [`docs/feature-flags/index.md`](docs/feature-flags/index.md)                                                                                                                                                                | `scale`-tier `/ff` × full `/fc` matrix registry (tier-owned flag catalogs + `README.md` registry), unified axes, precedence, and data-safety rule.                                                                                                                                                                                                         |
| [`docs/decisions/index.md`](docs/decisions/index.md)                                                                                                                                                                        | Unified ADRs (`core/`, `maui/`, `admin/`, `web/`), `/dtb` records, and execution ledger (`states.md`).                                                                                                                                                                                                             |
| [`docs/reference/sync-blocks.md`](docs/reference/sync-blocks.md)                                                                                                                                                            | Multi-home meanings that must sync (settings catalog mirror, version declaration sites, UI units).                                                                                                                                                                                                                 |
| [`CHANGELOG.md`](CHANGELOG.md)                                                                                                                                                                                              | Index of the per-app changelogs — history lives in `apps/*/CHANGELOG.md`, never here.                                                                                                                                                                                                                              |
| [`apps/desktop/CHANGELOG.md`](apps/desktop/CHANGELOG.md) · [`apps/mobile/CHANGELOG.md`](apps/mobile/CHANGELOG.md) · [`apps/admin/CHANGELOG.md`](apps/admin/CHANGELOG.md) · [`apps/web/CHANGELOG.md`](apps/web/CHANGELOG.md) | Per-app release history — read the one for the app you are changing (`devN` in Desktop; `mobile-devN` in Mobile).                                                                                                                                                                                                  |
| [`docs/postmortems/index.md`](docs/postmortems/index.md)                                                                                                                                                                    | Incident postmortems — the dump-parsing recipe (§12 of `published-layout-dispatcher-failfast-2026-10-28.md`) lives here.                                                                                                                                                                                           |

Shared/base context reads apply in every active context. These are the source
of truth for project
context; do not contradict them without verifying the codebase first.

---

## 3. How To

Procedures and policy-shaped rules, inline by choice (no separate how-to docs
exist yet — when one is
created it is registered in section 2 and routed here). **Read this section
before working a task class.**

### Branching & release channels

- **`canary` is the integration branch.** All new work lands on `canary` first;
  do not commit directly to
  `main`. `main` advances only by owner-approved merge of `canary`.
- **CI per branch:** push to `canary` publishes a GitHub prerelease
  `v{ApplicationDisplayVersion}-canary`;
  push to `main` publishes a stable `v{Version}`. Release jobs fire **only** on
  `canary`/`main` — other
  branches (e.g. `canary-all`) get the `quality` job but no release.
- **Channel isolation:** the canary build appends `.Canary` to every persistent
  OS identity (data root,
  mutexes, AppInstance key, AUMID, toast COM CLSID, HKCU Run value, tray temp
  dir) so stable and canary run
  side by side. Single source:
  `packages/MostaqlK.Foundation/Core/Platform/ChannelIdentity.cs`; CI
  passes `-p:Channel=canary`.
- **Database:** canary carries the newest schema; an older `main` build cannot
  open a canary DB.

### Versioning & changelogs — per app, each owns its own

| App                                                                                           | Version declared in                                                                                                                                      | Format                                                                                 | Changelog                                             |
| --------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------- | ----------------------------------------------------- |
| `apps/desktop` (Desktop MAUI)                                                                 | `apps/desktop/MostaqlK.Desktop.csproj` (`Label="DesktopVersion"` — `ApplicationDisplayVersion`, `ApplicationVersion`, `Version`, `InformationalVersion`) | `MAJOR.MINOR.PATCH.TAG{n}`, e.g. `1.0.4.dev123`; stable drops the `dev` tag            | `apps/desktop/CHANGELOG.md` (`dev{N}` headings)       |
| `apps/mobile` (Mobile MAUI)                                                                   | `apps/mobile/MostaqlK.Mobile.csproj` (`Label="MobileVersion"` — `net11.0-android` / `net11.0-ios`)                                                       | `MAJOR.MINOR.PATCH.TAG{n}`, e.g. `0.1.0.dev1`; `ApplicationId` `com.mostaqlk[.canary]` | `apps/mobile/CHANGELOG.md` (`mobile-dev{N}` headings) |
| `apps/admin` + shared `.NET` libraries (`packages/`, `capabilities/`, `runtime/`, `sources/`) | `apps/admin/src/MostaqlK.Admin/MostaqlK.Admin.csproj` (`<Version>`)                                                                                      | SemVer; shared tier libraries version implicitly with Admin                            | `apps/admin/CHANGELOG.md`                             |
| `apps/web`                                                                                    | `apps/web/package.json` (`version`)                                                                                                                      | SemVer                                                                                 | `apps/web/CHANGELOG.md`                               |
| `apps/telegram` (Telegram Bot)                                                                | `apps/telegram/MostaqlK.Telegram.csproj` (`<Version>`)                                                                                                   | SemVer                                                                                 | `apps/telegram/CHANGELOG.md`                          |

- **Every change that needs a rebuild increments the owning app's tag** (`dev1`
  → `dev2` … for MAUI;
  SemVer bump rules for admin/web) **and** `ApplicationVersion` (build code)
  where the app has one. Do not
  change a base version unless asked.
- **Changelog duty:** a user-visible change adds an entry to **that app's**
  `CHANGELOG.md` in the same
  change. Root `CHANGELOG.md` is an index only — never add entries there.
- **Per-version data (desktop):** app data lives in the channel root
  (`%LocalAppData%\MostaqlK[.Canary]\`); logs/crashes under
  `<channel-root>\<version-tag>\`
  (`AppPaths.VersionDirectory`); `AppPaths.PurgeOldLogs` applies 7-day
  retention; first launch of a new
  tag copies missing Data/Settings from the newest older version folder.

### Building & quality gates

- **One command:**
  `powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1`.
  Flags:
  `-Quick` (ParserTests + CrashPathTests, ~12 s), `-Build` (Windows canary +
  stable), `-Android`,
  `-Smoke` (canary/stable coexistence smoke), `-AdminE2E` (published-admin
  Playwright),
  `-FormatChanged` (scope format check to the working diff). Exit 0 only if
  every selected step passed.
- `EnforceCodeStyleInBuild` is on — `.editorconfig` violations fail the build.
  `IDE0051`/`IDE0052` stay
  `suggestion` on purpose (one TFM cannot see another platform's partial
  members).
- **Analyzer stack (warnings-only baseline):** root `Directory.Build.props`
  adds Meziantou.Analyzer,
  SonarAnalyzer.CSharp, Microsoft.VisualStudio.Threading.Analyzers,
  Roslynator.Analyzers,
  Microsoft.CodeAnalysis.BannedApiAnalyzers (banned surface: root
  `BannedSymbols.txt` — no
  `DateTime.Now`/`Today`, no `Newtonsoft.Json`), SecurityCodeScan.VS2019, and
  ErrorProne.NET
  (CoreAnalyzers + Structs) to every project except `tools/` directories (dev
  utilities; several
  treat warnings as errors and trip UI-threading rules by design). Findings are
  warnings, never
  errors — severity tiers and the ratchet path live in root `.globalconfig`;
  `dotnet format`'s
  analyzer-fix pass is therefore NOT a gate (the quality gate verifies
  whitespace + IDE style
  only). `Microsoft.CodeAnalysis.PublicApiAnalyzers` is additionally
  conditioned onto
  `MostaqlK.Types` and `MostaqlK.Foundation` only — their
  `PublicAPI.Shipped.txt`/
  `PublicAPI.Unshipped.txt` files freeze the public surface (RS0016/RS0017).
  XAML compiled
  bindings are on (`MauiEnableXamlCBindingWithSourceCompilation`): every
  `x:DataType`-scoped
  binding is compile-checked (XC0022/XC0045); `xstyler` (local tool,
  `apps/desktop/xamlstyler.json`)
  owns XAML formatting and is verified by the gate.
- **Central Package Management:** all NuGet versions live in root
  `Directory.Packages.props`
  (`ManagePackageVersionsCentrally=true` in `Directory.Build.props`); `.csproj`
  files carry
  `PackageReference Include=` with NO `Version=`. Bump versions in the props
  file only.
- **Coverage floor:** the quality gate runs Engine.Tests a second time with
  `Microsoft.Testing.Extensions.CodeCoverage` and fails if Cobertura line
  coverage drops below
  40% (deliberately below the current ~45% so it ratchets up, never down).
  Raise the floor in
  `tools/quality-gate.ps1` as coverage grows. Reports land under
  `scratch/quality-gate/*-coverage/`.
- **Hooks are opt-in and the owner's:** `git config core.hooksPath .githooks`
  enables
  `.githooks/pre-commit`/`pre-push`. Agents must not run that `git config`.
- **Solutions:** root `MostaqlK.slnx` spans `packages/` (`MostaqlK.Types`,
  `MostaqlK.Foundation`), `capabilities/` (`MostaqlK.Capabilities`), `runtime/`
  (`MostaqlK.Runtime`), `sources/` (`MostaqlK.Sources.Mostaql`,
  `MostaqlK.Sources.Nafezly`, `MostaqlK.Sources.Upwork`,
  `MostaqlK.Sources.Elharefa`), `apps/admin`, tests, and headless tools;
  `apps/admin/MostaqlK.Web.slnx` covers the non-MAUI subset used in Linux
  container builds and CI formatting.
- **New invariant?** Put the check in `apps/admin/tools/ParserTests`
  (`RepoPaths.cs` — root/tier path helpers covering `packages/MostaqlK.Types`,
  `packages/MostaqlK.Foundation`, `capabilities/MostaqlK.Capabilities`,
  `runtime/MostaqlK.Runtime`, and `sources/MostaqlK.Sources.*`) as a source
  scan with a
  `scanned >= N` floor (a scan matching nothing must not pass silently), and
  state the rule in the
  steering doc that owns the topic. Active drift gates in `ParserTests`
  (`TopologyBoundaryGate`, `SchemaParityGate`,
  `RepositoryOwnershipGate`, `BugfreeLayerAndGuardGate`, `FeatureFlagGate`,
  `DocsIntegrityGate`,
  `CapabilityAndLexiconGate`, `TypingTiersGate`,
  `TestNoSourceIdStringLiteralsInSharedCode` covering MAUI, shared 5-tier
  libraries, and
  `apps/admin/src/MostaqlK.Admin`, plus the test-architecture gates
  `RingBudgetGate` (ring manifest
  `docs/architecture/testing/test-ring-manifest.json`), `TestDataLiteralGate`
  (No-String ratchet), `MockFreeCoreGate`,
  `FakeDriftGate`, `OrphanFakeGate`, `LiveLaneGate`, and
  `DatabaseIsolationGate` — binding spec
  `docs/architecture/testing/testing-architecture.md`,
  program `docs/architecture/testing/test-architecture-program.md`)
  mechanically enforce 5-tier `.csproj` DAG boundaries, schema parity, core
  repository ownership,
  Bugfree layer direction/guards (including duplicated digit-loop,
  diacritics-regex, and
  `CanonicalValueNormalizer` vocabulary/Arabic-literal bans plus
  `Core/Languages` tree invariants),
  feature-flag hygiene, and source
  capability/lexicon/dictionary/normalizer/`/typing` tiers
  contracts (including zero hardcoded Arabic literals in Core logic, zero raw
  CLR primitive leaks in
  `MostaqlK.Types/{Brands,Shapes}` or audited pure domain code, and XML
  `<summary>` docstrings
  across `MostaqlK.Types/{Primitives,Brands,Shapes}`,
  `Foundation/Core/Languages/`, and
  `Capabilities/Core/{Capabilities,Terminology,Canonical}/`);
  unit/integration checks live in `apps/admin/tests/MostaqlK.Engine.Tests`
  (`BugfreeTests.cs`,
  `FeatureFlagsTests.cs`, `SchemaModuleTests.cs`,
  `CapabilityOrchestratorTests.cs`,
  `CanonicalNormalizerAndDriftTests.cs`, `FieldDriftLoggerTests.cs`,
  `TypingPrimitivesTests.cs`,
  `TypingBrandsTests.cs`, `LanguageDictionaryTests.cs`,
  `LanguageAndMultiscriptStressTests.cs`) and
  `apps/admin/tests/MostaqlK.Admin.Tests` (`SchemaMigrationTests.cs`).

### Shell & commands

- The agent shell is Git Bash; the repo's scripted tooling is **PowerShell**
  (`tools/*.ps1` plus
  `apps/desktop/tools/*.ps1` / `apps/admin/tools/*.ps1`; CI runs `pwsh`).
- **Run scripts with `-File`, never inline `-Command`** — bash expands `$vars`
  first and mangles the
  script. Keep `.ps1` files **ASCII** (PS 5.1 reads BOM-less UTF-8 as ANSI; an
  em-dash becomes a string
  delimiter). One command at a time — no `&&`/`||` chains unless unavoidable.
- **Long steps go to the background** with output to a log (`dotnet format` ~90
  s, android build ~130 s,
  publish ~2 min, smoke several minutes). **Multi-step probes** → throwaway
  script under `scratch/`,
  delete when finished (`scratch/` is git-excluded — never force-add).
- **Toolchain:** .NET SDK + `dotnet`, MAUI workloads (`maui-windows`,
  `maui-android`), Python for
  `apps/desktop/tools/*.py`
  (`pip install -r apps/desktop/tools/requirements.txt`), and **bun/bunx only
  inside `apps/web`** — `apps/desktop`, `apps/mobile`, and `apps/admin` have no
  JS toolchain.

### Environment & configuration

- **Environment SSOT:**
  [`docs/decisions/environment-ssot.md`](docs/decisions/environment-ssot.md).
  One canonical mode variable `MOSTAQLK_ENV` (`dev|test|staging|production`,
  aliases at the parse boundary only; `apps/web` maps `APP_ENV` onto the same
  semantics; toolchain vars `NODE_ENV`/`ASPNETCORE_ENVIRONMENT` are never
  repurposed). Call sites ask **capabilities**
  (`EnvironmentShorthands.CanUseDevShortcuts()` etc.), never `mode == "dev"`.
  Raw env reads are confined to one seam per surface (`AdminEnvironment`,
  `TelegramEnvironment`, `apps/web/scripts/env.mjs` + `astro:env`,
  `EnvironmentHostMode` in MAUI `MauiProgram`s, `ProcessEnvironment` in shared
  tiers) — enforced by `EnvironmentSeamGate` + `EnvironmentHygieneGate`
  (ParserTests). Every variable is declared in `EnvironmentRegistry`;
  `.env.example` templates must match it (`env-drift` gate).
- **`apps/web`, `apps/admin`, and `apps/telegram` carry `.env` configuration
  templates** (`apps/web/.env.example`: `SITE_URL`, `PB_URL`,
  `SESSION_SECRET`, `SMTP_*`; `apps/admin/.env.example`, loaded by
  `DotEnvLoader`; `apps/telegram/.env.example`, auto-loaded by
  `TelegramEnvironment`). `apps/desktop` and `apps/mobile` have no `.env` files
  — never create them there. Never read or commit live `.env` values.

| Surface                      | Where it lives                                                                                                                                                         | Owner in code                                                                                                                                                                                                                                                      |
| ---------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| User settings                | `preferences.dat` in the channel root: JSON containers keyed `""` (system/flat), `"mostaql"`, `"nafezly"`                                                              | `ISettingsRepository` (`packages/MostaqlK.Foundation/Core/Sources/ISettingsRepository.cs`); `ScopedSettings` (`capabilities/MostaqlK.Capabilities/Core/Sources/ScopedSettings.cs`) routes by `SettingsDescriptor.Scope`; every persisted name is in `SettingsKeys` |
| Feature flags (`scale` `/ff`) | Canonical `ops.*`/`rel.*`/`exp.*`/`perm.*` keys per tier catalog (`MostaqlKFlags`, `MobileFlags`, `AdminFlags`, `TelegramFlags`); precedence: ancestor ceiling → `IAuthorityBus` override → `MOSTAQLK_FF_*` env → `IFeatureFlagSource` (settings → admin 3NF → remote) → targeting rules → `SafeDefault`; consume ONLY via per-tier Domain Facades | `packages/MostaqlK.Foundation/Core/FeatureFlags/` (pure engine: `FlagRuleEngine`, `IFeatureFlagSource`, `FlagTargetingRule`) + tier flag catalogs + [`docs/feature-flags/index.md`](docs/feature-flags/index.md) + ADR [`ff-scale-and-fc-matrix-architecture.md`](docs/decisions/ff-scale-and-fc-matrix-architecture.md) |
| Project data                 | `mostaqlk.db` / `admin_live.db` (SQLite; `schema_module_migrations` + `PRAGMA user_version` for Core)                                                                  | `runtime/MostaqlK.Runtime/Infrastructure/Database/` (`Schema/` with `ISchemaModule`, `SchemaMigrationRunner`, `CoreSchemaCatalog`, `CoreSchemaModule`; `Migrations/`; `DbWriteContext`, `WritePolicies`)                                                           |
| Session cookies              | Encrypted rows in the DB, per-descriptor `CookieSecretKey`                                                                                                             | `runtime/MostaqlK.Runtime/Services/CookieStore.cs`, `CookieStoreProvider.cs`                                                                                                                                                                                       |
| Start-with-system            | HKCU `…\CurrentVersion\Run`, channel-isolated value name                                                                                                               | `packages/MostaqlK.Maui.Shared/Services/StartupService.cs` + `apps/desktop/Platforms/Windows/StartupService.Windows.cs`                                                                                                                                            |
| Channel identity             | Compiled via `-p:Channel=canary\|stable`; all persistent OS identity derives from one file                                                                             | `packages/MostaqlK.Foundation/Core/Platform/ChannelIdentity.cs` — never hand-write a `.Canary` suffix, mutex name, AUMID or CLSID                                                                                                                                  |

- **Opt-in diagnostic env vars** (all off in normal launches, and dead unless
  the mode capability permits them —
  dev/test hooks require `CanUseDevShortcuts`/`CanUseTestMocks`, seeded-data
  hooks require `CanUseLocalSeededData`):
  `MOSTAQLK_DIAG_COM=1` (first-chance
  exceptions with live stack), `MOSTAQLK_DIAG_NET=1` (every outbound site
  request),
  `MOSTAQLK_NO_WATCHDOG=1`, `MOSTAQLK_TEST_RADAR_FAULT=1` (DEBUG only),
  `MOSTAQLK_TRACE_FEED=1`
  (feed lifecycle trace; Debug defaults on, `=0` silences),
  `MOSTAQLK_TEST_DATA_ROOT=<abs path>`
  (isolated app-data tree + OS objects for observing a real launch; refuses
  relative/production
  paths). Mechanism notes:
  [`docs/postmortems/index.md`](docs/postmortems/index.md).
- **Never paste, log, or commit a cookie value, a secret, or a user's database
  row.** Describe the
  shape of the data if a bug report needs it.

### Debugging

- **Try multiple approaches**; if the code looks correct, do not stop at one
  failed attempt.
- **Escalate in this order** (each step has a real artifact):
  1. **Logs:** `%LocalAppData%\MostaqlK[.Canary]\<version-tag>\log\<date>\` —
     `interaction-log.txt`
     (pid-tagged `MARK`/`FAULT`/`NET`), `startup-debug.log`, `heartbeat.log`,
     `crash.log`.
  2. **Confirm the data:** read-only SQLite query against the channel's
     `mostaqlk.db`, or
     `dotnet run --project apps/desktop/tools/DbMigrationTests`. Never open the
     DB write-mode ad hoc.
  3. **Isolate the layer:** drive the service/pipeline from a scratch console
     or a
     `apps/admin/tools/ParserTests`-style harness to separate service faults
     from UI/routing.
  4. **Native crashes:** `0xC000027B`/`0xC0000409` leave only a WER dump in
     `%LocalAppData%\CrashDumps`; the full minidump recipe is
     `docs/postmortems/published-layout-dispatcher-failfast-2026-10-28.md` §12,
     `apps/desktop/tools/enable-full-dumps.ps1 -Restore` for full dumps.
- Scratch debug files read configuration from the same surfaces above — never
  hardcode a secret or
  connection string — and are deleted when finished.

### Repository topology & tier contracts (5-tier architecture)

Top-level `.NET 11` structure follows
[`docs/decisions/repository-topology.md`](docs/decisions/repository-topology.md).
Every new module or `<ProjectReference>` edge must satisfy its tier's defining
question and the acyclic DAG:

| Tier            | Project(s)                                                                                 | Allowed Outbound Deps                                | Prohibited                                                                                                                                                 |
| --------------- | ------------------------------------------------------------------------------------------ | ---------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `apps/`         | `apps/desktop`, `apps/mobile`, `apps/admin`, `apps/telegram`, `apps/web` (no .NET deps)    | `capabilities/`, `sources/`, `runtime/`, `packages/` | Cross-app imports (`desktop` <-> `mobile` <-> `admin` <-> `telegram`); authoring reusable cross-target domain scoring/classification solely inside one app |
| `capabilities/` | `capabilities/MostaqlK.Capabilities`                                                       | `packages/` (`Types`, `Foundation`) only             | Zero I/O, zero NuGet deps (no SQLite, DuckDB, `HttpClient`, `HtmlAgilityPack`, Hangfire, MAUI, Blazor, OS APIs)                                            |
| `sources/`      | `sources/MostaqlK.Sources.Mostaql`, `sources/MostaqlK.Sources.Nafezly`, `sources/MostaqlK.Sources.Upwork`, `sources/MostaqlK.Sources.Elharefa`                     | `packages/`, `capabilities/`, `runtime/` (acyclic)   | Referencing sibling `MostaqlK.Sources.*` projects, UI/notification hosts, or analytics DBs                                                                 |
| `runtime/`      | `runtime/MostaqlK.Runtime`                                                                 | `packages/`, `capabilities/`                         | Referencing `sources/*` or `apps/*`; embedding UI frameworks or site-specific HTML literals                                                                |
| `packages/`     | `packages/MostaqlK.Types`, `packages/MostaqlK.Foundation`, `packages/MostaqlK.Maui.Shared` | `Foundation` -> `Types`; `Maui.Shared` -> core tiers | `Types`/`Foundation` referencing `apps/`/`capabilities/`/`sources/`/`runtime/`; `Maui.Shared` referencing `apps/*`                                         |

- **Intra-app live mutations flow through `IAuthorityBus`:** UI/Settings
  Writers never reach directly into running background pipelines; they publish
  typed authority signals (`packages/MostaqlK.Foundation/Authority/`)
  dispatched by `InProcessAuthorityBus` (`runtime/MostaqlK.Runtime/Authority/`).
- **No junk drawers:** Never re-create the retired `MostaqlK.Engine`, or root
  `common/`, `utils/`, `helpers/`, or `shared/` folders.

### Shared primitives — reuse instead of inventing

This is a multi-app repo using a 5-tier `.NET 11` library split: `apps/desktop`
and `apps/mobile` are the independent `.NET 11 MAUI` clients over
`packages/MostaqlK.Maui.Shared`, `apps/admin` hosts
the Blazor admin, shared libraries live in `packages/` (`MostaqlK.Types`,
`MostaqlK.Foundation`),
`capabilities/` (`MostaqlK.Capabilities`), `runtime/` (`MostaqlK.Runtime`), and
`sources/` (`MostaqlK.Sources.*`)
(wired via root `MostaqlK.slnx` and `apps/admin/MostaqlK.Web.slnx`), and
`apps/web` is the Astro/bun
site. There are no `@kit/*` imports. The equivalents:

| Need                                                                   | Use                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                          |
| ---------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| An operation that can fail                                             | `packages/MostaqlK.Foundation/Core/Result.cs` (`Result<T>`) + `packages/MostaqlK.Foundation/Core/DomainError.cs` — errors are values; propagate `Result.IsError` or report via `InteractionLogger.Failure`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                   |
| Intra-app live authority signaling                                     | `packages/MostaqlK.Foundation/Authority/` (`IAuthorityBus`, `IAuthoritySignal`, `AuthorityEnvelope`, `AuthoritySignals`) + `runtime/MostaqlK.Runtime/Authority/InProcessAuthorityBus.cs`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                     |
| Single-origin value conventions, parsing, keys, jitter, and policies   | the 4 downward-only `/bugfree` layers across `packages/MostaqlK.Foundation/Core/{Conventions,Primitives,Shorthands}/` and `capabilities/MostaqlK.Capabilities/Core/Business/`, contracted in [`docs/contract/index.md`](docs/contract/index.md)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                              |
| `/typing` three-tier Primitives, Brands & Shapes                       | `packages/MostaqlK.Types/{Primitives,Brands,Shapes}/` (`Plain*`, `NonEmptyString`, `LowercaseString`, `UppercaseString`, `NonNegative*`, `Positive*`, `PercentageDecimal`, `FiniteDouble`, `UtcInstant`, `EnumPrimitives`, `SourceId`, `CapabilityId`, `FeatureFlagKey`, `SettingKey`, `LanguageTag`, `LabelKey`, `FieldKey`, `SectionKey`, `CurrencyIso`, `FailureCode`, `AdminPageKey`, `BudgetBandKey`, `ExtractionPath`, `AnalyticsCohort`, `SiteProjectId`, `InternalProjectId`, `OwnerId`, `EntityCompositeKey`, `SecretCookie`, `AuthToken`, `DurationDays`, `ProposalCount`, `RateLimitRpm`, `PollIntervalSeconds`, `ProjectTitle`, `ProjectUrl`, `SkillName`, `VersionTag`, `FilePathBrand`, `UtcTimestamp`, `DiagnosticMessage`, `TableName`, `ColumnName`, `SchemaColumnRef`, `AsyncOperationState<TData>`), indexed in [`docs/TYPES_CATALOG.md`](docs/TYPES_CATALOG.md) & [`docs/contract/typed_domain_primitives.md`](docs/contract/typed_domain_primitives.md) |
| OCP language packs, fallback chains, localized labels & lexical rules  | `packages/MostaqlK.Foundation/Core/Languages/` (`LanguageDictionaryService`, `BuiltInLanguagePacks`, `ILanguagePack`, `LexicalNumericRule`, `DurationUnitScale`), contracted in [`docs/contract/language_pack_resolution.md`](docs/contract/language_pack_resolution.md)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                     |
| Modular SQLite schemas & transactional writes                          | `runtime/MostaqlK.Runtime/Infrastructure/Database/Schema/` (`ISchemaModule`, `SchemaMigrationRunner`, `CoreSchemaCatalog`, `CoreSchemaModule`) and `DbWriteContext` + `WritePolicies` on Runtime repositories                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                |
| Runtime feature flags (`scale`-tier `/ff` × full `/fc`)                    | `packages/MostaqlK.Foundation/Core/FeatureFlags/` (pure engine only) + tier-owned flag catalogs (`MostaqlKFlags` in `capabilities/`, `MobileFlags`/`AdminFlags`/`TelegramFlags` in apps) + per-tier Domain Facades + [`docs/feature-flags/index.md`](docs/feature-flags/index.md)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                       |
| A reusable UI block or behavior                                        | an existing unit from the [`docs/UNITS.md`](docs/UNITS.md) router → [`docs/units/`](docs/units/index.md) catalog for the active app — reuse/extend; add a row the same task if genuinely new                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                 |
| Anything about a site/platform                                         | `capabilities/MostaqlK.Capabilities/Core/Sources/` (`ISourceDescriptor`, `SourceRegistry`, `FieldCatalog`, `PlatformEnablement`, `ScopedSettings`, `NotificationMute`, `SourceCadence`, `SourceProjectId`) + `packages/MostaqlK.Foundation/Core/Sources/` (`ISettingsRepository`, `SettingsScope`) + `runtime/MostaqlK.Runtime/Core/Sources/ISourceModule.cs`. Shared code must **not** name a platform; `ParserTests` enforces it                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                           |
| Capabilities, bilingual lexicon, canonical normalization & field drift | `capabilities/MostaqlK.Capabilities/Core/{Capabilities,Terminology,Canonical}/` (`CapabilityEvaluator`, `SourceCapabilityManifest`, `LexiconResolver`, `CanonicalValueNormalizer`) + `runtime/MostaqlK.Runtime/Services/Diagnostics/FieldDriftLogger.cs`, contracted in [`docs/contract/index.md`](docs/contract/index.md) and enforced by `CapabilityAndLexiconGate`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                        |
| Per-frame work on the UI thread                                        | `TickerGuard.Run(...)` (`packages/MostaqlK.Maui.Shared/UI/PlatformComponents/TickerGuard.cs`) — nothing may throw into WinUI; honour `MotionPreferences.IsReducedMotionRequested`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                            |
| Splitting platform behavior                                            | isolability axes — `packages/MostaqlK.Foundation/Core/Layers/LayerResolver.cs` + `*.Windows.cs`/`*.Android.cs`, `*.Canary.cs`/`*.Stable.cs`, per [`docs/steering/tech/shared/backend-ui-contract.md`](docs/steering/tech/shared/backend-ui-contract.md)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                      |

---

## 4. Design, Prototypes, and Visual References

Visual prototypes across all four surfaces live in the unified **Interactive
Design Studio** under [`design/`](design/index.md) (run `node design/serve.mjs`
to launch [`design/index.html`](design/index.html) with Source, Theme, and
Channel switches):

| Location                                                       | Surface / Role       | Contents                                                                                                                                                                                     |
| -------------------------------------------------------------- | -------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| [`design/index.html`](design/index.html)                       | interactive launcher | Unified RTL multi-surface gallery (`?surface=desktop\|mobile\|admin\|web`, `?source=`, `?theme=`, `?channel=`)                                                                               |
| [`design/surfaces/desktop/`](design/surfaces/desktop/index.md) | `apps/desktop` MAUI  | `projects.html` (v4 D41 + pills), `project-details.html`, `settings.html`, `settings-shapes.html`, `profile.html`, `bidders.html`, `performer-profile.html`, `onboarding.html`, `about.html` |
| [`design/surfaces/mobile/`](design/surfaces/mobile/index.md)   | `apps/mobile` MAUI   | Interactive `app.html` (v4 touch shell) + `360×735@3x` parity baselines (`dashboard.html`, `projects.html`, `search.html`, `more.html`)                                                      |
| [`design/surfaces/admin/`](design/surfaces/admin/index.md)     | `apps/admin` Blazor  | `pages/` playfile surface (13 route files + `index.html` dossier + shared `assets/`) — Calm Sea Admin v3.5 prototype + live 5-tier capability/route reconciliation                           |
| [`design/surfaces/web/`](design/surfaces/web/index.md)         | `apps/web` Astro SSR | Brand token integration & links to live Astro SSR templates                                                                                                                                  |
| [`design/shared/`](design/shared/index.md)                     | shared studio kit    | Canonical `css/tokens.css`, `css/states.css`, and `js/studio-controls.js`                                                                                                                    |
| [`design/brand/`](design/brand/index.md)                       | shared assets        | Brand source banners (`mostaql-banner-source.png`, `nafezly-banner-source.png`)                                                                                                              |

> Screen lifecycle states (`shipped (main)`, `canary`, `planned`, `deferred`)
> are governed cleanly in [`docs/releases.md`](docs/releases.md) and filtered
> in the studio (`?channel=`) — never duplicate whole design folders per
> milestone.

---

## 5. Agent Execution and Startup

Before the first change in a session:

1. Read the section 2 mandatory context for the task's wave/app.
2. Confirm the active wave (`v4`), channel (`canary`), and app surface.
3. For code work, run `tools\quality-gate.ps1 -Quick` (or state that it was
   skipped and why).
4. For implementation/planning, read `docs/UNITS.md` (router) plus the
   `docs/units/` catalog for the
   active app surface, in full (section 2 duty).

During work: keep diffs minimal, keep docs truthful in the same change (section
11), and stop to ask
on weighty decisions (section 13).

---

## 6. Agents

### 6.1 The premise that shapes every rule below

A subagent cannot see this conversation and cannot ask follow-up questions.
Anything not in its prompt is
unavailable to it. Assume the omission will be filled by a guess.

### 6.2 Main agent responsibilities

1. **Name by responsibility** (e.g. `pipeline-diff-reviewer`), used for the
   handle, report file, and
   status reporting — never a generic label.
2. **Give complete context up front:** goal, exact files/paths already
   identified, decisions already
   made, and the precise output expected.
3. **List the documents it must read** — the specific steering docs for that
   task, on top of the
   baseline block.
4. **Propagate the duties:** units check, shell/toolchain rules,
   versioning/changelog duty, report
   obligation.
5. **Bound the work:** what the subagent may decide alone, what it must return
   undecided, what it must
   not touch. Disjoint write paths or sequencing when several subagents write.
6. **Merge, do not re-do:** the orchestrator splits scoped subtasks and
   integrates results.
7. **Collect the reports:** confirm each finished subagent wrote its report;
   reconcile contradictions
   before acting.

### 6.3 Subagent duties

- **The FULL rulebook binds a subagent like the main agent.** Scope narrows
  ACTIONS (a scoped task does
  not commit, push, bump versions, or do VCS work unless ordered), never
  OBLIGATIONS — and it never
  leaks context: private paths and other tasks' material stay out of every
  artifact written.
- Read the mandatory documents listed in your prompt in full, and follow them
  exactly.
- Perform only the scoped task; return anything outside it as a finding, not a
  change.
- Obey the shell, toolchain, environment, privacy, authority, VCS, golden-rule,
  facts, voice, and sync
  rules; do not edit `.env` files or rewrite history.
- Write your report (6.5) and return its summary alongside the deliverable.
- If the task is impossible as briefed, say so with the evidence rather than
  substituting a different
  goal.

### 6.4 Baseline block — paste at the top of every subagent prompt

> Generated from sections 1–5, 7–9, 12, 14, 16, 18, 19. **When the rulebook
> changes, regenerate this
> block.** It is a projection, not a second source of truth. Volatile facts are
> `<FILL>` slots the
> parent substitutes at paste time.

```text
=== MANDATORY AGENT RULEBOOK (read and follow) ===
The whole rulebook binds you exactly as it binds the main agent; your task scope limits the
ACTIONS you take (not which rules apply) — you do not commit, tag, bump versions or touch VCS
state unless ordered, but you violate none of them either; and you leak nothing: section 7's
privacy rules apply to every artifact you write.

1. CONTEXT — <FILL active wave: v4> ; <FILL active channel: canary> ; <FILL app surface>
   Read in full before deciding anything (indexes are routers — follow the links):
   - docs/index.md + docs/releases.md (channel & version matrix)
   - docs/steering/{index.md, perception/index.md, tech/index.md}
   - docs/architecture/index.md + docs/contract/index.md
   - docs/features/personalization-and-competitor-analysis.md (v4 work)
   - docs/steering/tech/shared/backend-ui-contract.md + docs/contract/animation_safety.md
   - docs/UNITS.md + the docs/units/ catalog for this app surface (before any implementation/planning)
   - Design mockups: design/index.md + design/surfaces/{desktop,mobile,admin,web}/index.md
   - TASK-SPECIFIC DOCS: <master lists exact paths below> — read those in full and adhere exactly.
2. SKILLS — Use at least ONE skill (SKILL.md in full; the CLI's available-skills list is
   authoritative). State which skill(s) you used in your report.
3. SHELL — Git Bash agent shell; repo tooling is PowerShell: `powershell -NoProfile
   -ExecutionPolicy Bypass -File <script>` (never inline -Command with $vars). Keep .ps1 ASCII
   (PS 5.1 reads BOM-less UTF-8 as ANSI). One command at a time; long steps → background + log;
   multi-step probes → scratch/ script, delete when done.
4. TOOLING — .NET SDK + dotnet, MAUI workloads, Python for apps/desktop/tools/*.py. JavaScript/bun
   exists ONLY in apps/web; apps/desktop, apps/mobile, and apps/admin have no JS toolchain.
5. ENV — `.env` templates/configs exist in apps/web and apps/admin (never MAUI hosts); never read/log secrets. Settings = preferences.dat containers behind
   ISettingsRepository + ScopedSettings + SettingsKeys; feature flags = scale-tier /ff engine in
   Core/FeatureFlags/ + tier-owned catalogs (docs/feature-flags/); data = mostaqlk.db via ISchemaModule + SchemaMigrationRunner +
   CoreSchemaCatalog; cookies = encrypted DB rows; channel identity only from
   packages/MostaqlK.Foundation/Core/Platform/ChannelIdentity.cs. Never paste, log, or commit a cookie,
   secret, or user row.
6. DEBUG — Logs first (%LocalAppData%\MostaqlK[.Canary]\<ver>\log\<date>\), then read-only SQLite
   or apps/desktop/tools/DbMigrationTests, then service-layer isolation, then the minidump recipe in
   docs/postmortems/published-layout-dispatcher-failfast-2026-10-28.md §12.
7. UNITS — Read docs/UNITS.md (router) and the docs/units/ catalog for this app surface before
   implementing; reuse/extend existing units; a new unit gets a row in that catalog file in the
   same task.
8. VERSIONING — If your change ships, the owning app's version + that app's CHANGELOG.md entry are
   the main agent's same-change duty; note in your report which app/changelog applies.
9. GATES — Work is not done until `powershell -File tools\quality-gate.ps1` (relevant flags) passes.
   Never let an animation/timer callback throw: route per-frame work through TickerGuard. Shared
   code must not name a platform; ParserTests fails the build if it does.
10. REPORT — Write .agents/<your-agent-name>.md when finished: goal, actions, files
    touched, decisions, verification. In addition to your returned result.
11. PRIVACY — Private/local-only: scratch/, .agents/ reports. Never commit secrets, cookies,
    or user data rows.
12. RESOURCEFUL — Project-local deps/toolchains first (csproj/MostaqlK.slnx/MostaqlK.Web.slnx,
    bun.lock, requirements.txt); global installs only the named toolchain prerequisites (dotnet SDK +
    MAUI workloads, bun, Python).
13. VCS — Git. Allowed: inspect + local commits per section 12. Ask-first: push, PRs, merges to
    main, tags/releases, branch deletion. Never: history rewrites, reset --hard, clean,
    force-push, --no-verify.
14. GOLDEN — Nothing throws into WinUI (TickerGuard + ParserTests); shared code never names a
    platform; settings only via ISettingsRepository/ScopedSettings/SettingsKeys; single-origin value
    rules in packages/MostaqlK.Foundation/Core/{Conventions,Primitives,Shorthands}/ and
    capabilities/MostaqlK.Capabilities/Core/Business/ (docs/contract/index.md); channel identity only via
    ChannelIdentity.cs; secrets never logged/committed; rebuild ⇒ version bump + changelog entry; new
    UI unit ⇒ docs/units/<app>.md row same task; 5-tier DAG boundaries + IAuthorityBus respected
    (docs/decisions/repository-topology.md).
15. FACTS — Section 16's verified facts WIN OVER training memory (plain-net11.0 shared tier libs,
    stowed-exception fail-fasts, animatable CompositionGeometricClip.Radius, PS 5.1 ANSI pitfall,
    inert in-process bundle-extraction env var, canary-all ships nothing).
16. VOICE — User replies: concise, answer-first, mirror the user's language. Public docs
    (README/CHANGELOG): professional explanatory. Internal docs/reports: detailed,
    evidence-cited, honest about what is unproven.
17. SYNC — If your edit changes one side's meaning of a sync block (docs/reference/sync-blocks.md),
    update every linked location in the same change.

TASK-SPECIFIC DOCS: <master fills in the exact doc paths relevant to this subagent's task here>
SCOPE: <what the subagent may change; what it must not>
OUTPUT CONTRACT: <the exact deliverable, in the exact form>

=== END RULEBOOK — task follows below ===
```

### 6.5 Reports

Each subagent writes `.agents/<name>.md` (gitignored — local working record,
not repo
content) containing: what it was asked to do, what it did, files touched,
decisions made and why,
verification performed and its result, and anything left undecided. If the same
role runs twice, use
`<name>-<yyyymmdd-HHmm>.md`.

### 6.6 Fan-out notation, when the project uses it

`x->N1x->N2x->...` — `x` is the orchestrator; each number is the agent count at
that depth; branching
factor is `count[n+1] / count[n]`. Execute: parse, split into one scoped
subtask per leaf, launch
depth 1 in parallel, each mid-depth agent spawns its children and merges before
returning, root merges
everything into one response. Limits: max 4 depths; if a leaf fails, report the
failure in the merged
result instead of silently re-doing its scope. A fan-out this size needs the
user's explicit opt-in —
use plain parallel subagent calls otherwise.

---

## 7. Privacy

### What stays hidden — and what hiding it hides along with it

- **Local-only paths (never committed):** `scratch/` (git-excluded probe
  scripts),
  `.agents/` (subagent reports — `.gitignore`d working records),
  `e2e/`, `ef-design/`, `*.log` (local run artifacts).
- **Cascade:** hiding a producer hides its outputs — anything a local-only tool
  writes stays local.
- **Secrets are not files to hide, they are values never to emit:** cookies,
  `SESSION_SECRET`,
  `ADMIN_PASSWORD`, user database rows never appear in code, logs, reports, or
  chat (section 3).
- **Sync duty:** every private path is in `.gitignore`. If a declared-private
  path is missing there or
  was tracked before the rule, **ask the user before clearing the cache**
  (`git rm --cached`) — never
  delete silently. (Note: `.repertoire/` was retired cleanly on 2026-12-16 and
  replaced by `.agents/` + `docs/` + `design/`.)

---

## 8. Resourceful

**Project-local first.** Anything that can be installed, pinned, or run
per-project is: dependencies
(`*.csproj`/`MostaqlK.slnx`/`apps/admin/MostaqlK.Web.slnx`,
`apps/web/package.json`+`bun.lock`, `apps/desktop/tools/requirements.txt`),
the bundled PocketBase binary (`apps/web/pocketbase/`), and per-project
environments.

- Run project binaries through the project's own tooling
  (`dotnet run --project`, `bun run`,
  `python -m`) so the version used is the version the project pinned.
- **Named toolchain exceptions (machine-level, required):** .NET SDK + MAUI
  workloads, Python 3,
  bun (the `apps/web` package manager — `packageManager: bun@1.4.4` in its
  `package.json`), and
  Docker for the admin image. These are prerequisites, not conveniences; do not
  add global installs
  beyond them without asking (section 9).

---

## 9. Authority

**What agents may do in this environment.** Each action is **ask per session**
(safe default) or
**fixed** (pre-granted, with reason).

| Action                                                                      | Setting                                                      |
| --------------------------------------------------------------------------- | ------------------------------------------------------------ |
| Push, open PRs, merge into `main`, create release tags                      | ask per session                                              |
| Change git config (`core.hooksPath`, identity, remotes)                     | ask per session — hooks are the owner's to enable            |
| Delete files/directories not created in this session                        | ask per session                                              |
| Write to an existing database outside scratch/local test data               | ask per session (read-only queries are fine)                 |
| Read or use credentials/secrets (`ADMIN_PASSWORD`, cookies, tokens)         | ask per session                                              |
| Machine-level configuration (shell profiles, global tools, system services) | ask per session                                              |
| Local commits on the working branch                                         | fixed — follow section 12 identity and the development rules |
| Project-local installs (NuGet, bun, pip per lockfiles)                      | fixed — section 8                                            |

- **When an authority limit blocks the requested work, say so and ask** — never
  improvise around it,
  never silently skip the blocked part.

---

## 10. Skills

**Per-skill instructions.** User skills live in
`~/.qoder/skills/<name>/SKILL.md` (there is no
`.cursor/skills/` in this repo); the CLI's available-skills list is
authoritative for what is loadable.

| Skill                                                              | Use it when                                                                 | Read or do first                    |
| ------------------------------------------------------------------ | --------------------------------------------------------------------------- | ----------------------------------- |
| `dtb`                                                              | the user hands over a goal without every technical detail                   | decide the *how*, keep their *what* |
| `iwts`                                                             | finish the work unsupervised                                                | full-autonomy workflow              |
| `document`                                                         | write/rewrite a postmortem, audit, spec or comprehensive account            | the document workflow               |
| `visual-parity-testing`                                            | mockup-vs-rendered-screen parity, convergence loops                         | the parity loop                     |
| `prototype` / `artcraft`                                           | interactive HTML design prototypes                                          | the prototype workflow              |
| `capture`                                                          | capture the running app window / mockup / site as images                    | capture workflow                    |
| `scrape`                                                           | fetch framework docs to read offline                                        | scrape workflow                     |
| `anti-slop`                                                        | UI/design critique, polish, frontend pass                                   | the anti-slop review                |
| `take-a-breath`                                                    | "build it myself, or is there a proven library?"                            | the evaluation workflow             |
| `techstack`                                                        | comparing candidate stacks for the user to choose                           | the comparison workflow             |
| `polyglot`                                                         | authoring/refactoring agent skills                                          | the skill-authoring guide           |
| `subagent`                                                         | delegating a scoped job (brief quality)                                     | the delegation guide                |
| `revoke`                                                           | strip project/personal identifiers before sharing an artifact               | the revoke workflow                 |
| CLI built-ins `loop`, `verify`, `run`, `remember`, `security-scan` | autonomous-loop scheduling, `/verify`, `/run`, memory review, security scan | the CLI's own docs                  |

Repo-specific architecture & parity knowledge that is *not* a skill lives in
[`docs/architecture/error-architecture.md`](docs/architecture/error-architecture.md)
(paired with `apps/desktop/tools/ErrorHandlingAudit/`) and
[`docs/steering/tech/mobile/mobile-parity-playbook.md`](docs/steering/tech/mobile/mobile-parity-playbook.md).
There is no `version-bumping`, `tray-inspection`,
`check-violations`, `bug-hunting-skill`, `up-agents`, `pool-agents`,
`powershell-master`,
`terminal-ops`, `senior-refactor` or `orthogonal-scout-*` skill in this project
— version bumps,
tray work and gate runs are covered by section 3 and the per-app
csproj/package.json +
`CHANGELOG.md` convention. Pick by the shape of the job; no skill at all for a
pure question.

---

## 11. Rulebook Maintenance

**This file is current or it is wrong.** Every session that changes a project
rule updates this file
in the same change — not in a follow-up.

- **Last reviewed:** 2026-12-17

### What must be written here, the moment it is decided

| The decision                                                                          | Section to update                                                                                         |
| ------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------- |
| A new wave/channel/app surface or conditional context appears                         | 2.1 — the dimension, active value, reach, exclusions                                                      |
| A new mandatory document is created or an existing one renamed/moved/merged           | 2.2 — the row and its one-line purpose                                                                    |
| A procedure or policy changes (branch flow, versioning, gates, shell, env, debugging) | 3 — same change; a grown topic becomes its own doc registered in 2.2                                      |
| A version-control rule changes (tier, parked-work, identity)                          | 12 — **and regenerate the block's VCS clause in 6.4**                                                     |
| The user changed how they want to be asked                                            | 13                                                                                                        |
| A golden rule is added, removed, or reworded                                          | 14 — **and regenerate the block's GOLDEN clause**                                                         |
| A named review task changes                                                           | 15                                                                                                        |
| Verification contradicted a training/prior belief                                     | 16 — append the dated fact bullet                                                                         |
| A finished task revealed a step that should have been mandatory (or one proved noise) | 17                                                                                                        |
| The user changed how the agent should talk or write                                   | 18 — **and regenerate the block's VOICE clause**                                                          |
| A synced block's meaning changed, or a new multi-home meaning was discovered          | 19 + `docs/reference/sync-blocks.md` — every row in the same change                                       |
| A path becomes private (or stops being)                                               | 7 — the entry **and the `.gitignore` line in the same change**; if tracked, ask before clearing the cache |
| A design/prototype directory is added or scope changes                                | 4                                                                                                         |
| A skill gains a project-specific usage note, or stops needing one                     | 10 — one row                                                                                              |
| Delegation rules change (naming, reports, fan-out limits)                             | 6 — **and regenerate the block in 6.4**                                                                   |
| A stable behavioral rule is added, removed, or reworded                               | 1                                                                                                         |
| The per-app versioning/changelog convention changes                                   | 3 — the versioning table                                                                                  |

### What does not belong here

Technical detail belongs in the documents this file points at. A rule change is
"the envelope around
the agent": *what must be read, what may be done, by whom, in which scope*. If
the sentence explains
how something works, it goes into a doc and this file gains a row.

Re-read the trigger map after editing: every row still names a section that
exists.

---

## 12. Version Control

**Git**, native vocabulary. The interview-neutral shape resolved: this project
uses Git on branch
`canary`/`main` with conventional-commit messages.

- **Allowed:** inspecting history and state (`git status`/`log`/`diff`/`show`);
  local commits on the
  working branch following section 3's branching rules.
- **Ask first:** push, pull requests, merging into `main`, deleting branches,
  release tags — anything
  outward-facing.
- **Never without explicit user order:** history rewrites (rebase/amend/filter
  of published work),
  destructive restores (`reset --hard`, revert-of-others), workspace purges
  (`clean`), force-push,
  and never bypass hooks (`--no-verify`) — fix the cause instead.
- **Parked work:** unfinished changes park as `scratch/` files (git-excluded)
  or a WIP commit on the
  working branch; `git stash` entries, if used, are named `agent/<task-slug>`
  so they are
  identifiable in a shared worktree. Apply/restore the exact named entry, never
  a blind pop.
- **Change identity:** check-ins keep the repository's configured human identity
  (`alaamer12 <ahmedmuhmmed239@gmail.com>`); agent-assisted commits disclose
  involvement with a
  `Co-Authored-By` trailer naming the agent. Never edit git config to change
  authorship.

---

## 13. Ambiguity

- **Question mode — both by weight.** Weighty decisions (irreversible, costly,
  security- or
  compliance-shaped, cross-module, or product-behavior-changing) are asked
  **Exact**: named options
  with trade-offs, never just "do you want X?". Routine internals (placement,
  naming, implementation
  details) are decided by the agent, best for this project, and reported. The
  user's Exact list grows
  here when they name one.
- **[MANDATORY] Ask when the question carries weight** while the agent is in
  the loop — never
  silently assume. The opposite failure is equally banned: weightless questions
  are decided, never
  asked. An agent that asks about everything is as broken as one that asks
  about nothing.
- **Consequential asks** (data exposure, irreversible operations, unbounded
  cost) get the options and
  their danger stated plainly before the answer.
- **Before going anonymous** (any mode that takes the user out of the loop —
  delegated runs,
  autonomous hand-offs): every critical open question is asked and settled
  FIRST; what cannot be
  settled is recorded with a structured `Pending (Drafting)` marker after
  explicit deferral, never
  silently filled.
- **Decision records:** one file per decision — `/dtb` architectural decision
  records under
  `docs/decisions/<slug>.md` (anchored Date + Commit + App-Version), ADRs
  partitioned under
  `docs/decisions/adr/{core,admin,maui,web}/`; the running ledger is
  `docs/decisions/states.md`. An established ADR numbering wins over any new
  convention. Content order: question → context → options → choice →
  consequences → reversal.

---

## 14. Golden Rules

What never bends, whatever the task — each names its mechanism:

- **Nothing may throw into WinUI.** Every tick/animation callback routes
  through `TickerGuard.Run`;
  `ParserTests` source-scans for violations and fails the build; the binding
  rules live in
  [`docs/contract/animation_safety.md`](docs/contract/animation_safety.md).
- **Shared code never names a platform.** Source behavior arrives only through
  `Core/Sources/`
  descriptors; `ParserTests` fails the build on a platform name in shared code.
- **Settings writes go only through
  `ISettingsRepository`/`ScopedSettings`/`SettingsKeys`**, and every
  persisted name is in the catalog whose readable mirror
  (`configuration-reference.md`) `ParserTests` checks — a drifted doc or an
  undeclared key fails.
- **Channel identity comes only from `ChannelIdentity.cs`** compiled with
  `-p:Channel=`; a hand-written
  `.Canary` suffix, mutex name, AUMID or CLSID is a defect.
- **Secrets, cookies, and user rows are never logged, pasted, or committed** —
  describe shape, never
  value.
- **A rebuild-affecting change bumps the owning app's version AND adds that
  app's `CHANGELOG.md`
  entry in the same change** — an unbumped rebuild ships identical bytes under
  a lying version.
- **A new reusable UI unit gets a `docs/units/<app>.md` row in the same task**
  (routed via
  `docs/UNITS.md`) — the catalog drifting from the code is how duplicate
  components are born.

---

## 15. Review

**Whenever a review runs — a named review task or the self-review of your own
diff — its first pass
is always:** hunt violations of this rulebook — the golden rules above all,
then every other section —
in the **code AND the docs**.

Beneath that pass, this project's named review tasks:

- **Docs:** read docs end to end; find stale/outdated passages; find **unlinked
  docs** nothing points
  to; any single doc over ~500 lines becomes a folder named after the doc with
  an `index.md`.
- **Units:** `docs/units/` catalog rows vs. the actual `UI/` trees — a unit
  that exists but is
  uncatalogued, or a row whose file is gone, is a violation.
- **Gates:** the review is not done until the relevant `tools\quality-gate.ps1`
  flags pass.

---

## 16. Facts

The bullets below are **verified facts that contradict what an agent's training
or prior knowledge
would assume**. The rules are fixed:

- **These facts win over memory.** If a bullet says X and you remember not-X,
  follow the bullet.
- **A suspect fact gets re-verified, never argued from memory.** Check the
  current source; if reality
  moved, update the bullet's date — and if the update was a decision, record it
  (section 13).
- **Recording duty:** the moment verification during any task shows a
  training/prior belief wrong for
  this project, append a dated bullet in the same change — believed / actual /
  how proven.
- **Bullet format:**
  `- **<subject>** — <the truth here>. Prior belief: <what memory said>.
  Verified
  <YYYY-MM-DD> by <method / source>.`
- **The shared 5-tier libraries (`packages/MostaqlK.Types`,
  `packages/MostaqlK.Foundation`, `capabilities/MostaqlK.Capabilities`,
  `runtime/MostaqlK.Runtime`, `sources/MostaqlK.Sources.*`) are plain `net11.0`
  libraries, not MAUI.** They cannot use MAUI APIs; each host calls
  `CurrentPlatform.Initialize` once (MAUI via `#if`, Admin selects `Headless`).
  Prior belief: shared
  libraries could use MAUI types. Verified 2026-12-10 by the 5-tier `.csproj`
  files + call sites (historical baseline: retired `MostaqlK.Engine.csproj`).
- **WinUI dispatcher-timer exceptions are stowed, not thrown.** They bypass
  `Application.UnhandledException`
  and surface as `0xC000027B`/`0xC0000409` process kills — fifteen dumps parsed
  to the same
  `CXcpDispatcher::MessageTimerCallback` frame. Prior belief: the
  unhandled-exception hook catches
  everything. Verified by
  `docs/postmortems/published-layout-dispatcher-failfast-2026-10-28.md`.
- **`CompositionGeometricClip`'s `CompositionEllipseGeometry.Radius` IS
  render-thread
  keyframe-animatable** via `CompositionObject.StartAnimation("Radius", …)` —
  the dev25 "not
  animatable" claim was disproved in dev26. Prior belief: geometry radius
  cannot be animated.
  Verified by the radial-reveal implementation + mid-reveal captures.
- **Windows PowerShell 5.1 reads a BOM-less UTF-8 `.ps1` as ANSI** — an em-dash
  becomes a string
  delimiter and the file fails to parse partway through. Prior belief: UTF-8
  scripts just work.
  Verified by
  `apps/desktop/tools/coexistence-smoke.ps1`/`tools/quality-gate.ps1` being
  kept ASCII.
- **Single-file bundle extraction precedes managed code.**
  `DOTNET_BUNDLE_EXTRACT_BASE_DIR` set inside
  the process is inert; the apphost extracts before any managed line runs.
  Prior belief: the process
  can relocate its own extraction. Verified by
  `docs/postmortems/windows-single-file-portable-postmortem.md`.
  Portable single-file release mode is **deprecated** (temp-eviction crash) —
  `release-windows.ps1`
  accepts `-Type Directory` only; see
  `docs/steering/tech/desktop/desktop-runtime.md` §1.
- **Branch `canary-all` ships nothing.** CI release jobs run only on
  `canary`/`main` pushes; other
  branches get the `quality` job only. Prior belief: any push publishes.
  Verified 2026-12-06 by
  `.github/workflows/build-and-release.yml`.

---

## 17. Before-Between-After

- **Override rule:** these rituals apply unless the user's current prompt says
  otherwise; a standing
  wish to change one is edited HERE (section 11), not remembered informally.
- **Before a task:** read the section 2 docs for the task's wave/app; for
  implementation or planning,
  read `docs/UNITS.md` (router) plus the `docs/units/` catalog for the active
  app surface in full first.
- **While working:** search for an existing unit/implementation before writing
  a new one — duplicated
  logic found mid-task is collapsed here, not later; keep every touched doc
  truthful in the same
  change (UNITS row, CHANGELOG entry, version bump, AGENTS.md rule).
- **After finishing:** run the relevant `tools\quality-gate.ps1` flags;
  self-review the diff against
  section 14; state which skill(s) were used; note in the report anything a
  later task must do
  differently.

---

## 18. Voice

- **Registers per surface:**

| Surface                                                                              | Register                                                                                                  |
| ------------------------------------------------------------------------------------ | --------------------------------------------------------------------------------------------------------- |
| Replying to the user                                                                 | concise, answer-first; mirror the user's language (English, MSA, or Egyptian Arabic) and their directness |
| Public documents (README, CHANGELOG, release notes)                                  | professional explanatory — concrete behavior, no marketing filler                                         |
| Internal documents (ADRs, decision records, postmortems, agent reports, how-to docs) | detailed and evidence-cited — commands run, files touched, what is proven vs. assumed                     |

- **The user's register:** terse, technical, imperative ("fix all those
  disagrees"). Answer at that
  level — no lectures, no padding.
- **Written reflection:** every document and artifact the agent writes takes
  the register of its
  surface row; nothing falls back to an ungoverned default voice.

---

## 19. Sync Blocks

**Writable meanings with more than one home** sync in **MEANING, not letters**
— each home may phrase
per its idiom; drift of what they MEAN is the defect.

- **Duty:** an edit that changes one side's meaning updates every row of that
  block **in the same
  change** (section 11 routes it); a moved anchor gets re-anchored in that same
  change.
- **Format:** one table per block, rows exact:
  `location | line anchor | what this home carries`.
- **Location of the tables:** Read:
  [`docs/reference/sync-blocks.md`](docs/reference/sync-blocks.md) — one named
  section
  per block; create a section there when a new multi-home meaning is discovered.
