# Backend ⇄ UI Contract

> Living contract between the shared `.NET 11` tiers (`MostaqlK.Types`,
> `MostaqlK.Foundation`, `MostaqlK.Capabilities`, `MostaqlK.Runtime`,
> `MostaqlK.Sources.*`) and MAUI UI views/ViewModels.
> Settings scope & keys live in
> [`../../../reference/configuration-reference.md`](../../../reference/configuration-reference.md);
> UI rules in
> [`../../../architecture/ui-architecture.md`](../../../architecture/ui-architecture.md).

## 1. Source Identity & Registry (`MostaqlK.Capabilities/Core/Sources/`)

- **`SourceId`:** Branded lowercase value object (`SourceId.Mostaql`,
  `SourceId.LegacyDefaultSource`); Nafezly arrives via
  `SourceId.From("nafezly")`, never a hardcoded constant in shared code.
- **`SourceProjectId`:** `(SourceId Source, long ProjectId)` — composite
  identity crossing all layers (`ProjectId` alone is site-local).
- **`SourceRegistry` / `SourceRegistryProvider`:** `All`, `Get`, `TryGet`,
  `Contains`, band math (`ToInternalId` / `FromInternalId` / `ToSiteProjectId`).
- **`ISourceDescriptor`:** Declares `Id`, `DisplayNameAr`, `DisplayNameLatin`,
  `Domain`, `RailGlyph`, `RailIconImageName`, `Brands`,
  `MinSafePollIntervalSeconds`, `DefaultRequestsPerMinute`, `CurrencySuffix`,
  `CurrencyPlacement`, `OwnerFallbackMeta`, `Capabilities`, `SchemaMap`,
  `ParseProfile`, `Selectors`, `FilterFacets`, `BuildQueryFromFacets`,
  `ParseFacetSelection`, `ProfileCanon`, `ProfileReadMinIntervalMinutes`,
  `CookieSecretKey`, `SessionCookieName`, `SettingsContainerId`,
  `InternalIdBand`, and URL builders.
- **`SourceCapabilities` (`HasExecutorInfo`, `HasSupervisedFlag`,
  `NeedsSessionForFullEnrichment`, `HasBidderRows`):** Absent/false capability
  means the UI section never renders (`DetailSchemaRenderer`,
  `ProjectDetailsViewModel`, `SettingsCatalog`).

## 2. Pipeline & Read Model

- **`SourcePipelineOrchestrator` & `ActivePipeline`:** Isolates queue, tracker,
  rate limiter, enrichment, and poll service per source; transient ViewModels
  and `TrayIconService` resolve `ActivePipeline` dynamically.
- **`GlobalAppStatusService`:** UI projection facade exposing `Active`,
  `StatusFor(source)`, `SetActiveProjection(source)`, `AnyScanning`,
  `AnyScanFailed`, and active telemetry.
- **`SourceFeedStore`:** In-memory immutable `FeedSnapshot` per `SourceId`
  (`Provisional` / `Confirmed` / `Stale` / `Broken`) swapped generation-checked
  off the click thread; `SnapshotUpdated` is the sole feed-batch trigger for UI
  renderers.

## 3. Identity, Tokens & Morphing

- **`BrandTokenSet` + `IBrandTokenProvider`:** Light and dark brand colors
  (`Brand`, `BrandInk`, `BrandSoft`, `OnBrand`, `LinkLight`/`LinkDark`) per
  descriptor, projected into `Application.Resources` by `BrandPalette`
  alongside neutral `ThemeTokens` (`NeutralTokenSet`).
- **Source & Theme Morph:** `SourceMorph.ApplyOptimistic` updates projection +
  palette synchronously and persists asynchronously via `DeferredPreferences`.

## 4. Settings, Cookies & Contributions

- **`ScopedSettings` + `SettingsCatalog.Compose(...)`:** Renders `النظام` (rank
  0) -> `المنصة` (rank 10) -> contributed source sections (rank 12+) ->
  `الإجراءات` (rank 90).
- **`PlatformEnablement`:** Stores disabled sources in flat
  `settings_disabled_platforms`; enforces >= 1 enabled source and emits
  `SourceEnablementChanged` on `IAuthorityBus`.
- **`ICookieStoreProvider.For(source)` + `ICookieJarProvider.For(source)`:**
  Strictly per-source cookie stores and HTTP clients
  (`IHttpClientPolicyFactory`).
- **Contribution API (`SourceContributionRegistry`):**
  `ISourcePageContribution` (e.g., Profile page rail rows) and
  `ISourceSettingsContribution` (`Adds` + `Overrides`) extend Desktop/Settings
  without source branches in shared UI. Mobile source rail morphing remains
  `deferred` until a multi-source mobile rail design is introduced.

## 5. Navigation, Toasts & Storage Baseline

- **Routes (`AppRoutes`):** `ProjectDetails(SourceId, long)` propagates
  `?projectId=&sourceId=`. Individual and grouped toasts always stamp
  `sourceId`; toast activation morphs to that source before navigation
  (`SourceMorph.Apply`) and ignores missing `sourceId` payloads.
- **Schema Baseline:** Client SQLite uses `mostaqlk.sv{N}.db`
  (`CoreSchemaCatalog` / `SchemaMigrationRunner`), currently
  `PRAGMA user_version = 14` on `canary` — core v14 (ADR-0020) normalized the
  schema to 3NF: `project_read_state` holds per-user read state (replacing
  `projects.is_unread`), `project_skills` is keyed `(project_id, name)`,
  `project_bidders.display_name` / `user_bids.project_title` /
  `user_bids.category` / `user_profile.completeness_missing_json` were dropped
  in favour of `performers`/`projects` joins and `user_profile_missing_fields`
  rows; applied steps are recorded in `schema_module_migrations` with the
  legacy `user_version` stamp kept in sync.
- **Live-Polling Note:** Datacenter/CI outbound IPs can trigger Cloudflare JS
  challenges on Nafezly; fixture/offline parity uses `StressTest`
  (`apps/admin/tools/StressTest`) and `ParserTests` fixtures.
