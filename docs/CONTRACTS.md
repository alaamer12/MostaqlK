# Bugfree Contract Registry

Single-origin value conventions, normalization rules, business profile tables, and database ownership contracts for `packages/MostaqlK.Engine/`. Every micro-decision is defined once here and owned by one helper or table so `apps/maui` and `apps/admin` never diverge silently.

Update this registry in the **same change** whenever a contract changes.

---

## Quick Index: "Which helper do I use?"

Downward-only layer rule: **`Conventions` → `Primitives` → `Shorthands` → `Business`** (one file, one layer).

| I want to… | Use | Layer | Owner file |
|---|---|---|---|
| Check if text is missing or whitespace-only | `Presence.IsBlank` | Convention | [`packages/MostaqlK.Engine/Core/Conventions/Presence.cs`](../packages/MostaqlK.Engine/Core/Conventions/Presence.cs) |
| Collapse blank text to `null`, otherwise trim | `Presence.NullIfBlank` | Convention | [`packages/MostaqlK.Engine/Core/Conventions/Presence.cs`](../packages/MostaqlK.Engine/Core/Conventions/Presence.cs) |
| Render a missing/unknown scalar placeholder | `Placeholder.Unknown` (`"—"`) | Convention | [`packages/MostaqlK.Engine/Core/Conventions/Placeholder.cs`](../packages/MostaqlK.Engine/Core/Conventions/Placeholder.cs) |
| Format or capture a canonical UTC ISO-8601 timestamp | `CanonicalTimestamp.FormatUtc` / `FormatUtcOrNull` / `NowUtcIso` | Primitive | [`packages/MostaqlK.Engine/Core/Primitives/CanonicalTimestamp.cs`](../packages/MostaqlK.Engine/Core/Primitives/CanonicalTimestamp.cs) |
| Parse a persisted or wire timestamp safely | `CanonicalTimestamp.TryParseUtc` / `ParseUtcOrDefault` / `TryParseRoundtripDateTime` / `TryParseExactOffset` | Primitive | [`packages/MostaqlK.Engine/Core/Primitives/CanonicalTimestamp.cs`](../packages/MostaqlK.Engine/Core/Primitives/CanonicalTimestamp.cs) |
| Parse an enum from DB/wire/UI data without throwing | `CanonicalEnum.TryParse` / `TryParseOrDefault` | Primitive | [`packages/MostaqlK.Engine/Core/Primitives/CanonicalEnum.cs`](../packages/MostaqlK.Engine/Core/Primitives/CanonicalEnum.cs) |
| Parse an enum from startup/config and fail fast | `CanonicalEnum.ParseConfigStrict` | Primitive | [`packages/MostaqlK.Engine/Core/Primitives/CanonicalEnum.cs`](../packages/MostaqlK.Engine/Core/Primitives/CanonicalEnum.cs) |
| Normalize an identifier or lookup key | `TextNormalization.CanonicalKey` | Primitive | [`packages/MostaqlK.Engine/Core/Primitives/TextNormalization.cs`](../packages/MostaqlK.Engine/Core/Primitives/TextNormalization.cs) |
| Parse a numeric range from raw/Arabic-Indic text | `DecimalRangeParser.TryParseRange` | Primitive | [`packages/MostaqlK.Engine/Core/Primitives/DecimalRangeParser.cs`](../packages/MostaqlK.Engine/Core/Primitives/DecimalRangeParser.cs) |
| Build a cross-source composite project/owner key | `CanonicalEntityKey.ProjectKey` / `OwnerKey` | Shorthand | [`packages/MostaqlK.Engine/Core/Shorthands/CanonicalEntityKey.cs`](../packages/MostaqlK.Engine/Core/Shorthands/CanonicalEntityKey.cs) |
| Apply symmetric polling/backoff jitter | `Jitter.Apply` | Shorthand | [`packages/MostaqlK.Engine/Core/Shorthands/Jitter.cs`](../packages/MostaqlK.Engine/Core/Shorthands/Jitter.cs) |
| Classify a project budget into a canonical band | `BudgetBandProfile.ResolveBand` | Business | [`packages/MostaqlK.Engine/Core/Business/BudgetBandProfile.cs`](../packages/MostaqlK.Engine/Core/Business/BudgetBandProfile.cs) |
| Classify an HTTP/domain failure (rate-limit vs missing) | `HttpFailurePolicy.Classify` | Business | [`packages/MostaqlK.Engine/Core/Business/HttpFailurePolicy.cs`](../packages/MostaqlK.Engine/Core/Business/HttpFailurePolicy.cs) |
| Derive shared `core` table columns & aggregates | `CoreSchemaCatalog` | Infrastructure / Schema | [`packages/MostaqlK.Engine/Infrastructure/Database/Schema/CoreSchemaCatalog.cs`](../packages/MostaqlK.Engine/Infrastructure/Database/Schema/CoreSchemaCatalog.cs) |
| Register/run composable SQLite schema modules | `ISchemaModule` / `SchemaMigrationRunner` | Infrastructure / Schema | [`packages/MostaqlK.Engine/Infrastructure/Database/Schema/SchemaMigrationRunner.cs`](../packages/MostaqlK.Engine/Infrastructure/Database/Schema/SchemaMigrationRunner.cs) |
| Share ambient DB connection/transaction & write rules | `DbWriteContext` / `WritePolicies` | Infrastructure / DB | [`packages/MostaqlK.Engine/Infrastructure/Database/WritePolicies.cs`](../packages/MostaqlK.Engine/Infrastructure/Database/WritePolicies.cs) |

---

## Contracts

### C-001: Presence and missing-value placeholder
- **Decision:** *Blank* means `null`, `""`, or whitespace-only (`string.IsNullOrWhiteSpace`). Non-blank text is trimmed by `NullIfBlank`; blank text collapses to `null`. Missing scalar display values render as `Placeholder.Unknown` (`"—"`, U+2014 em dash) — never `""`, `"-"` or `"0"`.
- **Owner:** `Presence.IsBlank`, `Presence.NullIfBlank` in [`Presence.cs`](../packages/MostaqlK.Engine/Core/Conventions/Presence.cs); `Placeholder.Unknown` in [`Placeholder.cs`](../packages/MostaqlK.Engine/Core/Conventions/Placeholder.cs).
- **Example:** `Presence.NullIfBlank("  value  ")` → `"value"`; `Presence.NullIfBlank("   ")` → `null`; `Placeholder.Unknown` → `"—"`.
- **Not handled / out of scope:** Collection emptiness or numeric validity (`0` and `false` are valid values).
- **Verified by:** `BugfreeTests` in [`apps/admin/tests/MostaqlK.Engine.Tests/BugfreeTests.cs`](../apps/admin/tests/MostaqlK.Engine.Tests/BugfreeTests.cs).

### C-002: Canonical UTC timestamps
- **Decision:** Every persisted or serialized timestamp is formatted in UTC round-trip ISO-8601 (`"O"`) using `CultureInfo.InvariantCulture` (`FormatUtc(DateTimeOffset)`, `FormatUtc(DateTime)` treating `Unspecified` as UTC, and `FormatUtcOrNull(DateTimeOffset?)`). Current-time captures accept an optional `TimeProvider` (`TimeProvider.System` when `null`). Every read parses via `CultureInfo.InvariantCulture` using `TryParseUtc`/`ParseUtcOrDefault` (`DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal`), `TryParseRoundtripDateTime` (`DateTimeStyles.RoundtripKind`), or `TryParseExactOffset` (`DateTimeStyles.None`). Parsing is total over blank or malformed data. Enforced mechanically across Engine, Admin, and MAUI by `BugfreeLayerAndGuardGate` (with `InteractionLogger.cs` explicitly allowlisted for local-offset log line prefixes).
- **Owner:** `CanonicalTimestamp` (`FormatUtc`, `FormatUtcOrNull`, `NowUtcIso`, `TryParseUtc`, `TryParseRoundtripDateTime`, `TryParseExactOffset`, `ParseUtcOrDefault`) in [`CanonicalTimestamp.cs`](../packages/MostaqlK.Engine/Core/Primitives/CanonicalTimestamp.cs).
- **Example:** `CanonicalTimestamp.FormatUtc(2026-06-15T14:30:45+02:00)` → `"2026-06-15T12:30:45.0000000+00:00"`; `CanonicalTimestamp.ParseUtcOrDefault("garbage", fallback)` → `fallback`.
- **Not handled / out of scope:** Relative Arabic phrasing (handled separately in `ArabicRelativeTime.cs`) or UI local-timezone display formatting.
- **Verified by:** `BugfreeTests` (`ar-EG` and `fr-FR` culture-invariance tests, stub `TimeProvider` test) and `BugfreeLayerAndGuardGate`.

### C-003: Enum parsing (total data reads vs. fail-fast config)
- **Decision:** Untrusted DB, wire, and UI enum strings use `CanonicalEnum.TryParse` / `CanonicalEnum.TryParseOrDefault`, which trim non-blank input and check `Enum.IsDefined(parsed)` so undefined numeric values (such as `"999"` or `"-1"`) fail safely instead of producing an invalid enum value. Startup and settings configuration uses `CanonicalEnum.ParseConfigStrict`, which throws `ArgumentException` naming `settingName` (in both `Message` and `ParamName`) on blank, unparseable, or undefined values. Enforced mechanically across Engine, Admin, and MAUI by `BugfreeLayerAndGuardGate`.
- **Owner:** `CanonicalEnum` (`TryParse`, `TryParseOrDefault`, `ParseConfigStrict`) in [`CanonicalEnum.cs`](../packages/MostaqlK.Engine/Core/Primitives/CanonicalEnum.cs).
- **Example:** `CanonicalEnum.TryParseOrDefault("999", SampleMode.Beta)` → `SampleMode.Beta`; `CanonicalEnum.ParseConfigStrict<SampleMode>("gamma", "FeedMode")` → throws `ArgumentException` with `ParamName == "FeedMode"`.
- **Not handled / out of scope:** Flags enums composed of bitwise-OR combinations not declared as named enum members.
- **Verified by:** `BugfreeTests` and `BugfreeLayerAndGuardGate` (`RowMaps.cs`, `MauiProgram.cs`, `SettingsViewModel.cs`, `CloseBehaviorService.cs`, `SettingsRow.cs`).

### C-004: Identifier key normalization and composite entity keys
- **Decision:** Canonical identifier keys are produced once by `TextNormalization.CanonicalKey`, which returns `string.Empty` for blank inputs and `value.Trim().ToLowerInvariant()` otherwise (locale-invariant, e.g. immune to Turkish-I rules). Cross-source composite entity keys derive from `CanonicalKey`: project keys use `"{canonicalSourceId}:{siteProjectId}"` and owner keys use `"{canonicalSourceId}:owner:{ownerId}"` with `CultureInfo.InvariantCulture`.
- **Owner:** `TextNormalization.CanonicalKey` in [`TextNormalization.cs`](../packages/MostaqlK.Engine/Core/Primitives/TextNormalization.cs); `CanonicalEntityKey` (`ProjectKey`, `OwnerKey`) in [`CanonicalEntityKey.cs`](../packages/MostaqlK.Engine/Core/Shorthands/CanonicalEntityKey.cs).
- **Example:** `CanonicalEntityKey.ProjectKey("  Alpha ", 12345)` → `"alpha:12345"`; `CanonicalEntityKey.OwnerKey("  ALPHA ", 67890)` → `"alpha:owner:67890"`.
- **Not handled / out of scope:** Full Arabic search normalization (diacritics, Alef/Ya folding), which lives in `StringNormalization.cs` / `StructuralExtractor.cs`.
- **Verified by:** `BugfreeTests` (`tr-TR` culture test), `ProjectionFactMapper.cs`, `DuckDbAnalyticsProjection*.cs`.

### C-005: Decimal ranges and budget band profiles
- **Decision:** Raw budget strings are parsed by `DecimalRangeParser.TryParseRange`: Arabic-Indic (`\u0660–\u0669`) and Extended Arabic-Indic (`\u06F0–\u06F9`) digits are normalized to ASCII, commas are stripped, and up to the first two decimal amounts are parsed under `CultureInfo.InvariantCulture` (returning `null` if blank/numberless/overflow, `(x, x)` for one amount, or ordered `(Min, Max)` for two or more). Budget classification uses `BudgetBandProfile.ResolveBand(DecimalRange?)` against the declarative `Profiles` table using the **midpoint** `(Min + Max) / 2m` and half-open intervals:
  - `lt_100`: `(-∞, 100)` (`"أقل من 100"`)
  - `100_499`: `[100, 500)` (`"100 - 499"`)
  - `500_999`: `[500, 1000)` (`"500 - 999"`)
  - `gte_1000`: `[1000, +∞)` (`"1000 فأكثر"`)
- **Owner:** `DecimalRangeParser` / `DecimalRange` in [`DecimalRangeParser.cs`](../packages/MostaqlK.Engine/Core/Primitives/DecimalRangeParser.cs); `BudgetBandProfile` / `BudgetBandSpec` in [`BudgetBandProfile.cs`](../packages/MostaqlK.Engine/Core/Business/BudgetBandProfile.cs).
- **Example:** `TryParseRange("١٠٠ - ٢٥٠ $")` → `(100, 250)` → midpoint `175` → `"100_499"`.
- **Not handled / out of scope:** Currency conversion across different site currencies or non-numeric budget labels (e.g. `"غير محدد"` returns `null`).
- **Verified by:** `BugfreeTests`, `BudgetFormatter.cs`, `ProjectionFactMapper.cs`, `DashboardPageReader.cs`, `AnalyticsScope.cs`.

### C-006: Symmetric jitter and HTTP failure classification
- **Decision:** `Jitter.Apply(baseValue, jitterFraction, rng)` applies symmetric multiplicative jitter in `[1 - jitterFraction, 1 + jitterFraction)` and fails fast with `ArgumentOutOfRangeException` if `jitterFraction` is negative or `double.NaN`. `HttpFailurePolicy.Classify(DomainError)` inspects `error.HttpStatusCode` or walks `error.Cause` `InnerException` links for `HttpRequestException.StatusCode`: HTTP `429`/`403` classify as `RateLimited = true`; HTTP `404`/`410` or `error.Code == HttpErrors.NotFoundCode` (`"HTTP-004"`) classify as `Missing = true`. Throws `ArgumentNullException` if `error` is `null`.
- **Owner:** `Jitter.Apply` in [`Jitter.cs`](../packages/MostaqlK.Engine/Core/Shorthands/Jitter.cs); `HttpFailurePolicy.Classify` / `HttpFailureOutcome` in [`HttpFailurePolicy.cs`](../packages/MostaqlK.Engine/Core/Business/HttpFailurePolicy.cs).
- **Example:** `Jitter.Apply(100.0, 0.2)` → value in `[80.0, 120.0)`; `HttpFailurePolicy.Classify(HttpErrors.NotFound(url))` → `(RateLimited: false, Missing: true)`.
- **Not handled / out of scope:** Backoff delay schedules or source-specific cooldown durations (owned by `SourceCadence` / host schedulers).
- **Verified by:** `BugfreeTests`.

### C-007: Modular SQLite schema and repository write ownership
- **Decision:** All SQLite schemas install through composable `ISchemaModule` implementations ordered topologically by `SchemaMigrationRunner.ApplyAll` (`core` v10 in `CoreSchemaModule`, then host modules such as `admin.ingestion` v5 and `admin.analytics` v1), recording module versions and SHA-256 checksums in `schema_module_migrations` while keeping `PRAGMA foreign_keys = ON` and `PRAGMA user_version` synchronized for `"core"`. Shared `core` column lists (`ProjectsColumns`, `OwnersPrimaryKeyColumns`) and aggregate SQL (`SkillsAggregateSql`, `AssetsAggregateSql`) live once in `CoreSchemaCatalog`. Multi-step repository writes accept an optional `DbWriteContext(SqliteConnection, SqliteTransaction?)` (when supplied, the caller retains connection/transaction ownership) and explicit write-policy enums (`ProjectSummaryWritePolicy`, `ProjectDetailsWritePolicy`, `PerformerUpsertPolicy`) instead of ad-hoc raw SQL in hosts.
- **Owner:** [`CoreSchemaCatalog.cs`](../packages/MostaqlK.Engine/Infrastructure/Database/Schema/CoreSchemaCatalog.cs), [`ISchemaModule.cs`](../packages/MostaqlK.Engine/Infrastructure/Database/Schema/ISchemaModule.cs), [`SchemaMigrationRunner.cs`](../packages/MostaqlK.Engine/Infrastructure/Database/Schema/SchemaMigrationRunner.cs), [`CoreSchemaModule.cs`](../packages/MostaqlK.Engine/Infrastructure/Database/Schema/CoreSchemaModule.cs), [`DbWriteContext.cs`](../packages/MostaqlK.Engine/Infrastructure/Database/DbWriteContext.cs), [`WritePolicies.cs`](../packages/MostaqlK.Engine/Infrastructure/Database/WritePolicies.cs), and Engine repositories under [`packages/MostaqlK.Engine/Infrastructure/Database/`](../packages/MostaqlK.Engine/Infrastructure/Database/).
- **Not handled / out of scope:** Admin-specific operational tables (`admin_source_state`, `admin_project_state`, `project_snapshots`, `project_bid_observations`, `analytics_outbox`), which live in `apps/admin` schema modules depending on `"core"`.
- **Verified by:** `SchemaModuleTests` in [`apps/admin/tests/MostaqlK.Engine.Tests/SchemaModuleTests.cs`](../apps/admin/tests/MostaqlK.Engine.Tests/SchemaModuleTests.cs) and `SchemaMigrationTests` in [`apps/admin/tests/MostaqlK.Admin.Tests/SchemaMigrationTests.cs`](../apps/admin/tests/MostaqlK.Admin.Tests/SchemaMigrationTests.cs).
