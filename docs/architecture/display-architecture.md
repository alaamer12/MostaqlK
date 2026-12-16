# Display, Localization & BiDi Architecture

> Arabic-first RTL layout, bidirectional isolation for currencies/numbers, Open/Closed language packs, and neutral vs source-native terminology.
> Related contracts: [`../contract/index.md`](../contract/index.md) · [`../steering/tech/shared/index.md`](../steering/tech/shared/index.md).

## 1. RTL & Bidirectional Text Isolation

- **Shell-level RTL:** `FlowDirection="RightToLeft"` on MAUI Shells/pages and `dir="rtl"` on Web/Design HTML surfaces; use logical properties (`Start`/`End`, `margin-inline-start`, `border-inline-start`) so structural rails and unread edge bars mirror accurately without physical `Left`/`Right` hacks.
- **BiDi Isolation:** Numeric metadata, dates, URLs, and LTR `$` budget amounts render inside Unicode isolate markers (`\u2068...\u2069`) or `FlowDirection="LeftToRight"` / `dir="ltr"` spans so RTL punctuation never reorders `$100.00 - $250.00` or `10 - 25 $`.
- **Per-Source Currency Placement (`D63`):** `ISourceDescriptor` exposes `CurrencySuffix` + `CurrencyPlacement` (`Prefix` for Mostaql `$100.00 - $250.00`, `Suffix` for Nafezly `10 - 25 $`), enforced by `CurrencyPlacementContract`.

## 2. OCP Language Dictionary Tree (`Core/Languages/`)

- `LanguageDictionaryService` + `BuiltInLanguagePacks` (`ar`, `en`, extensible via `ILanguagePack`) own all multi-script digit folding (`ToAsciiDigits`), Unicode diacritic normalization (`FoldUnicodeDiacritics`), lexical numeric rules (`LexicalNumericRule`), duration scales (`DurationUnitScale`), and localized labels (`BudgetBandProfile`, `CapabilityCatalog`).
- Core business logic (`Capabilities`) contains **zero hardcoded Arabic literals** (`BugfreeLayerAndGuardGate` enforces it).

## 3. Adaptive Terminology (`Core/Terminology/`)

- `LexiconResolver` reads per-source `SourceLexicon` manifests and adapts UI/Admin terminology automatically: when inspecting a single source, display that site's native terms (e.g. `عدد المقترحات` vs `العروض المقدمة`); in multi-source aggregates, promote neutral canonical terms (`Proposal Count`) so platforms remain comparable without erasing native meaning.
