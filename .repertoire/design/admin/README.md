# Admin Design Archive & Codebase Reconciliation

This directory archives visual and structural HTML prototypes for the Blazor Admin dashboard (`apps/admin`).

## Files

| File | Scope | Status |
|---|---|---|
| [`mostaqlk_multi_platform_admin_v3_5.html`](mostaqlk_multi_platform_admin_v3_5.html) | Multi-platform Calm Sea Admin v3.5 reference mockup (4 nav groups, 13 routes including `/admin/parity` and `/admin/abuse`) | Archived visual reference (UI parity deferred) |
| [`mostaqlk_admin_production_dashboard_mockup-v2.html`](mostaqlk_admin_production_dashboard_mockup-v2.html) | Prior single/production Calm Sea Admin mockup (11 routes) | Archived reference |

## Real-Codebase Reconciliation (`mostaqlk_multi_platform_admin_v3_5.html` vs. Engine/Admin)

The v3.5 HTML mockup illustrates multi-platform Calm Sea concepts using synthetic sample data (`PLATFORMS`, `CAPABILITY_LABELS`, `NAV_GROUPS`). Where the mockup differs from live Engine descriptors (`packages/MostaqlK.Engine/Sources/`), **live code is authoritative**:

1. **Registered sources (`ISourceModule`):**
   - Only **`mostaql`** (`MostaqlSource`) and **`nafezly`** (`NafezlySource`) are registered in `MostaqlK.Engine`. `upwork` in the mockup is illustrative only and does not exist in code.

2. **Currencies & formatting (`CurrencyIsoCode`, `CurrencyPlacement`):**
   - Both `MostaqlSource` and `NafezlySource` declare `CurrencyIsoCode = "USD"` and `CurrencySuffix = "$"` (not `"USD/SAR"` as sketched on Mostaql in the mockup).
   - `MostaqlSource` uses `CurrencyPlacement.Prefix` (`$100.00 - $250.00`), whereas `NafezlySource` uses `CurrencyPlacement.Suffix` (`10 - 25 $`). Multi-currency / multi-shape normalization (`USD`, `SAR`, `EGP`, `EUR`, hourly, recurring) is handled by `CanonicalValueNormalizer` (`Core/Canonical/`).

3. **Verified capability matrix (`SourceCapabilities` & `CapabilityManifest`):**
   - **Mostaql (`mostaql`):**
     - `HasExecutorInfo = false`, `HasSupervisedFlag = false`, `NeedsSessionForFullEnrichment = true`, `HasBidderRows = false` (default).
     - `CapabilityManifest`: supports `market_pulse`, `award_outcomes`, `bid_velocity`, `economics`, `skills`, `clients`, `timing`, `content_briefs`, `content_briefs.attachments`, `sniper_scoring`, `catalog_projects`, `clients.owner_hire_rate`; marks `catalog_projects.project_type`, `catalog_projects.renewal_period`, and `award_outcomes.auto_close_21d` as `Exclusive`; marks `bidder_profiles`, `bidder_profiles.price_and_duration`, `catalog_services`, `award_outcomes.executor_name`, and `clients.owner_country` as `Unsupported` (with explicit reasons & workarounds).
   - **Nafezly (`nafezly`):**
     - `HasExecutorInfo = true`, `HasSupervisedFlag = false` (not server-rendered anonymously per capture manifest §1.10), `NeedsSessionForFullEnrichment = false`, `HasBidderRows = true` (backed by `NafezlyBidderParser`).
     - `CapabilityManifest`: supports `market_pulse`, `award_outcomes`, `bid_velocity`, `economics`, `skills`, `clients`, `bidder_profiles`, `timing`, `content_briefs`, `sniper_scoring`, `catalog_projects`, `clients.owner_country`; marks `bidder_profiles.price_and_duration` as `AuthenticatedOnly`; marks `catalog_services` and `award_outcomes.executor_name` as `Exclusive`; marks `content_briefs.attachments`, `catalog_projects.project_type`, `catalog_projects.renewal_period`, `clients.owner_hire_rate`, and `award_outcomes.auto_close_21d` as `Unsupported`.
   - Note on the mockup's `supervisedEscrow` exclusive entry: `NafezlySource.Capabilities.HasSupervisedFlag` remains `false` in production because the supervised/verified badge is not server-rendered for anonymous fetches.

4. **Admin UI routes & implementation status:**
   - Core/Data capability orchestration (`Core/Capabilities/`), bilingual terminology (`Core/Terminology/`), canonical normalization & `T -> T+1` field lineage (`Core/Canonical/`), and rotating `FieldDriftLogger` (`Services/Diagnostics/FieldDriftLogger.cs`) are implemented first.
   - `AdminPageCatalog` (`apps/admin/src/MostaqlK.Admin/Components/AdminPageCatalog.cs`) currently serves the 11 production Admin routes (`overview`, `lifecycle`, `economics`, `skills`, `clients`, `freelancers`, `timing`, `content`, `scoring`, `telemetry`, `settings`).
   - The new UI routes proposed in the v3.5 mockup — **`/admin/parity`** (Data Parity Reports) and **`/admin/abuse`** (Abusing Projects / AASE) — remain **deferred** until a dedicated UI/analytics phase wires Blazor pages and DuckDB/SQLite models onto `CapabilityEvaluator.BuildParityReport(...)` and `FieldLineage` telemetry.
