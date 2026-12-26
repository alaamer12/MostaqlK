# Typing & Bugfree Architecture

> Rules governing MostaqlK's three-tier type system (`/typing`) and four-layer
> single-origin Bugfree helpers.
> Exact type inventory: [`../TYPES_CATALOG.md`](../TYPES_CATALOG.md). Ownership
> contracts: [`../contract/index.md`](../contract/index.md).

## 1. Three-Tier `/typing` Architecture (`packages/MostaqlK.Types/`)

Raw CLR primitives (`string`, `int`, `long`, `decimal`, `double`, `bool`,
`DateTimeOffset`) live strictly inside Tier 1 and explicit System Boundaries
(SQLite readers, HTML parsers, UI view bindings, JSON boundary DTOs, CLI
parsing):

```text
Shapes (Tier 3)  ──▶  Brands (Tier 2)  ──▶  Primitives (Tier 1)  ──▶  CLR Raw Types
```

1. **Tier 1 — `Primitives/`:** Non-bypassable wrappers (`PlainString`,
   `NonEmptyString`, `LowercaseString`, `UppercaseString`, `PlainInt`,
   `NonNegativeInt`, `PositiveInt`, `PlainLong`, `NonNegativeLong`,
   `PositiveLong`, `PlainDecimal`, `NonNegativeDecimal`, `PositiveDecimal`,
   `PercentageDecimal`, `PlainDouble`, `FiniteDouble`, `NonNegativeDouble`,
   `PositiveDouble`, `UnitIntervalDouble`, `PlainBool`, `UtcInstant`,
   `EnumPrimitives`). Private constructors force validation through `From(...)`
   or `TryFrom(...)`.
2. **Tier 2 — `Brands/`:** Domain-semantic value objects built from Tier-1
   primitives (`SourceId`, `CapabilityId`, `FeatureFlagKey`, `SettingKey`,
   `LanguageTag`, `CurrencyIso`, `FailureCode`, `BudgetBandKey`,
   `SiteProjectId`, `InternalProjectId`, `OwnerId`, `SecretCookie`,
   `AuthToken`, `CanonicalProjectUrl`, etc.).
3. **Tier 3 — `Shapes/`:** Composite immutable contracts built exclusively from
   Tier-2 Brands and nested Tier-3 Shapes (`SchemaColumnRef`,
   `AsyncOperationState<TData>`), with zero direct `Primitives/` imports.

- **Mechanical Enforcement:** `TypingTiersGate` in `ParserTests` verifies 100%
  catalog parity in [`../TYPES_CATALOG.md`](../TYPES_CATALOG.md), private
  constructors on refined primitives/brands, and zero raw CLR primitive leaks
  in `Brands/`, `Shapes/`, and pure domain code. `PublicApiAnalyzers` freezes
  public surfaces via `PublicAPI.{Shipped,Unshipped}.txt`.

## 2. Four-Layer Bugfree Discipline

Every micro-decision (presence/blank folding, placeholder `"—"`, UTC ISO-8601
`"O"` formatting, strict vs total enum parsing, Unicode digit/diacritic
folding, entity composite keys, jitter, budget bands, HTTP error
classification) exists **exactly once** across four strictly downward-only
layers:

1. **Conventions** (`packages/MostaqlK.Foundation/Core/Conventions/`):
   `Presence`, `Placeholder`
2. **Primitives** (`packages/MostaqlK.Foundation/Core/Primitives/`):
   `CanonicalTimestamp`, `CanonicalEnum`, `TextNormalization`,
   `DecimalRangeParser`
3. **Shorthands** (`packages/MostaqlK.Foundation/Core/Shorthands/`):
   `CanonicalEntityKey`, `Jitter`
4. **Business** (`capabilities/MostaqlK.Capabilities/Core/Business/`):
   `BudgetBandProfile`, `HttpFailurePolicy`

- **Mechanical Enforcement:** `BugfreeLayerAndGuardGate` enforces downward-only
  dependencies and forbids inline re-implementations (duplicated digit loops,
  ad-hoc diacritic regexes, hardcoded Arabic literals in Core, or raw
  `DateTime`/`Enum.Parse` bypasses).
