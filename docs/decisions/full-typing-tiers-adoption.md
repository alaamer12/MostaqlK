# Decision record — Full Cross-Solution `/typing` Three-Tier Adoption (`MostaqlK.Types`)

- date: 2026-12-10 · commit: 5fc52a5 · app-version: maui 1.0.4.dev122 / admin
  1.0.3
- decided by: architecture unification per user directive · status: active ·
  supersedes / superseded by: builds on
  [`language-tree-and-type-hardening.md`](language-tree-and-type-hardening.md)

## Decision

Move all `/typing` Tier-1 Primitives (`Plain*` & refined
numeric/string/boolean/instant wrappers), Tier-2 Brands, and Tier-3 Shapes out
of `packages/MostaqlK.Engine/Core/Types/` into a new zero-dependency assembly
**`packages/MostaqlK.Types/MostaqlK.Types.csproj`** (`net10.0`) shared directly
by `MostaqlK.Engine`, `apps/admin`, `apps/maui`, all test suites, and
`ParserTests`, upgrade non-boundary domain contracts across Engine, Admin, and
MAUI onto Tier 1–3 types, and enforce the boundary/tier invariants
automatically via `TypingTiersGate` (`ParserTests`) and
[`docs/TYPES_CATALOG.md`](../TYPES_CATALOG.md).

### Context

- **Question:** How should `/typing tiers` apply uniformly across every C#
  surface (`MostaqlK.Engine`, `apps/admin`, `apps/maui`) instead of remaining
  an opt-in partial folder inside `Engine/Core/Types/`, without breaking
  WinUI/MAUI XAML bindings, Razor/Blazor components, Dapper/DuckDB/SQLite
  `IDataReader` mappings, or `System.Text.Json` wire serialization?
- Previously, only `10` Tier-2 Brand structs (`LanguageTag`, `LabelKey`,
  `FieldKey`, `SectionKey`, `CurrencyIso`, `FailureCode`, `AdminPageKey`,
  `BudgetBandKey`, `ExtractionPath`, `AnalyticsCohort`) and `1` Tier-3 Shape
  (`SchemaColumnRef`) lived under `MostaqlK.Engine/Core/Types/`. Missing Tier-1
  wrappers (`PlainString`, `NonEmptyString`, `LowercaseString`,
  `UppercaseString`, `PlainInt`..`FiniteDouble`, `PlainBool`, `UtcInstant`)
  allowed domain APIs (`FeatureFlags`, `CapabilityDeclaration`,
  `BudgetBandProfile`, `HttpFailurePolicy`, `WinnabilityEngine`, `TermForm`,
  `PlatformEnablement`, `SourceAccessPolicy`, `SourceMorph`,
  `OnboardingStateService`) to keep accepting/returning naked CLR primitives
  (`string`, `int`, `decimal`, `double`, `bool`, `DateTimeOffset`).

### Options considered

- **Keep `/typing` inside `MostaqlK.Engine/Core/Types` with only partial
  additive Brands:** leaves naked CLR types on core domain services
  (`FeatureFlags`, `CapabilityDeclaration`, `BudgetBandProfile`,
  `WinnabilityEngine`, `PlatformEnablement`, `SourceAccessPolicy`,
  `OnboardingStateService`), relies on convention rather than a compiler gate,
  and couples thin shared value types to `MostaqlK.Engine` dependencies
  (SQLite, HtmlAgilityPack, Serilog).
- **Rewrite XAML ViewModels, Razor components, Dapper/DuckDB readers, and OS
  P/Invoke directly on Tier-1 wrappers:** forces manual `.Value`
  boxing/unboxing at every WinUI `{x:Bind}` / MudBlazor / Dapper reflection
  slot without improving domain safety.
- **Dedicated `packages/MostaqlK.Types` (`net10.0`) assembly + audited pure
  domain hardening + explicit System Boundaries enforced by `TypingTiersGate`
  (chosen):**
  1. **Tier 1 (`MostaqlK.Types/Primitives`):** complete
     non-implicitly-convertible wrappers (`PlainString`, `NonEmptyString`,
     `LowercaseString`, `UppercaseString`,
     `PlainInt`/`NonNegativeInt`/`PositiveInt`,
     `PlainLong`/`NonNegativeLong`/`PositiveLong`,
     `PlainDecimal`/`NonNegativeDecimal`/`PositiveDecimal`/`PercentageDecimal`,
     `PlainDouble`/`FiniteDouble`, `PlainBool`, `UtcInstant`, `EnumPrimitives`,
     `CanonicalBrandJsonConverter<T>`). Raw CLR constructors on refined
     wrappers are `private`.
  2. **Tier 2 (`MostaqlK.Types/Brands`):** all domain identity, credential
     (`SecretCookie`, `AuthToken` with `"[REDACTED]"` `ToString()`), metric,
     path, message, and timestamp brands built strictly on Tier-1 primitives
     with zero raw CLR fields.
  3. **Tier 3 (`MostaqlK.Types/Shapes`):** closed multi-field shapes
     (`SchemaColumnRef`, `AsyncOperationState<TData>`) composed strictly from
     Tier-2 Brands/Shapes with zero `Primitives` imports.
  4. **Explicit Domain vs. Boundary separation:** audited pure domain modules
     use zero raw CLR types in fields, properties, parameters, or return
     values, while storage, HTTP, HTML parsing, UI control/XAML/Razor bindings,
     OS platform hosts, and Bugfree string-folding helpers serve as documented
     System Boundaries converting raw inputs at the edge.

### Rationale

- Zero-dependency `MostaqlK.Types` establishes a strict downward dependency
  graph: `apps/*` → `MostaqlK.Engine` → `MostaqlK.Types`. Neither
  `MostaqlK.Types` nor any `Shapes/` file imports `Bugfree` regexes or host
  frameworks.
- `MostaqlK.Types` uses flat JSON serialization
  (`CanonicalBrandJsonConverter<T>`) so persisted payloads, configuration
  files, and tests round-trip identically without wrapper object nesting.
- Removing legacy raw `string`/`decimal`/`bool` overloads and fields on domain
  APIs (`FeatureFlags`, `BudgetBandProfile`, `CapabilityDeclaration`,
  `SourceCapabilityManifest`, `HttpFailureOutcome`, `Winnability*`, `TermForm`,
  `PlatformEnablement`, `SourceAccessPolicy`, `SourceMorph`,
  `OnboardingStateService`) forces callers at compile time to construct valid
  domain values at system entrypoints.

### Consequences

- `packages/MostaqlK.Engine/Core/Types/` no longer exists; all projects
  reference `packages/MostaqlK.Types/MostaqlK.Types.csproj` directly in
  `MostaqlK.slnx` and `apps/admin/MostaqlK.Web.slnx`.
- Every new Brand or Shape added to `packages/MostaqlK.Types` must be
  registered in [`docs/TYPES_CATALOG.md`](../TYPES_CATALOG.md) in the same
  change (`TypingTiersGate` enforces 100% symbol parity).
- Any raw CLR primitive leaking into `MostaqlK.Types/Brands/`,
  `MostaqlK.Types/Shapes/`, or audited pure domain modules—or any `Plain*` type
  leaking into `Shapes/`—fails `ParserTests` immediately via `TypingTiersGate`.

### Reversal boundary

- Every Type-System file lives cleanly inside `packages/MostaqlK.Types/`.
  Individual boundary adapters (`Admin` Minimal API endpoints, DuckDB/SQLite
  readers, MAUI XAML/Razor bindings) continue to expose plain DTOs/scalars at
  the edge so wire schemas and SQLite tables require zero schema migration.
