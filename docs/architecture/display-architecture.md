# Display, Notation, Localization & BiDi Architecture

> Arabic-first RTL layout, bidirectional isolation for currencies and numbers,
> surface-class notation budgets, Open/Closed language packs, and adaptive
> source terminology.
> Contracts: [`../contract/index.md`](../contract/index.md) · Shared steering:
> [`../steering/tech/shared/index.md`](../steering/tech/shared/index.md) ·
> Accessibility:
> [`accessibility-architecture.md`](accessibility-architecture.md) · Seams:
> [`seams-architecture.md`](seams-architecture.md) · Gates:
> [`gates-architecture.md`](gates-architecture.md).

---

## 1. Arabic-First RTL & Bidirectional Text Isolation

- **Shell-Level RTL:** All MAUI Shells/pages declare
  `FlowDirection="RightToLeft"` and all Admin/Web/Design HTML roots declare
  `dir="rtl" lang="ar"`. *(Deferred — Decision D4: `apps/admin/src/MostaqlK.Admin/Components/App.razor:4` remains English LTR during the Wave 0–9 master-plans closure wave; full bilingual Arabic + English + RTL/LTR parity across all code is deferred to the dedicated i18n wave.)* Layouts use logical edge properties (`Start`/`End`,
  `margin-inline-start`, `border-inline-start`) so structural rails and unread
  indicators mirror cleanly without physical `Left`/`Right` hacks.
- **Bidirectional (BiDi) Isolation:** Numeric metadata, timestamps, URLs,
  usernames, and LTR currency strings (`$100.00 - $250.00`) render inside
  Unicode isolate markers (`\u2068...\u2069`) or explicit
  `FlowDirection="LeftToRight"` / `dir="ltr"` spans so surrounding RTL
  punctuation never scrambles order.
- **Per-Source Currency Placement (`D63`):** `ISourceDescriptor` declares
  `CurrencyIsoCode`, `CurrencySuffix`, and `CurrencyPlacement` (`Prefix` for
  Mostaql `$100.00 - $250.00`, `Suffix` for Nafezly `10 - 25 $`). Shared
  formatters (`BudgetFormatter`) never branch on site names
  (`CurrencyPlacementContract` enforces this).

---

## 2. Notation Spectrum & Container Budgets

Every numeric display chooses its notation level from the surface's reader
question and container width:

| Surface Class                                               | Preferred Notation                                                                                                          | Fallback Ladder on Tight Width                                                                                      | Rules                                                                                                                                                                                                                                               |
| ----------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Feed Project Card (`ProjectCard`)**                       | Grouped exact money (`$100 - $250`) + relative Arabic age (`منذ 5 دقائق`)                                                   | Truncate secondary meta (`TruncatingLabel`); never clip budget range or proposal count                              | Single-line metadata chips; BiDi-isolated currency                                                                                                                                                                                                  |
| **Project Details & Bidders (`ProjectDetails`, `bidders`)** | Exact scalars (`$125.50`, `4.8 ★`, `14 عرض`) + localized `BudgetBandProfile` label                                          | Wrap onto two-line key/value rows (`WordWrap`)                                                                      | Missing scalars render `"—"` via `Placeholder` (never `0` or blank)                                                                                                                                                                                 |
| **Admin Analytics & KPIs (`apps/admin`)**                   | Compact grouped scalars (`12.4K`, `68.5%`) in KPI headers; exact values in tooltips & CSV exports                           | Responsive card stack on narrow viewports                                                                           | CSV/Parquet exports always emit unformatted canonical ISO timestamps & raw decimals                                                                                                                                                                 |
| **Web & Academy (`apps/web`)**                              | Arabic `Intl.NumberFormat` / explicit Western digits for code/SHA-256 checksums (`/download`)                               | Monospace `dir="ltr"` scrollable container for checksums                                                            | Zero runtime localization strings missing fallback                                                                                                                                                                                                  |
| **Telegram Message (`apps/telegram`)**                      | Localized copy packs (`ar`/`en`, resolved per subscriber, BCP-47 `LanguageTag.Parent` fallback); BiDi-isolated currency `⁨…⁩` | Progressive truncation ladder (`StandardCard` → `CompactAlert`; `DigestItem` reserved for deferred digest batching) | Hard wire budgets: message ≤ 4096 UTF-16 code units, callback data ≤ 64 UTF-8 bytes; valid balanced HTML only; `/fc` per-field degradation via `CapabilityFieldSupportResolver`; `LexiconResolver`/`LanguageDictionaryService` integration deferred |

---

## 3. Open/Closed Language Dictionary Tree (`Core/Languages/`)

- `LanguageDictionaryService` + `BuiltInLanguagePacks` (`ar`, `en`, extensible
  via `ILanguagePack` with BCP-47 fallback chain) own:
  - Multi-script digit normalization (`ToAsciiDigits`, converting Arabic-Indic
    `٠١٢٣٤٥٦٧٨٩` and Persian digits in one shared helper)
  - Unicode diacritic folding (`FoldUnicodeDiacritics`)
  - Lexical numeric rules (`LexicalNumericRule` for Arabic
    singular/dual/plural/11+ forms)
  - Duration unit scaling (`DurationUnitScale`) and localized labels
    (`BudgetBandProfile`, `CapabilityCatalog`)
- **Zero Hardcoded Arabic Literals in Core:** Pure domain logic inside
  `capabilities/MostaqlK.Capabilities` contains zero embedded Arabic strings
  (`BugfreeLayerAndGuardGate` and `CapabilityAndLexiconGate` enforce this at
  T0).

---

## 4. Adaptive Domain Terminology (`LexiconResolver`)

- Each `ISourceModule` ships a complete `SourceLexicon` covering every
  `SemanticTerm` in `ar` and `en` (`CapabilityAndLexiconGate` verifies 100%
  coverage).
- **`LexiconResolver` Policy:**
  - **Single-source context** (Desktop/Mobile feed or details for one site):
    render that site's native Arabic term (e.g. `عدد المقترحات` vs.
    `العروض المقدمة`) so the user recognizes the exact marketplace vocabulary.
  - **Multi-source context** (Admin cross-platform charts, parity comparisons):
    render canonical neutral terms (`Proposal Count` / neutral Arabic
    equivalents).
- **Activation:** `LexiconResolver` resolves adaptive terms through
  `CapabilityEvaluator.EvaluateEffective`, which composes the `/ff` gate inside
  `/fc` evaluation (kill switch ⇒ uniform `DisabledByFlag`), and surfaces
  consume it through per-tier Domain Facades
  (`ISourcesFeatureFacade`, `IPersonalizationFeatureFacade`,
  `IAnalyticsFeatureFacade`, `IMobileFeatureFacade`,
  `IPlatformApiFeatureFacade`, `ITelegramFeatureFacade`) so labels and
  `Full`/`Partial`/`Unavailable` badges never bypass the `ff × fc` matrix.
