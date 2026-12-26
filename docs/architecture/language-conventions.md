# Language & Compiler Hygiene Architecture

> Compiler standards, typing rigor, C# 14 / .NET 11 idioms, TypeScript 7 strict
> mode (`apps/web`), Python tooling, and PowerShell 5.1 rules.
> Three-tier `/typing` & Bugfree rules:
> [`typing-and-contracts.md`](typing-and-contracts.md) · SQL conventions:
> [`db-architecture.md`](db-architecture.md) · Enforcement gates:
> [`gates-architecture.md`](gates-architecture.md).

---

## 1. `.NET 11` / C# 14 Standards (`packages/`, `capabilities/`, `runtime/`, `sources/`, `apps/`)

### 1.1 SDK, Central Packages & Analyzer Stack

- **SDK & Test Runner:** Root [`global.json`](../../global.json) pins
  `.NET 11.0.302` (`rollForward: latestFeature`) and
  `Microsoft.Testing.Platform`.
- **Central Package Management (CPM):** Root
  [`Directory.Build.props`](../../Directory.Build.props) enforces
  `ManagePackageVersionsCentrally=true`; all 50+ NuGet versions live solely in
  [`Directory.Packages.props`](../../Directory.Packages.props). Individual
  `.csproj` files never carry `Version=`.
- **Compiler Flags (All Shipped Targets):**
  `<TargetFramework>net11.0</TargetFramework>` (or platform TFMs in MAUI),
  `<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`,
  `<EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>`,
  `<AllowUnsafeBlocks>false</AllowUnsafeBlocks>`.
- **Analyzer Baseline (Warnings-Only Ratchet):** Every non-tooling project runs
  8 Roslyn analyzers (`Meziantou.Analyzer`, `SonarAnalyzer.CSharp`,
  `Microsoft.VisualStudio.Threading.Analyzers`, `Roslynator.Analyzers`,
  `BannedApiAnalyzers`, `SecurityCodeScan.VS2019`,
  `ErrorProne.NET.CoreAnalyzers`, `ErrorProne.NET.Structs`), governed by
  [`Directory.Build.props`](../../Directory.Build.props),
  [`.globalconfig`](../../.globalconfig), and
  [`.editorconfig`](../../.editorconfig).
  - `IDE0051`/`IDE0052` stay `suggestion` because single-TFM builds cannot see
    partial members used only on sibling platforms.
  - `Microsoft.CodeAnalysis.PublicApiAnalyzers` locks the public API of
    `MostaqlK.Types` and `MostaqlK.Foundation` via `PublicAPI.Shipped.txt` /
    `PublicAPI.Unshipped.txt` (`RS0016`/`RS0017`).

### 1.2 Banned Symbols & C# 14 Language Discipline

- **Banned APIs ([`BannedSymbols.txt`](../../BannedSymbols.txt)):**
  `System.DateTime.Now`, `System.DateTime.Today`, and `Newtonsoft.Json` are
  banned repo-wide. Always use `UtcInstant` / `CanonicalTimestamp` /
  `TimeProvider` and `System.Text.Json`.
- **C# 14 / .NET 11 Idioms & Breaking-Change Guards:**
  - Prefer C# 14 `field`-backed properties, `extension(...)` blocks for
    cohesive extension members, null-conditional assignments
    (`target?.Prop = value`), and `nameof(UnboundGeneric<>)` where clearer.
  - Guard against C# 14 breaking changes: never name identifiers `extension`
    unescaped; note that collection expressions targeting
    `Span<T>`/`ReadOnlySpan<T>` have block-scoped ref-safety (use explicit
    arrays when crossing conditional scopes); partial interface members with
    default bodies default to virtual.
- **Type Declaration Hierarchy:**
  - Small immutable value carrier (`<= 4` fields): `readonly record struct`
  - Larger immutable DTO / authority signal / snapshot: `sealed record` with
    `init` or `required` members
  - Services, repositories, ViewModels: `sealed class`
  - Behavioral seams: `interface`; closed finite states: `enum` (explicit
    `None = 0` or domain zero state)
- **Nullability & Defensive Collections:**
  - Use pattern checks (`is null`, `is not null`),
    `ArgumentNullException.ThrowIfNull`, and `??` rather than `!` suppressions.
  - Public APIs never expose mutable `List<T>`, `Dictionary<K,V>`, or
    `HashSet<T>` — return `IReadOnlyList<T>`, `IReadOnlyDictionary<K,V>`,
    `IReadOnlySet<T>`, or `IAsyncEnumerable<T>`. Empty returns use `[]`, never
    `null`.
- **Async & Concurrency:**
  - Public async APIs take `CancellationToken ct = default`
    (`cancellationToken` on interfaces).
  - Class libraries (`packages/`, `capabilities/`, `runtime/`, `sources/`)
    enforce `ConfigureAwait(false)` (`MA0004` at `warning`); `apps/` UI code
    omits it.
  - Use `System.Threading.Lock` instead of `new object()` locks, `Channel<T>`
    for bounded producer-consumer queues, and never swallow
    `OperationCanceledException`.
- **XML Documentation:** Required (`<summary>`) on
  `MostaqlK.Types/{Primitives,Brands,Shapes}`, `Foundation/Core/Languages/`,
  and `Capabilities/Core/{Capabilities,Terminology,Canonical}/` (enforced by
  `TypingTiersGate` and `CapabilityAndLexiconGate`).

---

## 2. TypeScript 7 & Astro SSR (`apps/web`)

- **Package Manager & Runtime:** `bun@1.4.4` pinned in
  [`apps/web/package.json`](../../apps/web/package.json) and Node `>=22.23.4`.
  Never run `npm`, `yarn`, or `pnpm`.
- **Strict TypeScript 7 (`7.0.2`):** Extends `astro/tsconfigs/strictest` with
  `noUncheckedIndexedAccess`, `exactOptionalPropertyTypes`,
  `verbatimModuleSyntax`, `noImplicitOverride`, and
  `noFallthroughCasesInSwitch`. Zero `any` escapes.
- **Boundary Validation:** All incoming form/query payloads and external inputs
  parse through `zod` schemas inside `lib/validation/` before entering feature
  logic; Markdown lessons pass through `marked` + `isomorphic-dompurify`
  (`lib/content/markdown.ts`).

---

## 3. Python & PowerShell Tooling

- **Python (`apps/desktop/tools/`, `tools/parity/`):** Dependencies pinned in
  `apps/desktop/tools/requirements.txt` (Playwright, Pillow, NumPy,
  scikit-image) for icon hygiene (`find_unicode_icons.py`) and visual
  SSIM/CIELAB parity.
- **PowerShell (`tools/*.ps1`, `apps/*/scripts/*.ps1`):**
  - **ASCII-only invariant:** Keep every `.ps1` file 100% ASCII (no em-dashes
    or curly quotes) because Windows PowerShell 5.1 reads BOM-less UTF-8 as
    ANSI and corrupts multi-byte tokens mid-parse.
  - Always invoke scripts via
    `powershell -NoProfile -ExecutionPolicy Bypass -File <script>` — never
    inline `-Command` with `$vars` from Git Bash.
