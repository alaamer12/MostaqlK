# Decision record — Capability Orchestrator, Bilingual Lexicon, Canonical Normalizer, and Field Drift Lineage

- date: 2026-12-08 · commit: f7bc98e · app-version: maui 1.0.4.dev121 / admin
  1.0.2
- decided by: engineering architecture update · status: active · supersedes /
  superseded by: none

## Decision

We establish four Open/Closed Engine contracts for multi-platform capability
modeling, terminology adaptation, schema-evolution normalization, and drift
diagnostics while deferring new Admin UI routes (`/admin/parity`,
`/admin/abuse`) until Core and Data parity stabilize:

1. **Hierarchical capabilities (`Feature` → `Micro` → `Column`) +
   `SourceLexicon`:** `CapabilityId`, `CapabilityCatalog`,
   `SourceCapabilityManifest`, and `CapabilityEvaluator` model per-source
   capabilities and schema pointers, paired with `SemanticTerm` /
   `SourceLexicon` / `LexiconResolver` for adaptive single-source vs. neutral
   multi-source terminology.
2. **OCP canonical normalization & `T → T+1` inference-first recovery:**
   `ISourceNormalizer` / `CanonicalValueNormalizer` normalize raw scraped
   values into `CanonicalMoney`, `CanonicalQuantity`, and `CanonicalDuration`
   with per-field `FieldLineage`, classifying recoverable schema evolution as
   `FieldQualityStatus.InferredDrift` and isolating failures per field
   (`FieldQualityStatus.Unrecoverable`) instead of quarantining whole projects.
3. **Isolated rotating `FieldDriftLogger`:** `FieldLineage` records requiring
   drift logging (`RequiresDriftLog`) stream asynchronously to
   `{baseLogsDir}/drift/{yyyy-MM-dd}/field-drift-001.jsonl` with a 5 MB
   per-file limit, 20 files/day cap, 7-day directory retention, and 4,096-item
   bounded `DropOldest` channel, separated from `interaction-log.txt`.
4. **Deferred Admin UI routes:** The v3.5 Calm Sea Admin mockup's
   `/admin/parity` and `/admin/abuse` routes remain archived design references
   while Core/Data capability and lineage pipelines land first.

### Context

- **Question:** How should `MostaqlK.Engine` and `MostaqlK.Admin` represent
  cross-platform differences (public vs. authenticated vs. exclusive vs.
  unsupported fields), adapt Arabic/English domain terms per scope, survive
  `T → T+1` scraper schema drift without discarding valid project data, and log
  field drift without polluting `interaction-log.txt` or prematurely building
  UI routes?
- `Mostaql` and `Nafezly` differ structurally (`Mostaql` lacks `executor_name`
  and `bidder_profiles` but exposes `project_type`, `renewal_period`, and `21d`
  auto-close; `Nafezly` exposes `executor_name`, `catalog_services`, and
  `client_meta` country while hiding `attachments` and `hiring_rate_percent`).
  Treating both as flat booleans or hardcoding source-id checks in shared
  UI/analytics violated OCP (`AGENTS.md` §14).
- When a source changes markup or value shape (`T → T+1`, e.g. `Range` →
  `Exact`, `HourlyRange`, or `QualitativeBand`), whole-project quarantine drops
  otherwise valid project fields (title, skills, owner) from feeds and
  analytics.
- Meanwhile, the Calm Sea Admin mockup (`design/surfaces/admin/pages/` playfile
  surface) sketches `/admin/parity` and `/admin/abuse` screens, including
  illustrative `upwork` data that does not match the two live registered
  sources.

### Options considered

- **Flat `SourceCapabilities` booleans + project-level parse quarantine +
  inline `interaction-log.txt` logging:** simple initially, but cannot express
  column-level pointers, authenticated vs. exclusive nuances, or bilingual
  workarounds; drops entire projects on single-field drift; and mixes
  high-volume JSONL field-drift telemetry into interactive command logs.
- **Immediate Blazor `/admin/parity` and `/admin/abuse` UI build alongside
  Core:** risks coupling UI views to unverified projections and mockup
  assumptions (`upwork`, `"USD/SAR"`) before Engine descriptors, SQLite/Admin
  schema pointers, and normalizers are gate-verified.
- **Hierarchical capabilities + `SourceLexicon` + `T → T+1` per-field
  `FieldLineage` + dedicated `FieldDriftLogger` with deferred UI routes
  (chosen):** keeps all source knowledge inside `ISourceDescriptor` modules,
  preserves valid sibling fields when one field drifts or fails, bounds drift
  disk/memory footprint, and validates every descriptor invariant at build-gate
  time via `CapabilityAndLexiconGate`.

### Rationale

- **Hierarchical capabilities & `LexiconResolver`:** Dot-delimited
  `CapabilityId` (`Feature` → `Micro` → `Column`) lets callers ask at any
  granularity (`bidder_profiles`, `bidder_profiles.price_and_duration`,
  `award_outcomes.executor_name`) while `CapabilityCatalog.BaselineDefinitions`
  keeps labels, schema pointers (`SchemaTable`, `SchemaColumn`), and Admin
  routes in one place. `CapabilityEvaluator` computes `Full` / `Partial` /
  `Unavailable` coverage (with optional `lite`-tier `/ff` gating via
  `EvaluateWithFlag`) and builds `ParityReport` rows dynamically from
  `ISourceDescriptor` instances. `LexiconResolver` returns native source terms
  only when a single source is selected and falls back to
  `SourceLexicon.Neutral` when multiple sources or zero sources are in scope.
- **Inference-first `T → T+1` recovery:** `CanonicalValueNormalizer` classifies
  empty/placeholder inputs as `Absent`, expected-shape parses as `Valid`,
  cross-shape or inference-recovered parses (`Inference` extraction path or
  observed shape differing from expected shape) as `InferredDrift`, and
  unparseable/contradictory inputs (e.g., conflicting currency markers or
  negative durations) as single-field `Unrecoverable` (`MoneyShape.Unset` /
  `QuantityShape.Unset` / `DurationShape.Unset`) so sibling fields continue
  flowing normally.
- **Isolated `FieldDriftLogger`:** Writing structured JSONL drift entries to
  `drift/{yyyy-MM-dd}/field-drift-001.jsonl` (5 MB max, 20 files/day cap, 7-day
  retention via `LogDirectoryPurger`, non-blocking
  `BoundedChannelFullMode.DropOldest` at 4,096 items, sanitized 120-char
  `RawSnippet`) prevents parser-drift storms from evicting crash/interaction
  logs or blocking scraper workers.
- **Ask-or-decide note (`/dtb`):** Structural placement (`Core/Capabilities`,
  `Core/Terminology`, `Core/Canonical`, `Services/Diagnostics`), `ParserTests`
  gate enforcement (`CapabilityAndLexiconGate`), and deferring `/admin/parity`
  - `/admin/abuse` UI pages were decided within delegated Core/Data parity
  scope because no public routes, user-facing shipped MAUI behavior, or
  irreversible database migrations were altered.

### Consequences

- Every `ISourceDescriptor` (`MostaqlSource`, `NafezlySource`) must declare
  non-empty `CapabilityManifest`, 3-letter `CurrencyIsoCode`,
  `ExpectedBudgetShape`, non-null `Normalizer`, complete `Lexicon` across all
  `SemanticTerm` values, non-blank `Reason` on `Unsupported` capabilities, and
  valid `(SchemaTable, SchemaColumn)` pointers verified against
  `CoreSchemaModule` and `IngestionSchema.cs` by `CapabilityAndLexiconGate`.
- `AdminPageCatalog` remains on its 11 production routes until a subsequent
  Admin UI phase enables `/admin/parity` and `/admin/abuse` atop
  `CapabilityEvaluator.BuildParityReport` and persisted `FieldLineage`
  telemetry.
- Verified by `CapabilityOrchestratorTests`,
  `CanonicalNormalizerAndDriftTests`, `FieldDriftLoggerTests`
  (`apps/admin/tests/MostaqlK.Engine.Tests/`), and `CapabilityAndLexiconGate`
  (`apps/admin/tools/ParserTests/CapabilityAndLexiconGate.cs`).

### Reversal boundary

- Capability manifests and lexicons are additive properties on
  `ISourceDescriptor` with safe defaults (`SourceCapabilityManifest.Empty`,
  `SourceLexicon.Neutral`, `CanonicalValueNormalizer.Default`); removing them
  affects only `Core/{Capabilities,Terminology,Canonical}/` and descriptor
  declarations.
- `FieldDriftLogger` is isolated behind
  `Services/Diagnostics/FieldDriftLogger.cs` and writes solely to its dedicated
  `drift/` subdirectory; disabling or replacing it touches zero SQLite schemas
  or `interaction-log.txt` consumers.
- Deferring `/admin/parity` and `/admin/abuse` requires no schema rollback when
  those routes are later added to `AdminPageCatalog` and Blazor pages.
