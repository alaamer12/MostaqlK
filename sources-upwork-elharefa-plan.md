# Live Scrape Probes, Full-HTML 3NF Persistence, & Upwork + Elharefa Integration Plan (`feat/sources-upwork-elharefa`)

> **Scope:** Independent companion plan to [`ff-fc-platform-matrix-plan.md`](ff-fc-platform-matrix-plan.md), [`transport-tiers-plugin-plan.md`](transport-tiers-plugin-plan.md), and [`ff-fc-access-vessel-followup-plan.md`](ff-fc-access-vessel-followup-plan.md).
> **Base branch:** Branch `feat/sources-upwork-elharefa` off the merged integration branch (`feat/access-vessel` once committed, or `canary-all` after `/ff+/fc` and `refactor/ladder` are merged).
> **Reference Patterns:** Modeled directly on the `.NET 10+` C# file-based PowerShell probes in `F:\Projects\Scripts\upwork_bench.ps1` (`Loxifi.CurlImpersonate@2.0.3` Tier 2 CFFI) and `F:\Projects\Scripts\scraper-test.ps1` (`HttpClient` Tier 1 + full HTML parsing).
> **Status:** Ready for autonomous execution by an implementing agent.

---

## 0. Goals & Core Architectural Decisions

### 0.1 What This Plan Delivers

1. **Four Live Running-Test Probes (`tools/live-probes/`):**
   - **Placement decision (`tools/live-probes/`):** Placed under root `tools/` (alongside `tools/parity/` and `tools/quality-gate.ps1`) — **NOT** under `apps/` (reserved for shipped hosts governed by `TopologyBoundaryGate`) and **NOT** under `tests/` (governed by `LiveLaneGate`, which bans live network calls in default CI).
   - **Four independent runnable `.ps1` C# file-based probes + a unified runner (`run-all.ps1`):**
     1. `tools/live-probes/mostaql-probe.ps1` — Tier 1 (`Requests` / `HttpClient`)
     2. `tools/live-probes/nafezly-probe.ps1` — Tier 1 (`Requests` / `HttpClient`)
     3. `tools/live-probes/elharefa-probe.ps1` — Tier 1 (`Requests` / `HttpClient`, `www.elharefa.com`)
     4. `tools/live-probes/upwork-probe.ps1` — Tier 2 (`Cffi` / `Loxifi.CurlImpersonate@2.0.3`, `BrowserProfile.Chrome152` — the **only** source requiring Tier 2 CFFI)
   - **Zero Hardcoded Project URLs (Dynamic 2-Stage Live Discovery):**
     - **Stage 1 (Listing):** Fetch the live listing/search page for the source, parse **all** listing cards, and dynamically select the latest/first live project URL from the DOM.
     - **Stage 2 (Detail):** Fetch that discovered project's live detail page and perform a **lossless full HTML parse** of **every** displayed field (canonical + every extra badge, metadata row, client stat, screening question, tag, work-type, payment verification, connects cost, etc.).
     - Emit structured outputs (`listing.json`, `detail.json`, `field-inventory.json`, `summary.txt`) into gitignored `scratch/live-probes/<source>/`.
     - Support `-OfflineListingHtml` / `-OfflineDetailHtml` flags (mirroring `scraper-test.ps1`'s `project.html` fallback) for deterministic offline re-parsing.
   - **Mandatory Execution Sequence:**
     - **Step 1A:** Build and run `mostaql-probe.ps1` and `nafezly-probe.ps1` **FIRST** to validate the probe harness on the two already-working sources and audit any displayed fields currently dropped by existing parsers.
     - **Step 1B:** Build and run `elharefa-probe.ps1` and `upwork-probe.ps1` **SECOND** against the live sites (`www.elharefa.com` and `www.upwork.com`) to capture ground-truth DOM selectors, currencies, states, anti-bot signals, and complete field inventories before writing/updating any production parser.

2. **Lossless Full-HTML Persistence in Strict 3NF (`CoreSchemaModule` v14 → v15):**
   - **Rule:** Parse and persist **100% of displayed data** on every site — whether or not a UI card currently renders it — with **zero JSON dump blobs** and **zero lossy drops**, strictly obeying **Third Normal Form (3NF)**.
   - Canonical cross-site fields remain in `projects`, `owners`, `project_skills`, `project_bidders`, and `assets` (normalized in `0014_core_3nf_normalization.sql`).
   - All additional/site-specific or newly discovered displayed fields are persisted via **`0015_full_parse_3nf_attributes.sql`** (`CoreSchemaModule.SchemaVersion = 15`) using normalized 3NF attribute catalog + value tables (`source_attribute_definitions`, `project_attributes`, `owner_attributes`) — eliminating transitive dependencies and repeated labels across rows.

3. **Full End-to-End Integration of Both Sources (`Upwork` + `Elharefa`) Across Every Surface:**
   - **Upwork (`sources/MostaqlK.Sources.Upwork/`):** Upgrade the existing unverified canary scaffold (`UpworkSource.cs:20-24` explicitly notes parser fidelity is unverified, and `UpworkFetcher.cs` still uses raw `HttpClient` instead of `SourceTransportPipeline`) to declare `TransportTier.Cffi` (Tier 2), route through `SourceTransportPipeline`, and use live-probe-verified selectors + full 3NF attribute extraction.
   - **Elharefa (`sources/MostaqlK.Sources.Elharefa/`):** Build a brand-new OCP source module (`www.elharefa.com`, `TransportTier.Requests`, full lossless parser, capability manifest, lexicon, settings contribution, brand assets).
   - **Wire Both Across All 4 App Surfaces (`apps/desktop`, `apps/mobile`, `apps/admin`, `apps/telegram`)** with **zero provider-name `if` branches**, fully respecting:
     - `/ff` scale-tier release flags (`rel.sources.upwork.enabled`, `rel.sources.elharefa.enabled`)
     - `/fc` capability manifests & adaptive `LexiconResolver`
     - Transport Tiers (`TransportPluginGate` + `TransportVendorImportWallGate`)
     - Multi-Soul Access Vessel (`FeatureFlagSoul` Tier 10, `SecurityPolicySoul` Tier 20, `HostCapabilitySoul` Tier 30 — cleanly gating `Cffi`-only Upwork on Mobile hosts without crashing, `SourceCapabilitySoul` Tier 40, `EntitlementPlanSoul` Tier 50, `UsageQuotaSoul` Tier 60)
     - 6-Layer Scoped Configuration & Bounds Envelope (`EffectiveConfigResolver` — honoring per-source RPM/poll ceilings across Admin/Desktop/Mobile/Telegram).

---

## 1. Non-Negotiable Architecture & Skill Compliance

- **5-Tier Topology (`TopologyBoundaryGate`):**
  - `MostaqlK.Types` & `MostaqlK.Capabilities`: strictly **0 `<PackageReference>`**.
  - `sources/MostaqlK.Sources.Upwork` & `sources/MostaqlK.Sources.Elharefa`: never reference sibling `MostaqlK.Sources.*`, `MostaqlK.Maui.Shared`, or `apps/*`.
  - **Zero raw `new HttpClient(` or `SocketsHttpHandler(` inside `sources/*`** (`TransportPluginGate`): both `UpworkFetcher` and `ElharefaFetcher` MUST execute through `SourceTransportPipeline`.
  - **Cffi Vendor Import Wall (`TransportVendorImportWallGate`):** `Loxifi.CurlImpersonate` stays sealed strictly inside the declared host seam files (`apps/admin/src/MostaqlK.Admin/Infrastructure/LoxifiCffiHttpEngine.cs` and `apps/desktop/Platforms/Windows/LoxifiCffiHttpEngine.cs`) — **NEVER** imported in `sources/MostaqlK.Sources.Upwork/`.
  - **Live-Probe Isolation (`LiveLaneGate`):** Live network probes live strictly under `tools/live-probes/` (never inside default `dotnet test` assemblies).
- **3NF Database Discipline (`db-architecture.md` & `ADR-0020`):**
  - `0015_full_parse_3nf_attributes.sql` MUST be zero-data-loss, pass `PRAGMA foreign_key_check`, use `ON DELETE CASCADE` on entity value rows and `ON DELETE RESTRICT` on definition keys, UTC ISO-8601 `"O"` timestamps, and `CHECK` constraints — **zero JSON attribute blobs**.
  - Every `DbWriteContext` write persists canonical row + `project_attributes` + `owner_attributes` inside a single atomic transaction.
- **OCP, Access Vessel & 6-Layer Bounds Compliance:**
  - Zero `if (sourceId == "upwork")` or `if (sourceId == "elharefa")` in shared code (`apps/desktop`, `apps/mobile`, `apps/admin`, `apps/telegram`, `MostaqlK.Maui.Shared`, `MostaqlK.Runtime`, `MostaqlK.Capabilities`).
  - Both sources declare complete `SourceCapabilityManifest` (with mandatory `Reason` on every `Unsupported`/`Partial`/`AuthenticatedOnly` item), `SourceLexicon`, `TransportRequirement`, and explicit `ISourceDescriptor` safety ceilings (`MinSafePollIntervalSeconds`, `DefaultRequestsPerMinute`, `MaxRequestsPerMinute`).
  - Surface availability (e.g., Upwork enabled on Desktop/Admin, cleanly gated via `HostCapabilitySoul` or `FeatureFlagSoul` on Mobile) flows strictly from declarative flags, manifests, and Access Vessel souls.

---

## 2. Phased Implementation Plan

### Phase 0 — Documentation & Contract Prep (Before Code)

1. Read `docs/decisions/repository-topology.md`, `docs/architecture/db-architecture.md`, `docs/architecture/plugin-architecture.md`, `docs/architecture/settings-architecture.md`, `docs/feature-flags/index.md`, `docs/TYPES_CATALOG.md`, and `ff-fc-access-vessel-followup-plan.md`.
2. Create `docs/decisions/adr/core/ADR-0022-lossless-full-parse-3nf-and-live-probes.md` (registered in `docs/decisions/adr/core/index.md` & `docs/decisions/index.md`):
   - Documents `tools/live-probes/` harness design (dynamic listing → detail discovery, zero hardcoded project URLs, Tier 1 vs Tier 2 CFFI).
   - Documents `CoreSchemaModule` v15 (`0015_full_parse_3nf_attributes.sql`) 3NF lossless attribute catalog + value tables.
   - Documents Upwork (Tier 2 `Cffi`) and Elharefa (Tier 1 `Requests`) onboarding under OCP, `/ff`, `/fc`, and the Multi-Soul Access Vessel.
3. Add dossier `docs/feature-flags/rel.sources.elharefa.enabled.md`, update `docs/feature-flags/rel.sources.upwork.enabled.md`, `docs/feature-flags/README.md`, and `docs/feature-flags/index.md`.
4. Update `docs/architecture/db-architecture.md`, `docs/TYPES_CATALOG.md`, and `docs/reference/configuration-reference.md`.

---

### Phase 1 — Live Running-Test Probes: Baseline First (`Mostaql` + `Nafezly`), Then New Sources (`Elharefa` + `Upwork`)

Create `tools/live-probes/` with `tools/live-probes/README.md`, unified runner `tools/live-probes/run-all.ps1`, and four self-contained `.NET 10+/11` C# file-based `.ps1` probes (pattern from `F:\Projects\Scripts\upwork_bench.ps1` and `scraper-test.ps1`):

#### Common Probe Contract (All 4 Scripts)
- **Zero hardcoded project URLs:** Accepts optional `-ListingUrl` override (defaults to each site's public projects listing URL). Never hardcodes a single project ID/URL.
- **2-Stage Live Execution:**
  1. Fetch listing page → validate HTTP 200 + real project links (reject bot/challenge pages) → extract **all** listing cards + **every** displayed field on each card → dynamically select the **first/latest live project URL**.
  2. Fetch that discovered detail URL → validate HTTP 200 + real detail DOM → extract **every** displayed section, table row, badge, client stat, skill/tag, attachment, proposal/bidder row, and metadata field (even fields not yet rendered by the app).
- **Structured Outputs (written to gitignored `scratch/live-probes/<source>/`):**
  - `listing.json` — discovered projects + full card attributes
  - `detail.json` — target discovered URL + canonical fields + `attributes[]` + `ownerAttributes[]` + `unmappedTextBlocks[]` audit
  - `field-inventory.json` — complete normalized key/label/section/sample-value catalog for seeding `source_attribute_definitions`
  - `summary.txt` — status, latency, transport tier used, listing count, detail field count, pass/fail exit code.
- **Offline fallback:** Supports `-OfflineListingHtml` / `-OfflineDetailHtml` flags so a saved browser capture can be re-parsed deterministically without hitting the network.

#### Step 1A — Working Baseline Probes (Build & Run FIRST)
1. **`tools/live-probes/mostaql-probe.ps1`** (Tier 1 `HttpClient`, dynamic listing `https://mostaql.com/projects` → latest `/project/...` detail).
   - Run live, confirm exit `0`, compare output against `MostaqlListingParser` / `MostaqlDetailParser`, and record every displayed field currently dropped.
2. **`tools/live-probes/nafezly-probe.ps1`** (Tier 1 `HttpClient`, dynamic listing `https://nafezly.com/projects` → latest project detail).
   - Run live, confirm exit `0`, compare output against `NafezlyListingParser` / `NafezlyDetailParser`, and record every displayed field currently dropped.

#### Step 1B — New Target Probes (Build & Run SECOND)
3. **`tools/live-probes/elharefa-probe.ps1`** (Tier 1 `HttpClient`, dynamic listing on `https://www.elharefa.com` projects/jobs listing → latest project detail).
   - Run live, inspect real HTML structure, capture complete field inventory (title, description, budget, currency, work type, Pay Safe flag, skills, category, proposals count, client info, dates, location, status, and all extra metadata rows).
4. **`tools/live-probes/upwork-probe.ps1`** (Tier 2 **`Loxifi.CurlImpersonate@2.0.3`**, `new CurlClient(BrowserProfile.Chrome152)` — matching `F:\Projects\Scripts\upwork_bench.ps1`).
   - Dynamic listing `https://www.upwork.com/nx/search/jobs?sort=recency&page=1&per_page=50` → extract latest `~0\w+` job URL → fetch job detail page via the same Tier 2 `CurlClient` → extract **every** displayed field (title, full description, hourly/fixed budget, experience level, project duration, weekly hours, connects required, payment verified, client country/city, client rating/reviews, total spent, hire rate, open jobs, member since, proposals tier, interviewing, invites sent, unanswered invites, last viewed by client, skills, screening questions, activity stats).
   - Run live, confirm exit `0`, and freeze full field inventory before modifying `MostaqlK.Sources.Upwork`.

---

### Phase 2 — Lossless 3NF Database Migration (`CoreSchemaModule` v14 → v15) & Domain Models

#### 2.1 New `/typing` Brands & Shapes (`packages/MostaqlK.Types/`)
- **`packages/MostaqlK.Types/Brands/AttributeBrands.cs`:**
  - `AttributeKey` (lowercase canonical slug `^[a-z][a-z0-9_.-]{1,63}$`)
  - `AttributeSectionKind` (`Listing`, `Detail`, `Client`, `Budget`, `Timeline`, `Requirements`, `Meta`, `Other`)
  - `AttributeValueKind` (`Text`, `Number`, `Money`, `Boolean`, `Timestamp`, `Url`, `Enum`)
- **`packages/MostaqlK.Types/Shapes/ScrapedAttributeShapes.cs`:**
  - `SourceAttributeDefinition(SourceId SourceId, AttributeKey Key, AttributeSectionKind Section, NonEmptyString DisplayLabel, AttributeValueKind ValueKind, NonEmptyString? Unit = null)`
  - `ScrapedAttributeValue(AttributeKey Key, NonNegativeInt Ordinal, NonEmptyString RawValue, PlainString? NormalizedValue, UtcTimestamp CapturedAtUtc)`
- Update `packages/MostaqlK.Types/PublicAPI.Unshipped.txt`.

#### 2.2 3NF SQLite Migration (`0015_full_parse_3nf_attributes.sql`)
Add embedded migration `runtime/MostaqlK.Runtime/Infrastructure/Database/Migrations/0015_full_parse_3nf_attributes.sql` and bump `CoreSchemaModule.SchemaVersion` from `14` → `15`:

```sql
CREATE TABLE source_attribute_definitions (
    source_id TEXT NOT NULL,
    attribute_key TEXT NOT NULL,
    section_kind TEXT NOT NULL CHECK (section_kind IN ('listing','detail','client','budget','timeline','requirements','meta','other')),
    display_label TEXT NOT NULL,
    value_kind TEXT NOT NULL CHECK (value_kind IN ('text','number','money','boolean','timestamp','url','enum')),
    unit TEXT NULL,
    PRIMARY KEY (source_id, attribute_key)
);

CREATE TABLE project_attributes (
    project_id TEXT NOT NULL,
    source_id TEXT NOT NULL,
    attribute_key TEXT NOT NULL,
    ordinal INTEGER NOT NULL DEFAULT 0 CHECK (ordinal >= 0),
    raw_value TEXT NOT NULL,
    normalized_value TEXT NULL,
    captured_at_utc TEXT NOT NULL,
    PRIMARY KEY (project_id, attribute_key, ordinal),
    FOREIGN KEY (project_id) REFERENCES projects(project_id) ON DELETE CASCADE,
    FOREIGN KEY (source_id, attribute_key) REFERENCES source_attribute_definitions(source_id, attribute_key) ON DELETE RESTRICT
);
CREATE INDEX ix_project_attributes_source_key ON project_attributes(source_id, attribute_key);

CREATE TABLE owner_attributes (
    source_id TEXT NOT NULL,
    owner_key TEXT NOT NULL,
    attribute_key TEXT NOT NULL,
    ordinal INTEGER NOT NULL DEFAULT 0 CHECK (ordinal >= 0),
    raw_value TEXT NOT NULL,
    normalized_value TEXT NULL,
    captured_at_utc TEXT NOT NULL,
    PRIMARY KEY (source_id, owner_key, attribute_key, ordinal),
    FOREIGN KEY (source_id, owner_key) REFERENCES owners(source_id, owner_key) ON DELETE CASCADE,
    FOREIGN KEY (source_id, attribute_key) REFERENCES source_attribute_definitions(source_id, attribute_key) ON DELETE RESTRICT
);
```

- Update `ProjectRepository`, `OwnerRepository`, `EnrichmentWorker`, and `AdminIngestionStore` to upsert `source_attribute_definitions` + `project_attributes` + `owner_attributes` atomically inside the existing write transaction.
- Update `MostaqlDetailParser` and `NafezlyDetailParser` to emit any extra displayed fields discovered during Step 1A so **all 4 sources** persist 100% of displayed fields losslessly.

---

### Phase 3 — Production-Grade `Upwork` (Tier 2 CFFI) & New `Elharefa` (Tier 1 Requests) Source Modules

#### 3.1 Upgrade `sources/MostaqlK.Sources.Upwork/`
1. **`UpworkSource.cs`:**
   - Declare `public TransportRequirement Transport { get; } = new(TransportTier.Cffi, ImpersonationProfile.ChromeLatest, CustomPluginKey: null);` (Tier 2 CFFI!).
   - Verify `MinSafePollIntervalSeconds`, `DefaultRequestsPerMinute`, `MaxRequestsPerMinute`, `CapabilityManifest`, `SourceLexicon`, and `DeclaredAttributeDefinitions` against Step 1B live probe output.
2. **`UpworkFetcher.cs`:**
   - Migrate completely off raw `HttpClient` onto `SourceTransportPipeline` (matching `MostaqlFetcher.cs` / `NafezlyFetcher.cs` so `TransportPluginGate` passes with zero violations).
3. **`UpworkSelectors.cs`, `UpworkListingParser.cs`, `UpworkDetailParser.cs`:**
   - Replace every best-effort/guessed selector with live-probe-verified selectors from `tools/live-probes/upwork-probe.ps1`.
   - Emit **every** displayed job & client field into canonical fields + `project_attributes` + `owner_attributes`.
4. **Assets & Flags:**
   - Add `icon_upwork.svg` and `banner_upwork.png` (`BrandIconContract`).
   - Wire `rel.sources.upwork.enabled` in `MostaqlKFlags` & `docs/feature-flags/` with targeting rules aligned to CFFI-capable hosts (`Desktop`, `Admin`, `PlatformApi`).

#### 3.2 Create `sources/MostaqlK.Sources.Elharefa/`
1. Create `sources/MostaqlK.Sources.Elharefa/MostaqlK.Sources.Elharefa.csproj` (referencing only `MostaqlK.Types`, `MostaqlK.Foundation`, `MostaqlK.Capabilities`, `MostaqlK.Runtime` — matching `Nafezly`/`Upwork`) and add to `MostaqlK.slnx`.
2. **`ElharefaSource.cs`:**
   - `Id = "elharefa"`, `DisplayNameAr = "الحريفة"`, `DisplayNameLatin = "Elharefa"`, `Domain = "www.elharefa.com"`.
   - `Transport = TransportRequirement.Requests` (Tier 1).
   - Verified `Currency`, `CurrencyPlacement`, light/dark AA-contrast `Brands` palette, `MinSafePollIntervalSeconds`, `DefaultRequestsPerMinute`, `MaxRequestsPerMinute`, complete `SourceCapabilityManifest`, `SourceLexicon`, and `DeclaredAttributeDefinitions`.
3. **`ElharefaFetcher.cs`:** Built cleanly on `SourceTransportPipeline` (zero raw `HttpClient`).
4. **`ElharefaListingParser.cs`, `ElharefaDetailParser.cs`, `ElharefaSelectors.cs`, `ElharefaQueryVocabulary.cs`:** Built directly from Step 1B live probe findings, emitting 100% of displayed fields into canonical + `project_attributes` + `owner_attributes`.
5. **`ElharefaSettingsContribution.cs` & `ElharefaModule.cs`:** Full OCP module registration.
6. **Assets & Flags:**
   - Add `icon_elharefa.svg` and `banner_elharefa.png` (`BrandIconContract`).
   - Add `rel.sources.elharefa.enabled` in `MostaqlKFlags`, `docs/feature-flags/README.md`, and `docs/feature-flags/rel.sources.elharefa.enabled.md`.

---

### Phase 4 — Full Cross-Surface Integration (`Desktop`, `Mobile`, `Admin`, `Telegram`) + Access Vessel & 6-Layer Bounds

1. **Composition Roots (Zero Hardcoded Branches):**
   - Register `UpworkModule` and `ElharefaModule` in `apps/desktop/MauiProgram.cs`, `apps/mobile/MauiProgram.cs`, and `apps/admin/src/MostaqlK.Admin/Program.cs`.
   - Confirm `SourceRegistry` enumerates all 4 sources dynamically (`Mostaql`, `Nafezly`, `Elharefa`, `Upwork`).
2. **Access Vessel & Feature System Integration (`ff-fc-access-vessel-followup-plan.md`):**
   - **Tier 10 (`FeatureFlagSoul`):** `rel.sources.upwork.enabled` and `rel.sources.elharefa.enabled` gate rollout per `(Surface, Channel, Environment)` — OFF yields `AccessVerdict.Hidden` (`404` / invisible, zero leak).
   - **Tier 30 (`HostCapabilitySoul`):** Upwork's `TransportTier.Cffi` requirement is evaluated declaratively against host transport capabilities:
     - `Desktop` (Windows `LoxifiCffiHttpEngine`) & `Admin` (server `LoxifiCffiHttpEngine`): allowed.
     - `Mobile` (Android/iOS without native CFFI binary): cleanly yields `AccessVerdict.UnsupportedOnHost` (or serves read-only data via Admin Platform API when connected) — never crashes.
   - **Tier 40 (`SourceCapabilitySoul`):** `/fc` manifests for Upwork and Elharefa automatically drive `Full` / `Partial` / `UnavailableBySource` + `LexiconResolver` across every screen and API endpoint.
   - **Tier 50–60 (`EntitlementPlanSoul` & `UsageQuotaSoul`) + 6-Layer Bounds (`EffectiveConfigResolver`):** Both sources participate automatically in subscription plan gating (e.g., unlocking Upwork on a paid plan emits `RequiresUpgrade` + Upgrade Callback) and per-surface/per-source rate limits (never exceeding `ISourceDescriptor.MaxRequestsPerMinute` or host envelope).
3. **Desktop & Mobile UI (`packages/MostaqlK.Maui.Shared`, `apps/desktop`, `apps/mobile`):**
   - Source Rail, Onboarding source picker, Feed, Search, and Settings automatically include both sources via `SourceRegistry` + `AccessGateView`.
   - **Generic Full-Attributes Details Section:** Add a reusable, source-blind key-value section on Project Details (Desktop + Mobile) rendering `project_attributes` grouped by `AttributeSectionKind` using `source_attribute_definitions.display_label`, exposing every extra field from all 4 sources with zero per-site UI hardcoding.
4. **Blazor Admin & Platform API v1 (`apps/admin`):**
   - Ingestion coordinator, `DashboardQueryService`, `TransportsApiModule`, and `SourcesApiModule` automatically include Upwork (`Cffi`) and Elharefa (`Requests`).
   - Extend `ProjectsApiModule` (`GET /api/v1/projects/{projectId}`) to expose normalized `attributes` and `ownerAttributes` (respecting `fieldMask` and `source_attribute_definitions`).
   - Admin Blazor UI: display all 4 sources in Pipeline, Transport Status, Settings, and Project Detail attribute inspector.
5. **Telegram Bot (`apps/telegram`):**
   - Verify `/start` and `/prefs` source selection dynamically lists all enabled sources from Platform API `/api/v1/sources` (zero hardcoded Mostaql/Nafezly lists).
   - Notification formatting uses `LexiconResolver` + `/fc` capabilities + `TelegramAccessRenderer` so Upwork and Elharefa alerts render cleanly with proper currency and source labels.

---

### Phase 5 — Verification, Gates, Migration Tests & End-to-End Suites

1. **Live Probe Verification (Manual / Opt-In Live Lane):**
   - Run `powershell -NoProfile -ExecutionPolicy Bypass -File tools\live-probes\run-all.ps1` → verify all 4 probes (`mostaql`, `nafezly`, `elharefa`, `upwork`) exit `0` with non-empty listings, dynamically discovered detail pages, and complete `attributes[]` / `field-inventory.json` outputs.
2. **Database Migration Verification (`DbMigrationTests`):**
   - Verify upgrading real v14 DB fixtures → v15 (`0015_full_parse_3nf_attributes.sql`) with zero data loss, `PRAGMA foreign_key_check` clean, `ON DELETE CASCADE` on `project_attributes` / `owner_attributes`, and 3NF `RESTRICT` FK enforcement against `source_attribute_definitions`.
3. **Unit, Parser & Contract Tests (Offline Fixtures Captured from Live Probes):**
   - Add `UpworkFetcherPipelineTests`, `UpworkParserTests`, `ElharefaFetcherPipelineTests`, `ElharefaParserTests` in `MostaqlK.Engine.Tests` asserting full lossless extraction of canonical + `project_attributes` + `owner_attributes`.
   - Add Access Vessel + 6-Layer Bounds tests covering Upwork (`Cffi` on Desktop/Admin vs `UnsupportedOnHost` on Mobile, `RequiresUpgrade` on Free plan) and Elharefa (`Requests` across all hosts).
   - Add Admin API tests (`ProjectsApiModule` attributes, `SourcesApiModule` 4-source parity, `TransportsApiModule` Upwork `Cffi` & Elharefa `Requests`) and Telegram tests (`MostaqlK.Telegram.Tests`).
4. **Full Automated Quality Gates (All Must Exit `0`):**
   - `powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1 -Quick`
   - `dotnet run --project apps/admin/tools/ParserTests/ParserTests.csproj` (verifying `TopologyBoundaryGate`, `TransportPluginGate`, `TransportVendorImportWallGate`, `FeatureFlagGate`, `CapabilityAndLexiconGate`, `BrandIconContract`, `LiveLaneGate`, `AccessVesselGate`)
   - `dotnet test apps/admin/tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj`
   - `dotnet test apps/admin/tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj`
   - `dotnet test apps/telegram/tests/MostaqlK.Telegram.Tests/MostaqlK.Telegram.Tests.csproj`
   - `dotnet run --project apps/admin/tools/DbMigrationTests/DbMigrationTests.csproj`
5. **Changelogs & Sync Blocks:**
   - Update `apps/desktop/CHANGELOG.md`, `apps/mobile/CHANGELOG.md`, `apps/admin/CHANGELOG.md`, `apps/telegram/CHANGELOG.md`, and `docs/reference/sync-blocks.md`.

---

## 3. Pitfalls & Guardrails for the Executing Agent

1. **NEVER hardcode a project URL in `tools/live-probes/*.ps1`** — always discover the latest project URL dynamically from the live listing page first, then fetch that project's detail page.
2. **Run `mostaql-probe.ps1` and `nafezly-probe.ps1` FIRST** before writing `elharefa-probe.ps1` and `upwork-probe.ps1` so the harness contract is proven against working sites.
3. **Never guess DOM selectors** for Upwork or Elharefa — every selector in `UpworkSelectors.cs` and `ElharefaSelectors.cs` MUST be verified against live probe output (and offline fixtures captured from those runs).
4. **Never import `Loxifi.CurlImpersonate` inside `sources/MostaqlK.Sources.Upwork/`** — `TransportVendorImportWallGate` restricts it to the single declared host CFFI seam; Upwork declares `TransportTier.Cffi` and executes through `SourceTransportPipeline`.
5. **Strict 3NF in `0015_full_parse_3nf_attributes.sql`** — never dump extra fields into a JSON column; store definitions once in `source_attribute_definitions` and values in `project_attributes` / `owner_attributes`.
6. **Zero provider-name `if` branches in shared UI, Runtime, Admin, or Telegram** — all surface gating, capability degradation, transport availability, and monetization paywalls flow through `/ff`, `/fc`, `AccessPipeline`, and `EffectiveConfigResolver`.
