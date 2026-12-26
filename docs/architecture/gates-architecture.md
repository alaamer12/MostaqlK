# Gates & Enforcement Architecture

> A rule without a gate is a preference. Every binding invariant across all 12
> pillars is mapped to a deterministic rung, tier, budget, owner, and evidence
> trail.
> Testing portfolio & ring manifest:
> [`testing/testing-architecture.md`](testing/testing-architecture.md) · Master
> CI script: [`tools/quality-gate.ps1`](../../tools/quality-gate.ps1).

---

## 1. Enforcement Ladder (Earliest Rung Wins)

Enforce every rule at the lowest rung capable of proving the fact completely:

| Rung                         | Mechanism                                                                                                                                                       | What It Catches                                                                                                                            | Current Repo Config                                                                    |
| ---------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------ | -------------------------------------------------------------------------------------- |
| **1. Types & Compiler**      | `Nullable=enable`, `EnforceCodeStyleInBuild=true`, `MauiEnableXamlCBindingWithSourceCompilation=true`, `BannedSymbols.txt`, `PublicApiAnalyzers`, `.csproj` DAG | Nullability defects, XAML binding typos (`XC0022`/`XC0045`), `DateTime.Now`, `Newtonsoft.Json`, public API breaks, cross-tier project refs | Root `Directory.Build.props`, `BannedSymbols.txt`, `PublicAPI.{Shipped,Unshipped}.txt` |
| **2. Analyzers & Format**    | 8 Roslyn analyzers (`Meziantou`, `SonarAnalyzer`, `Threading`, `Roslynator`, `BannedApi`, `SecurityCodeScan`, `ErrorProne.NET`), `dotnet format`, `xstyler -p`  | Threading/async bugs, security smells, whitespace/IDE style, XAML formatting                                                               | `.globalconfig`, `.editorconfig`, `apps/desktop/xamlstyler.json`                       |
| **3. Static Contract Gates** | `apps/admin/tools/ParserTests` (`*Gate.cs`, `*Contract.cs`, `Program.cs` scans) with `scanned >= N` anti-vacuity floors                                         | Topology DAG, `/typing` tiers, Bugfree layers, `#if` / SDK / vendor walls, schema parity, docs integrity, color tokens                     | `apps/admin/tools/ParserTests/`                                                        |
| **4. Executable Tests**      | `Engine.Tests` (40% Cobertura floor), `Admin.Tests`, `CrashPathTests`, `DbMigrationTests`, `apps/web` Vitest                                                    | Business logic, schema migrations, crash paths, contract fakes, SSR unit behavior                                                          | `MostaqlK.slnx`, `apps/web/package.json`                                               |
| **5. Runtime Guards**        | `TickerGuard.Run`, `DbWriteContext`, `ChannelIdentity`, `SourceRegistry` ID-band validation                                                                     | Stowed WinUI exceptions, SQLite write races, channel collisions                                                                            | `UI/PlatformComponents/TickerGuard.cs`, `runtime/`                                     |
| **6. Review & E2E**          | Published Admin Playwright E2E (`-AdminE2E`), Canary/Stable coexistence smoke (`-Smoke`), `@axe-core/playwright`                                                | Layout regressions, offline resilience, visual parity, accessibility                                                                       | `.github/workflows/build-and-release.yml`                                              |

---

## 2. Gate Tiers & Latency Budgets

| Tier                      | Trigger / Scope                             | Command                                                                                            | Target Budget                                                   | Blocking                                                   |
| ------------------------- | ------------------------------------------- | -------------------------------------------------------------------------------------------------- | --------------------------------------------------------------- | ---------------------------------------------------------- |
| **T0 — Quick Local**      | Pre-commit / fast agent loop                | `powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1 -Quick`                | **<= 15s** (`~12s` observed)                                    | Yes (local check before handoff)                           |
| **T1 — Pre-Merge Full**   | Default developer & agent completion check  | `powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1` (or `-FormatChanged`) | **<= 120s** (format + all unit/contract tests + coverage floor) | Yes                                                        |
| **T2 — CI Required Gate** | Push / PR to `canary` or `main`             | `./tools/quality-gate.ps1 -Build -AdminE2E -AdminE2EProductionLike` + Linux container build        | **<= 20m** (`60m` CI timeout)                                   | Yes (blocks release jobs)                                  |
| **T3 — Mobile / Smoke**   | Mobile changes or channel coexistence audit | `tools/quality-gate.ps1 -Build -Android -Smoke`                                                    | **<= 25m**                                                      | Required before Mobile/channel release                     |
| **T4 — Live / Nightly**   | Live site selector & parity verification    | `[Trait("Lane","live")]` + `apps/web` `bun run test` / `test:e2e`                                  | Unbounded / opt-in                                              | Non-blocking for offline CI; required before selector ship |

---

## 3. Master Gate Register (Active vs. Planned Wave-2 Remediation)

Every binding rule across the 12 architecture pillars maps to a gate row below.
Rules marked **`planned-wave-2`** close verified blind spots from our static
audit.

| Rule / Invariant                                                                                                     | Pillar                       | Gate / Check Name                                                                                                                       | Tier  | Owner          | Evidence / Artifact                                                                | Status                                            |
| -------------------------------------------------------------------------------------------------------------------- | ---------------------------- | --------------------------------------------------------------------------------------------------------------------------------------- | ----- | -------------- | ---------------------------------------------------------------------------------- | ------------------------------------------------- |
| 5-tier `.csproj` DAG & Desktop/Mobile split                                                                          | Seams, Cross-Platform        | `TopologyBoundaryGate`                                                                                                                  | T0    | Core           | `ParserTests/TopologyBoundaryGate.cs`                                              | **active** (update for 3-project split in Wave 2) |
| `/typing` 3-tier & `TYPES_CATALOG.md` parity                                                                         | Language (`typing`)          | `TypingTiersGate`                                                                                                                       | T0    | Core           | `ParserTests/TypingTiersGate.cs`                                                   | **active**                                        |
| Bugfree downward layers & Arabic-literal ban                                                                         | Language, Display            | `BugfreeLayerAndGuardGate`                                                                                                              | T0    | Core           | `ParserTests/BugfreeLayerAndGuardGate.cs`                                          | **active**                                        |
| Source manifests, lexicon & schema pointers                                                                          | Seams, Display               | `CapabilityAndLexiconGate`                                                                                                              | T0    | Core           | `ParserTests/CapabilityAndLexiconGate.cs`                                          | **active**                                        |
| SQLite `projects`/DuckDB/Ingestion schema parity                                                                     | Database                     | `SchemaParityGate`                                                                                                                      | T0    | Admin/Core     | `ParserTests/SchemaParityGate.cs`                                                  | **active**                                        |
| Core SQL write ownership                                                                                             | Database                     | `RepositoryOwnershipGate`                                                                                                               | T0    | Core           | `ParserTests/RepositoryOwnershipGate.cs`                                           | **active**                                        |
| Feature flag registry & literal bypass ban                                                                           | Settings (`ff`)              | `FeatureFlagGate`                                                                                                                       | T0    | Core           | `ParserTests/FeatureFlagGate.cs`                                                   | **active**                                        |
| Docs indexes, links & contract metadata                                                                              | All                          | `DocsIntegrityGate`                                                                                                                     | T0    | Docs           | `ParserTests/DocsIntegrityGate.cs`                                                 | **active**                                        |
| Test ring budgets, No-String, mock-free, fakes, DB isolation                                                         | Testing                      | `RingBudgetGate`, `TestDataLiteralGate`, `MockFreeCoreGate`, `FakeDriftGate`, `OrphanFakeGate`, `LiveLaneGate`, `DatabaseIsolationGate` | T0    | Testing        | `ParserTests/*Gate.cs` + `test-ring-manifest.json`                                 | **active**                                        |
| Version bumps, brand icons, currency, WAF mint, ticker/colors/settings                                               | UI, Cross-Platform, Settings | `VersionContract`, `BrandIconContract`, `CurrencyPlacementContract`, `WafMintContract`, `Program.cs` inline scans                       | T0    | MAUI/Core      | `ParserTests/*Contract.cs` & `Program.cs`                                          | **active**                                        |
| 40% Cobertura line coverage ratchet                                                                                  | Testing                      | `EngineTests` coverage step                                                                                                             | T1    | Core           | `scratch/quality-gate/*-coverage/`                                                 | **active**                                        |
| Whitespace, IDE style & XAML formatting                                                                              | Language, UI                 | `dotnet format` + `xstyler -p`                                                                                                          | T1    | All `.NET`     | `tools/quality-gate.ps1`                                                           | **active**                                        |
| **Ban `#if` outside central seams**                                                                                  | Cross-Platform               | `PreprocessorDirectiveGate`                                                                                                             | T0    | MAUI           | Baseline: 23 blocks across 7 files → 0                                             | **planned-wave-2**                                |
| **Ban `DeviceInfo`/`OnPlatform`/`OnIdiom`/mixed `OperatingSystem.Is*`**                                              | Cross-Platform               | `RuntimePlatformCheckGate`                                                                                                              | T0    | MAUI           | Baseline: `SettingsRow.cs:911` + `AppPaths.cs` → 0                                 | **planned-wave-2**                                |
| **Seal `Microsoft.UI.*`/`Windows.*`/P/Invoke inside `Platforms/Windows/`**                                           | Seams, Cross-Platform        | `NativeSdkWallGate`                                                                                                                     | T0    | Desktop        | Baseline: `ProjectCardWindowsLayout.Windows.cs`, `App.xaml.cs`, `CrashReporter.cs` | **planned-wave-2**                                |
| **Seal `HtmlAgilityPack`, `CommunityToolkit.Mvvm`, `MudBlazor`, `Hangfire`, `PocketBase`**                           | Seams                        | `VendorImportWallGate`                                                                                                                  | T0    | Core/Admin/Web | Baseline counts recorded per [`seams-architecture.md`](seams-architecture.md) §3   | **planned-wave-2**                                |
| **Ban raw MAUI controls (`Button`/`Entry`/`Switch`/`Picker`) & unguarded `TranslateToAsync`/`FadeToAsync` (Rule 5)** | UI, Seams                    | `MarkupWallGate`                                                                                                                        | T0    | MAUI/Admin     | Baseline: 13 raw MAUI controls + `<Mud*>` tags; Rule 5 transform scan              | **planned-wave-2**                                |
| **Error contract audit rules A–D**                                                                                   | Error                        | `ErrorHandlingAudit` wired into `quality-gate.ps1`                                                                                      | T1    | MAUI/Core      | `apps/desktop/tools/ErrorHandlingAudit`                                            | **planned-wave-2**                                |
| **Web tests, TypeScript 7 check & `@axe-core/playwright`**                                                           | Language, Accessibility      | `apps/web` Vitest + `tsc --noEmit` + axe gate in `quality-gate.ps1`                                                                     | T1/T2 | Web            | `apps/web/package.json`                                                            | **planned-wave-2**                                |
| **`/ff` scale × `/fc` full matrix gates G1–G10**                                                                     | Settings, Seams, Display     | `G1` zero provider-ID literals (incl. `apps/telegram`) · `G2` artifact bindings · `G3` mandatory `Reason` on `Unsupported`/`Partial`/`AuthenticatedOnly` · `G4` bilingual `LabelKey` + plurals · `G5` zero inline locale literals · `G6` arbitrary-depth ancestor ceiling (bans `CapabilityGranularity` switches) · `G7` pure manifests + `FeatureFlagGate` covering `apps/telegram`/`apps/web` + registry/dossier parity · `G8` zero fake-zero behavioral matrix · `G9` `FoundationPurityGate` (no product flag names/facades in `MostaqlK.Foundation`) · `G10` `FacadeBoundaryGate` (no direct `IsEnabled` outside domain facades) | T0 | Core | `ParserTests/*Gate.cs` extensions | **planned-ff-fc-matrix** |

---

## 4. Fail-Closed, Baselines, Suppressions & Agent Contract

1. **Fail-Closed & Anti-Vacuity (`G7`):** Every `ParserTests` scan asserts
   `scanned >= N` (floor > 0). A scan that matches zero files, a missing test
   report, or a crashed runner MUST exit non-zero (`tools/quality-gate.ps1`
   checks both `$?` and `$LASTEXITCODE`).
2. **Baseline + Ratchet Discipline:** Existing audited leaks are frozen in
   explicit per-file baselines (`TestDataLiteralGate`, `MockFreeCoreGate`,
   `.test-arch-baseline.json`, and Wave-2 seam baselines). **New violations
   fail immediately; baselines may only shrink.**
3. **Structured Suppressions Only:** Every allowed exception requires an inline
   justification token checked by the gate (e.g. `// color-token-exception:`,
   `swallow-ok:`, `[ErrorOutcome(...)]`, or explicit `Exempt` dictionary entry
   with reason + owner). Blanket `#pragma warning disable` without a comment or
   expiry is rejected in review.
4. **Protect the Gate from the Gated (Agent Contract):** Agents may NEVER pass
   a failing build by deleting tests, weakening assertions, raising a baseline
   count, lowering the 40% coverage floor, or using `--no-verify`. When a gate
   fires on real code, fix the code or obtain explicit user sign-off before
   altering a gate threshold.
5. **Fired-Fixture Rule:** No new gate (`PreprocessorDirectiveGate`,
   `VendorImportWallGate`, etc.) is declared complete until observed failing
   red against a planted violation and returning green after removal.
