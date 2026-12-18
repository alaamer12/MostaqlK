# MostaqlK Typing Tiers Catalog

Three-tier `/typing` architecture shared across `packages/MostaqlK.Types`, `packages/MostaqlK.Foundation`, `capabilities/MostaqlK.Capabilities`, `runtime/MostaqlK.Runtime`, `sources/MostaqlK.Sources.*`, `apps/admin`, `apps/desktop`, `apps/mobile`, and `packages/MostaqlK.Maui.Shared`. Raw CLR primitives (`string`, `int`, `long`, `decimal`, `double`, `bool`, `DateTimeOffset`) live strictly inside Tier 1 (`packages/MostaqlK.Types/Primitives/`) and explicit System Boundaries. Every Tier-2 Brand builds on Tier-1 primitives, and every Tier-3 Shape composes strictly from Tier-2 Brands and nested Tier-3 Shapes with zero `Primitives` imports.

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
| `NonNegativeDouble` | Tier 1 | `FiniteDouble` | `From(PlainDouble)`, `TryFrom(PlainDouble, out ...)`, `Zero` | Rejects `NaN`/`Infinity`/`< 0.0`; normalizes `-0.0` to `0.0`; JSON converter `NonNegativeDoubleJsonConverter`; private ctor | `MostaqlK.Types/Primitives/NumberPrimitives.cs` |
| `PositiveDouble` | Tier 1 | `NonNegativeDouble` | `From(PlainDouble)`, `TryFrom(PlainDouble, out ...)` | Rejects `NaN`/`Infinity`/`<= 0.0`; JSON converter `PositiveDoubleJsonConverter`; private ctor | `MostaqlK.Types/Primitives/NumberPrimitives.cs` |
| `UnitIntervalDouble` | Tier 1 | `NonNegativeDouble` | `From(PlainDouble)`, `TryFrom(PlainDouble, out ...)`, `Zero`, `One` | Closed interval `[0.0, 1.0]`; normalizes `-0.0` to `0.0`; JSON converter `UnitIntervalDoubleJsonConverter`; private ctor | `MostaqlK.Types/Primitives/NumberPrimitives.cs` |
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
| `SiteProjectId` | Tier 2 | `PositiveLong` | `From(PlainLong)`, `TryFrom(PlainLong, out ...)` | Positive site-local project identifier; JSON converter `SiteProjectIdJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `InternalProjectId` | Tier 2 | `PositiveLong` | `From(PlainLong)`, `TryFrom(PlainLong, out ...)` | Positive band-offset internal database project ID; JSON converter `InternalProjectIdJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `OwnerId` | Tier 2 | `PositiveLong` | `From(PlainLong)`, `TryFrom(PlainLong, out ...)` | Positive site owner identifier; JSON converter `OwnerIdJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `EntityCompositeKey` | Tier 2 | `NonEmptyString` | `From(PlainString)` | Cross-source composite entity key; JSON converter `EntityCompositeKeyJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `SecretCookie` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)`, `ExposeSecretForBoundary()` | Redacts `ToString()` to `"[REDACTED]"` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `AuthToken` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `ExposeTokenForBoundary()` | Redacts `ToString()` to `"[REDACTED]"` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `DurationDays` | Tier 2 | `PositiveInt` | `From(PlainInt)` | Positive project delivery days count; JSON converter `DurationDaysJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `ProposalCount` | Tier 2 | `NonNegativeInt` | `From(PlainInt)` | Non-negative project proposals/offers count; JSON converter `ProposalCountJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `RateLimitRpm` | Tier 2 | `PositiveInt` | `From(PlainInt)` | Positive requests-per-minute ceiling; JSON converter `RateLimitRpmJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `PollIntervalSeconds` | Tier 2 | `PositiveInt` | `From(PlainInt)` | Positive polling cadence in seconds; JSON converter `PollIntervalSecondsJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `ProjectTitle` | Tier 2 | `NonEmptyString` | `From(PlainString)` | Trimmed non-blank project title; JSON converter `ProjectTitleJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `ProjectUrl` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Validated absolute HTTP/HTTPS URL; JSON converter `ProjectUrlJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `UrlSlug` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | URL-path slug segment: Unicode letters/numbers, `-_.~`, or well-formed `%XX` triplets, ≤1024 chars, ≥1 letter/digit; language-agnostic; JSON converter `UrlSlugJsonConverter` | `MostaqlK.Types/Brands/UrlBrands.cs` |
| `CanonicalProjectUrl` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)`, `FromParts(siteRoot, id, slug)` | Absolute HTTP/HTTPS URL whose path is `/project/{digits}-{slug}` — the only project-page shape both sites emit; slugless `/project/{id}` refused; JSON converter `CanonicalProjectUrlJsonConverter` | `MostaqlK.Types/Brands/UrlBrands.cs` |
| `SkillName` | Tier 2 | `NonEmptyString` | `From(PlainString)` | Trimmed non-blank skill label; JSON converter `SkillNameJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `VersionTag` | Tier 2 | `NonEmptyString` | `From(PlainString)` | Non-blank version or normalizer revision tag; JSON converter `VersionTagJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `FilePathBrand` | Tier 2 | `NonEmptyString` | `From(PlainString)` | Non-blank local filesystem path; JSON converter `FilePathBrandJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `UtcTimestamp` | Tier 2 | `UtcInstant` | `From(UtcInstant)`, `Now(TimeProvider?)`, `TryParse(PlainString, out ...)` | Canonical UTC domain timestamp brand; JSON converter `UtcTimestampJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `DiagnosticMessage` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Non-blank domain error / drift / UI reason message; JSON converter `DiagnosticMessageJsonConverter` | `MostaqlK.Types/Brands/DomainEntityBrands.cs` |
| `AssetId` | Tier 2 | `PositiveLong` | `From(PlainLong)`, `TryFrom(...)` | Positive downloaded asset row identifier; JSON converter `AssetIdJsonConverter` | `MostaqlK.Types/Brands/OperationalBrands.cs` |
| `SnapshotId` | Tier 2 | `PositiveLong` | `From(PlainLong)`, `TryFrom(...)` | Positive profile snapshot identifier; JSON converter `SnapshotIdJsonConverter` | `MostaqlK.Types/Brands/OperationalBrands.cs` |
| `WorkItemId` | Tier 2 | `PositiveLong` | `From(PlainLong)`, `TryFrom(...)` | Positive ingestion queue work-item ID; JSON converter `WorkItemIdJsonConverter` | `MostaqlK.Types/Brands/OperationalBrands.cs` |
| `PerformerKey` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Non-blank source-scoped performer key; JSON converter `PerformerKeyJsonConverter` | `MostaqlK.Types/Brands/OperationalBrands.cs` |
| `SecretKey` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)` | Encrypted secret storage key `^[a-z0-9][a-z0-9._:-]*$`; JSON converter `SecretKeyJsonConverter` | `MostaqlK.Types/Brands/OperationalBrands.cs` |
| `SchemaModuleId` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)` | SQLite migration module key `^[a-z0-9][a-z0-9._-]*$`; JSON converter `SchemaModuleIdJsonConverter` | `MostaqlK.Types/Brands/OperationalBrands.cs` |
| `OperationId` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Operation / logical run correlation ID; JSON converter `OperationIdJsonConverter` | `MostaqlK.Types/Brands/OperationalBrands.cs` |
| `FencingToken` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Monotonic lease fencing token; JSON converter `FencingTokenJsonConverter` | `MostaqlK.Types/Brands/OperationalBrands.cs` |
| `ProfileCanonKey` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)` | Canonical profile facet key `^[a-z0-9][a-z0-9_.-]*$`; JSON converter `ProfileCanonKeyJsonConverter` | `MostaqlK.Types/Brands/OperationalBrands.cs` |
| `Sha256Hex` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)` | 64-char lowercase SHA-256 hex digest; JSON converter `Sha256HexJsonConverter` | `MostaqlK.Types/Brands/OperationalBrands.cs` |
| `HttpUrl` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Validated absolute HTTP/HTTPS URI (distinct from `ProjectUrl`); JSON converter `HttpUrlJsonConverter` | `MostaqlK.Types/Brands/WebAndUiBrands.cs` |
| `HttpStatusCodeValue` | Tier 2 | `PositiveInt` | `From(PlainInt)`, `TryFrom(...)` | Validated HTTP status code in `[100, 599]`; JSON converter `HttpStatusCodeValueJsonConverter` | `MostaqlK.Types/Brands/WebAndUiBrands.cs` |
| `ByteSize` | Tier 2 | `NonNegativeLong` | `From(PlainLong)`, `TryFrom(...)`, `Zero` | Non-negative byte size; JSON converter `ByteSizeJsonConverter` | `MostaqlK.Types/Brands/WebAndUiBrands.cs` |
| `RatingScore` | Tier 2 | `NonNegativeDouble` | `From(PlainDouble)`, `TryFrom(...)` | Bounded `[0.0, 5.0]` star rating; JSON converter `RatingScoreJsonConverter` | `MostaqlK.Types/Brands/WebAndUiBrands.cs` |
| `FileExtension` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)` | Normalized lowercase file extension without leading dot; JSON converter `FileExtensionJsonConverter` | `MostaqlK.Types/Brands/WebAndUiBrands.cs` |
| `HexColor` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Validated `#RGB`/`#RRGGBB`/`#AARRGGBB` hex color; JSON converter `HexColorJsonConverter` | `MostaqlK.Types/Brands/WebAndUiBrands.cs` |
| `DomainName` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)` | Lowercase domain name `^[a-z0-9-]+(?:\.[a-z0-9-]+)*$`; JSON converter `DomainNameJsonConverter` | `MostaqlK.Types/Brands/WebAndUiBrands.cs` |
| `CookieName` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Non-blank HTTP cookie name; JSON converter `CookieNameJsonConverter` | `MostaqlK.Types/Brands/WebAndUiBrands.cs` |
| `QueryString` | Tier 2 | `PlainString` | `From(PlainString)`, `Empty` | Normalized URL query parameter fragment; JSON converter `QueryStringJsonConverter` | `MostaqlK.Types/Brands/WebAndUiBrands.cs` |
| `FilterFacetKey` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Non-blank source filter facet key; JSON converter `FilterFacetKeyJsonConverter` | `MostaqlK.Types/Brands/WebAndUiBrands.cs` |
| `FilterFacetValue` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Non-blank source filter facet value; JSON converter `FilterFacetValueJsonConverter` | `MostaqlK.Types/Brands/WebAndUiBrands.cs` |
| `FilterKey` | Tier 2 | `LowercaseString` | `From(PlainString)`, `TryFrom(...)`, 16 known keys | Closed allowlist of 16 Admin filter keys; JSON converter `FilterKeyJsonConverter` | `MostaqlK.Types/Brands/WebAndUiBrands.cs` |
| `AppRoutePath` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)`, `ToWire()` | Non-blank MAUI Shell route with zero implicit `string` operator; JSON converter `AppRoutePathJsonConverter` | `MostaqlK.Types/Brands/WebAndUiBrands.cs` |
| `AppSurface` | Tier 2 | Enum + `LowercaseString` | `AppSurfaceExtensions.TryParse`, `ParseOrDefault` | Closed host surface (`Desktop`, `Mobile`, `Admin`, `Web`) + `AppSurfaceExtensions` + `AppSurfaceJsonConverter` | `MostaqlK.Types/Brands/AppSurface.cs` |
| `WorkLane` | Tier 2 | Enum + `LowercaseString` | `WorkLaneExtensions.FromLaneNumber`, `TryParse` | Closed DWRR lane (`Discovery = 1`, `Warm = 2`, `Cold = 3`) + `WorkLaneExtensions` + `WorkLaneJsonConverter` | `MostaqlK.Types/Brands/WorkflowEnums.cs` |
| `ExportFormat` | Tier 2 | Enum + `LowercaseString` | `ExportFormatExtensions.TryParse` | Closed export format (`Csv`, `Parquet`) + `ExportFormatExtensions` + `ExportFormatJsonConverter` | `MostaqlK.Types/Brands/WorkflowEnums.cs` |
| `AuthMode` | Tier 2 | Enum + `LowercaseString` | `AuthModeExtensions.ParseOrDefault` | Closed access mode (`Unconfigured`, `Anonymous`, `Authenticated`) + `AuthModeExtensions` + `AuthModeJsonConverter` | `MostaqlK.Types/Brands/WorkflowEnums.cs` |
| `EnvelopeStatus` | Tier 2 | Enum + `LowercaseString` | `EnvelopeStatusExtensions.TryParse` | Closed response status (`Ok`, `Empty`, `Partial`, `Stale`, `Degraded`, `Unavailable`) + `EnvelopeStatusExtensions` + `EnvelopeStatusJsonConverter` | `MostaqlK.Types/Brands/WorkflowEnums.cs` |
| `MetricStatus` | Tier 2 | Enum + `LowercaseString` | `MetricStatusExtensions.TryParse` | Closed metric status (`Neutral`, `Positive`, `Warning`, `Insufficient`, `Unavailable`) + `MetricStatusExtensions` + `MetricStatusJsonConverter` | `MostaqlK.Types/Brands/WorkflowEnums.cs` |
| `JobRunStatus` | Tier 2 | Enum + `LowercaseString` | `JobRunStatusExtensions.ParseOrDefault` | Closed job run status (`Queued`, `Running`, `Succeeded`, `Completed`, `Partial`, `Skipped`, `Failed`, `Cancelled`) + `JobRunStatusExtensions` + `JobRunStatusJsonConverter` | `MostaqlK.Types/Brands/WorkflowEnums.cs` |
| `MaintenanceOperation` | Tier 2 | Enum + `LowercaseString` | `MaintenanceOperationExtensions.TryParse` | Closed maintenance op (`Rebuild`, `Archive`, `Maintain`, `Rollups`) + `MaintenanceOperationExtensions` + `MaintenanceOperationJsonConverter` | `MostaqlK.Types/Brands/WorkflowEnums.cs` |
| `ProfileReadErrorKind` | Tier 2 | Enum + `LowercaseString` | `ProfileReadErrorKindExtensions.TryParse` | Closed snake_case failure kind (`session_expired`, `waf_challenge`, `not_found`, `network`, `parse_empty`) + `ProfileReadErrorKindExtensions` + `ProfileReadErrorKindJsonConverter` | `MostaqlK.Types/Brands/WorkflowEnums.cs` |
| `FailureDisposition` | Tier 2 | Enum + `LowercaseString` | `FailureDispositionExtensions.TryParse` | Closed error disposition (`Retryable`, `Terminal`) + `FailureDispositionExtensions` + `FailureDispositionJsonConverter` | `MostaqlK.Types/Brands/WorkflowEnums.cs` |
| `BudgetText` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Trimmed non-blank, ≤120 chars verbatim scraped budget range/label («$1000.00 - $2500.00», «حسب الاتفاق»); shape-only — numeric canonicalization stays `CanonicalMoney`'s job; JSON converter `BudgetTextJsonConverter` | `MostaqlK.Types/Brands/ScrapedDetailBrands.cs` |
| `ProjectStatusText` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Trimmed non-blank, ≤60 chars verbatim scraped status label («مفتوح», «Open»); requires ≥1 Unicode letter — bare numbers/punctuation are parser misfires, not site vocabulary; JSON converter `ProjectStatusTextJsonConverter` | `MostaqlK.Types/Brands/ScrapedDetailBrands.cs` |
| `ProjectTypeText` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Trimmed non-blank, ≤60 chars verbatim scraped project-kind label («مبلغ ثابت», «عقد متجدد»); requires ≥1 Unicode letter; JSON converter `ProjectTypeTextJsonConverter` | `MostaqlK.Types/Brands/ScrapedDetailBrands.cs` |
| `RenewalPeriodText` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Trimmed non-blank, ≤60 chars verbatim scraped renewal-cadence label («أسبوع», «3 أشهر»); requires ≥1 Unicode letter; JSON converter `RenewalPeriodTextJsonConverter` | `MostaqlK.Types/Brands/ScrapedDetailBrands.cs` |
| `ClientMetaText` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Trimmed non-blank, ≤120 chars verbatim scraped owner-meta line (mostaql job title, nafezly country); shape-only — per-source semantics live in the parity docs; JSON converter `ClientMetaTextJsonConverter` | `MostaqlK.Types/Brands/ScrapedDetailBrands.cs` |
| `PersonName` | Tier 2 | `NonEmptyString` | `From(PlainString)`, `TryFrom(...)` | Trimmed non-blank, ≤120 chars display name of a scraped person (executor, performer); requires ≥1 Unicode letter; JSON converter `PersonNameJsonConverter` | `MostaqlK.Types/Brands/ScrapedDetailBrands.cs` |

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
| **Pure Audited Domain Core (`Foundation`, `Capabilities`, `Admin`, `MAUI`)** | `packages/MostaqlK.Foundation/Core/FeatureFlags`, `capabilities/MostaqlK.Capabilities/Core/{Domain,Business,Capabilities,Terminology,Analysis/Winnability,Analysis/ProfileCompleteness}`, `capabilities/MostaqlK.Capabilities/Core/Sources/PlatformEnablement.cs`, `apps/admin/src/MostaqlK.Admin/Ingestion/SourceAccessPolicy.cs`, `packages/MostaqlK.Maui.Shared/Services/{SourceMorph,Onboarding/OnboardingStateService}.cs` | Zero raw CLR primitive fields, properties, parameters, or non-predicate return types (`Equals`/`GetHashCode`/`ToString` and `bool Try*(..., out ...)` exempted). All inputs/outputs pass through `MostaqlK.Types`. |
| **System Boundaries (External I/O, Storage, Framework)** | SQLite/DuckDB (`runtime/MostaqlK.Runtime/Infrastructure/Database/`, `Migrations/`, `Analytics/DuckDbAnalyticsProjection*`, `Analytics/ProjectionFactMapper.cs`, `Analytics/DashboardPageReader.cs`, `Persistence/`, `Contracts/CanonicalLineageMapping.cs`), HTTP & HTML/JSON-LD parsing (`runtime/MostaqlK.Runtime/Infrastructure/Http/`, `runtime/MostaqlK.Runtime/Core/Parsing/`, `capabilities/MostaqlK.Capabilities/Core/Parsing/`, `capabilities/MostaqlK.Capabilities/Core/Canonical/CanonicalValueNormalizer.cs`, `sources/MostaqlK.Sources.*`), XAML-Binding/Razor & UI controls (`UI/`, `Components/`, `Features/*/Views`, `Features/*/ViewModels`), Minimal API & DI (`Program.cs`, `MauiProgram.cs`, `Api/`, `Hangfire/`, `Configuration/`, `Security/`), OS-Platform/Diagnostics (`Platforms/`, `packages/MostaqlK.Foundation/Core/{Platform,Diagnostics}/`, `runtime/MostaqlK.Runtime/Services/Diagnostics/`, `packages/MostaqlK.Maui.Shared/Services/Diagnostics/`, `packages/MostaqlK.Maui.Shared/Infrastructure/Notifications/`, `runtime/MostaqlK.Runtime/Infrastructure/Security/`, `packages/MostaqlK.Maui.Shared/Infrastructure/Security/`) | Explicit wire/serialization/UI boundary where raw CLR types enter from SQL readers, HTML DOM nodes, JSON-LD payloads, HTTP headers, Preferences/Env, OS P/Invoke, or XAML/Razor data binding and convert at the edge into `MostaqlK.Types` Brands/Shapes. |
| **Wire-Edge Timestamp/Enum Parsing Utilities** | `packages/MostaqlK.Foundation/Core/Primitives/` (`CanonicalTimestamp`, `CanonicalEnum`), `capabilities/MostaqlK.Capabilities/Core/Formatting/` | `CanonicalTimestamp.TryParse*`/`FormatUtc` and `CanonicalEnum.TryParse` are the single-origin wire edge where ISO-8601 text and enum names cross into `UtcInstant`/`TEnum`; `Core/{Conventions,Shorthands,Utilities,Languages}/` are fully typed and scanned as domain code. |

---

## Boundary Classification Table by Tier & App Surface

| Tier / Surface | Pure / Audited Domain (Zero Raw CLR) | Documented Wire & Framework Boundaries | Edge Conversion Contract |
|---|---|---|---|
| **Types** (`packages/MostaqlK.Types/`) | `Brands/`, `Shapes/` (zero raw CLR; `Shapes/` forbids `Primitives`) | `Primitives/` (`Plain*`, `NonNegative*`, `Positive*`, `UtcInstant`, `EnumPrimitives`, `CanonicalBrandJsonConverter<T>`) | Refined Tier-1 wrappers hide constructors; zero implicit operators back to raw CLR primitives (`string`, `int`, `long`, `decimal`, `double`, `bool`, `DateTimeOffset`). |
| **Foundation** (`packages/MostaqlK.Foundation/`) | `Core/FeatureFlags/` (`FeatureFlags`, `IFeatureFlagEvaluator`, `FeatureFlagEvaluator`), `Core/{Conventions,Shorthands,Utilities,Languages}/`, `Infrastructure/` | OS-Platform (`Core/Platform/`), Diagnostics (`Core/Diagnostics/`), wire-edge timestamp/enum parsing (`Core/Primitives/`), `Result` / `IAuthorityBus` | Platform identities (`ChannelIdentity`), process/env reads, native crash/watchdog policy state, and `CanonicalTimestamp`/`CanonicalEnum` `Try*`/`Format` helpers convert raw OS/config/wire values into Brands at the boundary; all other Foundation code is typed domain. |
| **Capabilities** (`capabilities/MostaqlK.Capabilities/`) | `Core/{Domain,Business,Capabilities,Terminology}`, `Core/Analysis/{Winnability,ProfileCompleteness}`, `Core/Sources/PlatformEnablement.cs` | HTML/DOM & JSON-LD parsing helpers (`Core/Parsing/`, `Core/Canonical/CanonicalValueNormalizer.cs`), `Core/Formatting/` | Pure domain rules accept and return `MostaqlK.Types` Brands/Shapes; parsing/formatting adapters normalize raw DOM/JSON-LD text at entry. |
| **Runtime** (`runtime/MostaqlK.Runtime/`) | `Authority/InProcessAuthorityBus.cs`, typed service orchestration | SQLite/DuckDB (`Infrastructure/Database/`, `Migrations/`, `Analytics/*`, `Persistence/`, `Contracts/CanonicalLineageMapping.cs`), HTTP (`Infrastructure/Http/`), HTML/DOM (`Core/Parsing/`), Security (`Infrastructure/Security/`), Diagnostics (`Services/Diagnostics/`) | SQLite/DuckDB readers, HTTP responses, and DPAPI/cookie stores unbox/hydrate at the adapter edge via `Brand.From(...)` / `Brand.TryFrom(...)`. |
| **Sources** (`sources/MostaqlK.Sources.*`) | Source capability manifests, lexicons, `ProfileCanon` definitions | HTML/DOM (`HtmlAgilityPack`), JSON-LD, HTTP scrapers, site-specific filter/URL builders | Scraped HTML/DOM and JSON-LD fields are parsed and validated into `MostaqlK.Types` Brands (`SiteProjectId`, `ProjectTitle`, `ProjectUrl`, `CurrencyIso`, `ProfileCanonKey`, etc.) before leaving the source module. |
| **Admin** (`apps/admin/src/MostaqlK.Admin/`) | `Ingestion/SourceAccessPolicy.cs`, `Analytics/` (except `Analytics/TypedArgs.cs`, the raw-literal→typed-args coercion adapter) | Blazor-Razor (`Components/`, `*.razor`), HTTP Minimal API (`Program.cs`, `Api/`), Hangfire (`Hangfire/`, `Jobs/` — Newtonsoft job-arg serialization cannot round-trip STJ brand converters), SQLite/DuckDB wiring (`Configuration/`, `Security/`, `Persistence/`) | Razor bindings, HTTP endpoints, and Hangfire job arguments accept/render wire strings at the framework edge and delegate typed Brands into `Capabilities`/`Runtime`. |
| **MAUI** (`apps/desktop/` + `apps/mobile/` + `packages/MostaqlK.Maui.Shared/`) | `packages/MostaqlK.Maui.Shared/Services/{SourceMorph,Onboarding/OnboardingStateService}.cs` | XAML-Binding & UI (`UI/`, `Views/`, `Features/*/Views`, `Features/*/ViewModels`), OS-Platform (`Platforms/`, `Infrastructure/Notifications/`, `Infrastructure/Security/`, `Services/Diagnostics/`, `MauiProgram.cs`) | XAML `Binding`/`x:DataType` properties, Shell routes (`AppRoutePath.ToWire()`), and Windows/Android platform APIs convert between OS/UI primitives and `MostaqlK.Types` at the view/platform edge. |
