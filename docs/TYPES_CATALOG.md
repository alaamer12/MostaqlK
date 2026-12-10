# MostaqlK Typing Tiers Catalog

Three-tier `/typing` architecture shared across `packages/MostaqlK.Types`, `packages/MostaqlK.Foundation`, `capabilities/MostaqlK.Capabilities`, `runtime/MostaqlK.Runtime`, `sources/MostaqlK.Sources.*`, `apps/admin`, and `apps/maui`. Raw CLR primitives (`string`, `int`, `long`, `decimal`, `double`, `bool`, `DateTimeOffset`) live strictly inside Tier 1 (`packages/MostaqlK.Types/Primitives/`) and explicit System Boundaries. Every Tier-2 Brand builds on Tier-1 primitives, and every Tier-3 Shape composes strictly from Tier-2 Brands and nested Tier-3 Shapes with zero `Primitives` imports.

---

## Architecture Dependency Rule

```text
Shapes (Tier 3)  ──▶  Brands (Tier 2)  ──▶  Primitives (Tier 1)  ──▶  CLR Raw Types
   (zero Plain*, zero Primitives import)     (private ctors)          (isolated to Tier 1 & Boundaries)
```

Enforced mechanically by `TypingTiersGate` inside `apps/admin/tools/ParserTests/TypingTiersGate.cs`.

---

## Tier 1 — Primitives (`packages/MostaqlK.Types/Primitives/`)

| Name | Tier | Built From | Creation Point | Policy | Owners |
|---|---|---|---|---|---|
| `PlainString` | Tier 1 | CLR `string` | `PlainString.From(string?)`, `PlainString.Empty` | Total normalization collapsing `null` to `string.Empty` | `MostaqlK.Types/Primitives/StringPrimitives.cs` |
| `NonEmptyString` | Tier 1 | `PlainString` | `From(PlainString)`, `TryFrom(PlainString, out ...)` | Guarantees `!string.IsNullOrWhiteSpace(Value)`; private ctor | `MostaqlK.Types/Primitives/StringPrimitives.cs` |
| `LowercaseString` | Tier 1 | `NonEmptyString` | `FromNormalized(PlainString)`, `TryFromNormalized(...)`, `TryFromExact(...)` | Trimmed, non-blank invariant lowercase (`ToLowerInvariant`); private ctor | `MostaqlK.Types/Primitives/StringPrimitives.cs` |
| `UppercaseString` | Tier 1 | `NonEmptyString` | `FromNormalized(PlainString)`, `TryFromNormalized(...)`, `TryFromExact(...)` | Trimmed, non-blank invariant uppercase (`ToUpperInvariant`); private ctor | `MostaqlK.Types/Primitives/StringPrimitives.cs` |
| `PlainInt` | Tier 1 | CLR `int` | `PlainInt.From(int)` | Explicit boundary wrapper around 32-bit signed int | `MostaqlK.Types/Primitives/NumberPrimitives.cs` |
| `NonNegativeInt` | Tier 1 | `PlainInt` | `From(PlainInt)`, `TryFrom(PlainInt, out ...)`, `Zero` | Guarantees `Value >= 0`; private ctor; implicit widen to `PlainInt` | `MostaqlK.Types/Primitives/NumberPrimitives.cs` |
| `PositiveInt` | Tier 1 | `NonNegativeInt` | `From(PlainInt)`, `TryFrom(PlainInt, out ...)` | Guarantees `Value > 0`; private ctor; implicit widen to `NonNegativeInt`/`PlainInt` | `MostaqlK.Types/Primitives/NumberPrimitives.cs` |
| `PlainLong` | Tier 1 | CLR `long` | `PlainLong.From(long)` | Explicit boundary wrapper around 64-bit signed int | `MostaqlK.Types/Primitives/NumberPrimitives.cs` |
| `NonNegativeLong` | Tier 1 | `PlainLong` | `From(PlainLong)`, `TryFrom(PlainLong, out ...)`, `Zero` | Guarantees `Value >= 0L`; private ctor; implicit widen to `PlainLong` | `MostaqlK.Types/Primitives/NumberPrimitives.cs` |
| `PositiveLong` | Tier 1 | `NonNegativeLong` | `From(PlainLong)`, `TryFrom(PlainLong, out ...)` | Guarantees `Value > 0L`; private ctor; implicit widen to `NonNegativeLong`/`PlainLong` | `MostaqlK.Types/Primitives/NumberPrimitives.cs` |
| `PlainDecimal` | Tier 1 | CLR `decimal` | `PlainDecimal.From(decimal)` | Explicit boundary wrapper around `decimal` | `MostaqlK.Types/Primitives/NumberPrimitives.cs` |
| `NonNegativeDecimal` | Tier 1 | `PlainDecimal` | `From(PlainDecimal)`, `TryFrom(PlainDecimal, out ...)`, `Zero` | Guarantees `Value >= 0m`; private ctor | `MostaqlK.Types/Primitives/NumberPrimitives.cs` |
| `PositiveDecimal` | Tier 1 | `NonNegativeDecimal` | `From(PlainDecimal)`, `TryFrom(PlainDecimal, out ...)` | Guarantees `Value > 0m`; private ctor | `MostaqlK.Types/Primitives/NumberPrimitives.cs` |
| `PercentageDecimal` | Tier 1 | `NonNegativeDecimal` | `From(PlainDecimal)`, `TryFrom(PlainDecimal, out ...)` | Inclusive `[0m, 100m]` percentage invariant; private ctor | `MostaqlK.Types/Primitives/NumberPrimitives.cs` |
| `PlainDouble` | Tier 1 | CLR `double` | `PlainDouble.From(double)` | Explicit boundary wrapper around `double` | `MostaqlK.Types/Primitives/NumberPrimitives.cs` |
| `FiniteDouble` | Tier 1 | `PlainDouble` | `From(PlainDouble)`, `TryFrom(PlainDouble, out ...)` | Rejects `NaN`/`Infinity`; normalizes `-0.0` to `0.0`; private ctor | `MostaqlK.Types/Primitives/NumberPrimitives.cs` |
| `PlainBool` | Tier 1 | CLR `bool` | `PlainBool.From(bool)`, `True`, `False` | Eliminates boolean blindness on domain contracts & stores | `MostaqlK.Types/Primitives/BooleanPrimitives.cs` |
| `UtcInstant` | Tier 1 | CLR `DateTimeOffset` | `From(DateTimeOffset)`, `Now(TimeProvider?)`, `TryParse(PlainString, out ...)` | Always converts to UTC offset `TimeSpan.Zero` + invariant `"O"` wire format | `MostaqlK.Types/Primitives/DatePrimitives.cs` |
| `EnumPrimitives` | Tier 1 | `PlainString` + `Enum` | `TryParse<TEnum>`, `TryParseOrDefault<TEnum>` | Undefined numeric enum rejection via `Enum.IsDefined` | `MostaqlK.Types/Primitives/EnumPrimitives.cs` |
| `CanonicalBrandJsonConverter<T>` | Tier 1 | `PlainString` + `Utf8JsonReader` | Subclass converter implementing `ParseFromJson` / `ToWire` | Flat JSON string round-trip for every JSON-serializable Brand/Primitive | `MostaqlK.Types/Primitives/PrimitivesJsonConverters.cs` |

---

## Tier 2 — Brands (`packages/MostaqlK.Types/Brands/`)

| Name | Tier | Built From | Creation Point | Policy | Owners |
|---|---|---|---|---|---|
| `SourceId` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)`, `Mostaql`, `LegacyDefaultSource` | `^[a-z0-9][a-z0-9_-]*$`; JSON converter `SourceIdJsonConverter` | `MostaqlK.Types/Brands/SourceBrands.cs` |
| `CapabilityId` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)` | Arbitrary-depth dot path `^[a-z0-9_]+(?:\.[a-z0-9_]+)*$`; `Parent` + `IsChildOf` hierarchy; JSON converter `CapabilityIdJsonConverter` | `MostaqlK.Types/Brands/SourceBrands.cs` |
| `FeatureFlagKey` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)` | `^[a-z][a-z0-9_.-]*$`; JSON converter `FeatureFlagKeyJsonConverter` | `MostaqlK.Types/Brands/SourceBrands.cs` |
| `SettingKey` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Trimmed non-empty key for `preferences.dat`; JSON converter `SettingKeyJsonConverter` | `MostaqlK.Types/Brands/SourceBrands.cs` |
| `AdminPageKey` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)`, 11 known page singletons | `^[a-z][a-z0-9_]*$`; `ToRoute()` formats `/admin/{slug}`; JSON converter `AdminPageKeyJsonConverter` | `MostaqlK.Types/Brands/AdminPageKey.cs` |
| `AnalyticsCohort` | Tier 2 | Enum + `LowercaseString` | `AnalyticsCohortExtensions.ParseOrDefault(PlainString)` | Closed cohort enum (`All`, `Observed14`, `Observed21`) + `ToWire()`/`ToWirePlain()` + `AnalyticsCohortExtensions` | `MostaqlK.Types/Brands/AnalyticsCohort.cs` |
| `BudgetBandKey` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)`, `Lt100`, `Band100To499`, `Band500To999`, `Gte1000`, `All` | Canonical budget band key; JSON converter `BudgetBandKeyJsonConverter` | `MostaqlK.Types/Brands/BudgetBandKey.cs` |
| `CurrencyIso` | Tier 2 | `UppercaseString` | `From(PlainString)`, `TryFrom(...)`, `Usd`, `Sar`, `Egp`, `Eur` | Strict 3-letter ISO-4217 `^[A-Z]{3}$`; JSON converter `CurrencyIsoJsonConverter` | `MostaqlK.Types/Brands/CurrencyIso.cs` |
| `ExtractionPath` | Tier 2 | Enum + `NonEmptyString` | `ExtractionPathExtensions.ParseOrUnknown(PlainString)` | Closed provenance enum + `ToWire()`/`ToWirePlain()` + `ExtractionPathExtensions` | `MostaqlK.Types/Brands/ExtractionPath.cs` |
| `FailureCode` | Tier 2 | `UppercaseString` | `From(PlainString)`, `TryFrom(...)`, 9 known drift/parse codes | `^[A-Z0-9_-]+$`; JSON converter `FailureCodeJsonConverter` | `MostaqlK.Types/Brands/FailureCode.cs` |
| `FieldKey` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)`, 18 standard field keys + `AllStandardFields` | `^[a-z][a-z0-9_]*$`; JSON converter `FieldKeyJsonConverter` | `MostaqlK.Types/Brands/FieldKey.cs` |
| `LabelKey` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)` | `^[a-z0-9_]+(?:\.[a-z0-9_-]+)+$`; JSON converter `LabelKeyJsonConverter` | `MostaqlK.Types/Brands/LabelKey.cs` |
| `LanguageTag` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)`, `Root`, `Arabic`, `English` | BCP-47 `^[a-z]{2,8}(?:-[a-z0-9]{1,8})*$`; `Parent` + `FallbackChain()`; JSON converter `LanguageTagJsonConverter` | `MostaqlK.Types/Brands/LanguageTag.cs` |
| `SectionKey` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)`, 6 standard section keys + `AllStandardSections` | `^[a-z][a-z0-9_]*$`; JSON converter `SectionKeyJsonConverter` | `MostaqlK.Types/Brands/SectionKey.cs` |
| `TableName` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)` | SQLite/DuckDB `^[a-z_][a-z0-9_]*$`; JSON converter `TableNameJsonConverter` | `MostaqlK.Types/Brands/SqlIdentifiers.cs` |
| `ColumnName` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)` | SQLite/DuckDB `^[a-z_][a-z0-9_]*$`; JSON converter `ColumnNameJsonConverter` | `MostaqlK.Types/Brands/SqlIdentifiers.cs` |
| `SiteProjectId` | Tier 2 | `PositiveLong` | `From(PlainLong)`, `TryFrom(PlainLong, out ...)` | Positive site-local project identifier | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `InternalProjectId` | Tier 2 | `PositiveLong` | `From(PlainLong)`, `TryFrom(PlainLong, out ...)` | Positive band-offset internal database project ID | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `OwnerId` | Tier 2 | `PositiveLong` | `From(PlainLong)`, `TryFrom(PlainLong, out ...)` | Positive site owner identifier | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `EntityCompositeKey` | Tier 2 | `NonEmptyString` | `From(PlainString)` | Cross-source composite entity key; JSON converter `EntityCompositeKeyJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `SecretCookie` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)`, `ExposeSecretForBoundary()` | Redacts `ToString()` to `"[REDACTED]"` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `AuthToken` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `ExposeTokenForBoundary()` | Redacts `ToString()` to `"[REDACTED]"` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `DurationDays` | Tier 2 | `PositiveInt` | `From(PlainInt)` | Positive project delivery days count | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `ProposalCount` | Tier 2 | `NonNegativeInt` | `From(PlainInt)` | Non-negative project proposals/offers count | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `RateLimitRpm` | Tier 2 | `PositiveInt` | `From(PlainInt)` | Positive requests-per-minute ceiling | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `PollIntervalSeconds` | Tier 2 | `PositiveInt` | `From(PlainInt)` | Positive polling cadence in seconds | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `ProjectTitle` | Tier 2 | `NonEmptyString` | `From(PlainString)` | Trimmed non-blank project title | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `ProjectUrl` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Validated absolute HTTP/HTTPS URL | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `SkillName` | Tier 2 | `NonEmptyString` | `From(PlainString)` | Trimmed non-blank skill label | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `VersionTag` | Tier 2 | `NonEmptyString` | `From(PlainString)` | Non-blank version or normalizer revision tag | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `FilePathBrand` | Tier 2 | `NonEmptyString` | `From(PlainString)` | Non-blank local filesystem path | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `UtcTimestamp` | Tier 2 | `UtcInstant` | `From(UtcInstant)`, `Now(TimeProvider?)`, `TryParse(PlainString, out ...)` | Canonical UTC domain timestamp brand | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `DiagnosticMessage` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Non-blank domain error / drift / UI reason message | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |

---

## Tier 3 — Shapes (`packages/MostaqlK.Types/Shapes/`)

| Name | Tier | Built From | Creation Point | Policy | Owners |
|---|---|---|---|---|---|
| `SchemaColumnRef` | Tier 3 | `TableName` + `ColumnName` | `new SchemaColumnRef(TableName, ColumnName)`, `TryFrom(TableName, ColumnName, out ...)` | Validated SQLite/DuckDB `table.column` pointer | `MostaqlK.Types/Shapes/SchemaColumnRef.cs` |
| `AsyncOperationState<TData>` | Tier 3 | Closed union (`Idle`, `Loading`, `Ready`, `Failed`) over `UtcTimestamp`, `FailureCode`, `DiagnosticMessage` | `Idle`, `Loading(UtcTimestamp)`, `Ready(TData, UtcTimestamp)`, `Failed(FailureCode, DiagnosticMessage, UtcTimestamp)` | Total closed state machine replacing ad-hoc nullable error/loading triples | `MostaqlK.Types/Shapes/AsyncOperationState.cs` |

---

## Boundary vs. Domain Classification Across All C# Systems

`TypingTiersGate` (`apps/admin/tools/ParserTests/TypingTiersGate.cs`) partitions every production C# file into one of four architectural zones:

| Zone | Scope | Raw CLR Rule |
|---|---|---|
| **Type System (`packages/MostaqlK.Types/`)** | `Primitives/`, `Brands/`, `Shapes/` | Raw CLR primitives permitted **only** inside `Primitives/` with `private`/`internal` constructors on refined wrappers. Zero raw CLR fields/parameters/returns in `Brands/` (`override string ToString()` excluded) or `Shapes/`. `Shapes/` forbids importing `Primitives`. |
| **Pure Audited Domain Core (`Foundation`, `Capabilities`, `Admin`, `MAUI`)** | `packages/MostaqlK.Foundation/Core/FeatureFlags`, `capabilities/MostaqlK.Capabilities/Core/{Domain,Business,Capabilities,Terminology,Analysis/Winnability}`, `capabilities/MostaqlK.Capabilities/Core/Sources/PlatformEnablement.cs`, `apps/admin/src/MostaqlK.Admin/Ingestion/SourceAccessPolicy.cs`, `apps/maui/Services/{SourceMorph,Onboarding/OnboardingStateService}.cs` | Zero raw CLR primitive fields, properties, parameters, or non-predicate return types (`Equals`/`GetHashCode`/`ToString` and `bool Try*(..., out ...)` exempted). All inputs/outputs pass through `MostaqlK.Types`. |
| **System Boundaries (External I/O, Storage, Framework)** | SQLite/DuckDB (`runtime/MostaqlK.Runtime/Infrastructure/Database/`, `Migrations/`, `Analytics/DuckDbAnalyticsProjection*`, `Analytics/ProjectionFactMapper.cs`, `Analytics/DashboardPageReader.cs`, `Persistence/`, `Contracts/CanonicalLineageMapping.cs`), HTTP & HTML parsing (`runtime/MostaqlK.Runtime/Infrastructure/Http/`, `runtime/MostaqlK.Runtime/Core/Parsing/`, `capabilities/MostaqlK.Capabilities/Core/Parsing/`, `capabilities/MostaqlK.Capabilities/Core/Canonical/CanonicalValueNormalizer.cs`, `sources/MostaqlK.Sources.*`), XAML/Razor & UI controls (`UI/`, `Components/`, `Features/*/Views`, `Features/*/ViewModels`), Minimal API & DI (`Program.cs`, `MauiProgram.cs`, `Api/`, `Hangfire/`, `Configuration/`, `Security/`), OS/Diagnostics (`Platforms/`, `packages/MostaqlK.Foundation/Core/{Platform,Diagnostics}/`, `runtime/MostaqlK.Runtime/Services/Diagnostics/`, `apps/maui/Services/Diagnostics/`, `apps/maui/Infrastructure/Notifications/`, `runtime/MostaqlK.Runtime/Infrastructure/Security/`, `apps/maui/Infrastructure/Security/`) | Explicit wire/serialization/UI boundary where raw CLR types enter from SQL readers, HTML DOM nodes, HTTP headers, Preferences/Env, OS P/Invoke, or XAML/Razor data binding and convert at the edge into `MostaqlK.Types` Brands/Shapes. |
| **Bugfree String/Date Normalization Utilities** | `packages/MostaqlK.Foundation/Core/{Conventions,Primitives,Shorthands,Utilities,Languages}/`, `capabilities/MostaqlK.Capabilities/Core/Formatting/` | Low-level character/rune/CultureInfo helpers implementing Bugfree contracts `C-001`–`C-004` & `C-012`. |
