# Testing & Quality-Gate Architecture

> Map of MostaqlK's testing philosophy, 4-ring test pyramid, headless
> `ParserTests` gates, coverage floor, and rollout execution program.
> Ring manifest: [`test-ring-manifest.json`](test-ring-manifest.json).

## Documents in This Subtree

| Document                                                       | Scope                                                                                                      | Role                  |
| -------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------- | --------------------- |
| [`testing-architecture.md`](testing-architecture.md)           | 4-ring portfolio (`R1`–`R4`), `No-String Rule`, boundary mocking, deterministic seams, and `G1`–`G6` gates | Binding specification |
| [`test-architecture-program.md`](test-architecture-program.md) | Phased execution program (Phases 0–6), verified baselines, and remaining literal burn-down                 | Execution program     |

## 1. Execution Rings (`test-ring-manifest.json`)

Every C# test file in `apps/admin/tests/` and `apps/desktop/MostaqlK.UITests/`
is classified in [`test-ring-manifest.json`](test-ring-manifest.json):

| Ring                    | Scope                                                                                   | Projects                                                                                |
| ----------------------- | --------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------- |
| **R1 — Pure**           | Zero-mock, zero-I/O domain/Bugfree/`/typing`/capability tests                           | `MostaqlK.Engine.Tests`, `MostaqlK.Admin.Tests`                                         |
| **R2 — Sociable**       | In-memory / temp-file persistence, concurrency, authority bus, rate ceilings            | `MostaqlK.Engine.Tests`, `MostaqlK.Admin.Tests`                                         |
| **R3 — Adapter / Edge** | Real SQLite migrations (`SchemaMigrationTests`), DuckDB projections, Hangfire, security | `MostaqlK.Admin.Tests`, `MostaqlK.Engine.Tests`                                         |
| **R4 — Journey / E2E**  | Appium UIA desktop journeys and Playwright offline Admin browser journeys               | `MostaqlK.UITests`, `MostaqlK.E2E`                                                      |
| **GATES / TOOL**        | Headless invariant scanners and console verification harnesses                          | `ParserTests`, `CrashPathTests`, `DbMigrationTests`, `StressTest`, `ErrorHandlingAudit` |

## 2. Automated Quality Gate (`tools/quality-gate.ps1`)

The single repository gate command runs:

1. **`ParserTests`** (includes `TopologyBoundaryGate`, `TypingTiersGate`,
   `BugfreeLayerAndGuardGate`, `SchemaParityGate`, `RepositoryOwnershipGate`,
   `FeatureFlagGate`, `CapabilityAndLexiconGate`, `DocsIntegrityGate`,
   `VersionContract`, `TestConfigurationReferenceMatchesCatalog`,
   `RingBudgetGate`, `TestDataLiteralGate`, `MockFreeCoreGate`,
   `FakeDriftGate`, `OrphanFakeGate`, `LiveLaneGate`, `DatabaseIsolationGate`,
   plus fixture/XAML/animation scans).
2. **`CrashPathTests`** and **`DbMigrationTests`**.
3. **`MostaqlK.Engine.Tests`** (plus second pass enforcing **>= 40%** Cobertura
   line coverage floor) and **`MostaqlK.Admin.Tests`**.
4. **Style & Format verification:** `dotnet format whitespace` + `style`, plus
   `xstyler` for MAUI XAML.
5. **Optional full gates:** `-Build` (Windows canary + stable), `-Android`,
   `-Smoke` (canary/stable coexistence), `-AdminE2E -AdminE2EProductionLike`.
