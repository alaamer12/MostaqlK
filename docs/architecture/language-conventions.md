# Language Conventions

> Compiler, language, and toolchain standards across `.NET 10` / C# 14, TypeScript 7 (`apps/web`), Python parity tooling, and PowerShell scripts.
> Type-tier rules live in [`typing-and-contracts.md`](typing-and-contracts.md); SQL conventions in [`db-architecture.md`](db-architecture.md).

## 1. `.NET 10` / C# 14 (`packages/`, `capabilities/`, `runtime/`, `sources/`, `apps/{maui,admin}`)

- **SDK & Analyzer Baseline:** Root [`global.json`](../../global.json) pins `.NET 10.0.302` with `Microsoft.Testing.Platform`. Root [`Directory.Build.props`](../../Directory.Build.props) enables Central Package Management ([`Directory.Packages.props`](../../Directory.Packages.props)) and applies the house Roslyn analyzer stack (`Meziantou.Analyzer`, `SonarAnalyzer.CSharp`, `Microsoft.VisualStudio.Threading.Analyzers`, `Roslynator.Analyzers`, `BannedApiAnalyzers` via [`BannedSymbols.txt`](../../BannedSymbols.txt), `SecurityCodeScan.VS2019`, `ErrorProne.NET`, plus `PublicApiAnalyzers` on `MostaqlK.Types` and `MostaqlK.Foundation`).
- **Banned APIs:** Never call `DateTime.Now`, `DateTime.Today`, or reference `Newtonsoft.Json`. Use `CanonicalTimestamp` / `UtcInstant` / `TimeProvider` and `System.Text.Json`.
- **Code Style & Nullable:** `<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`, `<EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>`, `<AllowUnsafeBlocks>false</AllowUnsafeBlocks>`. `IDE0051`/`IDE0052` remain `suggestion` due to per-TFM partial visibility.
- **Type Declaration Hierarchy:**
  - Small immutable value carrier (≤ 4 fields): `readonly record struct`
  - Larger immutable DTO/message: `sealed record` with `init` / `required` properties
  - Concrete services, repositories, ViewModels: always `sealed class`
  - Contracts: `interface`; closed scalar sets: `enum` (with explicit `None = 0` or domain states)
- **Nullability & Collections:** Use `is null` / `is not null`, `?.`, `??`, `ArgumentNullException.ThrowIfNull`, and C# 14 `field` / `extension(...)` / null-conditional assignment (`x?.Prop = v`). Never return `List<T>`, `Dictionary<K,V>`, or `HashSet<T>` from public APIs — expose `IReadOnlyList<T>`, `IReadOnlyDictionary<K,V>`, `IReadOnlySet<T>`, or `IAsyncEnumerable<T>`. Return `[]` rather than `null` for empty collections.
- **Async & Concurrency:** Every public async method accepts `CancellationToken ct = default` (`cancellationToken` on interfaces). Use `ConfigureAwait(false)` in shared libraries/services (never in UI/ViewModels). Use `System.Threading.Lock` instead of `new object()` locks, and `Channel<T>` for producer-consumer pipelines. Never swallow `OperationCanceledException`.
- **XML Documentation:** Public types in `MostaqlK.Types/{Primitives,Brands,Shapes}`, `Foundation/Core/Languages/`, and `Capabilities/Core/{Capabilities,Terminology,Canonical}/` require `<summary>` comments (enforced by `ParserTests`).

## 2. TypeScript 7 & Astro (`apps/web`)

- **Runtime & Package Manager:** Bun (`bun@1.4.4` pinned in [`apps/web/package.json`](../../apps/web/package.json)) and Node `>=22.23.4`. Never use `npm`/`yarn`/`pnpm`.
- **Compiler Strictness:** TypeScript `7.0.2` extending `astro/tsconfigs/strictest` with unchecked-index, exact-optional, verbatim-module, override, and fallthrough checks.
- **Boundary Discipline:** All external form/PocketBase/query inputs are validated at boundaries with `zod`; public SSR markup sanitizes Markdown with `marked` + `isomorphic-dompurify`.

## 3. Python Tooling (`apps/maui/tools/`, `tools/parity/`)

- Python scripts under `apps/maui/tools/` use dependencies pinned in `apps/maui/tools/requirements.txt` (Playwright, Pillow, NumPy, scikit-image) for screenshot capture, icon hygiene (`find_unicode_icons.py`), and SSIM/CIELAB parity verification.

## 4. PowerShell Tooling (`tools/`, `apps/*/scripts/`)

- **ASCII-only invariant:** Keep every `.ps1` file strictly ASCII (no em-dashes, curly quotes, or raw UTF-8 symbols without BOM). Windows PowerShell 5.1 reads BOM-less UTF-8 as ANSI and mis-parses multi-byte characters as string delimiters.
- **Execution:** Always invoke scripts via `powershell -NoProfile -ExecutionPolicy Bypass -File <script>` — never inline `-Command` with `$vars` through Git Bash.
