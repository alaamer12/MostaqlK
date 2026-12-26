# .NET Testing Tools Landscape — 2026-12-12

> Research output for the test-architecture program
> (`docs/architecture/testing/test-architecture-program.md`).
> Two web-research passes: full stack survey + focused time/UI tooling.
> Verdicts are mapped to THIS repo's actual csproj state, not generic advice.

## Repo baseline (verified in csproj files)

Already on the modern stack — most "recommendations" are already adopted:

| Tool          | Repo state                                                                     |
| ------------- | ------------------------------------------------------------------------------ |
| xUnit         | **v3 4.0.3** (`xunit.v3`) in Engine.Tests + Admin.Tests; E2E still xunit 2.9.3 |
| bUnit         | **2.15.2** in Admin.Tests (component tests exist)                              |
| coverlet      | `coverlet.collector` 6.0.4 in all three test projects                          |
| MTP reporting | `Microsoft.Testing.Extensions.TrxReport` 2.5.3                                 |
| Playwright    | 1.65.1 (.NET) for admin E2E                                                    |
| UI automation | NUnit 4.2.2 + **Appium.WebDriver 4.4.5** (WinAppDriver-based)                  |
| Mocking       | none — hand-rolled fakes throughout                                            |
| Time control  | none — 50+ direct `UtcTimestamp.Now()`/`DateTimeOffset.UtcNow`                 |

## Verdict table (adopt / already-have / skip)

| Category       | Tool                                                           | Version (2026-12)                                               | Verdict for MostaqlK                                                                                                                                               |
| -------------- | -------------------------------------------------------------- | --------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Framework      | xUnit v3                                                       | 4.0.3                                                           | **Already have** — migrate E2E off xunit 2.9.3 to v3 for uniformity                                                                                                |
| Runner         | Microsoft.Testing.Platform                                     | via xunit.v3                                                    | **Already have**                                                                                                                                                   |
| Assertions     | xUnit built-ins                                                | —                                                               | **Already have** — sufficient; no new dep needed                                                                                                                   |
| Assertions alt | Shouldly 4.3 / FluentAssertions 8.11                           | FA is now **commercial-licensed** (v8+ paid for commercial use) | **Skip both** — xUnit asserts suffice; FA license is a real gotcha                                                                                                 |
| Time control   | `Microsoft.Extensions.TimeProvider.Testing` (FakeTimeProvider) | **11.1.0** (Dec 2026)                                           | **Adopt** — official Microsoft package; see clock-seam note below                                                                                                  |
| Time alt       | Timecop / Tardis / EonaCat                                     | —                                                               | Skip — non-standard, requires own abstraction anyway                                                                                                               |
| Mocking        | Moq 4.21 / NSubstitute 6.2 / FakeItEasy 9.0                    | all active                                                      | **Skip** — house style is hand-rolled fakes; formalize into TestSupport instead of adding a mock library                                                           |
| Test data      | AutoFixture 4.18/5.0-RC                                        | stale-ish                                                       | **Skip** — dated; repo uses branded constructors + generators instead                                                                                              |
| Test data      | Bogus 35.6                                                     | active                                                          | Optional — only if realistic names/emails needed; generators cover domain data                                                                                     |
| SQLite cleanup | Respawn 7.0                                                    | active, SQLite adapter added v7                                 | **Defer** — fresh-DB-per-test is our isolation pattern; Respawn only matters for shared-DB suites                                                                  |
| EF InMemory    | —                                                              | Microsoft discourages                                           | Skip (no EF anyway)                                                                                                                                                |
| PBT            | FsCheck 3.6 / **CsCheck 5.0.2**                                | both active                                                     | **Candidate Phase 3+** — parsers/brand invariants are ideal PBT targets; not Phase 2                                                                               |
| Mutation       | Stryker.NET 5.x + MTP runner                                   | active                                                          | **Candidate** — weekly/on-demand lane for critical core (brands, parsers, contract gate); not per-PR                                                               |
| Arch tests     | ArchUnitNET 0.13.5                                             | active                                                          | **Probably skip** — ParserTests gates already enforce topology/typing/layer rules as source scans (stronger for our needs); revisit if assembly-level rules emerge |
| Arch tests alt | NetArchTest.Rules                                              | stale since 2021                                                | Skip                                                                                                                                                               |
| Snapshots      | Verify 33.9                                                    | **Open Source Maintenance Fee** for revenue orgs post-2026-09   | Skip (license); ApprovalTests unmaintained — custom scrubbing where needed                                                                                         |
| Blazor tests   | bUnit 2.15.2                                                   | current, net11 OK                                               | **Already have**                                                                                                                                                   |
| Coverage       | coverlet.collector 6.0.4                                       | have; `coverlet.MTP` exists for MTP-only                        | Already have; consider `coverlet.MTP` only if moving fully to MTP                                                                                                  |
| CI reporting   | Microsoft.Testing.Extensions.GitHubActionsReport               | MTP 2.3+                                                        | Candidate when CI moves to MTP-native                                                                                                                              |
| Desktop UI     | **FlaUI 6.0.0**                                                | active, .NET 11, MIT                                            | **Migration candidate** — see below                                                                                                                                |
| Desktop UI     | WinAppDriver 1.2.99                                            | **unmaintained since 2020**                                     | **Dead** — our UITests sit on it via Appium.WebDriver                                                                                                              |
| Desktop UI     | Appium WinCore Driver                                          | active, official Appium replacement                             | Alternative if staying in Appium ecosystem                                                                                                                         |
| Test selection | TestDetta / dotnet-tia                                         | active                                                          | Optional later — suite is fast enough today                                                                                                                        |
| AI testgen     | Copilot Testing / NetAI.TestGenerator                          | GA 2026                                                         | Out of scope — human-authored tests only                                                                                                                           |

## Key findings

### 1. FakeTimeProvider — the "Frase" answer

`Microsoft.Extensions.TimeProvider.Testing` 11.1.0 is the official,
maintained package: `FakeTimeProvider : TimeProvider` with `SetUtcNow`,
`Advance`, `AutoAdvanceAmount`, `SetLocalTimeZone`.

**Critical caveat**: it does NOT auto-flow. It only controls code that
accepts `System.TimeProvider` (or `Func<DateTimeOffset>`) via injection.
Our ~50 `UtcTimestamp.Now()` / `DateTimeOffset.UtcNow` call sites are
untestable until an abstraction is injected.

**Repo-adapted recommendation**: the house already has the right seam
shape — `SourceFeedStore(Func<UtcTimestamp>? clock = null)`. Two options:

- **(a) House pattern (recommended, minimal diff)**: standardize
  `Func<UtcTimestamp>? clock = null` injection; `StubClock` in TestSupport
  implements `SetUtcNow`/`Advance` with the same API shape as
  FakeTimeProvider. No new package, matches existing convention, works with
  our `UtcTimestamp` brand (FakeTimeProvider only yields `DateTimeOffset`,
  which `UtcTimestamp` wraps anyway).
- **(b) Microsoft-native**: migrate call sites to `TimeProvider` +
  `FakeTimeProvider`. Cleaner long-term but a large diff across parsers,
  scheduler, processor, repositories — and `TimeProvider` doesn't know our
  `UtcTimestamp`/`UtcInstant` brands, so a conversion seam is still needed.

Decision recorded as **D5** in
`docs/architecture/testing/testing-architecture.md` — recommend (a)
opportunistically, revisit (b) only if Microsoft ecosystem pressure grows.

### 2. WinAppDriver is dead — UITests on borrowed time

- WinAppDriver: last release 2020/2021, unmaintained, not tested on
  Windows 11. Microsoft's own docs still point to it (stale).
- Appium `appium-windows-driver`: **ARCHIVED/deprecated** — incompatible
  with Appium 4+. Our `Appium.WebDriver 4.4.5` + WinAppDriver stack is on
  an unmaintained foundation.
- Replacements: **FlaUI 6.0.0** (pure .NET, UIA3, .NET 11, MIT — community
  standard, used by Katalon) or **Appium WinCore Driver** (official
  replacement, keeps Appium protocol).

Recommendation: UITests keep running (they work today) but log tech debt;
migrate to FlaUI when the suite next needs real work. Not a Phase 1–3 item.

### 3. xUnit v3 already adopted — one straggler

Engine.Tests + Admin.Tests on `xunit.v3` 4.0.3; **E2E still on xunit 2.9.3**

- VSTest SDK. Migrating E2E to `xunit.v3` unifies the fleet (same MTP

runner, same TRX extension) — small, mechanical, do in Phase 1.

### 4. Licensing landmines avoided

- **FluentAssertions v8+**: commercial license required — correctly absent.
- **Verify**: Open Source Maintenance Fee for revenue orgs after 2026-09 —
  skip; snapshot needs are covered by visual-parity baselines + plain asserts.

### 5. What we deliberately self-implement (and why it's correct)

| Self-built                     | Why not a tool                                                                                                                                                                                         |
| ------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| ParserTests gates (~180 scans) | Domain-specific invariants (typing tiers, Arabic literals, topology DAG) — no off-the-shelf tool expresses them; ArchUnitNET covers assembly deps only, which TopologyBoundaryGate already does better |
| Hand-rolled fakes              | Small, contract-clear, zero mock-framework magic; formalized into TestSupport in Phase 2                                                                                                               |
| Generators (planned)           | Bogus/AutoFixture produce anonymous data; our brands require semantically valid domain objects — generators are the correct tool                                                                       |
| Contract suites                | Shared-examples pattern already exists (OcpContractFreeze, BrandIconContract) — extending, not replacing                                                                                               |

## Sources (selected)

- Microsoft Learn: TimeProvider testing / FakeTimeProvider (v11.1.0)
- xunit.net v3 docs; Meziantou framework benchmarks (2026-09)
- NuGet: bUnit 2.15.2, coverlet 10.0.0, Respawn 7.0.0, Stryker.NET 5.x,
  ArchUnitNET 0.13.5, FlaUI 6.0.0, CsCheck 5.0.2, FsCheck 3.6.0
- github.com/appium/appium-windows-driver (ARCHIVED), appium-wincore-driver,
  FlaUI releases, microsoft/WinAppDriver issue #1550
- Xceed FluentAssertions licensing FAQ; VerifyTests maintenance-fee post
- blog.ploeh.dk "Fakes are test doubles with contracts"; Khorikov unmanaged
  dependencies (carried from Phase 0 research)
