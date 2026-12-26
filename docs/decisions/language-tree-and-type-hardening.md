# Decision record — OCP Language Tree, Universal Script Normalization, `/typing` Three-Tier Hardening, and Mechanical Gates

- date: 2026-12-08 · commit: f7bc98e · app-version: maui 1.0.4.dev122 / admin
  1.0.3
- decided by: engineering architecture update · status: active · supersedes /
  superseded by: none

## Decision

We harden `MostaqlK.Engine` and its `ParserTests` enforcement suite across five
coordinated architectural pillars:

1. **Universal digit and diacritic deduplication
   (`Core/Primitives/TextNormalization.cs` &
   `Core/Utilities/StringNormalization.cs`):** Consolidate all Unicode decimal
   digit conversion (`Arabic-Indic`, `Extended Arabic-Indic`/Persian,
   Devanagari, Thai, Bengali, Fullwidth, etc.) into
   `TextNormalization.ToAsciiDigits` via
   `CharUnicodeInfo.GetDecimalDigitValue`, add BiDi/BOM stripping
   (`StripBidiControls`) and compatibility diacritic/Latin-special folding
   (`FoldUnicodeDiacritics`), and delegate `StringNormalization.ToAsciiDigits`
   and `DecimalRangeParser.TryParseRange` to `TextNormalization` while
   retaining Arabic tashkeel/tatweel stripping in
   `StringNormalization.StripDiacritics`.
2. **OCP `Core/Languages/` pack tree (`LanguageDictionaryService` +
   `BuiltInLanguagePacks`):** Move all hardcoded Arabic/English vocabularies,
   currency tokens, localized labels (`field.*`, `section.*`, `cap.*`,
   `band.*`), `VocabularyCategory.OpenRangeMarker`, `LexicalNumericRule`
   word-count tables (`ProposalWordCounts`, `DurationWordDays`), and
   `DurationUnitScale` tables (`DurationUnitScales`) out of
   `CanonicalValueNormalizer`, `BudgetBandProfile`, `DetailSchemaRenderer`,
   `FieldCatalog`, and `CapabilityCatalog` into immutable `ILanguagePack`
   instances resolved along BCP-47 `LanguageTag` fallback chains (`ar-eg` →
   `ar` → `root`).
3. **`/typing` three-tier brands and shapes (`Core/Types/{Brands,Shapes}/`)
   alongside Bugfree `Core/Primitives/`:** Adopt opt-in `/typing` Tier-2
   validated brand structs (`LanguageTag`, `LabelKey`, `FieldKey`,
   `SectionKey`, `CurrencyIso`, `FailureCode`, `AdminPageKey`, `BudgetBandKey`,
   `ExtractionPath`, `AnalyticsCohort`) with `CanonicalBrandJsonConverter<T>`,
   plus Tier-3 validated shape (`SchemaColumnRef`), while keeping raw-type
   parsing primitives (`CanonicalTimestamp`, `CanonicalEnum`,
   `TextNormalization`, `DecimalRangeParser`) in Bugfree `Core/Primitives/`.
4. **Single-origin `FieldCatalog` (`Core/Sources/FieldCatalog.cs`):** Replace
   per-source duplicated `FieldSpec` boilerplate in `MostaqlSource.SchemaMap`
   and `NafezlySource.SchemaMap` with
   `FieldCatalog.Standard(FieldKey, order, labelKeyOverride?)`, preserving
   `FieldSpec` backward compatibility while exposing typed `TypedKey`,
   `TypedSection`, and `LabelKey`.
5. **Extended mechanical gates (`ParserTests`):** Enforce zero duplicated
   Arabic digit loops, zero duplicated diacritics regexes, zero static
   vocabulary arrays or inline Arabic literals in `CanonicalValueNormalizer.cs`
   / `Core/{Capabilities,Canonical,Business}/` / `FieldCatalog.cs` /
   `DetailSchemaRenderer.cs` / `SchemaMap` blocks,
   `Core/{Types,Languages,Capabilities,Terminology,Canonical}/` XML docstrings
   (`>= 30` files), `LanguageDictionaryService` label & `TermForm.ResolveFor`
   completeness, reflection-level `/typing` boundary properties, and
   `apps/admin/src/MostaqlK.Admin` inclusion in `SharedCodeDirs`.

### Context

- **Question:** How should `MostaqlK.Engine` eliminate duplicated
  digit/diacritic logic and hardcoded Arabic/English strings across
  normalizers, capabilities, budget bands, and source schemas while enforcing
  type-safe domain boundaries and multi-script readiness across both MAUI and
  Admin hosts?
- Prior to this change, `TextNormalization`, `StringNormalization`, and
  `DecimalRangeParser` each handled digit conversion separately;
  `CanonicalValueNormalizer.cs` embedded static vocabulary arrays
  (`QualitativeBudgetArabicLabels`, `ZeroProposalMarkers`) plus inline Arabic
  unit/word checks; `BudgetBandProfile`, `DetailSchemaRenderer`,
  `CapabilityCatalog`, and source `SchemaMap` declarations hardcoded Arabic
  display strings; and stringly-typed identifiers (`string` currency codes,
  failure codes, admin routes, field/section keys, table/column pairs) relied
  on ad hoc checks across layers.
- Meanwhile, `ParserTests` did not yet scan `apps/admin/src/MostaqlK.Admin` in
  `SharedCodeDirs`, did not guard `Core/Types` and `Core/Languages` docstrings,
  and did not verify zero Arabic string literals or `/typing` property
  contracts.

### Options considered

- **Keep Bugfree `Core/Primitives` flat with static bilingual dictionaries
  inside each service:** avoids introducing `Core/Types/` and
  `Core/Languages/`, but leaves stringly-typed boundaries vulnerable to
  typos/invalid ISO codes and forces every new language or script to edit
  `CanonicalValueNormalizer`, `BudgetBandProfile`, and `DetailSchemaRenderer`
  directly (violating OCP).
- **Replace Bugfree `Core/Primitives` entirely with `/typing` Tier-1 wrapper
  types:** would conflict with existing `Core/Primitives` contracts
  (`C-002`–`C-005`) and churn all callers across Engine, Admin, and MAUI
  unnecessarily.
- **Keep Bugfree `Core/Primitives` as the Tier-1/parsing foundation, add
  `/typing` `Core/Types/{Brands,Shapes}` + OCP `Core/Languages/` pack tree +
  `FieldCatalog`, and back them with `ParserTests` gates (chosen):** eliminates
  all duplicated digit/diacritic/vocabulary code, gives compilers and
  boundaries strict branded types with `System.Text.Json` converters, keeps
  existing string-accepting signatures additive where legacy callers depend on
  them, and turns every rule into an automated build gate.

### Rationale

- **Bugfree `Core/Primitives` vs. `/typing` `Core/Types`:** `Core/Primitives/`
  owns total/strict parsing and string/digit/range normalization
  (`C-002`–`C-005`), whereas `Core/Types/Brands/` and `Core/Types/Shapes/` own
  validated domain identity value objects and composite coordinates
  (`SchemaColumnRef`). `Core/Types/` depends downward only on
  `Core/Conventions` and `Core/Primitives`, preserving
  `BugfreeLayerAndGuardGate` hierarchy discipline.
- **OCP `Core/Languages/` tree:** `LanguageDictionaryService` is immutable
  (`WithPacks` returns a new instance), cycle-safe on `ParentOverride`, and
  walks `<subtag>` → `<primary>` → `LanguageTag.English` → `LanguageTag.Root`,
  so adding a new language pack (e.g. Czech `cs-CZ`, Japanese `ja`) or
  source-contributed `ISourceDescriptor.LanguagePacks` requires zero edits to
  `CanonicalValueNormalizer` or shared renderers.
- **Zero-Arabic-literal purity in shared Core logic:** Moving
  `OpenRangeMarker`, `ProposalWordCounts`, `DurationWordDays`, and
  `DurationUnitScales` into `BuiltInLanguagePacks` via `LexicalNumericRule` and
  `DurationUnitScale` leaves zero inline Arabic literals inside
  `CanonicalValueNormalizer.cs`, allowing `BugfreeLayerAndGuardGate` and
  `CapabilityAndLexiconGate` to enforce strict zero-tolerance regex checks
  without exemptions in Core logic.
- **Ask-or-decide note (`/dtb`):** Organizing `Core/Types/{Brands,Shapes}/`,
  `Core/Languages/`, `FieldCatalog`, and the extended `ParserTests` drift gates
  was decided autonomously within delegated architecture-hardening scope
  because all existing public signatures remain backward-compatible, no
  user-facing MAUI layout or DB schema changed, and every gate invariant is
  mechanically verifiable.

### Consequences

- All Unicode digit normalization flows through
  `TextNormalization.ToAsciiDigits`, and all Arabic diacritic regexes remain
  confined to `StringNormalization.cs`; any duplicate in Engine, Admin, or MAUI
  fails `BugfreeLayerAndGuardGate`.
- `CanonicalValueNormalizer.cs`, `Core/Capabilities/`, `Core/Canonical/`,
  `Core/Business/`, `FieldCatalog.cs`, `DetailSchemaRenderer.cs`, and
  `MostaqlSource`/`NafezlySource` `SchemaMap` blocks must remain free of
  hardcoded Arabic literals; localized strings belong in `ILanguagePack`
  (`BuiltInLanguagePacks.cs` or `ISourceDescriptor.LanguagePacks`).
- Every `LabelKey` declared by `FieldCatalog`,
  `CapabilityCatalog.BaselineDefinitions`, `BudgetBandProfile.Profiles`, and
  `SectionKey.AllStandardSections` must resolve non-blank and distinct from its
  raw key in both `ar` and `en`.
- `apps/admin/src/MostaqlK.Admin` is now scanned by
  `TestNoSourceIdStringLiteralsInSharedCode` alongside MAUI and Engine shared
  directories.
- Verified by `MostaqlK.Engine.Tests` (`BugfreeTests`, `TypingBrandsTests`,
  `LanguageDictionaryTests`, `LanguageAndMultiscriptStressTests`,
  `CapabilityOrchestratorTests`, `CanonicalNormalizerAndDriftTests`) and
  `ParserTests` (`BugfreeLayerAndGuardGate`, `CapabilityAndLexiconGate`,
  `TestNoSourceIdStringLiteralsInSharedCode`).

### Reversal boundary

- Additive `/typing` brand properties (`CanonicalMoney.Currency`,
  `FieldLineage.ExtractionPathKind`/`TypedFieldKey`/`TypedFailureCode`,
  `CapabilityDeclaration.ColumnRef`/`PageKey`/`LabelKey`,
  `FieldSpec.TypedKey`/`TypedSection`/`LabelKey`) coexist with string
  properties, so callers can adopt or revert typed access incrementally without
  breaking wire serialization or SQLite schemas.
- Custom `ILanguagePack` registrations via
  `LanguageDictionaryService.WithPacks` and `ISourceDescriptor.LanguagePacks`
  are pure additive data with no persisted storage dependency.
