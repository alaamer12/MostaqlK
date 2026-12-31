# Changelog

All notable changes to this project will be documented in this file.

The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased] — desktop development builds (`1.0.4.dev3` … `dev127`)

### Added

- Unified staged flow control (ADR-0024 v2.1): retired `DescriptorRequestGate` /
  `SourceRequestGateBootstrap` double-gating in favor of `FlowCoordinator` +
  single `FlowRequestGate`, decoupled `SettingsViewModel` rate/concurrency updates
  onto `IAuthorityBus` (`FlowPolicyChanged`), migrated `LoxifiCffiHttpEngine`
  buffering to `PooledStreamFactory` (`RecyclableMemoryStream`), and eliminated
  `EnrichmentWorker` 15-minute slot sleep and 250ms enablement busy-poll.

### Added (dev127)

- Lossless full-parse persistence (ADR-0022, core schema v15): new 3NF
  attribute tables `source_attribute_definitions`, `project_attributes` and
  `owner_attributes` persist every scraped fact without a canonical column —
  no JSON blobs. Mostaql/Nafezly/Upwork detail parsers now emit attribute rows
  from field provenance; `ProjectDetails`/`Owner` carry
  `ScrapedAttributeValue` lists written atomically with the canonical upsert.
- Elharefa source module (`sources/MostaqlK.Sources.Elharefa`): JSON-API
  fetcher over `SourceTransportPipeline` (paginated `/jobs` listing +
  URI-escaped `find-by-permalink` detail — the site is an Angular SPA with no
  public HTML data), mounted desktop-canary behind
  `rel.sources.elharefa.enabled` (safe-default off).
- Upwork fetcher migrated onto `SourceTransportPipeline` so
  `TransportTier.Auto` escalates Requests→Cffi on DataDome signals (live
  probes proved detail pages need WAF session reuse).

### Added (dev126)

- Access vessel wiring (ADR-0021): `AccessPipelineComposition` +
  `IAccessVerdictFacade` are registered so feature checks return typed
  `AccessVerdict`s; source-pipeline RPM/fetch clamps now resolve through
  `EffectiveConfigResolver` (surface envelope + plan bounds, safety-first
  tie-break) instead of raw settings; `SettingsCatalog` RPM/fetch rows carry
  real `IntRange` Min/Max bounds; Mostaql declares an explicit 60 RPM ceiling.
- Transport ladder (4-tier plugin architecture,
  `docs/decisions/transport-tiers-plugin-architecture.md`): source fetches now
  route through `SourceTransportPipeline` — `Requests`/`Cffi`/`Custom`/`Auto`
  tiers chosen by the audited pure decider, per-hop SSRF/redirect/WAF-cookie
  guards, `runtime.transport_state` rung persistence, and automatic
  Requests→Cffi escalation/de-escalation with hysteresis. Desktop registers a
  `HandlerBackedCffiHttpEngine` so the Cffi tier runs on the Windows
  `HttpMessageHandler` stack.

### Changed (dev126)

- Migrated the whole solution from .NET 10 to .NET 11: every `net10.0*` TFM is
  now `net11.0*` (`net11.0-windows10.0.19041.0`, `net11.0-maccatalyst`, shared
  `net11.0` libraries), `global.json` pins SDK `11.0.101`, and the Microsoft.*
  / EF Core / SQLite / Extensions packages moved to the `11.0.x` train.
  `CommunityToolkit.Maui` 13→17, `Sentry.Maui` 6.9→7.1 (`UseSentry` options
  unchanged; v7 keeps MAUI init on `UseSentry`), `Plugin.Maui.BottomSheet`
  10→11. .NET 11 minimums applied: Android API 24, Mac Catalyst 17.

### Added (dev125)

- Environment SSOT: `MauiProgram` now establishes the canonical `MOSTAQLK_ENV`
  mode at boot via `EnvironmentHostMode.Initialize` (Debug ⇒ dev, Release ⇒
  production; `MOSTAQLK_ENV` wins where readable), so every dev/test hook
  (`MOSTAQLK_DIAG_*`, `MOSTAQLK_NO_WATCHDOG`, `MOSTAQLK_TEST_RADAR_FAULT`,
  cookie overrides) is dead in shipped builds even if the variable is set. ADR:
  `docs/decisions/environment-ssot.md`.

### Changed (dev124)

- Core SQLite schema v14 — 3NF normalization
  (`0014_core_3nf_normalization.sql`): per-user read state moved out of the
  shared `projects` entity into `project_read_state` (`is_unread` is now
  computed as the absence of a read-state row via `LEFT JOIN`),
  `project_skills` is keyed `(project_id, name)`,
  `project_bidders.display_name` and `user_bids.project_title`/`category`
  dropped in favour of `performers`/`projects` joins,
  `user_profile.completeness_missing_fields` replaces the
  `completeness_missing_json` blob, and `projects` gains
  `ix_projects_source_id_project_id`. `SchemaMigrationRunner` disables
  `PRAGMA foreign_keys` around rebuild steps and runs
  `PRAGMA foreign_key_check` before commit; existing `mostaqlk.sv13.db` files
  upgrade in place to `mostaqlk.sv14.db` with zero data loss.

### Fixed (dev124)

- Repaired the catalog-driven `SettingsRow` path (the only settings UI): the
  `save` ActionButton's `CommandName` casing now matches `RowCommandOf`, the
  `session-cookie` editor expands/repaints and its pasted text reaches
  `SessionCookieInput` (paste-save works) with a new `اختيار ملف…` upload
  button bound to `UploadSessionCookieCommand`, dead `"عرض"` links on
  `ReadOnlyStat` rows are hidden unless a command exists, and the `archive` row
  navigates to the projects feed via a real `open-archive` command.

### Removed (dev124)

- Dead `StatusBarViewModel` DI registration removed from `MauiProgram.cs` — the
  class was never resolved by any view or service; the shared class itself was
  deleted under mobile wave task **W2-D** (agent worktree `pewter-neumann`). No
  behavioral change.

### Changed (dev123)

- Split MAUI Desktop (`Label="DesktopVersion"`, `1.0.4.dev123`, build `128`)
  and Mobile (`Label="MobileVersion"`, `0.1.0.dev1`, build `1`) version tracks
  in `apps/maui/MostaqlK.csproj`, reorganized repository documentation into
  unified map-first `docs/` (`index.md` per directory), consolidated mockups
  into the interactive `design/` studio, and retired `.repertoire/`.

### Changed

- Deprecated the Windows portable single-file release (`-Type Portable` removed
  from `release-windows.ps1` and `deploy.ps1`): the apphost extracts native
  assets to `%TEMP%\.net\` before managed code runs and OS temp maintenance
  evicts that tree, producing hours-in `0xC0000005` crashes in
  `Microsoft.UI.Xaml.dll` (see
  `docs/postmortems/windows-single-file-temp-eviction-and-native-crash-handling.md`).
  Releases now ship `MostaqlK-<tag>-windows-x64.zip` containing a launcher-shim
  layout — `MostaqlK.exe` (native stub in `apps/desktop/launcher/`) at the root
  forwarding to the full payload under `app\` — because the flat publish tree
  cannot itself be split into subfolders. `BundleExtractionGuard` and the
  bundle-cache paths remain in the binary as an inert safety net.

### Added (dev122)

- Full cross-solution `/typing` three-tier adoption
  (`packages/MostaqlK.Types/`): wired shared `net10.0` `MostaqlK.Types`
  assembly (`Primitives/`, `Brands/`, `Shapes/`) into `MostaqlK.csproj`,
  `DbMigrationTests`, `CrashPathTests`, `Engine`, and `Admin`; upgraded
  `SourceMorph` (`SettingKey`) and `OnboardingStateService` (`SettingKey`,
  `PlainBool`, `PlainString`, `NonEmptyString`) alongside shared Engine core
  contracts, documented in `docs/TYPES_CATALOG.md` and
  `docs/decisions/full-typing-tiers-adoption.md`, and enforced across all C#
  surfaces by `TypingTiersGate`.
- Shared Engine (`packages/MostaqlK.Engine`): hierarchical `Core/Capabilities/`
  (`Feature` -> `Micro` -> `Column`), `Core/Terminology/` (`SourceLexicon`,
  `LexiconResolver`), polymorphic canonical value contracts with T→T+1
  inference-first recovery (`Core/Canonical/`), rotating `FieldDriftLogger`,
  and populated `MostaqlSource` / `NafezlySource` manifests and lexicons (no
  desktop XAML/UI changes).
- Shared Engine (`packages/MostaqlK.Engine`): OCP `Core/Languages/` dictionary
  tree (`LanguageDictionaryService`, `ILanguagePack`, `BuiltInLanguagePacks`,
  `LexicalNumericRule`, `DurationUnitScale`), universal digit/diacritic
  `TextNormalization` primitives, `/typing` three-tier
  `Core/Types/{Brands,Shapes}/`, single-origin `FieldCatalog`,
  dictionary-driven `CanonicalValueNormalizer` and `DetailSchemaRenderer` with
  zero hardcoded language strings, plus `BugfreeLayerAndGuardGate` /
  `CapabilityAndLexiconGate` mechanical parity checks (no desktop XAML/UI
  changes).

### Added

- `Core/Sources/` multi-source contracts (`SourceId`, `SourceProjectId`,
  `ISourceDescriptor`, `SourceCapabilities`, `SourceRegistry`,
  discovery/enrichment + listing/detail strategy interfaces,
  `ISettingsRepository`) and `Sources/Mostaql/` — the first vertical source
  module holding every mostaql.com fact (descriptor, fetcher, parsers,
  listing/enrichment services, `AddMostaqlSource()` DI registration).
- Versioned SQLite schema steps `PRAGMA user_version` 1→2→3
  (`Migrations/0002_add_source_identity.sql`,
  `0003_add_source_unique_keys.sql`): `source_id` + `site_project_id` on
  projects, `source_id` on owners/backlog, unique
  `(source_id, site_project_id)` and `(source_id, owner_id)`, backlog rebuilt
  keyed `(source_id, project_id)`; Mostaql's internal-id band is 0 so all
  pre-existing rows, child tables, and FTS references stay valid untouched.
  Fresh installs bootstrap at the current version directly. Verified by the new
  `tools/DbMigrationTests` harness against synthetic v1 data, a real
  757-project database copy, and the live user database on first dev8 launch.
- Per-source pipeline engine: `SourcePipeline` + `SourcePipelineFactory` +
  `SourcePipelineOrchestrator` give each registered website its own queue,
  in-flight tracker, rate budget, diff providers, poll loop, worker pool, and
  `SourcePipelineStatus` telemetry; `GlobalAppStatusService` became the
  active-source projection facade (bindings unchanged) with tray aggregates.
- Second source module `Sources/Nafezly/` (nafezly.com, تنفيذلي): thin
  `ISourceDescriptor` (band `1_000_000_000_000`, 60s/8rpm cadence, light brand
  seed, `$` suffix), fetcher with Cloudflare-429 backoff honoring
  `Retry-After`, JSON-LD-primary/label-row-fallback parsers driving the SHARED
  `Core/Parsing` engines via nafezly's own `ParseProfile`+`SelectorMap` data
  (zero engine duplication), query-facet + state vocabularies as module data,
  first contribution-seam consumer (module-local settings section), one
  `AddNafezlySource()` DI line, offline fixture test suite, and real-band
  coexistence tests in the DB harness. Black-box Phase-A audit passed on all
  requirements (`.repertoire/agents/phase-a-plan-auditor.md`).
- `BrandTokenSet` gained the four locked dark brand variants (both descriptors
  seeded; provider exposes `CurrentFor(theme)` projecting them onto the base
  field names) and the active source now persists (`mostaqlk-source` global
  key, restored at startup — absent keeps the default source). DynamicResource
  palette sweep + switching UI consume these next (B1b/B2).
- B1b palette sweep: `BrandPalette` (`UI/DesignSystem/BrandTokens/`) seeds the
  app-level DynamicResource keys (`Brand`, `BrandInk`, `BrandSoft`, `OnBrand`,
  `BrandLink`) from `CurrentFor(theme)` and mutates them in place on both
  `TokensSwapped` and `RequestedThemeChanged`, so every swept control repaints
  on a source morph or theme flip. All ~70 inline brand-family hexes across
  `UI/` + `Features/` (XAML `AppThemeBinding` pairs, static brand literals,
  sidebar/settings/accent code constants, radar discovery ring, ribbon badge,
  unread card stroke, link chip) now read the live palette; grep gate
  (`#2563EB|#60A5FA|#2386C8|#5CA8DE|#1A6DA6|#EFF6FB`) is zero under
  `UI/`+`Features/`. Mostaql light pixels are value-identical; dark-mode legacy
  drift (controls stuck on the light link blue) now follows the locked dark
  link value. `Resources/Styles` accent literals + pre-baked active icon PNGs
  remain static (surfaced follow-ups).
- Brand tokens unit: `UI/DesignSystem/BrandTokens/` (`IBrandTokenProvider` +
  `SourceBrandTokenProvider`) sourced from each descriptor's `BrandTokenSet`.
- Parent wave closing the morph's last stale seams: `ActivePipeline`
  (`Services/Pipeline/`) resolves the
  queue/tracker/limiter/poll/pool/enrichment of the CURRENTLY projected
  pipeline per call (authority: `GlobalAppStatusService.ActiveSource`, set by
  the rail's switch and startup restore), and the DI registrations moved from
  startup-snapshot singletons to live transient resolutions — so every
  per-opening view-model re-points automatically on a morph;
  `SettingsViewModel` edits the active source's namespaced preferences instead
  of a startup snapshot; startup now restores the status projection too (was
  palette-only). Tray/dispatcher singletons remain startup-captured —
  documented B5 carry-in.
- B2 source-morph rail + active-source switching: `SourceSwitchTiles`
  (`UI/PlatformComponents/AppSidebar/`) renders one tile per
  `SourceRegistry.All` entry (glyph + Arabic name straight from the descriptor,
  so a third source appears with zero code change), paints each tile in its OWN
  source brand (theme-projected from `descriptor.Brands`, no inline hex) with
  the active tile at full opacity + a `{DynamicResource Brand}` inline-start
  indicator bar and inactive tiles at the mockup's 45% opacity; a tap is pure
  projection — write `mostaqlk-source`,
  `GlobalAppStatusService.SetActiveProjection` (first caller),
  `IBrandTokenProvider.SwapTo`, then re-point — never starting/stopping a
  pipeline. `AppSidebar` hosts the tiles above the section nav and renders the
  ACTIVE source's `SourceContributionRegistry.PagesFor` entries after it
  (`SourceRailContributionProjection`, honoring `Order`/`Glyph`/`TitleAr`,
  navigating via `AppRoutes`/Shell) — a data-driven rail with no source-id
  branch, proven headlessly with a temporary dev-only fake (nafezly ships none
  yet). `ProjectFeedViewModel.SwitchSourceAsync` re-points the list to the
  chosen source through the already source-scoped repository/FTS calls (clears
  the stale rows + active search term so a mostaql query never leaks into the
  nafezly feed).
- B3 typed facet vocabulary + FilterModal + nafezly feed facts:
  `ISourceDescriptor` gained `FilterFacets` (`Core/Sources/FilterFacetSpec.cs`
  data: MultiChoice chips / Range bounds, Arabic captions, option slugs) plus
  module-side `BuildQueryFromFacets`/`ParseFacetSelection` round-trips —
  nafezly exposes `NafezlyQueryVocabulary` (specialize 7 slugs, option-less
  skills, pricing band; %2C-safe comma parsing, unknown params echoed), mostaql
  keeps its legacy suffix as a byte-identical opaque passthrough
  (harness-proven). New shared unit `FilterModal` (`UI/PlatformComponents/`)
  renders whatever the active descriptor lists (never a facet name or source
  id), pre-fills from stored `QueryParams`, and Applies through the same single
  mutation path Settings uses (`ISettingsRepository.Set` →
  `IPollService.QueryParams`); the desktop feed grows a "الفلاتر" header button
  - active-query binding + "تعديل" opener, all presence-by-data
  (`HasFilterFacets` — mostaql shows none). Feed cards now carry the scraped
  state text verbatim (`حالة المشروع`, hidden when the source has none) and
  prefer the site's own relative-time text. ParserTests +51 checks (facet
  vocabulary vs capture-manifest §3, both-source round-trips, mostaql
  passthrough byte-identity; gates 297/0, DbMigration all-passed).
- B4 schema-driven details + capability gating + contributed settings +
  executor persistence: the details page now composes its meta card from
  `descriptor.SchemaMap` (section + order) via the MAUI-free
  `DetailSchemaRenderer` (`Features/Projects/ViewModels/`) — a null field is
  omitted (never an empty "—"), the executor group renders only when
  `Capabilities.HasExecutorInfo` AND a name is present, and a `$` currency
  figure is flagged for `FlowDirection=LeftToRight` isolation
  (`BoolToFlowDirectionConverter`, Arabic `ر.س` stays RTL).
  `ProjectDetails.ExecutorName` is threaded end-to-end: additive migration
  `Migrations/0004_add_executor.sql`
  (`ALTER TABLE projects ADD COLUMN executor_name TEXT`, user_version 3→4
  stepwise, FTS untouched) wired into the connection-factory chain +
  fresh-install schema, Dapper `RowMaps` DTO/mapper, repository UPSERT +
  readers, and the nafezly detail parser lifts `منفذ المشروع` from the
  anonymous HTML (name only; rating/success-count/profile-url are app-gated →
  null, Mostaql stays null). Settings renders the ACTIVE source's
  `SourceContributionRegistry.SettingsSectionsFor` after the descriptor rows
  through one generic `ISourceSettingsSectionViewModel` template (nafezly's
  enrichment-retry toggle persists per-source via `ISettingsRepository`;
  session row is descriptor-driven). A `Failed` enrichment row shows a retry
  button that re-enqueues the composite id on the `ActivePipeline` queue.
  ParserTests +17 checks (executor extraction + schema-renderer
  ordering/gating/money) and DbMigrationTests gained a v3→v4 upgrade (data
  preserved, idempotent re-run) + fresh-v4-column check; contract
  §1/§4/§7/§9/§10 UI rows flipped honestly (Windows on-device rendering
  pending).
- B5 Part A — notification + session hardening (plan's last code wave): (1)

  **§6 toast source resolution tightened** — both toast senders
  (`WinAppSdkVariation.BuildIndividualToast`,
  `WinRtVariation.BuildIndividualToastXml`) now ALWAYS stamp a `sourceId`
  argument on individual project toasts (default source included), and both
  activation handlers (`ToastActivator.OnActivated`,
  `WinAppSdkVariation.OnNotificationInvoked`) resolve the project's own source
  from it and **ignore the click with an `InteractionLogger`
  "Ignored-MissingSourceId" mark when it is missing/unparsable** instead of
  silently defaulting (which would open a same-numbered project on the wrong
  source); external pre-v3 deep links keep the documented route-level default
  (AppRoutes/ProjectDetailsPage untouched), grouped toasts unaffected. (2)

  #### Per-source `CookieStore` via `ICookieStoreProvider`

  (`Services/CookieStoreProvider.cs`, mirroring `ICookieJarProvider`) — one
  store per descriptor, each bound to its own `CookieSecretKey`/legacy key/jar;
  the Settings cookie card + placeholders now follow the ACTIVE source, startup
  runs `InitializeAllAsync`, and a latent DI last-wins bug (the single
  `CookieStore` was silently nafezly-bound, so a mostaql-active upload wrote
  `cookie_nafezly`) is fixed while **Mostaql behavior stays identical** (same
  `cookie_mostaql` key, `mostaql_cookie` legacy migration, jar, file paths).
  (3) **Tray live handles** — `TrayIconService` injects `ActivePipeline` and
  reads `.Poll`/`.Queue` per use (pause/resume/check-now + backlog act on the
  active source after a morph) instead of capturing them at construction;
  `NotificationDispatcher` was already live (holds only
  `GlobalAppStatusService`). (4) **Mobile morph deferred on evidence** — no
  mobile source rail/tiles exist in `design/postmvp/v3-multisource/`
  (desktop-only) or `design/postmvp/mobile/`, so no mobile UI was invented;
  recorded in contract §10. Grep gates (source literals in shared, inline brand
  hexes) zero; ParserTests 297/0, DbMigrationTests all-passed; contract
  §2/§5/§6/§10 rows + UNITS (`CookieStore`, `ICookieStoreProvider`,
  `TrayIconService`, `ToastActivator`) updated. Windows on-device smoke + §6
  "morph-first activation" (theme-switch before cross-source toast navigation)
  left as follow-ups.
- W1 v3 shell — `SourceRail` unit (`UI/PlatformComponents/SourceRail/`): 64px
  icon-only rail replacing the 256px `AppSidebar` on the projects page, 1:1
  with `projects.html` (`RailWidths` single token now drives rail + splitter
  clamp — old `sidebarWidth = 256` deleted): 40px brand mark · per-source 44×44
  brand tiles (`SourceSwitchTiles` relocated, new `IconOnly` rail form,
  switching still the `SourceMorph.Apply` triple only, no animation) · 4
  section buttons + `PagesFor` contributed entries (transparent-Button hit
  targets keep every `Sidebar_*` AutomationId UIA-reachable;
  `Sidebar_NotificationsButton` restored) · bell w/ live unread pill + moon
  theme button. Columns re-mirrored rail|feed|splitter|panel (`DragSign`
  flipped). `AppSidebar` stays on Settings/About/Details until their waves
  (mixed shell by plan). Deliberate migration: today-stat leaves the shell for
  the feed header wave (`Sidebar_StatValueLabel` still on Settings/About).
  Contract §6 rows flipped REAL (morph-first activation dev21; per-source
  unread dev19). Gates: Windows 0 new warnings, android 0/0 (JDK17 override —
  machine JAVA_HOME=22 hits pre-existing XA0030), ParserTests 297/0,
  DbMigration all-passed; UNITS `SourceRail`+`RailWidths` rows. Report
  `.repertoire/agents/source-rail-implementer.md`.
- W4 details page restyle to `project-details.html` — continuous full-page
  surface (two-column grid + floating Border cards → flat in-flow sections,
  hairline dividers), header = scraped title + source chip (BrandSoft/BrandInk)
  - kept enrichment badge + `· اكتُشف` line + round back control
  (`Details_BackButton` preserved) + descriptor-driven `SourceLinkButton` CTA;
  5-fact DECISION STRIP (الميزانية accent-green LTR-isolated via currency data
  · مدة التسليم · العروض المقدمة · الحالة · نُشر; per-fact data-driven
  omission, no dashes); الوصف 2-line clamp + عرض المزيد toggle (appears only
  when actually clamped); executor block stays schema/capability-gated;
  dedicated owner card (brand-avatar initials, sub-line + stat cells from
  scraped data only — no fabricated verified check); footer actions نسخ رابط
  المشروع (Clipboard) + تحديد كمقروء والعودة (mark-read → feed). All 8
  `Details_*` AutomationIds preserved; mobile layout untouched (still full
  `MetaSections`). Deviations reported not improvised: copy/eye-slash glyphs
  lack pre-baked PNG art and AppIcon artwork was another agent's boundary →
  text-only buttons (icon pass queued for the convergence loop). Gates: Windows
  0/0 ×3, ParserTests 297/0; android blocked machine-wide by pre-existing
  XA0030 JDK21 gap (files platform-neutral). Report
  `.repertoire/agents/details-visual-implementer.md`.
- W5 settings restyle to `settings.html` — continuous `.set-row` page
  (label+hint / value+inline-edit | pill toggle, hairline dividers; local keyed
  styles over existing AppEntry/AppToggle/AppButton/LastScanStatus units, no
  new component) replacing floating cards; row vocabulary fully DATA-DRIVEN:
  session row gated by `NeedsSessionForFullEnrichment`, supervised-types by
  `HasSupervisedFlag` (honestly absent today), currency row only for
  non-default suffix, archive via `CountTrackedAsync`, last-scan via
  `GlobalStatus`; new prefs `settings_remember_last_source` (global, default ON
  — startup-restore consumption is the parent's follow-up in App.xaml.cs) +
  per-source `settings_enable_source_notifications` (dispatch-side gating
  follow-up); TEST-DRIFT FIXED: the six asserted ids now exist as realized
  controls (`Settings_PollIntervalInput`, `Settings_RequestsPerMinuteInput`,
  `Settings_GroupingModePicker`, `Settings_GroupingThresholdInput`,
  `Settings_DarkModeToggle`, `Settings_SaveButton` — the old file used `*Entry`
  names tests could never find); unasserted extras (query-params,
  include-assets, parallel-enrichment, close-behavior, MVP banners) dropped per
  mockup, VM persistence semantics untouched; header switcher deliberately NOT
  bound to the mid-flight SourceSwitchTiles relocation — placeholder comment
  marks the parent's SourceRail wiring. Gates: Windows 0/0, android 0/0 (JDK17
  override), ParserTests 297/0, DB all-passed, grep clean. Report
  `.repertoire/agents/settings-visual-implementer.md`.
- W6 morph transition (interim class, radial upgrade queued): new unit
  `SourceMorphTransition` — rail tile taps + theme button now route the
  UNCHANGED `SourceMorph.Apply`/dark-mode mutation through a presentation
  wrapper: Windows = render-thread compositor OPACITY cross-dissolve (one
  finite `Visual.StartAnimation("Opacity")`, ease-in-out, 500ms source / 400ms
  theme per steering §4.3 — brief's 450 was only the CSS var default), the
  animation-safety rule-3 sanctioned stand-in (zero transform allocation, zero
  per-frame managed loops; single bounded finalizer timer); reduced-motion
  (MotionPreferences incl. tray ambient) or non-Windows = instant; re-entrancy
  fast-finish keeps newest intent. Radial circular reveal + orbit ring deferred
  mid-wave pending MainWindowPage host — being replaced by a dedicated radial
  agent next (clip-ring radius IS render-thread-animatable via
  CompositionObject properties; deferral rationale contested). Smoke +
  long-idle heartbeat remain owner items (bin exe was lock-held by concurrent
  runs). Gates: build 0/0 (alt output path), ParserTests 297/0, DB all-passed,
  animation grep gate clean; UNITS row added. Report
  `.repertoire/agents/morph-transition-implementer.md`.
- Mount/demount settle (design's `card-settle`): new unit `ContentSettle` —
  after a source/theme morph (and on first page open) the feed's realized cards
  LAND with the mockup treatment: 8px rise → rest, 340ms
  `cubic-bezier(.22,.61,.36,1)`, 50ms stagger (total ≤600ms, cap by
  realized-window), TRANSFORM-ONLY per the design's snapshot-freeze rationale.
  Windows mechanism = one finite render-thread `Visual.Offset`
  `Vector3KeyFrameAnimation` per realized card via
  `ListViewBase.ContainerFromIndex` — animation-safety rule 3's "single reused
  transform via the existing mapping", zero banned APIs (grep gate; banned
  names appear only in doc comments), zero timers; re-entrancy fast-finish
  reverts prior visuals to base offset (never a stuck 8px);
  reduced-motion/ambient-hidden/non-Windows = instant. SDK ground-truth
  captured: WindowsAppSDK 1.7 has NO `Visual.Translation` (animatable position
  is `Offset`) and no `AnimationController.Completed` projection. Public entry
  `ContentSettle.RunForActiveFeed()` is the handoff the radial reveal will call
  post-wavefront (last-pass-wins makes double-invocation safe);
  details/settings adoption path documented. Feed host files ALSO carry the
  harness agent's in-progress `--parity-state=filters-open` hooks (shared-file
  ride-along, will be finalized in the harness commit); UNITS ContentSettle row
  lands with the morph commit. Gates: Windows 0/0 + isolated-output recompile
  proof, ParserTests 297/0, DB all-passed; manual desktop settle confirmation +
  long-idle heartbeat = owner items. Report
  `.repertoire/agents/mount-settle-implementer.md`.
- TRUE circular reveal + orbit ring shipped (radial wave; dev25's "radius not
  render-thread-animatable" claim DISPROVED —
  `CompositionEllipseGeometry.Radius` is a Vector2 d-property,
  keyframe-animatable via `StartAnimation("Radius")` in WinAppSDK 1.7).
  `SourceMorphTransition.Windows.cs` rewritten: double-buffered pattern = old
  frame captured once via WinUI `RenderTargetBitmap`, inserted pixel-aligned
  BELOW the live surface through a runtime-resolved window-content overlay
  (zero MainWindowPage/App.xaml.cs edits); live visual gets
  `CompositionGeometricClip` grown 2%→farthest-corner around the tile's
  per-invocation raw-pixel center (DPI-safe); compositor `ShapeVisual` orbit
  ring = 3px brand sprite-stroke + 10px 45%-alpha glow on the SAME Radius
  channel, opacity fade over final 25% — the ring rides the wavefront exactly
  like the mockup. Degrade ladder: capture/host failure → dev25 opacity
  dissolve → instant. Idempotent `Finish()` restores Clip=null + disposes all
  composition objects on the UI thread; re-entrancy fast-finish applies
  superseded mutation synchronously so newest-old-frame pairing stays correct.
  `Run(...)` API unchanged — rail wiring compiles untouched. Mid-reveal
  screenshot evidence (3 morphs, per-frame timestamps) stashed for the owner
  per request (not committed). UNITS row corrected + the deferred dev26
  `ContentSettle` row lands with this commit. Gates: Windows 0/0 (+2
  pre-existing baseline CS8604), ParserTests 297/0, DB all-passed. Owner items:
  live feel pass, 150% DPI eyeball, long-idle heartbeat (rule 4). Report
  `.repertoire/agents/radial-reveal-implementer.md`.
- Harness app-side machinery (parity wave; scripts/images per owner request
  live in git stash `owner-parity-assets-2026-10-22`, not committed):
  `Services/ParityLaunchFlags.cs` centralizes `--skip-onboarding`,
  `--parity-state=panel-collapsed|filters-open`, `--source-id=` startup pin
  parsing; `App.xaml.cs` applies them (panel state via layout hook, onboarding
  latch override); `DesignDataSeeder` `--seed-design-data=v3` mode seeds BOTH
  sources with mockup-literal Arabic content through the real repositories
  (idempotent, purgeable by `=off`, fixed details targets mostaql 1300101 /
  nafezly 990000001, today/counts matching the mockup, synthetic 99xxxxxxx
  nafezly band proven collision-safe); `ProjectFeedViewModel` honors startup
  source pin. Proven end-to-end by the harness's 14/14 non-blank baseline run
  (mean 52.92% pre-convergence). Gates re-run green on the committed union.

### Added (frame-decoupling wave 1 — dev29)

- **`SourceFeedStore`** (`Services/`) — the doctrine made real: *render loop
  reads memory only; the DB feeds memory.* Immutable per-source `FeedSnapshot`
  (volatile pointer, build-next-then-swap, lock-free `Peek`), rows ALWAYS exist
  via `FeedRowState` (Provisional skeleton shell published synchronously on
  cold ⇒ UI never blank; Confirmed; Stale dim on refine-start;
  Broken-with-retry on failure — prior rows retained dimmed, never dropped),
  monotonic `Generation` + per-pass linked CTS so superseded queries are
  cancelled AND late results dropped at the apply guard, 60ms quiet-window
  burst coalescing (one query pass + one batched apply), warm-peer prefetch
  (other sources refreshed lowest-priority after interactive applies, 30s TTL,
  cancelled on supersession), `ISourceFeedDataProvider` seam keeping the unit
  Dapper/MAUI-free, `ApplyOptimisticRead` same-generation overlay (no unread
  flicker on racing refine). `ProjectFeedViewModel` demoted to pure RENDERER:
  repaints only from `SnapshotUpdated` (generation-checked), `Projects.Clear()`
  on switch GONE (diff-apply reuse-by-id), the rail/projection DOUBLE-TRIGGER
  race replaced by one synchronous idempotent `SwitchSource` (headless-proven:
  3 burst refreshes → 1 query pass; superseded pass never paints).
  `ProjectDetailsViewModel` never spinner-blocks: shell painted synchronously
  from in-store summary → refine or Broken + `RetryLoadCommand`, navigation
  never gated on DB; footer mark-read optimistic+deferred.
  `ProjectCardViewModel` gained the row-state surface
  (`RowState/IsProvisional/IsStale/IsBroken/BrokenMessage/RetryCommand`) for W3
  to template visuals against. **`DeferredPreferences`** (`Core/Platform/`):
  ordered last-wins fire-and-forget prefs queue + `FlushAsync` (Settings Save
  awaits; app-teardown call = click-path wave); 13 SettingsViewModel writes +
  filter-apply persist through it; reads stay sync (cached dict). Settle
  re-timed: trigger = `BatchApplied` paint-complete frame (not data-await),
  forced `UpdateLayout()` replaced by `ContainerContentChanging`-driven
  realization, guardrails intact. LIMIT audit: FTS `SearchAsync` was UNBOUNDED
  — now hard `MaxSearchResults=50` clamp + ct; GetRecent verified bounded.
  ParserTests **333/0 (+36 store doctrine checks: coalescing,
  generation-cancel-drop, state machine, prefetch, optimistic overlay)**;
  Windows 0-new-warnings; DB all-passed; UNITS rows
  `SourceFeedStore`+`DeferredPreferences`. Report
  `.repertoire/agents/feed-store-implementer.md`.

### Added (frame-decoupling wave 2 — dev30)

- Click path ≤1 frame: `SourceMorph.ApplyOptimistic` (in-memory
  projection+palette sync, prefs persistence off-thread via ordered last-wins
  drain + bounded teardown flush) wired into rail tile + theme click through
  the unchanged `SourceMorphTransition.Run` contract; reveal now consumes a
  QUIESCED PRE-CAPTURED old frame (`_cachedFrame`, refreshed one-shot
  post-reveal/palette-change, never a standing timer) so the circular reveal
  starts in the click frame instead of awaiting a GPU capture — full degrade
  ladder intact. `PipelineRadar`'s 16ms managed `Animation.Commit`→Invalidate
  ticker REPLACED by looping compositor `RotationAngleInDegrees` key-frames
  (render-thread, StopAnimation+Dispose on park) — the last per-frame managed
  animator on the v3 surface retired. `App.xaml.cs` honors
  `SettingsKeys.RememberLastSource` (closing dev24's handoff) and teardown now
  drains BOTH deferred queues (SourceMorph + DeferredPreferences — merge-point
  resolved by parent). DEBUG-only `MOSTAQLK_DB_LATENCY` env poison (0–300ms +
  outliers before DB commands) = the doctrine's acceptance harness. Gates:
  Windows 0/0-new (parent re-verified after agent hit its turn cap mid-smoke),
  ParserTests 333/0, DB all-passed. Owner items: live feel pass, latency-spam
  smoke, radar park check, long-idle heartbeat. Report (parent-authored from
  diff survey) `.repertoire/agents/click-path-implementer.md`.

### Added (W3 feed wave — dev31)

- Projects feed restyled to `projects.html` truth: header = centered 'المشاريع'
  - cadence caption + **today-card 'أُضيفت اليوم'** top-right
  (`Sidebar_StatValueLabel` migrated here per dev22 plan) + row-2 الفلاتر
  outline button + full-width SearchInputField (descriptor-named placeholder);
  rows = continuous hairline-divided 5-band grammar (title+state-color
  enrichment badge / clamp-2 description / BrandSoft skill chips / brand-avatar
  client band + relative time / fact minis with dir-ltr $ + brand-dot unread) —
  ribbons, card borders and per-card source buttons retired; **dev29 row-state
  visuals bound**: Provisional → band-geometry-mirroring ShimmerBox skeleton,
  Stale → dimmed DataTrigger, Broken → message + إعادة المحاولة retry; footer =
  tracked·unread·mark-all | active-query·تعديل | last-scan + OUTLINE poll-pill
  (paused→green variant) wired to existing commands; pipeline panel = 252/44px
  states with source chip, »-collapse, radar/backlog/worker rows per mockup via
  existing units. FIX A (root-caused): modal state-leak was a truthy "any
  parity state" check catching the harness single-instance arg — now strict
  `ShouldOpenFiltersModal` allowlist; FIX B: FilterModal resolved colors at
  construction — now re-resolves on Open + live `RequestedThemeChanged`
  (event-lifetime clean). Ids: 20+ preserved, `ProjectCard_ExecutionLabel`
  re-placed on مدة التسليم (same data), 4 retired with test-side notes
  (tracked-count caption text now mockup copy — DataSyncTests retargeting
  logged). Gates: Windows compile 0/0-new (bin copy blocked by AV MostaqlK.exe
  quarantine — env, not code; clean via alt OutDir), Android 0 errors,
  ParserTests 333/0, DB all-passed, grep gates clean, store semantics
  untouched. Report `.repertoire/agents/feed-visual-implementer.md`.

### Fixed (dev32 — crash hunt from iteration-1 matrix)

- **Native fail-fast killed** (`0xC000027B STATUS_STOWED_EXCEPTION` 14–26s
  after every projects/details launch): dev31's continuous rows realize ~5
  ShimmerBoxes per card and EACH ran its own infinite
  `while(true) await TranslateToAsync` loop (~40 concurrent native composition
  animations) — the exact pattern the EnrichmentShimmerOverlay postmortem
  documents. `ShimmerBox` rewritten to the established single-driver pattern:
  ONE app-wide IDispatcherTimer (33ms) assigning TranslationX directly, sweeps
  only while self+ALL ancestors visible (IsVisible=false parents keep Loaded
  children ticking — the amplifier), parks under ambient suspension, static
  under reduced motion; look unchanged, no new unit (UNITS row updated).
  Lifetime probe: EXITED@26s → SURVIVED 150s; watchdog.log shows zero
  relaunches post-fix. This crash + the watchdog's FLAGLESS relaunch +
  single-instance redirect dropping
  `--theme/--default-page/--parity-state/--project-id` contaminated the entire
  iteration-1 matrix (dark states captured light, "stuck skeleton", "modal
  leak", "project not found" were all zombie-instance captures, NOT product
  bugs — each re-verified clean on a healthy instance). Also: FilterModal now
  force-closes in `MainWindowPage.OnDisappearing` (nav-seam belt), harness
  hardened (MOSTAQLK_NO_WATCHDOG=1 per launch + process-table drain in
  kill_running_app — local-only files). TRUE deterministic baseline
  established: 14/14 scored, mean **55.57%**, 0 retries/redirects. Gates:
  Windows 0/0-new, Android 0, ParserTests 333/0, DB all-passed. Report
  `.repertoire/agents/parity-defect-fixer.md`.

### Changed (dev33 — shell unification)

- Settings/Details/About Windows layouts re-hosted from the 256px AppSidebar
  onto the 64px `SourceRail` (mockups show the rail on EVERY page; the 192px
  offset was ghosting all 8 non-projects states): rail physical-left + content
  column per dev22's exact pattern, per-page `ActivePage`, nav/bell/theme
  cluster live on all pages, settings header 'إعدادات المنصة الحالية:' now
  hosts the real IconOnly source-tile switcher (dev24 placeholder wired;
  switching via the shared ApplyOptimistic path), `RefreshForActiveSource()` on
  settings VM; AppSidebar fully retired (UNITS: 'superseded everywhere,
  retained for reference'). Proven via harness: settings mostaql light
  60.79→68.92 (+8.1), dark 43.63→51.59 (+8.0), details light 58.05→60.71;
  residual = content-level (row-height rhythm, seed-data literals, panel
  content) — next wave. Gates: Windows 0/0-new, Android 0, ParserTests 333/0,
  DB all-passed, no AppSidebar refs left. Report
  `.repertoire/agents/shell-unifier.md`.

### Fixed (dev34 — shell frame overflow)

- **v3 shell content no longer overflows the window frame.** At every window
  width the 64px `SourceRail` was laid out past the window's physical-left edge
  and the feed painted clipped mid-content (reproduced at 1280/1100/900/700).
  Root cause: `MainWindowWindowsLayout`'s root grid was `Auto,Auto,*,Auto` with
  the rail as the trailing Auto column; MAUI's Grid resolves the feed star
  before Auto tracks whose cells live in a star row are measured (they defer to
  the second pass), so the star consumed the rail's width and the grid
  stretched 64px past the content area — RTL then clipped the overflow at the
  physical left. Fix: shell tracks are pinned, never Auto — the rail column is
  an absolute track from the new `RailWidths.ColumnWidth` token (single
  source), and the panel/splitter columns are absolute tracks synced live from
  the panel's `WidthRequest` (the 240ms collapse slide and splitter drag keep
  their exact motion); applied to the projects root plus the dev33-migrated
  settings/details/about roots. Verified by live UIA geometry (rail
  AutomationIds regain real rects, feed starts after the rail) and captures at
  1280 and 700.
- Lands the in-tree W-content parity polish: source-native card facts trio
  (delivery mini presence-by-data via `ShowsDeliveryFact`, proposal label
  `عدد المقترحات` / `العروض المقدمة`), details header CTA `عرض في {source}` +
  Arabic-month discovery caption, fixed details-capture discovery literal in
  the v3 seed, settings row density (32px inline / 11px block, dark surface
  `#1E293B`), feed header 36px title, pipeline panel compact stat boxes +
  252/44 tracks. Gates: Windows build 0 errors (1 pre-existing CS8604);
  1.0.4.dev34.

### Fixed (dev42 — tall rail glyphs un-clipped + ribbon chrome surface)

- **Theme-toggle moon was "half eaten" at the bottom.**
  `TintableIcon.ApplyGeometry` scaled every glyph by its viewBox WIDTH and
  forced a square `Size×HeightRequest`, but the FontAwesome marks are not all
  square — moon is 384×512, bell 448×512 — so a tall glyph rendered ~22 px
  inside an 18 px box and its bottom was clipped. Now each glyph fits the
  `Size` box preserving its true aspect (scale by the longer edge; the record
  gained a `ViewBoxHeight` defaulting to 512), so square icons are
  pixel-unchanged and the moon/bell show whole.
- The "جديد" ribbon now carries the today-counter's brushed-metal **chrome on
  its background surface** (one reused WinUI `LinearGradientBrush` painted into
  the native `BoxView`→`Border`, endpoints swept by the existing shared gated
  33 ms ticker, `ChromeValueLabel` contract; parks on
  reduced-motion/hidden/inactive, zero per-frame allocation), replacing the
  retired light-band opacity pulse. Windows-only via a
  `NewRibbonBadge.Windows.cs` partial; other platforms keep the flat brand
  fill.
- Gates: Windows build 0 warnings / 0 errors; live-verified the un-clipped moon
  on the running app. 1.0.4.dev42.

### Added (dev41 — real source icons on the tiles)

- Mostaql and Nafezly now ship real brand marks instead of the single-letter
  tiles. New assets `Resources/Images/icon_mostaql.svg` (white ring) +
  `icon_nafezly.svg` (white dot + open ring), converted from the owner-supplied
  art to **fill-only geometry** (stroked arcs → annulus/annular-sector paths)
  so the MAUI Resizetizer bakes them faithfully; the baked PNGs were
  pixel-verified (mostaql center-row alpha transitions 4 + 21.2% coverage =
  true transparent-hole donut; nafezly dot+arc present; both corners
  transparent).
- Per the owner note the **decorative square background was stripped** from the
  shipped SVGs: the brand square stays painted live from `descriptor.Brands`
  (`ResolveOwnBrandFill` / settings `DynamicResource Brand`), so the icons keep
  following theme flips and source morphs. The c2pa provenance blob in the
  source files was dropped too.
- Wiring stays source-blind (contract §1 hard rule):
  `ISourceDescriptor.RailIconImageName` (default `null` — existing mocks/test
  descriptors untouched) with each module naming its own art; new unit
  `SourceGlyphImage` resolves it to the baked raster via the AppIcon
  absolute-path `FromFile` convention and returns null → letter `RailGlyph`
  fallback (never a blank tile); `SourceSwitchTiles` renders `Image` in the
  44px square,
  `SettingsViewModel.ActiveSourceGlyphImage`/`ShowsSourceGlyphLetter` drive the
  20px settings header tile. Contract §member list updated; UNITS
  `SourceGlyphImage` row + `SourceSwitchTiles` mechanism text.
- Gates: Windows compile 0 warnings/errors (bin copy still lock-blocked by the
  live app — env, not code); ParserTests **337/337** (+2 icon-name identity
  checks). 1.0.4.dev41.

### Fixed (dev40 — CS8604 retired + IDE0040 interface-modifier lint)

- **The long-standing baseline CS8604 is gone**
  (`WinAppSdkVariation.Windows.cs:80`): the `SourceMorph.Apply` arguments
  dereferenced the nullable `IPlatformApplication.Current?.Services` without
  `?.`; the three `GetService` calls now use `services?.` — null services
  yields null args, which `SourceMorph.Apply` already tolerates (mirrors the
  sibling `services?.` reads in the same handler; ToastActivator's equivalent
  was already guarded by an early `services is null` return).
- Repo-wide `EnforceCodeStyleInBuild` lint pass surfaced 11 pre-existing
  IDE0040s (editorconfig
  `dotnet_style_require_accessibility_modifiers = always`): interface members
  in `Core/Sources/ISourceSettingsSectionViewModel.cs` (7) and
  `Services/SourceFeedStore.cs`'s `ISourceFeedDataProvider` (4) now carry the
  explicit `public` the codebase's other interfaces (`IToastVariation`) already
  use.
- Gates: Windows build 0 warnings / 0 errors (full compile with
  `EnforceCodeStyleInBuild=true`; alt OutDir — bin copy stayed blocked by the
  live MostaqlK.exe instances, env not code);
  `dotnet format whitespace --verify-no-changes` clean over
  `Infrastructure/Notifications`. 1.0.4.dev40.

### Fixed (dev39 — card cursor + "جديد" ribbon restored + mark-all-read counter)

- Project cards show the hand cursor: the row root's WinUI `ProtectedCursor` is
  set ONCE declaratively (`ProjectCardWindowsLayout.Windows.cs`, same
  reflection seam as `PressableEffect`/`SplitterHandle`) instead of per
  pointer-enter/exit — enter/exit-driven cursors go stale when the events
  unbalance (minimize/restore). `PressableEffect`'s own cursor moved to the
  same declarative attach, so every pressable keeps its hand cursor across
  window state changes.
- The "جديد" corner ribbon is RESTORED on unread feed rows (dev31 retired it
  with the floating-card design; owner asked for it back). Re-anchored to the
  row's inline-start (physical-right in RTL) top corner fully INSIDE the card —
  the full-bleed v3 rows made the old corner-wrapping offsets read as a ribbon
  on the window frame. Its shimmer loop was rewritten from the
  `TranslateToAsync` sweep (banned by animation-safety) to a light-band OPACITY
  pulse on one shared, gated 33 ms ticker (park on
  reduced-motion/ambient/invisible-ancestor/inactive, zero per-frame
  allocations); deactivation cross-fades the ribbon out instead of cutting.
- "تحديد الكل كمقروء" fixed end-to-end. (1) Clickability: the footer action was
  a `Label` + `TapGestureRecognizer` that stopped receiving pointer clicks; it
  is now a real chrome-stripped `Button` bound to `MarkAllReadCommand` (+
  `PressableEffect` hand cursor). (2) The frozen counter: `card.MarkAsRead()`
  mutates the very `ProjectSummary` instance the snapshot's `FeedItem`
  references, so calling `SourceFeedStore.ApplyOptimisticRead` AFTER the flip
  made the store see an already-read row — `Counts.Unread` never decremented
  and the next batch repainted the stale footer count. Both `MarkAllRead` and
  `SelectProjectAsync` now overlay FIRST, then mutate. Verified live: mark-all
  flips every card (wash/dot/ribbon cross-fade) and the footer lands on "0 غير
  مقروء" and stays; DB `SUM(is_unread)` reaches 0 for both sources.
- Gates: Windows build 0 errors (pre-existing CS8604 only); live captures
  `tools/temp/projects/final_1_before/2_after/3_stability.png` (ribbon at card
  corner → all-read + counter 0, stable past the poll pass); cursor probe via
  `GetCursorInfo` returns the system HAND over rows. 1.0.4.dev39.

### Fixed (dev38 — nafezly owner meta/country)

- The nafezly listing parser now reads the poster's country from the owner
  block (the non-image `a[data-profile-role=owner]` name anchor plus the
  `fa-map-marker-alt` country span under it) and persists it as the new
  `ProjectSummary.ClientMeta`; the feed card sub-line shows the scraped value
  ("مصر") instead of the descriptor fallback/dash. Capture evidence:
  `.capture/dom/nafezly.com_projects.html` (owner card "Lily Mohamed / مصر");
  fixture `listing-page1.html` owner "Nasser Alanzi / السعودية".
- Schema v4→v5: additive nullable `projects.client_meta`
  (`Migrations/0005_add_client_meta.sql`, fresh schema updated), threaded
  through the summary insert, recent/FTS reads, RowMaps and the feed-store
  clone; the design seeder now passes each mockup card's owner meta. Existing
  rows keep NULL (store-and-forget) — only new discoveries gain the country.
- Gates: ParserTests **335/335** (two new checks: owner name + country);
  DbMigrationTests all passed (v4→v5 upgrade, idempotent re-run, fresh v5
  schema); Windows build 0 errors.

### Fixed (dev37 — details page section width + source swap)

- The details page's first content section (the decision strip) is now a
  full-width five-column `Grid` (`ColumnDefinitions="*,*,*,*,*"`,
  `ColumnSpacing=24`, 32/24 padding) with each fact bound to its own `Column`
  index. The previous fixed-width/negative-margin row (and an interim flex row)
  measured wider than the content column and spilled the strip under the
  SourceRail; the Grid measures to the page width, so the strip, section text
  and dividers all respect the rail. Captured against `project-details.html` at
  1280x800.
- A details page is source-specific: the Details rail now raises
  `SourceChanged` and navigates back to the projects feed 650 ms after the
  source-morph reveal lands (tearing the page down mid-reveal reproduced the
  native `0xC000027B` fail-fast). The feed view-model re-points through its
  `ActiveSource` subscription, so the platform swap lands on the projects page
  instead of leaving the old platform's project on screen.
- Residual: synthetic UIA invocation of a rail source tile can still trip the
  native fail-fast path (the watchdog recovered in automation); a real pointer
  tap is the verified path. Remaining details deltas surfaced (not yet
  changed): the header CTA is the shared ghost `SourceLinkButton` while the
  mockup uses a solid brand button; section heads are content-inline rather
  than the mockup's sticky full-width `.section-head` bands; executor/owner
  stat blocks render only what the scraped data provides.

### Changed (dev36 — settings page field anatomy)

- Settings rows now follow `settings.html`'s field anatomy with the real
  configurations kept: scalar values render as the mockup's bold ink-1 value
  plus a `تغيير` link that focuses the inline editor (the AppEntry stays the
  always-realized testable control, styled chrome-less like the value),
  values/units are grouped at the row end, and labels/hints use the mockup's
  13/11 typography (SetLabel/SetHint/SetValue/SetUnit/SetEditor).
- `LastScanStatus` gained `ShowLabel` (settings shows the bare "منذ …" because
  the row already names آخر فحص) and `LabelFontFamily` (the settings value uses
  the bold face); section headers use the mockup's plug (`Plug`, new
  `icon_plug.svg`) and sliders glyphs, a real bottom hairline, the 18px head
  rhythm and 9px group lead-in; the contributed section header aligns to the
  32px row inset.
- `AppEntry` on Windows now also zeroes the native TextBox padding, so inline
  values hug their units; `AppToggle` on Windows clears the WinUI
  `ToggleSwitch` On/Off content and min width, which had reserved a ~154px
  label column and pushed every track ~115px inward from the row end — switches
  now sit on the row edge like the mockup.
- Gates: Windows build 0 errors (pre-existing CS8604 only); settings page
  captured against `settings.html` at the same 1280x800 frame.

### Fixed (dev35 — header/counter parity + notifications)

- Feed header/counter parity with `projects.html` (Nafezly/Mostaql): cadence
  caption uses the mockup's terms/format ("المسح كل N ثانية · N طلب/دقيقة") and
  stays rendered while paused, search placeholder = "بحث في مشاريع {source}
  (العنوان، الوصف، المهارات، الميزانية...)", poll pill = "إيقاف الفحص"/"استئناف
  الفحص"; the header band measures 105px with the hairline on its true bottom
  edge and the title/caption glyph rows on the mockup's y positions.
- Search + filters: mockup `fa-sliders` glyph (new `Sliders` AppIcon +
  `icon_sliders.svg`), ink-2 text/icon, 42px controls; `AppEntry` strips the
  native WinUI TextBox border/background/focused rule so the rounded search box
  renders ONE border (the dark-mode double-border is gone).
- Today counter: new `ChromeValueLabel` unit paints the mockup's brushed-metal
  gradient into the glyphs (brand ink + 35%-ink/65%-white specular) and sweeps
  it from ONE shared gated 33ms dispatcher ticker — parks static under reduced
  motion / tray-ambient / effective invisibility, with no
  Storyboard/`TranslateTo*`/RenderTransform and no per-frame object creation
  (animation-safety rules 1–3); card gains the 165deg surface gradient, 1px
  shadow, 30px/leading-none value and the mockup's content rhythm.
  `MotionPreferences` now caches the OS `UISettings` reduced-motion lookup (2s)
  because the per-tick `new UISettings()` was itself native garbage in the
  animation hot path.
- Project rows: unread wash = the mockup's `color-mix(brand 6%, surface)` (was
  a full BrandSoft fill); hover layer = surface-2 for read rows / 9% brand mix
  for unread rows (`.project-card:hover`).
- Notifications: the flyout opens next to the bell at the bottom-left (was
  top-left over the feed); history is written when a notification is queued
  (not only on toast-group flush), so the badge and the source-scoped list
  populate in lockstep; the bell badge counts the active source's unread inbox
  rows (the app-wide counter previously promised items the source-scoped list
  could not show); rows are square with a visible hover base.
  `chrome-sheen-implementer` report:
  `.repertoire/agents/chrome-sheen-implementer.md`.
- Gates: Windows build 0 errors (pre-existing CS8604 only); UIA/capture proof
  for the bell (bottom-left position, populated list) and the target regions
  (regional SSIM: today_card 0.86, search_row 0.86, filters_button 0.80,
  search_box 0.81); long-idle heartbeat `finalizePending` audit remains the
  owner-side release gate for the new animation.

### Changed (1)

-- Nafezly stress audit (80 unique listing projects + 3 state-covering details
from fixtures; live scraping beyond that is owner-side per the Cloudflare
precondition): inference engine measured at 0% tier usage (no tuning hotspot;
structural+JSON-LD+icon resolution carries everything at confidence 1.0) — full
JSON dumps, tier histogram and anomaly sweep in
`.repertoire/agents/nafezly-stress-auditor.md`. Fixes from it: pagination hrefs
are now HTML-entity-decoded (next/prev URLs had `&amp;amp;` leaks); the
temporary `LastProvenance` static is removed in favor of the authoritative
`ProjectDetails.FieldProvenance`. Surfaced open (not silently fixed): listing
`ClientName`/country present in DOM but unparsed — candidate follow-up; `مغلق`
stays unobserved-but-verbatim.
 Final-wave closures (parent): notification inbox is source-scoped to the
 active projection (rows re-filter on morph);
 `NafezlyDetailParser.LastProvenance` diagnostic exposes per-field resolution
 tier/confidence for stress auditing; per-source session-store provider wired
 through startup `InitializeAllAsync`; audit bookkeeping (contract §11 version
 text, `ActivePipeline` UNITS row, stale brand comment).

- Composite `SourceProjectId` identity threaded through repositories, discovery
  queue, in-flight tracker, diff engine, workers, backlog, notifications,
  routes (`ProjectDetails?sourceId=&projectId=`, absent `sourceId` = default
  source so old deep links keep working), and toast activation arguments.
- SQLite repositories now map rows through Dapper + explicit database-shape
  DTOs (`Infrastructure/Database/RowMaps.cs`) instead of hand-written ordinal
  reader loops; SQL statements, write paths, error shapes and mapping defaults
  are byte-preserved (verified against a read-only replay of the live
  database).
- Web-parsing logic generalized into shared source-blind engines
  (`Core/Parsing/`: `HtmlStructureEngine`, `FieldInferenceEngine`,
  `ParseProfile`, `SelectorMap`); the Mostaql parsers are thinned to per-source
  data plus call order so a second site reuses the same engines with its own
  profile instead of duplicated code (135 golden-parser tests unchanged). Added
  source-contribution seam contracts (`ISourcePageContribution`,
  `ISourceSettingsSectionContribution`, `SourceContributionRegistry`) so a
  source can grow its own pages/settings without the shared UI branching on it.
- FTS search is source-scoped: `FtsQueryService.SearchAsync(source, query)`
  filters by `source_id` and resolves full composite identity (`Source` + site
  id) like every other reader, replacing the historical
  raw-internal-id/no-source row shape.
- Shared code de-coupled from mostaql.com: error texts take the site name from
  the descriptor; link chip renamed `MostaqlLinkButton` → `SourceLinkButton`
  (descriptor-driven label + brand palette); toast button copy resolves the
  source display name; `BudgetFormatter` takes the source's currency suffix;
  card/details view-models build fallback URLs via
  `descriptor.BuildProjectUrl`; owner fallback meta comes from the descriptor;
  settings namespaced per source with legacy flat-key read-through (lazy
  migration, no data-loss step); per-source cookie store/jar with real Netscape
  domain-column filtering and seamless rewrite of the legacy secret row;
  `HttpClient` headers built from descriptor-supplied policy values; the site's
  session-cookie name is a descriptor fact (`SessionCookieName`).

### Added (dev43 — canary channel)

- Two-channel build support: `main` ships stable (`v1.0.4`) and `canary` ships
  prerelease builds (`v1.0.4.devN-canary`). CI derives the channel from the
  branch and passes `-p:Channel=canary`, which stamps `CHANNEL_CANARY` and
  appends `.Canary` to every persistent identity.
- `ChannelIdentity` (`Core/Platform/ChannelIdentity.cs`) as the single source
  for the app-data root (`%LocalAppData%\MostaqlK.Canary`), named kernel
  objects (singleton/wake/watchdog mutexes, AppInstance key), AUMID, toast COM
  CLSID, HKCU Run value and tray temp directory, so stable and canary binaries
  can run side by side with total isolation.
- Canary-only toast activation CLSID and Start Menu shortcut
  (`MostaqlK.Canary.lnk`), and a `.Canary` badge on the splash, tray tooltip,
  sidebar and About version labels.

### Changed (dev43 — canary channel)

- Stable release tags and artifacts now use clean SemVer (`v1.0.4`) instead of
  exposing the internal `devN` counter; the dev counter and `-canary` suffix
  are canary-channel only.
- Release scripts accept `-Channel`; the canary channel skips the
  `tools/reset*.ps1` scripts because they target the stable data root.
- Bundle-extraction guard relaunches a process that landed in the other
  channel's `bundle-cache` (the single-file apphost extracts before managed
  code runs, using a user-scoped env var both channels share).

### Added (dev44 — layered isolability, settings plugin step 0)

- `Core/Layers/`: typed layer keys (`LayerAxis`/`LayerCoordinate`/`LayerKey`),
  explicit `LayerRegistration<T>` cells, and `LayerResolver` implementing the
  resolution rules — most-coordinates-matches wins, equal-specificity
  collisions throw `AmbiguousLayerException` (never resolved by registration
  order), duplicate cells and missing bases fail at startup.
  Base/single-axis/tie-breaker layers plus the ascending-specificity merge
  chain are proven by 9 new ParserTests checks.
- `tools/coexistence-smoke.ps1`: publishes both channels from one tree,
  launches them together, and asserts both singleton mutexes, both data roots,
  and zero crash logs — the manual side-by-side proof is now a repeatable gate.
- Identity-literals lint (`TestIdentityLiterals`): the brand string may appear
  as a runtime literal only inside `ChannelIdentity`; process-local names
  (splash window class, thread names) now derive from it, with a documented
  allowlist for the shared `MostaqlK.exe` fallback and the mobile keystore
  alias.

### Changed (dev44 — layered isolability, settings plugin step 0)

- The channel axis moved from `#if CHANNEL_CANARY` branches to per-variant
  files (`ChannelIdentity.Stable.cs` / `ChannelIdentity.Canary.cs`) selected by
  the `-p:Channel` build property — one axis per filename, and a channel's
  layer files never compile into the other channel's binary.
- Window/onboarding shell titles are channel-derived, so a canary window no
  longer labels itself like a stable install.

### Added (dev45 — settings plugin step 2: descriptor contract + catalog)

- `Core/Sources/SettingsDescriptor.cs`: the self-describing settings row —
  shape (14-value closed enum matching the settings-shapes gallery), scope,
  Arabic label/hint/placeholder/unit, min/max/step, options, validation kind +
  error template, literal-or-descriptor-fact defaults, per-platform
  AutomationIds, visibility flag. Plus `SettingsDescriptorPatch` for
  field-level partial overrides.
- `ISourceSettingsContribution` (Adds + Overrides) on the contribution
  registry, and `SettingsCatalog.Compose` folding base → source layers through
  `Core/Layers` with same-specificity field conflicts throwing and stale-key
  overrides dropped — deleting a descriptor can never crash the next run.
- `SettingsCatalog.Builtin`: the entire current settings inventory as data,
  including the three formerly UI-less settings (safe-requests,
  parallel-enrichment, include-assets) now surfaced as rows, and every
  historical `Settings_*` / `Settings_Mobile_*` AutomationId reproduced
  exactly. 13 new ParserTests checks cover integrity, partial override, full
  replace, unknown-key tolerance and visibility flags (360/0 total).

### Added (dev46 — settings plugin step 3: the renderer + CRAFT gallery, and preference-isolation proof)

- `UI/PlatformComponents/SettingsRow/` — the settings plugin's one row renderer
  (`SettingsRow.cs` + `SettingsRow.Theme.cs`): `SetRow` switches on
  `SettingsShape` over the 14-value closed enum (`default: throw`), composing
  existing units only (`AppToggle`, `AppEntry`, `Picker`, `Slider`, chip
  buttons, bordered fields), with the mockup's row anatomy pinned in code
  (`.set-row` paddings, 92×29px hairline value box, pill chips,
  `.btn-primary`/`.btn-ghost`/`.set-edit`, `line-height: 1.5`) and its exact
  token hexes. No source id appears in the file.
- `SettingsDescriptor` grew the copy a control needs that is not the row label
  (`ActionLabelAr`, `SecondaryLabelAr`) and the tone of its secondary line
  (`HintTone`: neutral note / auto-clamp notice / saved-session success) — all
  three patch-able field-by-field like the rest, proven by a new ParserTests
  check.
- `Features/Settings/Views/SettingsShapesPage.xaml(.cs)` — permanent dev-only
  CRAFT gallery (toolbar, section heads with the mono `SettingsShape` eyebrow,
  two-column variant cards), reached only via `--default-page=settings-shapes`;
  `--parity-shape=`/`--parity-state=` isolate one section/cell exactly like the
  mockup's `?shape=`/`?state=` force script. Its fixture mirrors the mockup's
  copy cell for cell, and the "نص متجاوز جزئيًا (نفذلي)" card is real
  `SettingsCatalog.Compose` output with a label-only Nafezly override.
- SHAPE↔CRAFT parity measured with `visual-parity-testing`:
  `tools/v3_parity.py --shapes` (18 states: 4 full frames × source × theme +
  one isolated frame per shape; all 18 captured clean, none blank). Mean **raw
  1:1 80.3%**, mean **structure similarity 96.8%** (every state ≥94.6%, palette
  99.4–99.97%), alignment ±1px, up from 69.6% / 71% on the first baseline.
  Three of the six fix rounds were defects in the harness itself, which is what
  the loop is for: the mockup's `?state=default` hid every variant card;
  `design_screenshot.capture` had lost the DPR/reduced-motion parameters its
  own header documents (breaking the whole 14-state matrix, not just this
  page); and the app frame was normalized by assuming the window's last row is
  the client's last, when PrintWindow also returns the invisible resize border.
  Two were real product bugs the measurement exposed: the window was 16px
  narrower than its own "client is 1280x800" contract (`Window.Width` covers
  the frame), stretching every capture 1.3% horizontally exactly under the RTL
  text column, and the gallery painted white where the mockup paints `bg-app`
  below its content — that one alone took the isolated-shape states from 72% to
  97% structure.
- Honest limit recorded: the raw blend weights MSE-pixel at 15%, and MSE across
  two text rasterizers (DirectWrite vs Chromium) does not go below ~300 on a
  page this dense no matter how faithful the layout — the shipping settings
  page scores 69% by the same metric. Structure (glyph-noise-normalized SSIM +
  histogram + perceptual hash) is the term that answers "is the clone
  faithful"; both numbers are reported per state.

### Fixed (dev46 — per-channel preference isolation)

- `FilePreferences.Install()` no longer fails silently: it verifies
  `Preferences.Default` actually resolved to the file-backed, channel-rooted
  instance and returns the answer, appending a `preferences-backend-fallback`
  line to the channel's `crash.log` when it did not. The reflection it performs
  is the only thing standing between `Microsoft.Maui.Storage.Preferences` and
  MAUI's own store, which is keyed off the package family name rather than
  `AppPaths` — a silent fallback would have put preferences outside the channel
  root while looking like they were inside.
- `tools/coexistence-smoke.ps1` now proves isolation instead of assuming it:
  before launching, each channel's `preferences.dat` gets its own
  `parity_probe` value, and after both run the script asserts each store still
  reads its OWN probe (a shared or cross-read store ends up holding whichever
  channel wrote last) and that neither logged the fallback line. Both stores
  are restored from backup afterwards, so a smoke run never edits a developer's
  settings.
- Gate status, honestly: the isolation assertions pass (each store kept its own
  probe; no fallback line logged), but the coexistence run as a whole is RED
  and was already red at commit `d10a7cb` — verified by running the same script
  from a worktree of that commit. Both *published* layouts fast-fail in
  `Microsoft.UI.Xaml.dll` (`0xc000027b`) about 4s into a `--silent-start`
  launch, preceded by `ms-appx:///` font-resolution failures (`0x800700A1`);
  the same build output launched from `bin/Debug` runs indefinitely, and the
  18-state parity matrix ran 18 clean app sessions against it. So this is the
  publish layout, not the settings work, and it is tracked with the other
  startup-path follow-up.
- Verified end to end: stable writes
  `%LOCALAPPDATA%\MostaqlK\Settings\preferences.dat`, canary
  `%LOCALAPPDATA%\MostaqlK.Canary\Settings\preferences.dat`;
  `MigratePreviousVersionData` only ever scans siblings inside its own channel
  root; `SecretProtector`'s DPAPI entropy is channel-derived
  (`ChannelIdentity.AppName + ".v1.secret-store"`), so a canary-encrypted
  cookie cannot be opened by the stable binary and vice versa.

### Changed (dev46 — settings plugin step 3)

- `tools/v3_parity.py` grew the shapes matrix (`--shapes`, `--shape=`), reports
  raw and structure scores side by side, and normalizes the app frame from the
  OS client rect instead of assuming the window's last row is the client's
  last.

### Changed (dev47 — settings plugin step 4: the view-model reads the catalog)

- `SettingsViewModel` composes its rows from
  `SettingsCatalog.Compose(activeSource, sourceContributions)` and exposes them
  as `Groups` (section → rows), so the settings surface is a list of
  descriptors; the shipped layouts keep binding the historic properties until
  step 7 deletes them, and the row callbacks read/write THROUGH those
  properties so there is still exactly one mutation path and one live-apply
  path.
- New `Features/Settings/SettingsValidator.cs`: bounds and Arabic messages are
  evaluated off the descriptor (`IntRange`/`IntMin`/`EnumIndex`/`CookieParse`),
  replacing four hand-written range checks that each carried their own
  literals. The one rule a descriptor cannot state — the grouping threshold is
  only required when the mode consumes it — stays explicit in the view-model,
  documented as such rather than smuggled into the contract.
- The view-model's private constants (`DefaultPollIntervalSeconds`,
  `DefaultMaxRequestsPerMinute`, min/max) and its hardcoded Arabic
  grouping-mode array are gone; defaults resolve through the descriptor
  (`DefaultLiteral`/`DefaultFrom` → the source descriptor's own cadence facts)
  and the Picker's options come from `SettingsDescriptor.Options`.
- Drift the wiring exposed, all fixed in the catalog:
  `MaxConcurrentDetailFetches` claimed a ceiling of 16 that
  `WorkerPool.Reconfigure` never enforced (and defaulted 4 vs the real 2);
  `SafeRequests` was modeled as a numeric count when the limiter takes a bool;
  the grouping threshold defaulted 3 where `NotificationGrouper` uses 5;
  grouping-mode option values were `"0"/"1"/"2"` while the repository stores
  enum NAMES on every existing install, which would have rendered the picker
  empty and written a value nothing reads.
- ParserTests +11 checks (validator rules with the exact historical Arabic
  wording, unbounded-above rate, non-numeric rejection, and four
  defaults-agree-with-services assertions): **372 passed / 0 failed**. Canary
  build 0 warnings / 0 errors; settings page re-verified live on the nafezly
  source (rows, contributed section, toggles, archive count, last-scan all
  rendering as before).

### Added (dev48 — settings plugin steps 5+6: a source's rows are descriptors, and the close dialog shares one key path)

- `NafezlySettingsContribution` (`ISourceSettingsContribution`): nafezly's
  section is now four descriptors — a `SectionHeader` that carries the Arabic
  caption, the enrichment-retry toggle under the module's own key, and TWO
  mutually exclusive session read-outs gated by opposite capability flags
  (`NeedsSessionForFullEnrichment` / the new `WorksWithoutSession`). A module
  invents a section without the shared page learning any source name, and the
  section's header is data rather than a key→label map.
- `CloseBehaviorService` reads and writes through `ISettingsRepository` with
  keys that now live in `SettingsKeys` (`CloseBehaviorRemembered`,
  `CloseBehaviorAction`). It previously used
  `Microsoft.Maui.Storage.Preferences` with private constants — the same file
  in practice, but outside the one interface every other setting goes through,
  which is how the settings page came to render a row whose value a different
  code path owned. The close-behavior descriptor's option VALUES are now the
  real `CloseAction` names plus an explicit `Ask` (the cleared flag), replacing
  `"0"/"1"/"2"` indices that silently disagreed with the stored strings.
- `LayerResolver.ResolveChain` gained `requireBase`: an implementation seam
  with no base is a configuration error, but a COLLECTION seam (settings rows,
  nav items) is additive — a layer registered at coordinates the context does
  not satisfy means "not present for you", not "missing base". Found by the
  nafezly contribution composing for mostaql: it threw `MissingBaseException`
  instead of contributing nothing.
- ParserTests +5 (section header, module-local key stays out of the base layer,
  exactly one session row composes, a foreign contribution composes nothing for
  another source): **377 passed / 0 failed**. Canary build 0 warnings / 0
  errors.

### Changed (dev49 — settings plugin step 7a: the shipped settings page renders from the catalog)

- `SettingsPanelWindowsLayout.xaml` lost its hand-placed rows (532 → 218
  lines): the page is now a `BindableLayout` over `Groups`, one
  `<settingsrow:SettingsRow Row="{Binding .}" />` per descriptor. Adding a
  descriptor to the catalog adds a row on the next open; deleting one removes
  it; nafezly's contributed section arrives with its own header row.
- `SettingsRow` gained what that required, all as descriptor data: a top
  hairline whose visibility the composition decides (position, not setting),
  section bands with the descriptor's `IconName` + caption + hint, a hosted
  `LastScanStatus` for the scan-time stat, and `BareEditor` — the same numeric
  shape drawn as settings.html's bold value + `تغيير` focus link instead of
  settings-shapes.html's hairline field.
- Two id rules fixed after a UIA walk of the live page: a row's PRIMARY control
  now takes `AutomationId` verbatim (the role-suffix derivation had silently
  renamed `Settings_SaveButton` to `Settings_SaveButtonInvoke` and
  `Settings_ViewArchiveButton` to `…ButtonView`, which would have broken the UI
  tests without any build error), and a link with no command stays visible (the
  focus link was being hidden by the "hide when the command can't run" rule).
- Verified on the running app: every one of the 12 AutomationIds the UI tests
  and this wave assert resolves (0 missing), including the contributed
  `Settings_NafezlyRetryToggle`; parity against `settings.html` raw 69.9% /
  structure 90.8% / palette 99.9% — at or above the hand-written layout's
  committed baseline (69.0%).

### Changed (dev50 — settings plugin step 7b: the old section seam is gone, both platforms render descriptors)

- `SettingsPanelMobileLayout.xaml` (226 → 90 lines) renders the same `Groups`
  through `SettingsRow`; the renderer picks each platform's id from the
  descriptor (`AutomationId` on Windows, `AutomationIdMobile` elsewhere)
  because the two sets were named in different eras and no rule connects them.
- Deleted `ISourceSettingsSectionViewModel`,
  `ISourceSettingsSectionContribution`, the registry's section axis,
  `NafezlySettingsSectionViewModel` and its DI registration. Nafezly's section
  now arrives purely as four descriptors, and the shared page holds no
  view-model type, no template and no source name for it.
- Deleted 81 lines of orphaned settings view-model surface: the capability
  visibility flags, the descriptor-owned copy (cookie section title, paste
  placeholders, session state word, budget-currency text, safe-requests
  tooltip), the grouping-mode Picker bridge and `IsCookieEditorClosed` — each
  was a second home for something the catalog already states.
  `close_behavior_remembered` flipped from hidden to a real toggle row, because
  undoing a remembered close choice had nowhere to live once the dialog stopped
  being the only path.
- ParserTests 375/0 (the registry test now proves contribution isolation
  through descriptors; the visibility test asserts the remember-close row
  composes and a `Visible=false` descriptor still never does). Windows build
  0/0, android build 0/0 with the JDK-17 override, UIA walk of the live page:
  37 AutomationIds, 0 missing.

### Added (dev50 — settings plugin acceptance example, live)

- `NafezlySettingsContribution.Overrides` now carries the plan's acceptance
  example for real: nafezly patches ONLY the cookie row's `LabelAr` ("ارفع ملف
  ال cookies الخاص بك لموقع نفذلي"), while shape, validation, scope and both
  AutomationIds stay global. Proven offline (ParserTests: the override sets
  exactly one field, nafezly reads its label, mostaql keeps the shared text,
  behavior fields identical) and on the running app through a UIA text walk
  (the overridden label is present, the global one is not).
- The CRAFT gallery suppresses the new inter-row hairline inside its variant
  cards (the mockup's `.set-row:first-child { border-top: 0 }` applies to every
  card); shapes parity re-measured after the renderer changes — every isolated
  shape ≥ 93.9% structure, mean across the sampled shapes 96.3%.

### Fixed (dev51 — every PUBLISHED build died ~4s after launch: WinUI's en-US MUI folder was being deleted)

- `MostaqlK.csproj` lost its `CleanupUnwantedLocales` publish target. It
  deleted every top-level locale folder except `ar*` from the publish output to
  save space, but those folders are not only .NET satellites — they are where
  WinUI keeps its own string tables (`<lang>\Microsoft.ui.xaml.dll.mui`). With
  the `en-US` fallback gone, `Microsoft.ui.xaml.dll` throws `E_NOINTERFACE` on
  the UI thread during the first layout pass (`WinUI.UnhandledException`,
  `System.InvalidCastException 0x80004002`, empty managed stack) and WinUI
  fail-fasts `0xc000027b` roughly 4 seconds into any launch. `dotnet build`
  outputs never ran that target, which is why the same source ran for hours
  from `bin/Debug` and died on schedule from every `dotnet publish` output, in
  both channels, self-contained or not.
- Bisected per folder on a real published layout: only `en-US` restored → alive
  past 5 minutes; all 88 other locale folders present but `en-US` missing →
  dead at 3.9s; nothing → dead. So the rule is one file, not "keep the
  languages we support", and `SatelliteResourceLanguages` (which trims only
  `*.resources.dll`) stays as the sole, platform-provided trimming mechanism.
- Corrects the evidence recorded in dev46: the
  `ms-appx:///OpenSans-Regular.ttf` / `0x800700A1` font failures there were a
  red herring — a surviving build-layout run logs exactly the same four, so
  they track nothing. What the coexistence smoke was actually measuring was
  this. Task "canary first-toast native crash (`combase 0x80004002`)" is the
  same defect seen from the other side; the hardened toast call sites stay, the
  crash they were guarding is gone.
- Made it a build error instead of a crash on a user's machine:
  `tools/coexistence-smoke.ps1` refuses to launch a layout without
  `en-US\Microsoft.ui.xaml.dll.mui`, and `scripts/release-windows.ps1` fails
  the release before uploading — filesystem check for a Directory build,
  bundle-index check for Portable, which carries all 89 locale folders inside
  the single-file bundle and extracts them whole next to
  `Microsoft.ui.xaml.dll` (verified: `bundle-cache\MostaqlK\<hash>\en-US\`, and
  the portable exe from the pre-fix project ran fine — Portable was never
  affected, because the target had no loose folders left to delete there). The
  stale comment in the smoke script that blamed the framework-dependent publish
  shape is corrected in place.
- Opt-in COM probe kept: `CrashReporter.RegisterGlobalHandlers` logs
  first-chance
  `InvalidCastException`/`COMException`/`EntryPointNotFoundException` with the
  intact stack when `MOSTAQLK_DIAG_COM=1`; that is what produced the 65
  `OnApplyTemplate` faults and let the surviving and dying layouts be compared
  signature by signature.
- Gates: **coexistence smoke GREEN for the first time** (both channels alive,
  both singleton mutexes held, both channel roots present, each channel's
  `preferences.dat` kept its own probe value, no
  `preferences-backend-fallback`, zero crash logs and zero WER dumps); Windows
  builds 0 warnings / 0 errors on both channels; ParserTests **378 passed / 0
  failed**.

### Changed (dev52 — settings system/platform split, step 0: scope decides the container, in one place)

- New `Core/Sources/ScopedSettings.cs`: `ReadScoped` / `SaveScoped` /
  `HasValueScoped` (plus `DeferredPreferences.SetScoped` for the UI's deferred
  path) are now the only code that turns a row's `SettingsScope` into a storage
  container. Before this, every call site picked `Get` vs `GetGlobal` by hand,
  which is exactly how `settings_notification_grouping_enabled` ended up stored
  per platform while its own hint promised "على كل المنصات", and how `RowWrite`
  routed by `d.Scope` while `LoadFromPreferences` hardcoded `_source` for the
  same key.
- `SettingsViewModel` touches `ISettingsRepository` through two helpers only
  (`ReadSetting` / `WriteSetting`, plus `HasStoredValue` for the tri-state
  theme seed); the 13 deferred writers and 13 load reads now resolve their
  container from the composed descriptor, falling back to the base catalog for
  a hidden row and to per-source for a module's own key. No behavior changed in
  this step — every row is still in the container it was in.
- `SettingsCatalog.BuiltinByKey` / `TryGetBuiltin` give a caller that holds
  only a key the row's scope. Declared after `Builtin` (static initializers run
  in textual order) and built with `TryAdd`, so a duplicated key is a failing
  test rather than a settings page that throws on first open.
- Two new ParserTests (386/0, +8): `TestScopedSettingsRoutesByScope` against a
  `FakeSettingsRepository` that mirrors the real read-through (namespaced hit →
  legacy flat → default), including the direction that read-through does NOT
  cover — flat → container — which is why moving a row to Global needs a
  harvest and not just a scope flip; and
  `TestSettingsCallSiteScopesMatchCatalog`, a source-text lint that fails if
  any `SettingsKeys.*` call site asks a container the catalog disagrees with
  (same "isolation is a build error" mechanism as the identity lint, and it
  carries its own `scanned >= 12` guard so it cannot pass by matching nothing).
- Verified behavior-neutral on the running app: `settings__mostaql__light`
  re-measured at raw 69.91% / structure 90.82% — identical to the committed
  dev49 baseline — with the live values read from the containers the store
  actually holds (interval 30, rate 12, safe on, parallel 2, threshold 5, query
  params through the legacy read-through). Windows builds 0 warnings / 0 errors
  on both channels.

### Added (dev53 — settings split step 1: the harvest that keeps a moved value from vanishing)

- `Features/Settings/SettingsScopeHarvest.cs`: the repository's read-through
  goes namespaced → legacy flat → default, so a row that becomes `Global` has
  NO fall-through into a platform container — without a harvest, the first
  launch of the split would have answered every moved row with its default and
  left what the user actually set sitting unread. Precedence is the owner's: an
  existing global value is never overwritten, then the active platform's
  container (the value it last saw on screen), then any other platform that has
  one, so a setting tuned on a single platform is not lost because the user
  happened to be on another. Types are copied through the kind the row
  declares, so an int does not arrive as a string and the grouping mode stays
  an enum NAME.
- Runs in `App.xaml.cs` right after the startup source is resolved — before the
  pipeline starts and before anything reads those keys — stamps
  `settings_scope_harvest_v1` so the decision is one-way, and logs what moved
  (`App.Startup.SettingsScopeHarvest`). Losing containers stay on disk
  untouched: deleting a user's stored values is not this class's call.
- ParserTests 395/0 (+9 `TestSettingsScopeHarvestPrecedence`): active wins /
  types survive / loser preserved / explicit global never clobbered /
  other-platform fallback / marker makes it one-way / rows that stay
  per-platform are never copied / enum copies as name not index.
- Verified against the real canary store, not just the fake: before, `mostaql`
  held interval 30 and `nafezly` 60 with nothing global; after one launch the
  flat container reads `settings_poll_interval_seconds=30` +
  `settings_notification_grouping_enabled=true` + the marker, `nafezly`'s 60 is
  byte-for-byte intact, the harvest mark appears exactly once across two
  launches, and the second launch re-harvests nothing. Windows builds 0
  warnings / 0 errors on both channels.

### Changed (dev54 — settings split step 2: النظام and المنصة bands, and a section ranks itself)

- The settings page now composes two bands with different promises: **النظام**
  (one value shared by every enabled platform — scan interval, safe-request
  spacing, parallel detail fetches, grouping enable/mode/threshold, startup,
  remember-last-platform, dark mode, close behavior, remember-close) and
  **المنصة** (what belongs to one site — rate budget, extra query params,
  attachments, that platform's notifications, cookie/session,
  currency/supervised/last-scan/archive read-outs, plus whatever a module
  contributes). The old `عام` band is gone: its rows were never a third
  category, they were system rows parked away from the rest of the system's.
- Six rows flipped `PerSource` → `Global` (the dev53 harvest is what makes that
  lossless), and the comment in `SettingsKeys` that claimed to know which keys
  are "deliberately global" now points at the catalog as the single authority
  instead of restating it.
- **`حد الطلبات` deliberately stayed per-platform**, and the reason is recorded
  where someone tempted to "finish the move" will read it: each pipeline owns a
  private `TokenBucketRateLimiter`, so a budget spent on mostaql.com says
  nothing about nafezly.com — it is a property of a site, not of app behavior.
- Deleting the interval row's per-platform default surfaced what that number
  was really protecting. Nafezly's 60s was never a preference — Cloudflare
  answers a burst from one client with a 429/1015 — so
  `ISourceDescriptor.DefaultPollIntervalSeconds` became
  **`MinSafePollIntervalSeconds`** (default 10, nafezly 60): a floor the
  pipeline clamps the shared value UP to, per site. One system 30s can now make
  mostaql faster without making nafezly illegal, and the feed header applies
  the same clamp so its caption reports the cadence actually in force instead
  of promising one the pipeline refuses to run at.
- Section order became data: a `SectionHeader`'s `Order` is its band's rank
  (system 0, platform 10, actions 90) and a header always renders first inside
  its band whatever that number is. Wiring it exposed the trap in the obvious
  design — using the field for rank AND position let the save button's
  `Order: 10` jump above the actions band ranked at 90; one meaning per field
  fixed it. Side effect the earlier review asked about: nafezly's contributed
  section no longer lands after the save button, it ranks itself at 12, between
  the platform band and the actions band.
- Call sites follow the catalog instead of their own memory:
  `SourcePipelineOrchestrator.StartAll` and
  `ProjectFeedViewModel.RefreshHeaderStatus` read the interval globally,
  `SourcePipelineFactory` reads the spacing policy globally while keeping the
  per-site budget namespaced, and the v3 design-data seed writes one system
  cadence instead of two.
- ParserTests 423/0 (+18): `TestSettingsScopeClassification` pins every row's
  band AND container (including the rate-row exception, and the harvest list
  agreeing with the catalog), `TestSettingsSectionRanking` proves a contributed
  section lands where its own header ranks it, and the band-order assertions
  replaced the old `platform → general → actions` expectation. The dev52
  call-site lint still passes — now against the flipped scopes, which is the
  only reason it was worth writing.
- Verified on the running app: the system band opens the page with its caption
  and the harvested values (interval 30, safe on, parallel 2, grouping on, mode
  نهاية الدقيقة, threshold 5, startup off, remember-source on); Windows builds
  0 warnings / 0 errors on both channels, android 0 errors (2 pre-existing
  `CS1574` cref warnings in `SettingsPanelWindowsLayout.xaml.cs:52` and
  `ContentSettle.cs:27`, untouched by this change — those cref targets only
  resolve on the Windows TFM).

### Fixed (dev55 — settings split step 3: stored values now reach the engine without anyone opening Settings)

- **`NotificationGrouper` is seeded from the store at construction**
  (`MauiProgram.cs`). It is one app-wide singleton that used to start with
  `Enabled=false` and only be told otherwise when `SettingsViewModel` happened
  to be constructed — so grouping was off after every fresh launch no matter
  what the user configured, and the settings page showed it ON while the engine
  ran muted-by-accident. The seed logs `NotificationGrouper.Seeded` so the
  state a launch started with is evidence in the log, not a guess.
- **`WorkerPool` is seeded from `تحميل التفاصيل المتوازي` before it spawns**
  (`SourcePipelineFactory`). The pool defaulted to 3 workers and only obeyed
  the setting after the page was opened; an install that never looked at
  Settings ran a concurrency the settings screen had never claimed.
- **`تنبيهات هذه المنصة` now actually mutes that platform.** The row has
  persisted since the multi-source work and nothing ever read it — switching it
  off changed a number on disk while every toast still arrived.
  `NotificationDispatcher` asks `NotificationMute.IsMuted(source)` before
  feeding the shared toast buffer, and the unread badge plus the flyout history
  keep counting: muting a platform's popups must not hide its projects. The
  rule lives in `Core/Sources/NotificationMute.cs` rather than inline, because
  step 5 adds a second, unconditional authority (a switched-off platform) next
  to it and the two must stay separate facts with separate copy.
- One clamp for the shared cadence: new `Core/Sources/SourceCadence.cs` holds
  the ceiling, the untouched-install defaults the catalog's literals now
  *reference* instead of restating
  (`DefaultLiteral = SourceCadence.DefaultPollIntervalSeconds.ToString()`), and
  `ClampPollInterval` — used by pipeline start-up, the live settings apply, and
  the feed header caption. Three copies of `Math.Clamp(...)` was three chances
  for the header to promise a cadence the pipeline refuses to run at.
- ParserTests 433/0 (+10): `TestPollIntervalIsClampedPerSite` (a shared 15s is
  honored by mostaql and raised to nafezly's 60s Cloudflare floor; the ceiling
  still applies; the catalog's literals are the engine's constants; a system
  row cannot carry a per-platform default) and `TestPlatformNotificationMute`
  (unconfigured defaults to notifying, one platform's mute does not leak to
  another, and the value never lands in the flat container).
- Verified live on the running app: a fresh `--silent-start` launch that never
  opened the settings page logs
  `NotificationGrouper.Seeded {Enabled=true, Mode=EndOfMinute,
  AfterCountThreshold=5}`
  — the state the harvest put in the flat container, applied without a page
  visit. The mute path is proven offline and by the single call site; no new
  project arrived during the observation window, so no live mute mark was
  emitted. Windows builds 0 warnings / 0 errors on both channels.

### Fixed (dev56 — settings split step 4: the header describes both bands, and startup asks the OS)

- The settings header caption said "إعدادات المنصة الحالية:" (settings of the
  CURRENT platform) while the page it titles now opens with a band of system
  settings shared by every platform. It reads "إعدادات النظام وإعدادات المنصة
  الحالية:" with the same compact active-platform tile, and the XAML/VM
  comments that quoted the old string follow. `settings.html` still carries the
  old caption — it is redrawn in step 6, where the mockup and app are
  re-measured together.
- **`تشغيل مع النظام` now seeds from `IStartupService.IsStartupEnabled`**
  (which reads `HKCU\…\CurrentVersion\Run` directly) instead of the stored
  bool, falling back to the preference only where the platform has no startup
  API. Two authorities had been claiming the same fact: a manual registry edit,
  a failed write, or an uninstaller left the toggle showing a state Windows
  would not honor. On this install the two agree today (unregistered + stored
  false), so the row reads the same — the fix removes the possibility of the
  disagreement, which is what the row's truthfulness depends on.
- **The plan's mobile item was dropped after checking it.** Step 4 called for
  `SettingsPanelMobileLayout` to call `RefreshForActiveSource` the way the
  Windows layout does, on the theory that mobile keeps stale per-platform rows
  after a source switch. It cannot: the mobile settings layout contains no
  source switcher at all (no `SourceRail`/`SourceSwitchTiles`), and
  `SettingsViewModel` is registered Transient — every open constructs it and
  loads fresh. Adding the subscription would have been code for a state nothing
  can reach.
- ParserTests unchanged at 433/0 (no catalog or routing change); Windows build
  0 warnings / 0 errors.

### Added (dev57 — settings split step 5: «المنصات», one switch per platform)

- A new system-band row lists every supported platform with its own switch.

  **Nothing about it names a platform**: the lines are enumerated from
  `SourceRegistry` and each label comes from that module's own `DisplayNameAr`,
  so adding a third source makes it appear — enabled by default, lockable,
  gateable — with zero edits to the settings page, the renderer, or this
  catalog. New `SettingsShape.PlatformSwitches` is the 15th shape;
  `SettingsRow` builds one `AppToggle` per item, and
  `TestRendererCoversEveryShape` now fails if a shape is ever added without a
  branch.
- **At least one platform stays enabled, and the UI says so instead of refusing
  a click.** When exactly one is on, its switch renders ON and un-togglable
  while the row's own hint states the rule once ("منصة واحدة على الأقل يجب أن
  تبقى مفعّلة…"). `PlatformEnablement.TrySetEnabled` still refuses the write as
  the belt for a stale view or a second window, and logs the reason key.
- Storage is one flat key — `settings_disabled_platforms`, the **disabled** ids
  — not a boolean per container: the invariant is a property of the set, so the
  set is written atomically and a crash between two writes can never leave
  every platform off. An absent key means all on (so a newly registered source
  needs no migration), and an id left behind by a removed source is skipped
  rather than fatal.
- **Disabling a platform is network silence, not deletion.** Its poll loop
  stops — including the tray/footer "check now", which deliberately overrides a
  pause and must not override a switch-off — its worker pool stops dequeuing
  enrichment (items already queued **wait**, they are not dropped, so
  re-enabling resumes them), and it emits no toast whatever its own
  `تنبيهات هذه المنصة` says (two separate authorities ORed at one place, never
  merged). Stored projects, the feed, filters, details, the archive, routes,
  deep links and the unread badge all keep working.
- The state is visible where the user looks: the feed's status line shows **"لا
  يوجد فحص — هذه المنصة معطّلة"** (amber, not the red of a fault) on both
  platforms' layouts, and an empty feed says so in its own headline.
  `SourcePipelineStatus.IsPlatformDisabled` carries it for the tray/live-status
  projection, and `StartAll` seeds + logs
  `Pipeline.PlatformGate {source, enabled}` per pipeline so "quiet" and "slow"
  are distinguishable in the field without opening Settings.
- ParserTests 446/0 (+13): the invariant (locked only at one, refused write
  leaves the store untouched), the flat-set storage shape, unknown-id inertness
  both ways, the row composing in the system band with its ids, and the
  renderer-coverage lint.
- Verified live: with `nafezly` disabled in the store, the settings page
  renders مستقل ON (locked) and نفذلي OFF from their own descriptors, and
  startup logs `Pipeline.PlatformGate {mostaql, enabled:true}` +
  `{nafezly, enabled:false}` before any page opens; that run's log contains
  zero nafezly activity. Honest limit: a full "no request reached the site"
  contrast needs pending enrichment work on both platforms at once, which this
  machine's drained backlog could not supply — the flag is the only gate in the
  poll condition and the worker's hold, and that is inspection, not
  observation. Windows builds 0 warnings / 0 errors.

### Changed (dev58 — settings split step 6: the mockups follow the app, and the shapes catalog grows)

- **`settings.html` redrawn to the two bands.** It used to show one
  source-scoped section plus a `عام` section that mixed app behavior with
  per-site values, and the app had grown past both. Now: **النظام** first (the
  «المنصات» switches, scan interval, safe requests, parallel fetches, grouping
  enable/mode/threshold, startup, remember-last-platform, dark mode, close
  behavior, remember-close), then **المنصة** per source panel (rate budget,
  query params, attachments, that platform's notifications, cookie, currency,
  last scan, archive), then **الإجراءات** with the save row the app ships and
  the mockup never had. The header caption matches the app's new one, and the
  per-source panels lost the rows that moved out of them — including
  `أنواع المشاريع المتابَعة`, which both sources' capabilities hide today, and
  nafezly's `تخطي المشاريع المغلقة`, replaced by what the module actually
  contributes (`إعادة محاولة الإثراء التلقائي` + the no-session-needed
  read-out).
- **`settings-shapes.html` gained the 15th shape** (`PlatformSwitches`: all-on,
  and one-off with the remaining platform locked) and `tools/v3_parity.py`
  gained it in `SHAPES`, so the gallery matrix is 4 full frames + one per shape
  = 19.
- **The mockup enforces the rule instead of drawing its result.** The first cut
  hard-set `disabled` on the last enabled switch and reused the plain `flip()`
  handler, so a viewer could click the *other* switch off and reach an all-off
  state the app cannot produce — and in the "منصة معطّلة" cell, mostaql was
  clickable-off while nafezly was clickable-on. Both mockups now compute the
  lock from the group (`refreshPlatformGroup`: exactly one on ⇒ that switch is
  disabled; turning another on releases it) through `flipPlatform()`, mirroring
  `PlatformEnablement.LockedSource`, and the duplicate hand-drawn variant was
  dropped: under the real rule, "one platform off" and "the last one locked"
  are the same state.
- `SettingsShapesPage` (CRAFT twin) matches cell for cell, and its fixture
  derives the lock the same way rather than asserting a state by hand; the
  switch lines are enumerated from `SourceRegistry` so the gallery names no
  platform either.
- Measured after the redraw: the four `settings` frames (2 sources × 2 themes —
  the plan said six; there are four) score structure **91.06–92.16%** and raw
  **70.11–71.42%**, up from the committed 90.82% / 69.9% baseline; the new
  `switches` shape frame scores structure **95.82%** / palette 99.88%.
- `docs/UNITS.md` gained a **Settings scopes** section (`ScopedSettings`,
  `SettingsScopeHarvest`, `SourceCadence`, `NotificationMute`,
  `PlatformEnablement`, `SettingsPlatformSwitchItem`) and the `SettingsRow` row
  now lists `PlatformSwitches`; the v3 design README's Files table and decision
  log record the split and why `حد الطلبات` stayed per-platform. Windows build
  0 warnings / 0 errors.

### Added (dev59 — settings split step 7: the rulings are written down, and the doc cannot lie)

- `configuration-reference.md`'s "Full settings table" now has a real

  **Storage** column (`system` = flat container, `per-platform` = that
  platform's container) keyed by the persisted names, with every row the
  catalog carries. Its old single `Scope` column meant *which version
  introduced the key* — reading it as storage is what let a row advertise "على
  كل المنصات" while its value lived in one platform's container.
- New **"Who owns a setting's scope"**: the six rulings a future platform needs
  and nothing else, so nobody re-litigates them — what makes a value system vs
  per-site (and why the rate budget stays per-site: one private limiter per
  pipeline, no shared aggregate), that a system value may still be *floored*
  per site (`MinSafePollIntervalSeconds`, nafezly 60 because Cloudflare answers
  a burst with 429/1015), that disabling a platform is network silence rather
  than deletion with at least one platform always on, that a module may
  override its own configuration fully or partially but never the user's stored
  value, and a checklist for adding a platform that ends with "put nothing
  about your id in `SettingsCatalog.Builtin.cs`".
- New **"Moving a setting between scopes"**: the repository's read-through runs
  namespaced → legacy flat → default, so the flat→container direction needed no
  step and the reverse needs `SettingsScopeHarvest` — recorded with its
  precedence, its one-way marker, and the fact that losing containers are left
  on disk untouched. Plus the behavior notes worth not re-discovering
  (`تنبيهات هذه المنصة` is read now; the startup row asks the registry;
  grouping is applied at construction, not on first visit to Settings).
- `backend-ui-contract.md` §4 follows: the `SettingsKeys` row now says the key
  table is *not* the scope authority (the descriptor's `Scope`, routed through
  `ScopedSettings`, is) and links the rulings; the rendering row documents the
  bands and header-rank; a `PlatformEnablement` row records the switch
  semantics and what a disabled platform keeps.
- **The doc is checked, not trusted**: ParserTests
  `TestConfigurationReferenceMatchesCatalog` parses the table and fails if any
  listed row disagrees with the catalog's scope or if a key with a row is
  missing from the table — and it carries its own `rows >= 15` guard so it
  cannot pass by matching nothing. Falsified on purpose before committing:
  flipping `settings_query_params` to `system` in the doc produced
  `doc says 'system', catalog scope is PerSource` and a red run, then went
  green again on restore.
- ParserTests **450/0** (+4). Windows builds 0 warnings / 0 errors on both
  channels.
- Gates after the split: **coexistence smoke GREEN** (both channels alive, both
  mutexes held, both roots present, preferences channel-isolated, zero crash
  logs and zero WER dumps), android 0 errors (same two pre-existing `CS1574`
  cref warnings), and the shapes matrix re-measured at **19 frames, none blank,
  structure 93.91–98.90% (mean 96.70%)** with the new `switches` frame at
  95.82%. One earlier smoke run failed on a WER dump from a canary process that
  neither instance was (`0xc000027b` in `Microsoft.UI.Xaml.dll`, underlying
  `0x80070005`, pid not the two launched) and did **not** reproduce on a clean
  re-run nor when the published canary layout was launched alone;
  `tools/coexistence-smoke.ps1` now prints whether a dump's pid belongs to an
  instance it launched, so the next occurrence is self-diagnosing instead of
  costing an hour of `dotnet-dump`.

### Fixed (dev60 — nothing may throw into WinUI's dispatcher: `TickerGuard`)

- New Platform Concept **`UI/PlatformComponents/TickerGuard.cs`** — the only
  seam an `IDispatcherTimer.Tick` subscription or a MAUI `Animation.Commit`
  callback may run through. It swallows whatever the body throws, logs the
  FIRST failure per ticker name to `crash.log` + `interaction-log.txt` **with
  the live stack** (the exception's own stack is empty when native code threw,
  which is exactly what made these deaths unreadable), and parks a ticker that
  fails 30 times running (`timer.Stop()`, or `ShouldStop(ticker)` in the repeat
  condition for callbacks that own no timer, so a broken 60 fps loop cannot
  become an exception storm in an app that lives in the tray for days).
- **Why it must exist (proven from crash dumps,
  `docs/postmoterm/published-layout-dispatcher-failfast-2026-10-28.md`)**:
  WinUI raises dispatcher-timer ticks through its own delegate adapter, so an
  exception leaving that adapter is **stowed** by combase and turned into
  `RoFailFastWithErrorContextInternal2` → `0xC000027B` — an instant process
  kill that **never consults `Application.UnhandledException`**, the hook that
  saves every other XAML fault. Two dumps captured the identical chain with
  *different* inner errors (`0x80004002`, `0x80004005`), which is the proof
  that the escape itself is fatal rather than one specific throw.
- All **ten** managed per-frame loops routed through it: `ShimmerBox`,
  `EnrichmentShimmerOverlay`, `NewRibbonBadge`, `ChromeValueLabel`,
  `LastScanStatus`, the dashboard text timer, the dashboard slide's `finished:`
  callback, `PipelineRadar`'s frame ticker, and `SourceMorphTransition`'s
  cleanup + refresh timers. Three of them took their handler signature down to
  parameterless (`OnSharedTickerTick`/`OnCleanupTick`/`OnRefreshTick` never
  used `sender`/`e`).
- The WinUI `UnhandledException` handler now also records the **live** thread
  stack with the report, for the faults that *do* reach it.
- Binding **rule 6** added to `.repertoire/.steering/v3/animation-safety.md`
  ("No tick or animation callback may throw into WinUI"), with the dump
  evidence inline so the next reader does not re-derive it, and a
  `docs/UNITS.md` row for the new unit.
- **`ParserTests.TestTickerCallbacksAreGuarded`** scans every source directory
  and fails if any `.Tick +=` exists outside `TickerGuard`, carrying a
  `guarded >= 8` floor so it cannot pass by matching nothing (the vacuous-lint
  mistake this suite already documents once). ParserTests **453/0** (+3).

### Added (dev61 — the crash hunt's instruments stay in the tree)

- **`Platforms/Windows/Program.cs` logs a birth certificate** on every launch —
  `pid`, parent pid (via `NtQueryInformationProcess`), channel, version,
  `toastActivation=`, redirect key — before any WinUI/singleton code runs, and
  every `startup-debug.log` line now carries `pid:` while every
  `interaction-log.txt` line carries `| pid= |`. Two channels writing into one
  log with nothing but timestamps to separate them made a WER dump whose pid
  matched no launched instance un-debuggable; the first such dump this session
  (`16864`) is now attributable in one grep.
- **`InteractionLogger.Request(...)`** under `MOSTAQLK_DIAG_NET=1` records
  every outbound site request at the three places bytes leave the process
  (`MostaqlFetcher`, `NafezlyFetcher`, `AssetDownloadService`), each naming its
  own source through its own descriptor — no literals. This is what makes "a
  disabled platform is network-silent" a measured claim: control run (both
  enabled) **mostaql 3 / nafezly 4**, treatment run
  (`settings_disabled_platforms="nafezly"`,
  `Pipeline.PlatformGate nafezly=false`) **mostaql 3 / nafezly 0**, instance
  alive throughout, the seeded stuck `discovery_backlog` row left untouched.
- **The first-chance probe was widened to every exception type**
  (`MOSTAQLK_DIAG_COM=1`, capped at 400 records) and now captures the throwing
  thread's live stack. Its old filter —
  `InvalidCastException / COMException / EntryPointNotFoundException` — was
  hiding the very failure being hunted: the fatal `0x80004005` is what a
  *plain* `System.Exception` marshals to, so the probe saw nothing in the runs
  that died. A diagnostic that filters by type cannot see a crash it has not
  yet explained.
- **`tools/enable-full-dumps.ps1`** — opt-in per-user WER `DumpType=2` for
  `MostaqlK.exe`, with `-Restore`. It exists because the mini dump cannot
  expose the stowed exception's attached strings; it is a hunting-day switch,
  not a default, and was removed again after the hunt (registry verified gone).
- **`tools/coexistence-smoke.ps1` hardened**: `-SoakSeconds` (a 4 s window was
  catching early deaths and letting later ones through) and `-SkipPublish` for
  re-runs; liveness now identifies an instance by *pid + executable path +
  start time*, so a recycled pid can no longer produce a false GREEN; a WER
  dump is reported as belonging to this run's pids or not; the WinUI
  `en-US\Microsoft.ui.xaml.dll.mui` assertion stays as the layout gate it was
  written to be.
- **`docs/postmoterm/published-layout-dispatcher-failfast-2026-10-28.md`** —
  fifteen dumps parsed by hand, every one dying at the same instruction,
  symbolicated to `CXcpDispatcher::MessageTimerCallback` (WinUI's own
  dispatcher pump, not a callback we own), inner errors `E_NOINTERFACE` (eight
  Oct-27 dumps) and `E_FAIL` (four Oct-28). It records the parser bug that hid
  the answer since September (`MINIDUMP_LOCATION_DESCRIPTOR` is
  `{DataSize, Rva}` — size first — so every "captured range" the old script
  computed was garbage), the proof by which that was established (median field
  8 bytes, second field monotonic to the end of the file), the four
  `ctypes`/`dbghelp` traps that make symbolication look dead when it is fine
  (32-bit handle truncation, unset `MaxNameLen`, the missing `symsrv.yes`,
  deferred loads), the recipe for pulling `Microsoft.ui.xaml.pdb` with plain
  `curl` when `symsrv` gives up on its 292 MB, the publish-shape finding that
  the crashing `Directory` shape **is** the release script's default, the full
  soak table including the runs that did not reproduce, and what is explicitly
  *unproven* (the web sources behind the image/item-template lead were never
  readable — one 403, one rate-limit — so the hint is recorded as a lead, not
  evidence).
- **`docs/postmoterm/animation-tick-failfast-2026-10-28.md`** — the companion
  write-up for the `TickerGuard` class: how the chain was reached from the
  smoke's dump attribution, the mechanism table (why `UnhandledException`,
  `SetUnhandledExceptionFilter` and per-body `try/catch` all fail to cover a
  tick), the ten-callback audit with file:line and what each drives, the
  rejected alternatives and why each lost, and the honest boundary — the guard
  removed a proven reachability, it did not stop these deaths (zero
  `TickerGuard` catches in every run, including the ones that died).
- Gates: Windows canary 0/0, Windows stable 0/0, android 0 errors, ParserTests

  **453/0**, coexistence smoke **GREEN twice** on the published dev60 layouts
  (150 s and 240 s dual-channel soaks, both channels alive, both mutexes held,
  preferences channel-isolated, zero dumps).
- Honest status: `TickerGuard` removes a real and proven class of silent death,
  but the `CXcpDispatcher` fail-fast is **not** fixed — it is intermittent
  (observed at 2 s, 31 s, 40 s; absent from two long soaks), it happens inside
  WinUI before any managed tick runs, and it is the September
  cross-thread-release class arriving early. The next step, already
  instrumented, is reading the stowed strings out of a full dump; no managed
  handler can intercept this path.

### Added (dev62 — the quality pipeline is one command, and it is enforced)

- **`tools/quality-gate.ps1`** — the whole review pass in one invocation:
  ParserTests, CrashPathTests, and a **read-only** repo-wide
  `dotnet format --verify-no-changes` (never rewrites files), plus opt-in
  `-Build` (Windows canary+stable), `-Android`, `-Smoke` (coexistence smoke,
  publishes) and `-Quick`. Per-step timings, a final table, and exit 0 only if
  every selected step passed. It exists because the gates were real but
  scattered across memory: 457 headless checks and a `.editorconfig` that CI
  never ran.
- **`EnforceCodeStyleInBuild=true`** in the csproj, so `.editorconfig` style is
  now a *build* concern rather than a manual command — and the gate fails on
  warnings, so drift cannot land quietly. Measured before enabling: 0 warnings
  on Windows and Android with it on. `IDE0051`/`IDE0052` remain `suggestion`
  (the existing `.editorconfig` note explains why: one TFM cannot see another
  platform's partials, so "unused" is a false positive there), and the format
  step is verify-only so the same hazard stays theoretical.
- **Repo-wide format cleared.** Not one file as first measured — four (11
  errors): `MauiProgram.cs`,
  `UI/PlatformComponents/FilterModal/FilterModal.cs`,
  `Features/Settings/ViewModels/SettingsViewModel.cs`,
  `UI/PlatformComponents/AppEntry/AppEntry.Windows.cs`, plus `App.xaml.cs`
  (tabs where `.editorconfig` says 4 spaces) and two import-order violations in
  `NewRibbonBadge.Windows.cs` / `SourceMorphTransition.Windows.cs` that were
  **pre-existing** (byte-identical before this session — confirmed by diffing
  against `ad96735`, not assumed). Every reformat verified whitespace-only with
  `git diff -w` before keeping it.
- **Two new source lints in ParserTests** (both with an anti-vacuity
  `files scanned >= N` floor, because a scan that matches nothing passing for a
  gate is the failure mode this suite already documents):
  - `TestNoSourceIdStringLiteralsInSharedCode` —
    `Core/Services/Features/UI/Platforms/Infrastructure` may not contain a
    `"mostaql"`/`"nafezly"` literal in code (doc comments excepted). This is
    the «المنصات» rule made machine-checkable: a fourth source must require no
    shared edit. Two exemptions, each with its reason in the code:
    `SourceId.cs` (where ids are born) and `DesignDataSeeder.cs` (a fixture
    table whose every constant is already `V3Mostaql*`/`V3Nafezly*`).
  - `TestNoInlineBrandHexesOutsideTheirOwners` — the locked brand hexes may not
    appear in `UI/` + `Features/`; the palette's home is each descriptor's
    `BrandTokenSet`. One documented exemption: the shapes gallery, which must
    paint both identities at once, so its colors are the mockup's. That
    exemption is explicit rather than a widening of the rule, because mapping
    it to `descriptor.Brands` is **not** value-identical (nafezly's on-text is
    the mockup's `#3A2A00` in both themes while
    `NafezlySource.Brands.OnBrandDark` is `#2A1D00`) — recorded as a
    parity-owner follow-up, not silently "fixed".
- **Doc-string defects retired** (the last two `CS1574`s that recent gate notes
  excused as pre-existing): `SourceSwitchTiles` cref fully qualified in
  `SettingsPanelWindowsLayout`, and `ContentSettle`'s Windows-only `Visual`
  cref converted to `<c>`. While there, the same comment claimed the settle
  animates `Visual.Translation`; the code animates `Offset`
  (`OffsetPropertyName`), which `docs/UNITS.md` already stated — the doc now
  matches the code instead of contradicting it. Android: **0 warnings / 0
  errors**.
- **`SourceId.Nafezly` does not exist** (only `Mostaql`, because it is the
  default) — the first attempt at the shared-code lint fix assumed it did and
  failed the build, so the shapes gallery now compares `ActiveSource` against
  `NafezlySource.Instance.Id` (a descriptor, not a string) and the seeder keeps
  its canonical `SourceId.From(...)`.
- **Hooks, opt-in and owner-enabled:** `.githooks/pre-commit` (the two headless
  suites, ~12 s) and `.githooks/pre-push` (+ repo-wide format, ~82 s).
  `pre-push` deliberately checks the whole repo because a working tree is clean
  at push time — diff-scoping it there would check zero files and pass. Agents
  must not run `git config core.hooksPath`; the command is documented in both
  hook headers and in AGENTS.md.
- **CI:** a `quality` job (ubuntu, `setup-dotnet` only — the two suites are
  plain `net10.0` console projects, no MAUI workload) runs both headless suites
  on every push/PR. Release jobs intentionally do **not** yet declare
  `needs: quality`; the workflow file says so and where to add it, because
  gating what ships is the owner's call, not a side effect of adding a test
  job.
- **Verified by falsification, both directions:** planting an unguarded
  `timer.Tick +=` made the gate report `ParserTests FAIL` and `exit 1`;
  removing it returned `QUALITY GATE PASSED (5 steps)`. The exercise also
  caught a bug in my own gate script — `$results += …` inside a function writes
  a *local* copy, so the summary printed "PASSED (0 steps)" while a failing
  suite still exited 0: a gate that is green while checking nothing. Fixed to
  `$script:results`.
- **Evaluated and deliberately not adopted:** `markdownlint` (the steering
  corpus is prose-heavy and `.editorconfig` already governs md whitespace; the
  churn would dwarf the value), a `.ruleset`/`globalconfig` (analyzers are
  already configured through csproj + `.editorconfig`, and a second layer of
  severity files is a maintenance trap), Rider/ReSharper `.DotSettings` (not in
  this project's toolchain), and the `pre-commit` python framework (a new
  dependency for what git hooks do natively).
- **`AGENTS.md` reconciled with the filesystem.** Several sections had been
  copied wholesale from a TypeScript monorepo and were simply false here:
  skills pointed at a nonexistent `.cursor/skills/` (real location
  `~/.qoder/skills/`, with the CLI's skill list authoritative), toolchain said
  bun/npm (there is no JS in this repo — .NET + Python), configuration
  described `.env` + `packages/shared/src/configenv` (neither exists; settings
  are `preferences.dat` containers behind
  `ISettingsRepository`/`ScopedSettings`), design references used
  `design/post-mvp/` (the folder is `postmvp/`, and `settings.html` exists in
  three different folders), `@kit/shared` blocks/filters had no equivalent
  (replaced by the repo's real primitives: `Result<T>`/`DomainError`,
  `docs/UNITS.md`, `Core/Sources/`, `Core/Layers/`), the pool-notation section
  linked `.cursor/commands/pool-agents.md` (gone), and the version note told
  agents to read only V1 while **`v3/` governs the wave actually shipping** —
  that block now lists base+v1 as shipped, v3 as active (contract,
  animation-safety, multi-source requirements) and v2 as future, and the
  mandatory-docs table gained the three v3/config docs agents were previously
  never pointed at. Dead `CMD`/`process.env` debugging advice was replaced with
  the real escalation path (pid-tagged channel logs → read-only SQLite /
  `DbMigrationTests` → service-layer isolation → the minidump recipe), plus the
  opt-in diagnostic env vars. The file now says what to do if a path in it
  stops existing: the filesystem wins.
- **`.gitattributes`** pins `.githooks/*` and `*.sh` to `eol=lf`. With this
  machine's `core.autocrlf=true` a fresh clone would otherwise get
  `#!/bin/sh\r` and every hook would die with "bad interpreter" before running
  — a silent, other-machine-only failure for a gate. Verified with
  `git check-attr` and by executing `.githooks/pre-commit` directly (it ran the
  gate, exit 0). `.ps1` files were deliberately left alone: PowerShell reads LF
  fine, so pinning them would churn every existing script's working-tree ending
  for no correctness gain.
- Gates at dev62: ParserTests **457/0** (+4), CrashPathTests all pass, Windows
  canary **0/0**, Windows stable **0/0**, Android **0/0**, repo-wide
  `dotnet format --verify-no-changes --severity warn` clean, quality gate 5/5
  green.

### Added (dev63 — the toast branding seam, headless before it is visible)

- New **`Core/Notifications/ToastBranding.cs`**: the one place a toast's
  branded markup is decided and serialized, as pure string work on the toast
  XML. It exists in that form because both notification APIs this app can pick
  end up carrying the *same* XML (`AppNotification.Payload` is it, and
  `WinAppSdkVariation` already rebuilds a notification from patched payload
  text for RTL) — deciding the visual once in text space is what keeps the
  WinRT and App-SDK paths from growing two definitions of "a Nafezly toast". It
  never throws: a payload without a binding, or any unexpected shape, comes
  back byte-for-byte unchanged, because a cosmetic failure must never cost the
  notification.
- New **`Core/Notifications/BrandImageEncoder.cs`**: writes a valid PNG (IHDR +
  stored-deflate IDAT + IEND, real CRC32/Adler-32) from nothing but colors — no
  `System.Drawing`, no SkiaSharp, no new dependency, no filesystem. The reason
  generation exists at all is the OS ceiling: a toast's surface color, text
  color and fonts belong to the shell, so brand color can only reach a
  notification **as imagery**. Bands, not text, so RTL fonts, theme contrast
  and whatever crop the shell applies cannot go wrong inside it.
- ParserTests +28 checks (**485/0**): `TestToastBrandingXmlShape` (one hero,
  logo replaced never duplicated, circular crop, text/actions/arguments
  untouched, idempotent re-apply, neutral chrome, escaped scraped text, and
  **both backends arriving at identical image markup** — the drift guard) and
  `TestBrandImageEncoderPng` (signature, chunk order with every CRC verified,
  IHDR dimensions, decoded pixel equals the *real* `MostaqlSource` brand hex,
  opaque alpha, filter bytes, ARGB tokens with alpha dropped, malformed hex
  refused, 3-digit shorthand, degenerate input yielding no bytes rather than
  throwing).
- URI correctness pinned as a rule, not a hope: the seam percent-encodes
  `file:///` paths by hand, and the test asserts the `#` case specifically —
  the senders used to splice the path raw, so any checkout path containing `#`
  (this repo's own `…\C#\MostaqlKin\…`) silently lost the toast's logo image.
- **`InformationalVersion` was pinned at `1.0.4.dev59` while the display
  version had reached dev62** — the reason dev60-62 builds wrote their
  per-version log folders under a dev59 name, breaking "each build keeps its
  own evidence" and the copy-forward-on-new-tag logic. It now tracks
  `ApplicationDisplayVersion`; the ParserTests check that keeps them agreeing
  lands with the feature's docs step.
- The brand-hex lint now also scans `Infrastructure/` and `Core/` (where the
  toast seam lives) with its floor raised to match, and its own helper had a
  CRC bug the new test caught — a seeded table lookup started from the
  polynomial instead of the byte, which validates nothing. Fixed, with the
  reason in a comment.
- Gates: ParserTests 485/0, CrashPathTests pass, repo-wide
  `dotnet format --verify-no-changes` clean (it covered both new files),
  Windows canary and stable 0 warnings / 0 errors. No behavior change yet —
  nothing sends branded markup until step 2.

### Added (dev64 — ToastLab, and the first real toast of the feature)

- **`Core/Notifications/ToastAssets.cs`** resolves a source's descriptor +
  theme into the imagery a toast may carry (a `BrandTokenSet`-coloured hero
  band plus, when present, the module's own baked tile as the app-logo
  override), writing generated files into a **caller-supplied** cache directory
  and degrading to `ToastBrandVisual.Neutral` on any IO/permission/parse
  failure — never throwing into a send. Taking the directory as a parameter is
  what lets the app pass `AppPaths.CacheDirectory` while a console harness and
  a headless test pass their own; reaching for `AppPaths` from here would have
  tied the toast's whole visual identity to the MAUI host and made it
  untestable.
- **`tools/ToastLab/`** — a real harness (git-tracked, its own project, linking
  the production seam + the descriptors the way `ParserTests` links Core) that
  fires Windows toasts without launching the app:
  `--source --theme --grouped --no-hero --neutral --title --body --dump-xml
  --out-dir --smoke`.
  It registers its **own** identity (`ToastLab.App` + its own Start Menu
  shortcut, no toast-activator CLSID) precisely so it cannot overwrite the
  app's.
- **Proof, not intention.** `--smoke` sent six payloads; Windows recorded
  `…Notifications\Settings\ToastLab.App\LastNotificationAddedTime = 2026-10-29
  12:01:45Z`
  — the same acceptance marker it keeps for `MostaqlK.App` — and the four brand
  bands are real files (207,491 bytes). Loading one with **GDI+** rather than
  my own reader gives 1080x48 with sampled rows
  `#1A6DA6 / #2386C8 / #EFF6FB / #2386C8 / #1A6DA6`, i.e. exactly Mostaql's
  `BrandInk / Brand / BrandSoft`, so the renderer's image pipeline accepts what
  the encoder writes. The dumped payload also shows the URI fix working:
  `file:///F:/Projects/Mobile/C%23/MostaqlK/…`, where the raw splice would have
  truncated the path at `#`.
- Two bugs the harness caught by being run instead of reviewed: a trimmed
  `IShellLinkW`/`IPropertyStore` declaration (COM dispatches by slot, so
  `SetPath` was executing `GetPath`'s slot — an access violation on the first
  run), and `--dump-xml` overwriting one file so the only payload left on disk
  was the least interesting case.
- Why the harness came before the senders: the plan had it as step 5, but
  nothing in the feature is worth building until a plain toast demonstrably
  reaches this machine's Action Center. The owner's "I see no notifications"
  was the correct prompt — and it exposed a live problem, not a cosmetic one
  (see the coexistence-smoke fix in this version).

### Fixed (dev78 — THE FIX: the cards were there but never arranged, so the panel drew one and hid the rest)

Owner's own observation closed the hunt: "the data is there — when I scroll
down a lot, the hidden cards just pop back into place." That is not a data bug,
not the dev75 patch strategy, and not the settle animation. It is a stale
**arrange** pass.

- **Mechanism:** after the items source changes structurally, the Windows
  virtualizing panel kept its containers but never re-arranged them. An
  unarranged `FrameworkElement` reports the identity transform, which is
  exactly what dev77's geometry probe caught: `12 containers, all at y=0, x=0`,
  each `Visible`, opacity 1, 1172x322, with the panel still claiming 23,918 px
  of extent. On screen: one card over a tall blank viewport; a scroll forces
  the arrange pass and the rest pop in. The same inconsistent panel is what
  answers a scroll with `E_INVALIDARG` and the `0xC000027B` fail-fast.
- **Fix:** `ContentSettle.RefreshLayout(feed)` invalidates measure on BOTH
  sides — the MAUI `CollectionView` and the native items host — so the next
  layout pass arranges the containers that already exist.
  `ProjectFeedViewModel` raises a new `StructuralPatchApplied` event from the
  reset branch of the patch (the only moment the arrange state can go stale)
  and the feed host handles it on the next dispatcher frame; the
  batch-repopulated path calls it before the settle so the mount animation
  never runs against unarranged cards.
- **Deliberately an invalidation, not `UpdateLayout()`:** the forced
  synchronous full-layout call on the settle frame is the cost the morph story
  explicitly removed (long-idle/layout postmortem), and a per-batch nudge does
  not get to buy it back.
- **Still open:** the clipped pipeline-dashboard column (the `0%` strip off the
  right edge in the owner's screenshot) is a separate RTL track-ordering issue
  in `SyncShellColumns`, untouched here. The dev74-dev77 `FeedDiag.*` marks and
  `scratch/` probes stay in until the owner confirms on their machine, then
  come out in one cleanup commit.

### Added (dev121 — scrape failures are diagnosable from the project row itself)

- Schema step 10 adds `enrichment_error` + `enrichment_error_at` on `projects`:
  every enrichment failure now stamps the row with the bounded one-line "CODE:
  message" detail (`DomainError.PersistenceDetail`, 500-char cap, whitespace
  collapsed) and its UTC timestamp — retryable attempts included — while a
  terminal outcome also flips `enrichment_status` to `Failed` (previously a
  permanently failed project sat at `Pending` forever with the reason living
  only in a transient log line and the cleanable backlog row). A successful
  detail upsert clears both columns, so the fields always describe the *latest*
  state. The admin ingestion store mirrors the same stamp/clear on its own
  failure and commit paths, and `ProjectDetails` carries both values back out
  through the details readers for future UI use.

### Added (dev120 — Mostaql's new project-type meta rows: fixed price vs recurring contract)

- The scraper now reads the site's new «نوع المشروع» (مبلغ ثابت / عقد متجدد)
  and «يتجدد كل» (أسبوع / شهر / 3 أشهر) meta rows, persists them via schema
  step 9 (`project_type`, `renewal_period` columns on `projects`), and the
  schema-driven details card renders them in the site's own order — recurring
  contracts show both rows, fixed-price projects show the type only, and
  sources/pages without the rows omit them entirely. Both fields resolve
  structurally only (no inference profile — their cell text is never a
  value-shaped candidate, and an entry would perturb every other field's
  softmax share). Recurring pages carry no «مدة التنفيذ» row by design, so an
  inference-sourced delivery-days value is voided there specifically — without
  that guard the per-period budget ("$250.00") mis-latched as 250 days.
  Existing rows fill in on the next enrichment pass.

### Changed (dev119 — Phase 6's queue generalization: work items carry *which work*, and the resolver is explicitly not pretended)

- `DiscoveryQueue` now carries `EnrichmentWorkItem` — **(project, kind)** —
  instead of a bare `SourceProjectId`. This is the rewire `R4.13`/`D43` asked
  for: bidder-batch resolution will ride the same per-source queue, worker pool
  and `TokenBucketRateLimiter` as detail enrichment, rather than becoming a
  second pipeline whose rate limiting someone has to remember to add. A
  backward-compatible `EnqueueAsync(SourceProjectId)` overload is kept because
  every current producer means detail work; spelling `ForDetail` at five call
  sites would have added ceremony without adding information.
- **The resolver is not shipped, and the code says so instead of faking it.**
  The worker checks the kind and, for anything that is not `Detail`, logs
  `EnrichmentWorker.KindUnrouted` and skips — it does *not* quietly run detail
  work on a batch item, which is the failure mode that would have looked like a
  working feature while producing wrong data. A new gate asserts nothing in the
  repo calls `ForBidders(` yet, so the gap is held open on purpose rather than
  discovered later.
- `Count` now counts items, not projects, and that is a real semantic note
  because the tray icon's draining-backlog signal reads it: one project may
  legitimately sit in the queue as two kinds.
- Proven behaviorally rather than by a string scan: `EnrichmentQueueContract`
  writes into a live `Channel` and reads back, checking kind preservation for
  both producer shapes, FIFO order across kinds, that the same numeric id on
  two sources remains two distinct items (the composite-isolation guarantee
  surviving the element change), and that `Complete()` terminates readers
  instead of hanging a worker loop. 8 new checks.
- Gate at dev119: ParserTests 1008/0, format pass, canary Windows build 0
  warnings 0 errors. Not done in this unit, deliberately: the batch resolver
  itself, and Nafezly's own-profile read (needs the owner's linked session — I
  will not ask for or handle a cookie value, so that one waits for the app to
  hold it).

### Added (dev118 — watched the crawl run for real: the app minted its own token and wrote the row, and the cadence unit turned out to be wrong)

- **The claim dev116 and dev117 said needed a device has now been settled on
  one.** Rather than hand it back, the shipped canary binary was launched
  against an isolated data root and left running: at the crawl point it fetched
  `https://mostaql.com/u/{slug}`, met the challenge, **minted a 346-char
  `aws-waf-token` through its own WebView2** (`Mostaql.WafMint OK`,
  `WafBootstrap attempts=1 successes=1`), retried with the token, received
  **HTTP 200 / 116,490 bytes**, and `ProfileCrawl OK` wrote `profile_snapshots`
  row #1 carrying **14 fields** — `name`, `title`, `bio`, `skills` (91 chars)
  plus all eight `#user-stats` rows, with `completion_rate` and friends
  arriving at 11 characters each, exactly the qualitative band the fixture
  predicted, and `rating` as a one-character `0`. Log lines carry lengths and
  counts only; no token value and no field values were ever printed or
  committed. The throwaway root was destroyed afterwards and the real
  `%LocalAppData%\MostaqlK.Canary` tree's mtime never moved.
- **`MOSTAQLK_TEST_DATA_ROOT` (D65)** is what made that safe: an opt-in
  absolute path that redirects the entire derived app-data tree — Data,
  Settings, Cache, logs and the WebView2 profile — and extends to the named OS
  objects. The OS-identity part is not decoration: without a distinct
  `AppInstanceKey` a test launch redirects into the already-running instance
  and measures nothing, which is exactly what happened to two early attempts in
  this session before the discriminator existed. AUMID, the HKCU Run value and
  the tray temp dir are deliberately *not* isolated, because those are
  persisted system writes and a test run must not leave artifacts in the user's
  system. Guards: absolute paths only, and the override refuses to point at the
  production root. The birth certificate now records
  `dataRoot=ISOLATED(<path>)`, and `ChannelIdentity` is the only file that
  declares the variable (gated).
- **A measured number disproved a shipped design (D64 amended).**
  `ProfileReadEveryNCycles = 20` was chosen on the assumption that a cycle is
  roughly the poll interval. Observation: ~35 s per cycle, because a cycle ends
  only when the listing fetch and the rate-limited enrichment backlog behind it
  finish — so twenty cycles landed at 11½ minutes, not forty seconds, and would
  drift further on a heavier backlog. Replaced with
  `ProfileReadMinIntervalMinutes` (Mostaql 10, default 0 = never): the read
  still happens only on a poll tick, so every reason for borrowing the loop —
  platform gate, pause, check-now, the shared token bucket — survives, but the
  promise is now about minutes, which is what it always claimed to be. The
  cycle counter is gone rather than left as a vestigial field.
- **Android mint written and compile-verified — and labelled as unverified.**
  `Platforms/Android/AndroidWebViewTokenMint.cs` is the system-WebView half of
  the same seam (JS on, off-screen, cookie read through `CookieManager`, engine
  disposed in a `finally`, value never logged). Three Android APIs I initially
  guessed did not exist — a `PackageInfoFlags` invention,
  `Android.Webkit.CacheMode`, and `WebView.GetCurrentPackage` — so the
  capability *probe* was dropped instead of guessed a fourth time:
  `IsAvailable` is now the honest statement "this platform has the API", and a
  device with no provider surfaces as the `null` the interface already defines
  as a normal answer. The file says in its own header that it has not been
  observed solving a challenge on a device, which is the difference between
  this and the Windows half.
- Also fixed: the `ProfileCanon` cref I "corrected" at dev117 pointed at a
  namespace that does not exist (`Core.Analysis.Winnability` — the type lives
  in `Core.Analysis`); it only ever warned on the Android target, which is
  where it was finally visible. `CookieManager.Instance` is nullable and is now
  handled instead of dereferenced.
- Gate at dev118: ParserTests **1000 passed / 0 failed**, CrashPath pass,
  format pass, canary Windows + Android builds clean. Two contract checks were
  themselves wrong and fixed here rather than relaxed: one counted the
  harness's own assertion strings while chasing a "single owner", and one
  grepped for a literal that the code legitimately spells as a constant.

### Added (dev117 — the crawl's answer is proven where it lands: the mapping moved onto the result and runs against real SQLite)

- `ProfileReadResult.ToSnapshot(source)` — the read-to-row mapping now lives on
  the result, not inside the scheduler. Two reasons, one design and one
  practical. Design: this is the line a failed crawl must not be able to cross
  (D39), so it belongs to the data type that carries the answer rather than to
  whichever component happens to schedule it. Practical: it is pure, so it
  links into the headless store harness, whereas `ProfileCrawlRunner` correctly
  depends on `CrashReporter` — the pipeline's own fault sink, shared with
  `PollService` and `EnrichmentWorker` — which would have meant dragging Sentry
  into a SQLite test project or weakening the runner to suit the test. Neither
  was accepted.
- New `TestProfileReadMapping` in `tools/DbMigrationTests`, on its own
  database, proving through the real repository: an ok read stores fields and
  no error kind; **a failed read stores NULL fields even though the caller
  passed values**, keeping its kind for the UI to name; an ok read that found
  *nothing* degrades to `parse_empty` rather than writing an empty success the
  projection would read as a profile; two later failures cannot displace the
  earlier good read; and the writer's JSON round-trips into
  `ProfileFacts.ParseScrapedFields` — including the Arabic band word «جيد جدًا»
  and `rating=0` as an answer rather than an absence. That last pair is dev115
  and dev116 meeting for the first time in one assertion.
- **The first version of this test failed, and the test was wrong, not the
  code.** It asserted "newest ok=1 wins" inside `TestProfileSnapshotIsolation`,
  which deliberately leaves retention rows stamped up to 22 seconds *into the
  future* — so a real row inserted moments later legitimately lost. Rather than
  relax the assertion or reorder the neighbors, the section got its own
  database, which is also what makes the ordering meaningful.
- Also: the runner no longer constructs rows inline or serializes fields
  itself, so `Ok=false → no fields` now has exactly one author in the codebase.
- Gate at dev117: DbMigrationTests all-pass (+8 checks), ParserTests/CrashPath
  pass, format pass, builds 0 warnings 0 errors. What remains genuinely
  unproven is unchanged from dev116: no device has run twenty poll cycles with
  a session linked, so the *scheduling* is contract-checked rather than
  observed — that needs the owner's real install, and is now the only crawl
  claim still open.

### Added (dev116 — the crawl runs: profile read seam, snapshot writer, and a cadence that borrows the poll loop instead of starting a second one)

- `Core/Sources/ISourceProfileRead.cs` is the new per-source seam for reading
  the user's own profile; `Sources/Mostaql/MostaqlProfileRead.cs` fulfils it,
  and `Services/Pipeline/ProfileCrawlRunner.cs` turns the answer into a
  `profile_snapshots` row. This is the first time the token bootstrap does work
  rather than being available: dev114 could reach `/u/`, dev115 could read it,
  and until now nothing asked.
- **The result is a record, not a `Result<T>`, on purpose.** A failed read is a
  normal outcome that still deserves its row, because the snapshot table is the
  evidence trail that lets the page say «the last good read is #14, ten minutes
  ago» instead of going blank — which is exactly what R2.8 asked for («if a
  crawling failed we use the last one passed», D39). A failure writes
  `Ok=false` with `FieldsJson` null and one of the five documented kinds;
  `waf_challenge` is recorded as distinct from `network`, because a disabled
  kill switch and a dead internet look identical otherwise.
- **No new timer, and that was the actual decision (D64).** The v4 documents
  name no profile interval, and §11's own reading is that any such number would
  be invented — so rather than invent a number *and* a second scheduler, the
  existing `PollService` counts its own successful cycles and asks the runner
  whether a read is due. Profile reads therefore inherit the platform gate, the
  pause, «check now», and most importantly the shared `TokenBucketRateLimiter`,
  which is the only thing between a crawl and the 8-req/min Cloudflare ceiling
  §3 measured. Frequency is descriptor data:
  `ISourceDescriptor.ProfileReadEveryNCycles`, default **0 = never**, so a
  source that says nothing is never crawled; Mostaql says 20 (≈10 minutes at
  the 30-second default). A second per-pipeline loop would have had to
  re-implement all of that to be equally safe, and would have drifted.
- `Sources/Mostaql/MostaqlProfileRoute.cs` got its own file for one reason: «a
  username is data, never a path». A stored username is user input, so an
  unescaped `../../admin`, a `?query` or a `#fragment` would turn «read my
  profile» into «fetch an arbitrary page on this host» and then parse the
  answer as a profile. Seven checks prove it on inputs — traversal, query,
  fragment, padding, whitespace, null, and an Arabic username — which a source
  scan could only ever have paraphrased.
- Also fixed while here: `HttpErrors.NotFound` now emits its code through a
  named `NotFoundCode` constant rather than a bare `"HTTP-004"`, for the same
  reason `WafChallengeCode` already exists — a literal that drifts from the
  factory emitting it makes every consumer that compares codes wrong silently.
- Gate at dev116: ParserTests 982/0 (+19 `ProfileCrawlContract`), CrashPath
  pass, format pass, canary Windows build 0 warnings 0 errors. **Honest gap:**
  the runner is proven by its contract checks and by the store's existing
  isolation tests, not yet by a live crawl row — nothing has run the real poll
  loop to cycle twenty on a device. Nafezly's read is the next unit (four
  pages, `nfthly_session`), and the Android mint from dev114 is still the one
  stub.

### Added (dev115 — the /u/ profile is parsed against a real capture, and two of its fields turn out not to be what they were written as)

- `Sources/Mostaql/Parsing/MostaqlProfileParser.cs` reads a Mostaql
  `/u/{username}` page into the derived field shape the profile projection
  already consumes (R1.6), and
  `tools/ParserTests/Fixtures/mostaql/profile_u_scrubbed.html` is the capture
  it is verified against — plan §11.4's order, fixture before claims. The
  parser is MAUI-free, so the harness runs it offline with no network and no
  repository.
- **The capture could only be made behind the token**, which is the point: the
  same route answers 202 anonymously. That makes this fixture the counterpart
  to `catalog_freelancers_excerpt.html` (anonymous) rather than a third copy of
  it.
- **Two measured corrections.** (1) The four rate rows — `إكمال المشاريع`،
  `التسليم بالموعد`، `إعادة التوظيف`، `نجاح التواصلات` — carry a **qualitative
  band word** inside `label.label-rating-*`, not a percentage: eleven
  characters, zero digits. Any code or copy that treats them as rates would be
  quietly wrong, and the completeness count (D62) is safe precisely because it
  counts answers rather than interpreting them. (2) An unrated profile renders
  **five empty stars**, which is a real zero, not an absence — so the parser
  emits `rating=0` and the slot stays answered. The rating row also prints its
  figure wrapped in parentheses («(0)»), which is unwrapped rather than passed
  through.
- **Absence is kept as absence.** The page does not carry
  `total_completed_projects`, `active_projects`, `received_projects`,
  `financial_deals`, `target_band`, `usual_speed_days`, `availability` or
  `category`, so the parser does not ask for them and they stay out of the
  result — which is what makes the «الناقص» list mean something. Eight checks
  assert exactly that, one per invented key.
- **The scrubber's first two versions leaked, and the guard caught it.**
  Replacing `/u/<slug>`, `data-user-id`, avatar attributes and free text still
  left the CDN host inside protocol-relative `<link>`/`<script>` URLs, and
  after that was fixed a name-shaped string survived outside the `<h1>` — in
  `<title>` and the `og:`/`twitter:` meta content, which is the leak surface
  that attribute-by-attribute scrubbing never sees. The builder now derives the
  identity strings *from the page* (slug and display name) and purges them
  everywhere, refuses to write unless five independent checks pass, and the
  committed fixture re-checks both inside `ParserTests` so a future re-capture
  that leaks fails the gate rather than a reader. Inline `<script>`/`<style>`
  bodies are dropped: the stats are server-rendered, so the page's SPA
  bootstrap is not needed to prove the parser and is the densest place personal
  data hides.
- Gate at dev115: ParserTests 963/0 (+26), CrashPath pass, format pass, canary
  - stable builds 0 warnings 0 errors. The read path itself — the seam that
  fetches, the service that writes the `profile_snapshots` row, and the cadence
  that triggers it — is dev116; nothing calls this parser yet, and the profile
  page still reads the seeded snapshot.

### Added (dev114 — the app mints its own WAF token: D53's open spike, measured and closed)

- `Platforms/Windows/WebView2TokenMint.cs` fulfils the `ITokenMint` seam that
  has been honest-but-empty since dev104: the operating system's own WebView2
  opens one `/u/` page invisibly, the interstitial's JavaScript runs, and the
  resulting `aws-waf-token` goes back to the existing provider — which already
  had the TTL cache, single-flight, counters and the D54 kill switch waiting
  for it. The engine is closed after every mint, so no browser process outlives
  a token.
- **D53's spike is now answered with the app's own engine, not borrowed
  evidence.** Measured 2026-11-06: WebView2 157.0.4341.42 minted a 346-char
  token in 0.5–3.0 s with `navigator.webdriver` `undefined`, and a plain
  `HttpClient` replay carrying only that cookie returned **HTTP 200 / 75,864
  bytes** of real profile HTML where the same route without it answered
  **202**. The owner's `mostaql_f_scraper` was run as prior art first and
  passed identically (202 without, 200 with), which is what made the port worth
  doing rather than arguing.
- **UA consistency became part of the seam.** The descriptor already replays as
  Chrome/126, so `ITokenMint.MintAsync` now carries the user agent and the
  engine is told that same identity. Both orderings were measured (truthful
  Edge UA and the descriptor's Chrome/126 — 200/75,864 either way), so the
  choice is stated as self-consistency rather than a claim that the alternative
  failed.
- **Two things the projection taught by refusing to compile**, now written down
  because they contradict how D53 was originally phrased: this app has no
  BlazorWebView, and WebView2 reaches it as the **C#/WinRT projection**, whose
  3-argument factory is `CreateWithOptionsAsync` and whose controller wants
  `CoreWebView2ControllerWindowReference.CreateFromWindowHandle(ulong)`, not a
  bare `HWND`. The shipped mint uses the parameterless factory and passes the
  profile folder and the automation flag through `WEBVIEW2_USER_DATA_FOLDER` /
  `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS`, verified honoured by reading the
  folder back out of the engine. Resolving this took reading the projection
  assembly's own metadata after four build-cycle guesses — recorded so a
  successor does not repeat the archaeology.
- The browser profile lives under the channel's own cache root: canary and
  stable run side by side in the coexistence smoke, and two processes on one
  `EBWebView` folder fight over its lock.
- `MostaqlModule` now selects the mint through
  `partial void AddPlatformTokenMint` with a
  `TryAddSingleton<ITokenMint, UnavailableTokenMint>` fallback, so the Windows
  target registers a real engine, Android keeps saying it cannot, and shared
  code still names no platform. New gate `TestWafMintContract` holds all of
  that: no WebView2 namespace or `CoreWebView2` type outside `*.Windows.cs`,
  the fallback and the variant both present, the UA actually threaded, the
  engine closed in a `finally`, the folder channel-scoped, and **no mint log
  payload able to carry a token value** (anti-vacuity floor: ≥40 shared files
  scanned, ≥3 log payloads inspected).
- Docs: **D53 → DECIDED** with the four spike questions answered (TTL still
  *assumed* at 300 s, not measured; route-scoped-vs-site-wide **not
  established**; fingerprint and webdriver both resolved); **new C20** retires
  R1.10's `GetCookiesAsync`/`HasToken` contract in favour of the shipped shape,
  with the three reasons the written one lost; §9.2 item 7 and §11.1 item 1
  closed, so Mostaql profile fields are no longer held out of the score model
  pending evidence — what remains is the read path itself (parser → snapshot
  writer → cadence), which is code. Android's mint is the one platform still
  unwired.
- Gate at dev114: ParserTests 937/0 (+11), CrashPath pass, format pass, canary
  Windows + Android builds 0 warnings 0 errors.

### Added (dev113 — Nafezly gets a session probe, and its reference file stops claiming what the site no longer gives)

- `Sources/Nafezly/NafezlySessionSignal.cs` + `NafezlySessionProbe.cs`,
  registered in `NafezlyModule`. Measured on the live site with no cookie sent:
  `/profile` answers **HTTP 200, final URL `/login`, 95,061 bytes** — a full
  login page, so neither the status code nor a byte-size ceiling separates a
  dead cookie from a live one. The discriminator is the login page's own title
  («تسجيل الدخول»), and that is the *opposite* mechanism from Mostaql's
  2,219-byte shell under the same 200. Two sites fail a session in two ways, so
  the rule lives in each module and `SessionProbeContract` asserts both shapes
  plus the inequality that proves one shared threshold would be wrong for one
  of them. dev105's note «Nafezly ships no probe, because no nafezly
  session-only URL has been measured here» is now false in the helpful
  direction: it has been measured.
- A fetch failure still answers `Unknown`, never `Expired` (D10), and
  Cloudflare's 429/1015 is the ordinary way this site answers a burst — telling
  a user to re-upload a working session because a rate limit fired would be the
  exact lie D10 exists to stop.
- **C19**: the Nafezly reference file claimed four public read slots. A live
  anonymous profile page (107,894 bytes) yields JSON-LD `Person` = name, url,
  avatar — and nothing else: `المهارات`/`معرض الأعمال`/`عضو منذ` appear zero
  times, `نبذة عني` is a tab link, and an app-gate overlay («حساب المنفذ متاح
  على التطبيق») now sits over the rest. `bio`, `portfolio_count`,
  `offers_count` and `completed_offers_count` are therefore `SessionRead` — §3
  proved them from `/offers` and `/portfolio` with the owner's cookie — leaving
  `name` the only public slot. The ratio is unchanged (a count is a count);
  what changed is the *reason* the page gives for each gap, which is the part
  R2.6 and R1.9 actually govern.
- Verified as far as it can be on this machine: the app launched on the Nafezly
  profile page with `MOSTAQLK_DIAG_NET=1` and logged **zero outbound requests**
  — no Nafezly cookie is stored in this install, so the page correctly reports
  *not probed* rather than guessing at an expiry. The authenticated crawl
  (reading `/offers` + `/portfolio` into a `profile_snapshots` row and
  projecting the counts) is the next unit and is deliberately not half-shipped
  here: it needs a session linked through Settings → the app's own cookie path,
  and no cookie value was asked for, read, or logged in this commit.
- Gate at dev113: ParserTests 926/0 (+14), CrashPath pass, format pass, canary
  - stable builds 0 warnings 0 errors.

### Changed (dev112 — bidders.html loses a probability it was never entitled to, and the parity matrix is measured)

- `profile.html`'s odds block in `bidders.html` read «احتمال الفوز التقديري
  ~22% · لو عُرض المشروع على 100 ملف مثل هذه المجموعة» — the same three errors
  §9.3 item 8 just removed from the feed: a percent sign on a hand-authored
  index (R4.1/D15), the word for probability where D15 rules it a relative
  index, and a counterfactual frequency nothing measured. It now reads «مؤشر
  الفوز في هذا الزحام · 22 · مؤشر نسبي من 100 — ليس احتمالًا ولا نسبة مئوية»,
  and the section tip says «المؤشر محسوب من». D16 says what the number means;
  that is not permission for it to claim a probability.
- Left alone and recorded instead (new §9.3 item 13, the owner's call like §9.2
  item 10): the competitor table's threat column is drawn `8.6 · 7.9 · 7.6` — a
  0-10 scale with a decimal — while R4.1/D15 rule the winnability index is
  0-100. No decision sets a scale for rival threat, so rescaling it would be
  inventing a ruling, and the app has not built the column either.
- The parity matrix ran across the shipped surfaces with the per-source frames
  dev111 made possible — aligned ssim: feed mostaql light 0.753 / dark 0.726,
  feed nafezly light 0.746 / dark 0.720, details mostaql 0.807, details nafezly
  0.800, profile mostaql light 0.752, profile nafezly light 0.760. Every page's
  residual is the same two things: the app's own title band (3-22px depending
  on page) and the named unbuilt features (the feed pill, the rival-threat
  column). No new UI defect surfaced, which is the useful result — the
  remaining distance is stated, not mysterious.
- No C# changed. Gate at dev112: ParserTests 912/0, CrashPath pass, format
  pass, canary + stable builds 0 warnings 0 errors.

### Fixed (dev111 — the parity harness was scoring Nafezly against a Mostaql frame)

- `parity_check.py` now resolves the design side per source
  (`<page>_<source>/design_<theme>.png` first, falling back to the shared frame
  **with a printed warning**), because `capture_designs.py` has written one
  frame per source since the v4 wiring and the reader ignored it. Every
  `--source nafezly` number taken before this commit compared two different
  pages and reported the difference as a score — recorded as C18, with the same
  warning attached to any earlier nafezly figure.
- `profile.html`'s skills fixture is per-source: the page kept one `SKILLS`
  list, so the Nafezly frame drew Mostaql's six chips while the app draws
  Nafezly's two. The boot block now picks from `SKILLS_BY_SOURCE[SRC]` — the
  same reason `DesignDataSeeder` gives the two sources deliberately different
  rows, and the same class of leak as the harness bug: a shared fixture hides a
  cross-source difference instead of showing it.
- Re-measured on the profile page with the correct pairing: nafezly light raw
  0.738 / aligned 0.760 (was 0.734 / 0.757 against the wrong frame), dark
  mostaql 0.692, dark nafezly 0.694. The dark gap against light is the app's
  window title band and palette depth, both named rather than tuned; the
  remaining content differences are the mockup's name/sub-line (needs a
  username no read has produced) and the score pill (Phase 7, owner-blocked).
- No C# changed. Gate at dev111: ParserTests 912/0, CrashPath pass, format
  pass, canary + stable builds 0 warnings 0 errors.

### Changed (dev110 — the feed mockup stops contradicting the shipped feed, and gains the states R1.7 asked for)

- `projects.html` drew the score pill on **one card in ten** while R5.1
  specifies it on the feed row. Every card now carries one: each `<article>`
  got a `data-score`, and a small script appends the unit to the header row, so
  the pill exists on all ten rows or on none. The numbers stay illustrative
  (§9.3 item 5 says so for every figure in these files); what is not
  illustrative is the form — bare 0-100 index, brand-scale band tint, no
  percent sign, no label meaning "match" (D15/D16/D55).
- New `?score=off` state: R5.3's no-profile collapse, which is also exactly
  what the app renders today. A parity harness that cannot express a state can
  only ever report a failure, so the missing Phase-7 pill is now a *comparable
  state* instead of a permanent score penalty — and the gap itself stays
  recorded as blocked, not drawn as done.
- The mockup drew unread rows with a brand wash and **no «جديد» ribbon**, but
  `NewRibbonBadge` has been shipped and bound to `IsUnread` since dev31
  (`ProjectCardWindowsLayout.xaml:291`). The spec was behind the product;
  unread rows now carry the corner ribbon, sized to the app's ~78px triangle
  with a header inset so the pill clears the diagonal.
- Recorded as §9.3 item 12, with the reason each side was wrong: this is the
  same class of finding as the «مشرف عليه» flag, in the opposite direction, and
  it was found by rendering both and looking rather than by reading either.
- No C# changed. Gate at dev110: ParserTests 912/0 (the version contract now
  documents dev110), CrashPath pass, format pass, canary + stable builds 0
  warnings 0 errors.

### Added (dev109 — v4 D63: the currency marker sits where the site puts it)

- `Core/Sources/CurrencyPlacement.cs` + `ISourceDescriptor.CurrencyPlacement`
  (default `Suffix`, so nothing changes for a source that says nothing): the
  marker's side of the amount is now a fact the module supplies.
  `BudgetFormatter` reads it instead of always appending, and both call sites
  pass the descriptor's value.
- Why it is a defect and not a style choice: §4.1 read
  `الميزانية $100.00 - $250.00` off a real Mostaql page and `10 - 25 $` off a
  real Nafezly fixture. The app printed the second form for both, so every
  Mostaql budget was labelled in a grammar that site never uses — the same
  class of error D49 folded into v4 for `CurrencySuffix` itself, one field
  further along.
- Found by putting the two renders side by side, not by reading the code: the
  details page at `1300101` showed `2,500 - 5,500 $` where its own mockup shows
  `$ 2,500 - 5,500`. After the change the app prints `$ 2,500 - 5,500`, which
  is what the site prints.
- `CurrencySuffix` keeps its name even though it is now placement-neutral:
  renaming a member every source module implements buys nothing that one doc
  line does not already say.
- New gate `tools/ParserTests/CurrencyPlacementContract.cs` (+10 checks): the
  two measured raw strings must render into the two measured display forms, the
  default must not change the shipped output, the formatter must name no site
  (quoted-literal and `SourceId.` form, the house rule — not the bare word,
  which matches the app's own namespace `MostaqlK` and was this gate's first
  false positive), and every budget call site must pass the placement, with a
  `calls >= 2` floor so the scan cannot pass by finding nothing.
- Also fixed in this commit: the alignment helper landed at dev108 pasted the
  app capture at `(-dy, -dx)`, the opposite of what its own offset search
  means, so the "aligned" score was the page shifted twice as far off — which
  is why an aligned ssim came out *lower* than the raw one. The convention is
  now stated in the function and the report reads as a direction («app content
  is 22px below and 8px left of the mockup»), and the aligned pair scores
  better than the raw pair on all three v4 pages.
- Whole-surface parity state, measured rather than assumed: profile aligned
  ssim 0.752, project-details (mostaql) 0.809, project-details (nafezly) 0.797,
  projects feed 0.738 raw / better aligned. The residual on every page is the
  same constant — the app's own title bar (~22px) and an 8-9px gutter — plus
  three named gaps: the score pill (owner-blocked on the weight table), the
  feed's «جديد» ribbon which no v4 mockup draws, and the pipeline column drawn
  busy in the mockup while the parity launch skips the pipeline. Those three
  are the next work, and two of them are mockup fixes.
- Gate at dev109: ParserTests 912/0 (+10), CrashPath pass, format pass, canary
  - stable builds 0 warnings 0 errors.

### Added (dev108 — v4 R1.8's read half: the reference slots a crawl filled are shown as facts)

- `ProfileCanonField` gained `ShownAsFact`, and `ProfileCompletenessEngine` now
  returns the filled read slots it is marked on, with the site's own text
  (`ProfileFact(Key, LabelAr, AxisAr, Value)`). Which slots deserve a card is a
  judgement about that site, so it is module data: Mostaql marks six
  (portfolio, rating, reviews, completed, active, completion rate), Nafezly
  marks two. The rule the gate holds: a card is a **read** slot with no custom
  probe — the typed facts already wear an editable cell, and one value shown
  twice on one page is two chances to disagree.
- `ProfileFacts.ScrapedValue` returns the read's string or null, and the app
  prints it verbatim. No formatter was added, because re-uniting «100.00%» or
  «20 سبتمبر 2024» would be the app claiming it knows better than the page it
  read.
- Both profile layouts render the cards, and the desktop band is now the
  mockup's `.me` row exactly: a three-column `Auto,*,2*` Grid — stage · text ·
  cards — so the cards wrap 3-up beside the portrait instead of under it, and
  the band keeps the mockup's ~170px height. An intermediate pass put them
  under the text, which made the band ~300px tall and pushed every section
  below it down by ~150px; that self-inflicted drift is recorded below because
  it is the reason the harness changed.
- `ProfileEntryViewModel` exposes `SiteFacts` / `HasSiteFacts` /
  `SiteFactsKickerAr` («6 من 25 خانات المرجع قرأها التطبيق · لا تُعدَّل هنا»),
  so the section states how much of the reference it is, instead of presenting
  six numbers as the whole file.
- **Fixed a defect the parity capture found and the suite could not see
  (C17):** `LoadAsync` awaited the session probe — a live `GET /dashboard/bids`
  — *before* the try/finally that ends the loading state. With a site that does
  not answer, the profile page sat on its shimmer showing nothing it already
  had on disk; the log recorded the request with no status 40 s later. The page
  now renders the stored profile and the measurement first and probes
  afterwards, inside an 8-second budget whose timeout answers `Unknown` — never
  `Expired`, which is exactly what D10 forbids for something the app did not
  observe. `TestV4ProfileRenderDoesNotWaitOnNetwork` asserts the order in the
  file, the budget, the Unknown-on-timeout rule, and that no other view-model
  awaits a probe.
- `profile.html` derives its cards the same way now: the hand-authored `FIELDS`
  array is gone, `CANON` carries `shown:1`, and `shownFacts()` filters the
  active source's canon against the read. The deleted array carried values no
  reference slot produces («فوزك في نطاقك 2/6», «سجل العروض 26»), which is how
  a mockup starts inventing data the app cannot show.
- **The parity harness now measures alignment before it scores (the
  `take-a-breath` decision on this commit):** `parity_check.py` gained
  `best_fit_shift` + `shift_copy`, a coarse-to-fine offset search over the two
  captures, and prints
  `content offset dy=… dx=… (mean abs diff X raw -> Y aligned)` plus a second
  score for the aligned pair. No new dependency — numpy and PIL were already
  the scorer's own. The reason is concrete: for two commits the profile score
  was read as "the components are wrong" when the measurement was a ~80px
  vertical drift, and the only thing that found it was a throwaway landmark
  probe. The offset is now reported instead of being absorbed into the UI, and
  the raw score stays printed so a real shift cannot hide inside the
  correction.
- Parity evidence for this page, in order: v3 the stage with no ring painted,
  v4–v6 the page frozen on its loading shimmer (the C17 defect), v7 the read
  cards in a band below, v9 the cards inside the band but the band grown to
  ~300px, v10 the mockup's own three-part row — content offset down from dy=+80
  to dy=-18, and the page now reads as the mockup by eye: same header, stage at
  the reading start with «أنت» and the swept ring, 3×2 read cards to its left,
  skills and fact cells below. What still differs is stated rather than tuned
  away: the app's own title-bar row (no mockup has window chrome), Arabic font
  metrics, and the mockup's name/sub-line, which needs a profile read that has
  never written a username and is absent for that reason (R6.9).
- Gate at dev108: ParserTests 902/0 (+29 across the two new gates), CrashPath
  pass, format pass, canary + stable builds 0 warnings 0 errors.

### Added (dev107 — v4 plan §5's avatar stage, found by putting the app next to the mockup)

- `UI/PlatformComponents/AvatarStage/AvatarStage.cs` — the portrait disc, the
  reference ring and the tap as one unit
  (`Diameter`/`PhotoPath`/`Initials`/`PlaceholderText`/`Ratio`/`BadgeText`/`HasSession`
  - a `PickRequested` event), composing dev106's `CompletenessRing` instead of
  redrawing it. Three face states in the mockup's order: photo, initials, else
  the word the mockup itself prints («أنت»). It is not `RailAvatar` — that cell
  navigates and falls back to a dot because a rail has no room for a word — and
  the reason is written in the unit's own doc rather than left to be
  rediscovered.
- Both profile layouts now bind the stage (168 desktop, the mockup's own
  geometry; 112 phone) and their hand-rolled 72px disc +
  `Image Source="{Binding AvatarPhotoSource}"` are gone, along with
  `ProfileEntryViewModel.AvatarPhotoSource`: the stage resolves the path the
  way the rail does, and a property with no consumer left is deleted rather
  than kept as a second way to be wrong.
- `HasSession` feeds the mockup's `.stage.manual` edge — brand-coloured instead
  of hairline, meaning «the photo is yours to supply, because the site cannot
  be read». It comes from the D10 probe
  (`ProfileEntryViewModel.HasLiveSession`), so the outline says what the app
  actually knows, and `NotProbed` counts as not-read rather than as a dead
  cookie.
- Pressing the portrait runs the page's existing `ChoosePhotoCommand`, so the
  two affordances cannot drift into two storage paths.
- **The bug this commit is really about, and the parity run is how it was
  found:** dev106's ring rendered in the app but not inside the stage, and the
  disc printed no word — while every bound value was correct. A bindable
  property whose bound value equals its default never raises `propertyChanged`,
  so a control that applies its state only from those callbacks starts life
  unsized and invisible; the ring's canvas measured nothing and the label's
  text was still empty. Both controls now apply their own default state in the
  constructor, and
  `ParserTests/V4Completeness.VerifyPortraitControlsApplyTheirDefaultState`
  holds that rule structurally (+11 checks) — including a scan that forbids
  either profile layout from re-rolling its own disc.
- Parity evidence:
  `tools/parity_check.py --page profile --theme light --source mostaql`
  captured three versions — v1 the 84px ring with an empty centre, v2 the 168
  disc with no ring painted and no word, v3 the stage as drawn in
  `profile.html`: brand disc, «أنت», arc swept to 88%, «8.8/10» badge at the
  corner. The remaining top-right divergence is the mockup's name/sub-line
  («مهندس برمجيات · مصر · …»), which the app does not render because no profile
  read has ever written a username — an absent section, not a broken one
  (R6.9), and the same unbuilt site-facts grid §5 already lists.
- Gate at dev107: ParserTests 873/0 (+11), CrashPath pass, format pass, canary
  - stable builds 0 warnings 0 errors.

### Added (dev106 — v4 D62: اكتمال becomes a count over each source's own reference profile)

- `Core/Sources/ProfileCanon.cs` — the reference file as module data: a slug,
  an Arabic label, a display group (R2.4's six axes are grouping ONLY), how the
  slot is filled (`UserEdits` / `PublicRead` / `SessionRead`) and an optional
  probe that defaults to the scraped key of the same slug.
  `ISourceDescriptor.ProfileCanon` exposes it, defaulting to null, which means
  no ring rather than a zero (R6.9).
- `Core/Analysis/ProfileCompleteness/ProfileCompletenessEngine.cs` —
  source-blind: it walks the module's own order and answers filled-over-total,
  the ordered missing list R2.6 asks the row to store, and the ratio the ring
  draws. **No weights and no thresholds on purpose.** A count is the one
  completeness figure that is defensible while §9.2 item 10 still holds the
  winnability weights open — nothing measured them, so nothing is authored here
  either (D44's discipline, applied).
- Two canon modules carry the field sets:
  `Sources/Mostaql/MostaqlProfileCanon.cs` (25 slots, the owner's extractor
  schema of §4.8 minus what §4.8 says is not a fact about a person) and
  `Sources/Nafezly/NafezlyProfileCanon.cs` (9 slots, because §3 found this site
  publishes less). Different denominators by data alone; no code anywhere
  compares them.
- Absent from the canon with the reason written down, not silently:
  `avatar_url` (D52 already ruled a photo moves nothing),
  `skills_count`/`skills_str`/`member_since` (duplicates of slots already
  counted — one fact would weigh three times), `metadata`/`rank`/`scraped_at`
  (extractor plumbing), and the services group (§3 found it empty in all ten
  files analysed, so it would subtract from everyone while measuring nothing).
- New units (`docs/UNITS.md` rows in this commit): `CompletenessRing`
  (`UI/PlatformComponents/CompletenessRing/`) — `Diameter`/`Ratio`/`BadgeText`,
  unpainted centre and input-transparent so the avatar face underneath still
  takes the taps, `FlowDirection` pinned LTR because a sweep is physical
  geometry. It owns NO ticker: the figure is a pure function of state, one
  `Invalidate()` per change, so there is no per-frame callback that could throw
  into WinUI, and the mockup's 450 ms dash transition is deliberately not
  ported (a motion that carries no information still has to pass
  `MotionPreferences`). `CompletenessRingDrawable` (`IDrawable`, the repo's
  only custom-drawing idiom) paints track in `ThemeTokens.Border` and arc in
  the live `BrandPalette.Brand`, so a source morph repaints it for free.
- `ProfileEntryViewModel` is the caller: it reads `descriptor.ProfileCanon`,
  the newest **usable** snapshot's `fields_json` (a failed crawl is never read,
  R2.8), re-measures on every edit through the same path that sets the dirty
  flag — R2.5's promise that filling a row visibly raises the figure, before
  anything is saved — and stores the exact missing list into
  `user_profile.completeness_missing_json` on save. Both layouts gained «الناقص
  مقابل الملف المرجعي», split by WHY each slot is empty: you type it, a public
  read yields it, or the site sends it to nobody but a session. Three headings,
  no advice (R1.9).
- `ProfileEditCell.Clear()` now notifies after the value is gone; the old order
  measured the value it was about to discard.
- `DesignDataSeeder` seeds two mock reads (and purges them with the mock
  profiles via `PruneToNewestAsync(source, 0)`) so the read path runs in the
  app instead of being dead code, with only the field set mocked —
  `http_status`/`body_bytes`/`pages_read` stay NULL because those columns exist
  to record real attempt evidence and a fabricated number there would poison
  the diagnostics they were added for.
- Gates: `tools/ParserTests/V4Completeness.cs` — three new gates, +139 checks
  (canon well-formedness and slug form; an unread unfilled profile is exactly
  all gaps; typing raises the figure; a read fills exactly the read slots; one
  fact set scores differently per source; the engine names no source and holds
  no field list; the page reaches the ring through the descriptor; and the
  scraped-field reader's strictness — blank string, empty list and non-object
  are all «not read»). ParserTests 723 → **862**, 0 failed; DbMigrationTests
  all-passed (both harness csprojs needed the new links).
- **Found and recorded, not worked around:** `profile.html`'s اكتمال is drawn
  from a five-axis threshold curve (`axes()`: portfolio ≥4 → 10, ≥2 → 4, else
  0. averaged to «7.5/10», and its `cmp-tip` explains that averaging to the
  user. The app does not implement it and dev106 makes the disagreement
  explicit in **§9.3 item 11** rather than letting a spec describe an algorithm
  no code contains. Re-basing the mockup onto the canon is the next commit's
  Phase 9 work.

### Added (dev105 — v4 D10: the app can now tell an expired session from an empty profile, and says which)

- `Core/Sources/ISourceSessionProbe.cs` — five states, including the two that
  exist to stop a lie: `Expired` (the route answered 200 with the logged-out
  shell) and `Unknown` (the fetch failed, which is NOT evidence about the
  user's cookie). `NotProbed` is the honest default for a source that ships no
  probe.
- `Sources/Mostaql/MostaqlSessionProbe.cs` fetches `/dashboard/bids`;
  `MostaqlSessionSignal.Classify` is the rule, and it lives in its own file
  with no dependency on the fetcher so the headless suite can drive it against
  the shapes §2.4 measured. Discrimination is by body markers and byte mass,
  never by status code — a dead Mostaql session is HTTP 200, and that equality
  is the entire reason this type exists.
- The threshold (8,192 bytes) sits strictly between the two measurements
  (2,219-byte `accounts.hsoub.com` shell, ~200 KB real page), and the gate
  asserts that inequality rather than trusting the number: below both and every
  page reads expired, above both and every shell reads alive.
- The profile page gained its caller. `ProfileEntryViewModel` probes only when
  the source declares sessions matter, ships a probe, AND a session is actually
  stored — so a user who never linked a cookie is not told their session
  expired. The «ما تفتحه الجلسة» section appears when the probe said something
  and carries the reason in its own words; everywhere else it is absent, not an
  empty locked box (R6.9, D11).
- Nafezly ships no probe, because no nafezly session-only URL has been measured
  here; inventing one to fill a dictionary would be the same fabrication the
  facts-not-guesses rule exists to stop.
- New gate `TestMostaqlSessionProbeDiscriminatesByBodyNotStatus` (+6): shell →
  Expired, real page → Alive, WAF interstitial → Blocked (not the user's
  fault), large-but-wrong-title → Unknown, empty → Unknown, plus the threshold
  inequality.
- Verified on device: `profile__mostaql__light` renders at 60.46% raw / 99.09%
  palette with the section correctly ABSENT — no session is stored on this
  machine, which is the state the gate cannot fake.
- Gates at dev105: ParserTests 723/0 (+6), canary build 0 warnings 0 errors.

### Added (dev104 — v4 Phase 5, the half that can be verified: the token seam, the kill switch, and the reactive retry)

- `Core/Sources/IWafTokenProvider.cs` — the contract, deliberately four
  members, in shared code; `NoWafTokenProvider` as the honest default. Which
  site needs a token and how it is minted stay module-side, so shared HTTP
  never learns an origin's name (§1 I1).
- `Sources/Mostaql/MostaqlWafTokenProvider.cs` — the real machinery: the D54
  kill switch read from the module's own settings key, a 300 s TTL cache
  (`TokenTtlSeconds`, named so a successor sees it is tuned and not derived),
  single-flight behind a bounded gate so thirty concurrent 202s cannot open
  thirty engines, attempt/success counters, and `Invalidate()` for the case the
  prior scraper's log showed (30 challenges against 8 bootstraps — a token that
  ages out is corrected by the next 202, not by a clock).
- **What is NOT claimed:** the mint itself. `ITokenMint.IsAvailable` is false
  behind `UnavailableTokenMint`, so `IsEnabled` is false, `TryMintAsync`
  returns null, and the fetcher keeps its typed `WafChallenge` error. This app
  has no WebView infrastructure at all (verified: the only `WebView` match in
  the repo is a comment), and writing speculative WebView2 code I cannot
  compile against a real challenge would be shipping exactly the unverifiable
  claim I have refused to ship. The headless spike proved the approach; the
  in-app mint is the open half, and it needs a device.
- `MostaqlFetcher` now splits into one attempt plus a public wrapper that
  retries ONCE on the WAF signal only, matched by error code
  (`HttpErrors.WafChallengeCode`) rather than by message text, and invalidates
  a token that just failed instead of carrying it. With no provider, no token,
  or the switch off, this is byte-for-byte the old single attempt.
- Mostaql gains its first settings contribution: the per-source toggle, shipped
  ON with the switch available, exactly as D54 ruled.
  `configuration-reference.md` gained its row, and the doc-coverage gate now
  enumerates contributed module keys too — the old reflection only saw
  `SettingsKeys`, so a module-local switch could be undocumented and green.
- New gate `TestV4NoSecretsAndNoTokenVocabularyInSharedCode` (G-nosecret): the
  bot-filter vocabulary may not appear in shared dirs, no snapshot writer or v4
  migration may name a cookie/token, and the provider's log payload may carry
  counters only. It failed four times while being written, and each failure was
  the gate's fault, not the code's: it was flagging SQL comments that *state*
  the rule, punishing `CancellationToken` for containing "token", and its own
  floor was a guess. Fixed to strip comments in both dialects and match
  case-insensitively, with the reason recorded inline — a gate that flags its
  own documentation gets muted inside a week.
- Gates at dev104: ParserTests 717/0 (+8), canary build 0 warnings 0 errors.

### Changed (dev103 — v4 Phase 9: the tracked parity tools can actually reach the v4 surfaces)

- `tools/capture_designs.py`: the page list gains `profile`, `bidders`,
  `performer-profile`, and a `--design-root` that names which mockup folder is
  being served. Before this the script assumed `.repertoire/design/mvp/` and
  nothing else, so adding a v4 page to the list would have captured a 404 and
  scored it as a design mismatch. The root and the page list are now checked
  together and the run refuses to start when they disagree (verified:
  `--design-root .repertoire/design/mvp --pages profile` exits 1 with the
  missing page named). `--sources` captures each platform's own reference
  frame, because these pages switch content on `?source=`.
- `tools/parity_check.py`: `launch()` now always passes `--skip-onboarding`,
  `--seed-design-data=v3` and `--source-id=`. Their absence was not a nicety —
  on a fresh store the command captured the wizard, and on a used store it
  captured whatever the last real crawl left behind, so the same invocation
  scored two different screens depending on the machine. `--source` is exposed
  for the same reason: a v4 page under the wrong source is a different page,
  not a colour variant.
- `tools/run_visual_parity_tests.py`: `profile` joins the Android screen list,
  and a missing baseline is now a FAILURE instead of a printed line that
  `main()` threw away — the old loop discarded every result, so a run that
  scored nothing still exited 0. The mobile profile baseline genuinely does not
  exist yet (`design/postmvp/mobile/` has no profile page), and the run now
  says so and exits 1 rather than pretending.
- Honest gap, recorded rather than papered over: the richest harness in this
  repo, `tools/v3_parity.py` (the 14-state matrix, PrintWindow normalization,
  landmark checks), is excluded from git by the owner's own `.git/info/exclude`
  entry of 2026-10-22. Every v4 capture in this changelog was produced with it.
  A fresh clone therefore cannot reproduce the matrix from tracked tooling
  alone — that is the owner's standing choice about those assets, not something
  to work around by adding a parallel tool, and it is worth knowing before
  anyone treats the tracked scripts as the whole pipeline.
- Gates at dev103: all three tools parse and their guards behave; app code
  untouched, so the full gate is re-run for the version contract only.

### Added (dev102 — v4 D22/D23/D52: the rail carries the user's own identity, and the photo survives a version bump)

- New unit `UI/PlatformComponents/RailAvatar/RailAvatar.cs`: a 40px circle in
  D23's three states — photo, initials, dot — with a transparent Button on top
  so `Sidebar_AvatarButton` reaches UI Automation and the keyboard (the
  dotnet/maui#4715 workaround every rail cell already uses). Colors ride
  `SetDynamicResource`, so a morph or theme flip repaints it with no code of
  its own. The photo gets an `EllipseGeometry` clip because a `Border`'s
  `StrokeShape` rounds its own frame, not the image inside it.
- Tapping it opens the ACTIVE source's profile page. The rail navigates rather
  than raising an event, because it already resolves contributed-page routes
  for its own cells — so no host layout changed.
- **D22's trial ambiguity, resolved and recorded (D61) rather than silently
  picked**: the decision says "avatar top of the existing rail" with "fallback
  = replace brand mark". The avatar sits BELOW the app mark. Replacing the mark
  to host a circle that is empty for every user until a profile read exists
  would destroy a recognizable identity to test whether that was wrong, and the
  rail would show it.
- `Services/ProfileAvatarStore.cs` + `ProfileErrors.cs` (`PROF-001..003`): one
  file per source under `AppPaths.AvatarDirectory`, copied (never moved — the
  picked file belongs to another app), written through a `.part` name then
  moved over so an interrupted copy cannot leave the rail pointing at half an
  image, and never re-encoded.
- **D52's actual requirement**: the directory is built from `DataDirectory`
  because the first-launch migration recurses `Data` and `Settings` and nothing
  else. A sibling folder would work until the next version bump, then quietly
  drop the user's picture. New gate `TestV4AvatarLivesInTheCopySet` asserts the
  composition, the temp-name write, and the copy-not-move rule — the kind of
  failure no runtime test catches, only reading does.
- The profile page gained the «صورتك» stage (choose / remove). The mockup's «من
  ملفي العام» option is deliberately NOT offered: reading the site's own photo
  needs a profile read that does not exist yet, so it is absent rather than
  dead (R6.9).
- Verified on device: the rail head shows the dot for a user with nothing
  saved, the stage renders with its empty circle and the choose affordance, and
  `profile__mostaql__light` moved 60.05% → 61.23% raw / 81.23% → 83.05%
  structure with the new section.
- Gates at dev102: ParserTests 709/0 (+5), canary build 0 warnings 0 errors.

### Added (dev101 — v4 R5 surface 2: «من تقدمّوا للمشروع» on the details page, capability-gated and proven on device)

- `ProjectDetailsViewModel` reads the stored offer rows and both details
  layouts render them — name, the site's own truncated offer text, and a «بلا
  معرّف» mark on the one row whose person id the page never carried. Gated
  twice over: the source must claim `HasBidderRows` (nafezly now does, mostaql
  does not — R4.9) AND the project must actually have rows, so the section is
  absent rather than empty (R6.9).
- Nafezly claims `HasBidderRows` only now that dev99's extractor exists and is
  proven on real markup. New gate `TestV4CapabilityNeedsExtractor` enforces
  that ordering generally: a claim with no extractor in the same module fails,
  mostaql is asserted NOT to claim it, and shared code is asserted to reach the
  section through the capability rather than a source name.
- Two defects the captures caught, both real and both fixed: the bidder fixture
  seeded five rows beside a project whose own «العروض المقدمة» said four — one
  page holding two truths — so the count is now a single constant
  (`V3NafezlyDetailsProposalCount`) and the seeder THROWS at seed time if the
  rows and the count disagree; and the unresolved row's template put its name
  in two grid columns, which drew the name and the caption on top of each
  other, then dropped the name entirely after the first fix. Verified frame:
  four rows, four in the strip, «Shenouda Tharwat · بلا معرّف» legible, and
  mostaql's details page unchanged at no section.
- Gates at dev101: ParserTests 704/0 (+4 capability gates), canary build 0
  warnings 0 errors.

### Added (dev100 — v4 R3.5: the bidder rows a detail crawl finds now reach storage on their own)

- `ProjectDetails.Bidders` carries the rows from the parser into the pipeline,
  `NafezlyDetailParser` fills it from the SAME root node it already counted
  offers on (so the feed's «عدد المتقدمين» and the bidder list can never become
  two truths about one project — asserted equal in the gate), and
  `EnrichmentWorker.PersistBiddersAsync` writes them through
  `IProjectBidderRepository` for that source and that site project only.
- Threading was three constructors (`SourcePipelineFactory` → `WorkerPool` →
  `EnrichmentWorker`), all resolved from DI, so the per-source pipeline the
  factory already builds now owns a bidder store like it owns the project and
  owner stores.
- An empty bidder list is NOT written. A crawl that saw no offers is evidence
  about the attempt; R2.8's rule that a failed read never replaces good
  evidence applies one table earlier than the snapshot store it was written
  for. A failed bidder write is reported through `InteractionLogger.Failure`
  and cannot lose the project the user is waiting on — the details row already
  landed.
- Gates at dev100: ParserTests 700/0 (+1 model-carries-rows check),
  DbMigrationTests all-passed, canary + stable builds, format pass.

### Added (dev99 — v4 R3.4: bidder rows are now read and stored, and one real page proved the identity gap is not hypothetical)

- `Models/ProjectBidder.cs` +
  `IProjectBidderRepository`/`ProjectBidderRepository` + DI, and
  `Sources/Nafezly/Parsing/NafezlyBidderParser.cs` — module-side, naming
  nafezly's own `offer-order` / `profile-app-gate` / avatar-URL shapes the way
  `NafezlySelectors` does, so shared code gained no branch. §4.2's complaint
  was that the shipped parser counted these rows and threw the identities away
  (`NafezlyDetailParser.cs:156` produced a number only); it now produces the
  people.
- Identity is the numeric user id inside the avatar URL (R3.2). Amount,
  delivery days and offer state are **null** on an anonymous offer row because
  the page does not show them — the parser does not read a price out of offer
  prose, and the competition factor renormalises over what is real (R4.4).
- **Measured on the real fixture, this session:** `detail-open.html` carries 72
  offer rows and exactly ONE has no avatar id at all (row 51, «Mahmoud Mohamed»
  — an image tag whose `src` matches no avatar path). So the unresolved-rival
  case R4.13 was written for exists in today's markup, at about 1 in 72.
  Dropping that row would have silently shrunk the depth the score measures, so
  it is kept under the site's offer id in a separate key space (`offer:422149`)
  and marked unresolved.
- `IsResolvedIdentity` is DERIVED from the key prefix rather than stored in a
  column. The first version stored a flag beside the key and `DbMigrationTests`
  caught it coming back wrong after a round trip — two sources of truth for one
  fact, disagreeing. The prefix is the state.
- `OfferId` is read and asserted but deliberately not persisted:
  `project_bidders` has no such column, and adding a migration for a
  non-identifying field is not this row's job.
- New gates: `TestNafezlyBidderRows` (real fixtures; asserts the 72/71 split,
  unique keys, verbatim site-truncated text, no fabricated price, and that the
  identity count equals the proposal count the card already shows — otherwise
  the feed and the bidder list would be two truths about one page) and
  `TestBidderRowsArePerSourceAndPerProject` (same site project id + same
  performer id stay two rows one per source; a re-crawl REPLACES; a mostaql
  re-crawl leaves nafezly's row standing; the same bidder on two projects is
  two rows).
- Gates at dev99: ParserTests 699/0 (+11), DbMigrationTests all-passed (+7),
  canary build 0 warnings 0 errors.

### Changed (dev98 — v4 D57: the details renderer stops knowing what a field is, so a new field kind is one module-side entry)

- `FieldSpec` gained `LabelAr`, `Resolve`, `IsMoney` and
  `RequiresExecutorInfo`, all additive with defaults so every existing
  `new FieldSpec(...)` call site compiles unchanged. The Arabic label and the
  value retrieval now travel with the field the source declared.
- `DetailSchemaRenderer` lost its `FieldLabels` dictionary, its `ResolveValue`
  switch **and the `_ => null` arm that made an unregistered key invisible**,
  plus the two key-name branches (`spec.Key == "executor_name"`,
  `spec.Key == "budget"`). It is a pure walker: skip structural keys, skip a
  row whose declared capability is absent, ask the field for its own label and
  value, omit when there is none. A spec missing either half throws in DEBUG
  and reports through `FaultSink` (the `DeferredPreferences` seam) in release,
  wired to `InteractionLogger`.
- Both descriptors now state their own rows (mostaql 11, nafezly 7 including
  the executor row, which says `RequiresExecutorInfo: true` instead of being
  recognized by name in shared code). New pure helper
  `Core/Formatting/FieldValueText` supplies
  `NonEmpty/Days/Count/Percent/Proposals` for modules to compose — a vocabulary
  of functions, not a table of known keys.
- New gate `TestV4SchemaFieldSelfDescription`: every non-structural SchemaMap
  key must carry a label and a retrieval, floor `scanned >= 18` so a source
  deleting a field cannot pass vacuously. The pre-existing
  `TestB4DetailSchemaRenderer` suite passed untouched, which is the actual
  proof the rendered rows did not change. Recorded honestly inside the gate:
  the throw/report path is not exercised headlessly, because a fake
  `ISourceDescriptor` costs ~30 members for one assertion.
- Gates at dev98: ParserTests 688/0 (+39 self-description checks), canary build
  0 warnings 0 errors, full gate re-run after the bump.

### Fixed (dev97 — v4 profile: the empty state, and the unfilled cell that was lying about being data

- Capturing the page with the fixture purged
  (`--seed-design-data=off --default-page=profile`) exposed a real lie: «لم
  تُحدَّد» rendered in the same 26px bold primary ink as a scraped value, so an
  unanswered field looked like an answer. Unfilled cells now render smaller in
  `TextMuted` through the details decision strip's own two-label trick (no
  color literals in code, which the shared-code gate would flag). Verified on
  device in both registers and both brands: mostaql/light filled, nafezly/dark
  empty.
- Same capture pass proved the rest of the state matrix the mockup never draws:
  the wizard-skipped note («لم تُجب عن هذه الحقول بعد…»), the skills row
  correctly absent when there are no skills, the add-skill affordance still
  reachable, and nafezly's amber brand sweeping chips, rail tile and section
  header through `BrandTokenSet` with no page-side color.
- §9.3 item 7 records the mockup defect this surfaced: `profile.html` has no
  empty state at all, so the app's wording here is the app's, not the design's.
- Gates at dev97: canary build 0 warnings 0 errors; full quality gate re-run
  after the bump.

### Added (dev96 — v4 profile parity pass: the entry form now looks like profile.html, and the fixture proves isolation

- Parity harness extended to the new page (`PAGES += profile`, mockup dir
  pointed at `v4-analysis`) and the first real captures taken:
  `profile__mostaql__light` 60.05% raw / 81.23% structure / 99.09% palette,
  `profile__nafezly__light` 59.53% / 81.08% / 99.41%, neither blank. The
  residual gap is the mockup's portrait/history/session sections, which are
  ABSENT from the app on purpose (their data has never been read) — the number
  is reported as that, not smoothed over.
- Three defects the captures exposed, all fixed: the three fact cells were a
  right-packed text row and are now EQUAL-WIDTH framed cards spanning the
  content column with the value centered and «تعديل» in the corner (the
  mockup's `grid grid-cols-3`); the section had no dividing hairline above it;
  and the cell copy merged two different lines into one — the mockup's second
  line is the CURRENCY for the band, «أيام» for delivery and «لمشروع جديد» for
  availability, with the explanatory clause on its own third line. The band's
  currency now comes from `descriptor.CurrencySuffix`, so the page labels a
  price band per source without shared code naming one.
- `user_profile_tags` reads gained `ORDER BY rowid`. Without it the same
  profile rendered its skill chips in a different order between launches — the
  capture showed «Pandas» landing mid-row — and tag order is user-entered
  meaning, not an accident.
- The parity fixture grew profile rows (`--seed-design-data=v3` writes and
  `=off` deletes them through the real repository). The two sources
  deliberately get DIFFERENT values so a cross-source leak would be visible in
  the screenshot itself, and `--default-page=profile` was added to
  `StartupPage` so the page is reachable headlessly.
- Rendered proof on device, both sources: nafezly's frame carries its own two
  skills, its own 10–25 band, 7 days and «بعد أسبوع», its own amber brand on
  chips and rail tile, and its own «نفذلي» chip — the per-source profile read
  (R1.1) and the palette morph (B1b) working together on a v4 surface, not
  asserted.
- `UserProfileRepository.DeleteAsync` added (per-source, transactional) with
  two new `DbMigrationTests` checks: it removes the row it was asked to remove
  and leaves the other source's row and tags untouched.
- Gates at dev96: DbMigrationTests all-passed (+2), canary build 0 warnings 0
  errors.

### Added (dev95 — v4 Phase 8 surface 1: the profile entry form, the second writer of the profile model (R2.1/R2.2, D2)

- `Features/Profile/` — `ProfileEntryViewModel` + `ProfilePage` +
  `ProfileWindowsLayout` + `ProfileMobileLayout`. The page edits ONLY what the
  platform cannot tell us: the structured skill tags and the three
  self-declared facts the factors consume (B4 price band, B5 usual delivery, C4
  availability), each edited in place exactly as `profile.html` does it.
  Nothing scraped is editable here, and nothing that has not been read is
  rendered at all — the site-facts grid, read log, session section, charts and
  completeness ring are ABSENT because their data does not exist yet
  (R6.9/D11), not shown empty.
- Two deliberate deviations, recorded rather than hidden: the mockup's «تسليمك
  المعتاد» is a select whose last option «أبطأ» has no number, while the column
  is `usual_speed_days INTEGER` — so delivery is an honest numeric day entry
  instead of inventing a value for a word; and the rail entry uses the
  `ISourcePageContribution` seam (v4 is its FIRST consumer — the seam had no
  implementer since v3) rather than the D22 avatar, which still needs the photo
  pipeline.
- R2.1 landed with it: `SettingsKeys.QueryParams` is now a DERIVED output.
  `OnboardingStateService` writes the wizard's interests into
  `user_profile_tags` per source (the first of the two writers) and the page
  re-derives the same string through the same `OnboardingQueryComposer`, so
  editing a skill can never silently wipe the feed filter the wizard chose.
- New gate `TestV4ProfilePageContributions`: scans `Sources/**` for
  `ISourcePageContribution` implementers with a `scanned >= 2` floor, checks
  each routes the shared profile page (never a per-source branch), and proves
  the route is registered, both platform layouts exist (the barrel is
  compile-time selected, so a missing mobile layout cannot be caught by
  building Windows alone), and onboarding goes through the profile repository.
- Gates at dev95: ParserTests 649/0 (+7), canary build 0 warnings 0 errors (11
  MVVMTK0045 AOT warnings fixed by moving `[ObservableProperty]` to partial
  properties, the SettingsViewModel form).

### Added (dev94 — v4 Phase 8 data foundation: the user-profile store, structured and source-scoped (R2.1/R2.2)

- `Models/UserProfile.cs` + `IUserProfileRepository`/`UserProfileRepository` +
  DI. This is the storage the profile page and onboarding's "two writers"
  share, and it fixes the shape problem up front: skills and interests are
  **rows** (`user_profile_tags`, `kind = skill | interest`), not a comma string
  that a later screen would have to re-parse. Manual facts (target band,
  availability, usual speed) and the completeness-missing list are their own
  columns; the list is JSON because its order is the answer, not a key.
- Isolation is mechanical, not a remembered `WHERE`: the whole write is ONE
  transaction scoped to a single `source_id`
  (`INSERT … ON CONFLICT(source_id) DO UPDATE` →
  `DELETE FROM user_profile_tags WHERE source_id=@source` → re-insert), so a
  Mostaql save cannot clear Nafezly's tags and a failure mid-write leaves the
  other source untouched (§1 I3).
- `tools/DbMigrationTests` drives the real Dapper class (not a mock) to prove:
  tags round-trip as structured rows per kind; manual facts + the maturity list
  round-trip; a nafezly profile stays its own record through a mostaql write; a
  re-write REPLACES the skill set instead of appending; and the mostaql
  re-write leaves nafezly's tag rows byte-identical.
- Gates at dev94: DbMigrationTests all-passed, ParserTests pass, CrashPathTests
  pass, format clean, canary + stable builds 0/0.

### Added (dev93 — v4 Phase 6 producer: the anonymous `/freelancers` catalog parser, proven against a real masked capture

- `Sources/Mostaql/Parsing/MostaqlCatalogParser.cs` turns the public catalog
  page into competitor `Performer` files (R1.2/§4.6) with NO session and NO WAF
  token — the performer source that works today while `/u/` is still gated on
  the WebView2 check. It is module-side, so it names Mostaql's own card classes
  directly (like `MostaqlSelectors`); shared code gained no platform branch.
  Identity is the `/u/` username slug (D37). Extracted: username, display name,
  star-count rating, live-presence indicator (and its absence), the
  `fa-percent` completion metric, profile url. An empty page throws rather than
  returning an empty-success (facts-not-guesses, R1.9).
- New gate fixture
  `tools/ParserTests/Fixtures/mostaql/catalog_freelancers_excerpt.html` (+
  `.meta.json`): a structure-only excerpt of 2 of the 25 real cards from the
  anonymous capture — usernames/avatar-CDN URLs/bio free-text masked everywhere
  (verified: 0 hsoubcdn URLs, 0 real slugs/names, 0 emails), while the real DOM
  (freelancer-row, usercard__indicator-top, rating-star, fa-percent cell) is
  kept so the test proves the parser against genuine markup, not authored
  markup.
- `TestMostaqlCatalogPerformers` asserts both cards parse, source is stamped
  Mostaql, 5 stars → rating 5.0, the online card carries presence and the
  offline card does not, completion parses to 66.67/92.86, and empty html
  throws. This gives the dev92 Performer repository its real producer (store +
  producer now both landed).
- Gates at dev93: ParserTests 642/0 (+9 catalog checks), format clean, canary +
  stable builds 0/0.

### Added (dev92 — v4 Phase 6 foundation: the Performer model + source-isolated repository (retroactive log entry)

- NOTE: this entry was omitted from the changelog when dev92 shipped — the
  version-bump script anchored on a heading whose prefix had changed from
  "Added" to "Changed", so it inserted nothing while still moving
  `CurrentSchemaVersion`'s tag, which silently broke the version contract
  (csproj=dev92, changelog=dev91). Caught by the version-contract test while
  landing dev93; the entry is restored here so the history is truthful, and the
  whole gate is re-run rather than trusted.
- `Models/Performer.cs` + `IPerformerRepository`/`PerformerRepository` + DI.
  `DbMigrationTests` drives the REAL Dapper code to prove: two performers whose
  key strings are identical across sources stay two distinct rows; each source
  keeps its own fields; upsert refreshes stats without duplicating; a
  per-source listing never returns another source's row (the §1 I2 isolation
  guarantee at the data layer).

### Changed (dev91 — v4 Phase 4: the app chrome moves to the D41 look (rail physical-right, panel physical-left)

- All four Windows layouts reversed their shell column order so the icon rail
  sits on the reading-start edge (physical RIGHT in RTL) and the pipeline panel
  on the far physical LEFT: MainWindow (rail→col0, feed→col1, splitter→col2,
  panel→col3, header/footer spans shifted off the rail, notifications flyout
  re-anchored to the feed column), and ProjectDetails / Settings / About
  (rail→col0, content→col1). MainWindow code-behind SetColumnWidth indices
  moved to panel=3 / splitter=2 so the live-width clamp follows the reversal;
  the SplitterHandle DragSign flipped 1→-1 because the panel now sits to the
  LEFT of the handle (the unit documents exactly this case).
- Verified: the full quality gate is green (ParserTests 633/0, CrashPath pass,
  repo-wide format clean, Windows canary + stable builds 0 warnings / 0 errors)
  and the re-indexing is deterministic XAML (Grid.Column=0 in an RTL container
  renders inline-start = physical right). ON-DEVICE confirmation is a
  follow-up, per this repo's own convention for UI waves: the splitter drag
  *feel* and the notifications-flyout corner placement need a human eye, and
  one deliberate non-change awaits the owner — SourceRail's internal
  FlowDirection="LeftToRight" (a physical-left exception from the old shell)
  was left untouched, because it governs the rail's own content arrangement,
  not where the rail sits in the window; whether the move should revoke it is a
  visual call I will not guess.

### Added (dev90 — v4 Phase 3 completion: the profile-snapshot repository, its safety proven by driving the real class

- `ProfileSnapshotRepository` + `IProfileSnapshotRepository` + the
  `ProfileSnapshot` model, registered in DI. This was the Phase 3 piece
  deliberately held back from dev89 — it now lands because the harness can
  drive it, not as dead code ahead of its Phase 5 caller.
- Three contracts enforced in code, not comments: the read path selects ONLY
  `ok = 1` per source
  (`WHERE source_id = @source AND ok = 1 ORDER BY crawled_at DESC, id DESC
  LIMIT 1`)
  so a dead-session crawl that answers HTTP 200 never replaces a good profile
  (R2.8 / I3); `InsertAsync` stores `fields_json = NULL` for a failed attempt
  and `error_kind = NULL` for a success, whatever the caller passed — so a
  failed row physically cannot be mistaken for profile data;
  `PruneToNewestAsync` filters its `NOT IN` subquery on the SAME `source_id`,
  so pruning Mostaql deletes zero Nafezly rows, following the
  `CleanOldBacklogAsync` delete-by-cutoff precedent (per-source cap 20).
- `DbMigrationTests` now drives the REAL repository (linked with Dapper, not a
  re-typed query) and asserts: newest-ok=1 wins over a later failed row; a
  failed row stored NULL fields; a nafezly read never returns mostaql data;
  26→20 prune leaves the other source's row intact.
- Isolation invariant G-iso already gates the schema; these tests gate the
  data-access behaviour.
- Gates at dev90: ParserTests 633/0, CrashPath pass, format clean, canary +
  stable builds 0/0 (the snapshot files landed CRLF-normalised, matching the
  repo's checked-out convention).

### Added (dev89 — v4 Phase 3: schema 0006, the five competitor-analysis tables, isolated per source by construction)

- New migration `Migrations/0006_add_competitor_analysis.sql` (+ its
  byte-matched `Migration0006Sql` const, the `currentVersion == 5 → 6` step,
  and the same DDL in `InitialSchemaSql` so fresh installs land at v6 without
  replaying steps). `CurrentSchemaVersion` 5 → 6. Tables: `profile_snapshots`
  (append-only per crawl; `ok` flag, `error_kind`, `body_bytes`, `pages_read`,
  the `ok=1` newest-per-source read path, last-20-per-source retention),
  `user_profile` + `user_profile_tags` (structured skills/interests, R2.1),
  `performers` (rival files, R3.2), `project_bidders` (offer rows incl preview
  text as-is, R3.1/R3.4), `user_bids` (my history incl the agreed price only
  when I won, D35/C13).
- Isolation is structural, not conventional: EVERY table carries an explicit
  `source_id` + a composite natural key, repeating the lesson 0003 recorded
  (band disjointness must not be the only guard) and deliberately NOT repeating
  the weaker `project_skills`/`assets` precedent that has no `source_id`.
  Additive-only DDL. No score column anywhere (R4.12 derives the index at
  read).
- Three new gate invariants with anti-vacuity floors: **G-iso** (every v4 table
  declares `source_id`, floor ≥5 tables), **G-nosecret** (no
  cookie/token/secret *column* — comments naming them are fine),
  **G-nostoredscore** (no score/winnability column in schema or bootstrap).

- The six `DbMigrationTests` version asserts were made **relative** to
  `SqliteConnectionFactory.CurrentSchemaVersion` (const widened
  `private`→`internal`, same-assembly) so a future 0007 bump won't silently
  break them; the README version table gained the missing 0005 row and the new
  0006 row. `DbMigrationTests.csproj` now links the pure
  `Core/Analysis/Winnability` files (the descriptor references them) — the same
  compile fix ParserTests needed at dev86.
- Scope kept honest: the `profile_snapshots` **repository** class is NOT in
  this commit — its read/write path is driven by Phase 5's acquisition, so
  landing it here would be dead code ahead of its caller. This commit is the
  schema layer only, which the migration harness proves.
- Gates at dev89: ParserTests **633/0** (+3 schema invariants),
  DbMigrationTests all-passed (5→6 upgrade + fresh-at-6 + re-run no-op),
  CrashPath pass, format clean, Windows canary + stable builds 0/0.

### Added (dev88 — v4 Phase 2 part B: a real Mostaql capture in the gate, which falsified a §4.7 claim)

- D48 honoured: a REAL captured Mostaql project page now lives in the gate as
  `tools/ParserTests/Fixtures/mostaql/detail_anon_1271465.html` + a
  `.meta.json` provenance record. Per the owner's choice it is a
  **structure-only excerpt**: sliced by byte region from an anonymous
  (no-session) capture, with every free-text run (title, description, bid
  previews, client name) masked to `[text]`, emails/avatar-CDN/Sentry
  URLs/`/u/` slugs/`data-user-id` values neutralised, and only whitelisted
  Arabic field labels + numeric/percent values kept. The masking was verified
  programmatically (0 emails, 0 hsoubcdn, 0 sentry, 0 real /u/ slugs) because
  the transcript cannot be trusted to eyeball Arabic — and the `.meta.json`
  says so explicitly.
- Running the SHIPPED `DetailParser` against that real markup (new
  `TestMostaqlRealMarkupOwnerStats`) resolved hire-rate, open, in-progress,
  ongoing and skills correctly — which CORRECTS §4.7/D38 (new C15). That
  section inferred from selector-occurrence counts that these fields “resolve
  to null in production”, but it never ran the parser:
  `HtmlStructureEngine.cs:151` takes the primary `<table>` branch and reads the
  `<tr><td><td>` pairs, so the dead `justify-between` string at `:169` is only
  a never-reached fallback on table-shaped pages. `data-user-id` is genuinely
  absent (OwnerId-as-hash stays a documented design fact, not a bug); skill
  hrefs are dead on detail pages but skills parse from list text.
- Deliberately NOT changed: the `justify-between` fallback was left alone
  rather than rewritten to `space-between` blind — no div-shaped real page was
  captured to prove a rewrite would help, so editing it now would be an
  unverified change against a hypothetical. It gets fixed test-first the day
  such a page shows up. Recorded, not hidden.
- `TestMostaqlRealFixturesPresent` now fails the build if the real fixture (or
  a page's `.meta.json`) disappears, so the gate cannot silently fall back to
  only-hand-authored markup. Gates at dev88: ParserTests **630/0** (+6: 5
  characterization checks + 3 fixture-presence checks, version contract pins
  dev88), CrashPath pass, repo-wide format clean, Windows canary + stable
  builds 0/0.

### Fixed (dev87 — v4 Phase 2 part A: the four shipped descriptor defects + the WAF-202-as-success bug)

- The §9.5 / D49 defects the requirements doc listed as hard prerequisites are
  fixed, each pinned by a new `TestV4DescriptorCorrections` so it cannot
  regress: Mostaql `CurrencySuffix` was `ر.س` while every real page prints USD
  (`$100.00 - $250.00`) — now `$` (C9); `OwnerFallbackMeta` rendered a
  fabricated «السعودية • عضو منذ 2021» as scraped fact whenever a parse yielded
  no owner meta — now null, so `ProjectCardViewModel.ClientMeta` falls back to
  the neutral placeholder (C10); Mostaql declared its session cookie
  `mostaql_session` but the site issues `mostaqlweb`, so the Settings paste
  path could store a live session under a name the site ignores — corrected
  (R1.3); Nafezly named no session cookie (null) though it issues
  `nfthly_session` (confirmed present in the real cookie jar, names only) —
  named, so Settings auto-wraps a bare paste.
- `MostaqlFetcher` returned an AWS WAF JavaScript challenge as
  `Result.Ok(html)`: a challenge is HTTP 202, a 2xx that sails past
  `EnsureSuccessStatusCode`, so a blocked request looked like a
  successful-but-empty page — the same “dead cookie looks like a good scrape”
  class R1.4 exists to stop, now with a second trigger. A 202 (or a 200
  carrying the `gokuProps` interstitial) now returns a distinct
  `HttpErrors.WafChallenge` (HTTP-007), the signal the future token provider
  will react to with a force-refresh + one retry (R1.10).
- Side effect verified, not assumed: the `$` suffix flips
  `DetailSchemaRenderer.MoneyNeedsLtr` for Mostaql, so its budget cells become
  LTR-isolated exactly like Nafezly’s. The two ParserTests money assertions
  that had pinned the old riyal/RTL behaviour were corrected to the true
  USD/LTR rule, and the vacuous `budget (if present) is not money-isolated`
  check was made non-vacuous by giving the fixture a real budget.
- Deliberate deferrals, reported not hidden: the generic fetcher does NOT try
  to sniff the Hsoub login shell by page size — R1.4 puts that discrimination
  in the dedicated `/dashboard/bids` session probe (Phase 5), not the per-page
  fetcher. The §4.7 selector fixes ship only after their real-markup fixtures
  (part B). No cookie value was read or committed — only names, per R1.3.
- Gates at dev87: ParserTests **620/0** (+4 descriptor-correction checks;
  version contract pins dev87 both sides), CrashPath pass, repo-wide format
  clean, Windows canary + stable builds 0/0.

### Added (dev86 — v4 winnability: the architecture seam, no behaviour yet)

- v4 (competitor analysis) moved from design to code with only the extension
  seams wired, so every later phase builds on data carried by the descriptor
  rather than a source-name branch. New `Core/Analysis/Winnability/`:
  `WinnabilityProfile.cs` (the pure per-source weight records `WinFactorData` /
  `WinFactorEntry` / `WinnabilityProfileTable`, the exact analogue of
  `Core/Parsing`'s `FieldProfileTable`), `WinnabilityModels.cs`
  (source-agnostic `WinnableProject` input plus `WinnabilityResult` output
  carrying the 0-100 relative index, coverage, and the F3 self-selection
  caveat), and `WinnabilityEngine.cs` — the shared, source-blind engine that
  implements the two settled rules now (renormalise-over-available-factors R4.4
  / D18, and the staleness decay `f(t) = 1/(1 + λ·ln(1 + t/H))` with the named
  `DecayHorizonDays = 7` / `DecayLambda = 0.9` constants R4.11 / D42).
  Per-factor sub-scores evaluate to a deliberate 0 until the engine-completion
  phase, so the index is honestly 0, never a dressed-up guess.
  `ISourceDescriptor` gained an optional `Winnability` table (defaulted null =
  no pill, so neither module is forced to change yet); `SourceCapabilities`
  gained four additive default-false flags (`HasBidderRows`,
  `HasOwnProfileRead`, `HasOutcomeHistory`, `HasWafTokenPath`) so existing
  sources compile untouched and a capability is claimed only once its parser
  exists. `EnrichmentWorkItem` / `EnrichmentKind` define the queue contract for
  v4's batch rival resolution (R4.13) without yet rewiring `DiscoveryQueue`
  (deferred to the phase that has a batch to schedule). The three pure
  Winnability files are linked into `tools/ParserTests` for offline proof;
  `EnrichmentWorkItem` (channels/DI) stays app-only.
- Phase 0 (docs + a build exclusion, no behaviour): the v4 record and four
  approved surfaces committed, `Resources/Images/Analysis/*.png` excluded from
  the resizetizer (2.4 MB of mockup art for a page that does not exist yet),
  and the four owner answers logged as D54-D57 (the token bootstrap ships
  on-by-default behind a kill switch D54; the dimmed pill carries no caption,
  closing R4.6's dangling consequence D55; small samples shrink toward the
  source prior `k = 3` D56; `DetailSchemaRenderer`'s open/closed break is fixed
  inside v4 D57). D54 and D55 are both owner rulings made against the agent's
  recommendation, recorded as such. This also corrected a real defect in the
  decision log, where D52 and D53 had been written onto one physical line out
  of order.
- Gates at dev86: quality gate — ParserTests (the version contract now pins
  dev86 on both sides), CrashPathTests all pass, repo-wide `dotnet format`
  clean, Windows canary + stable builds 0 warnings / 0 errors. `-Android` not
  re-run (the new Core files are BCL-only but compile into all TFMs; the
  Windows build proves the shared language surface). Deviations from the plan,
  both deliberate: the two per-source weight tables and the `DiscoveryQueue`
  element rewiring are deferred to the engine/pipeline phases, because the
  factor keys need the Phase-2 measurement vocabulary and the queue has no
  batch to drive it yet.

### Fixed (dev88 — explicit headless identity and stricter source URL boundaries)

- Headless builds now report `AppPlatform.Headless` instead of silently
  claiming Windows; `PlatformCapability<T>` can resolve an explicit headless
  implementation.
- Mostaql and Nafezly same-site checks now require an absolute HTTP(S) URI with
  the exact approved host and no user info, rejecting deceptive suffix hosts
  and `file:` URLs before any cookie is attached.
- Attachment downloads now validate every redirect, block
  private/loopback/link-local DNS results, never forward cookies cross-host,
  sanitize filenames, enforce a configurable 25 MB streaming cap, and
  atomically rename temporary files.
- Mobile secret protection no longer claims hardware-backed storage. Its
  machine/user-derived AES-GCM key is documented as obfuscation with residual
  risk.
- The quality gate now preserves full per-step logs, reports infrastructure
  failures instead of filtering them away, includes untracked C# files in
  changed-file formatting, and supports Windows-only builds without unrelated
  MAUI workloads.
- Discovery backlog schema v6 records pending/retryable/failed outcomes and
  safe error evidence. Failed enrichment or persistence no longer deletes
  durable work; successful project/owner writes permit removal, while
  notification failure does not undo a commit.
- Backlog recovery, discovery queues, and known-state diffing are bounded:
  source-scoped cursor pages, a bounded channel, and candidate-only set queries
  replace whole-table materialization.
- Settings, schema, secret-store, and cookie initialization are awaited by
  every source network path. The two deferred settings queues are merged,
  synchronous write failures surface, and corrupt preference files are
  preserved instead of overwritten with defaults.
- Lowering worker concurrency now stops excess workers after their current
  item; worker telemetry supports configured counts instead of assuming exactly
  three.
- Added the platform-neutral `MostaqlK.Engine` project and standalone
  `MostaqlK.Admin` host with single-administrator Identity, persisted Data
  Protection keys, isolated SQLite/Hangfire stores, MudBlazor, and the pinned
  analytics/UI package set.
- Source HTML reads now use response-header streaming with a hard 8 MB cap,
  including when Content-Length is missing or understated.

### Fixed (dev85 — the toast path's malformed PROPVARIANT was overrunning its own buffer on every launch, and the settle pass stopped minting composition objects per card)

The fail-fast that the feed postmortem left open (`0xC000027B` at
`Microsoft.UI.Xaml.dll+0x39CDE5`) came back with the owner's filter→next-check
report. Seven dumps decoded today (three owner, four local) all carry the
**same fault offset and the same stowed `E_FAIL` (`0x80004005`)**; the
corrected dump parser (see below) resolves the faulting frame to the one
already named in
`docs/postmoterm/published-layout-dispatcher-failfast-2026-10-28.md` §4:
`CXcpDispatcher::MessageTimerCallback` → `FailFastWithStowedExceptions`. So the
death itself is still the documented, still-open WinUI dispatcher fault — not a
new one — and per that document §11 the only lever in our code is **producing
less finalizer-crossed native churn**. Two churn sources were found and closed.

- **`ToastAumidRegistrar` marshalled a 24-byte native `PROPVARIANT` into a
  16-byte managed buffer.** `PropVariant` was declared
  `[StructLayout(Explicit)]` with only `vt@0` and `pwszVal@8`, which sizes it
  at 16 (verified: `Marshal.SizeOf` returns 16 for that declaration, 24 for the
  same layout with `Size = 24`) while `IPropertyStore::GetValue` writes the
  full 24 through the pointer the marshaller hands it — eight bytes past the
  end. Its own stack in the interaction log named the call site on every
  launch: `NullReferenceException` at `ToastAumidRegistrar.Windows.cs:148`, the
  `GetValue(ref PKEY_ToastActivatorCLSID, out ...)` line, present in pid 18460
  (dev83) and pid 24060 (dev84). Fixed with the real layout.
- **Rule 7 compliance in the same file.** `ShortcutMatches` was a bare
  `catch { return false; }` — anonymous, and it silently rewrote the `.lnk` on
  every launch because a match could never survive the fault. Every COM object
  the two methods create (`IShellLinkW`, `IPersistFile`, `IPropertyStore`) is
  now released on the calling thread in a `finally` instead of being left for
  the finalizer to release off its apartment, read `PropVariant`s are cleared
  through `PropVariantClear`, the `CoTaskMem` frees moved into the `finally` so
  a throw cannot orphan them, and the caught fault is named through
  `InteractionLogger.Fault`. `tools/ToastLab/Program.cs` carried a copy of the
  same undersized struct and is fixed with it.
- **`ContentSettle` minted two composition objects per card per pass.**
  `AnimateContainer` called `CreateVector3KeyFrameAnimation` +
  `CreateCubicBezierEasingFunction` for every realized card — 32 native peers
  per settle, and a pass runs on every structural feed patch, so an enrichment
  burst manufactured hundreds of them, all released by the finalizer. The
  stagger only ever needs `MaxStaggerSlots + 1` = 6 distinct durations, and a
  keyframe animation is a template any number of visuals on the same compositor
  can start from, so the pass now uses a per-compositor cache of those six,
  disposed on the UI thread when the compositor changes.
- **Parser bug that hid the evidence for a week (mine, recorded so nobody
  re-derives it):** `scratch/stack_scan.py` read `MINIDUMP_THREAD` at
  `+16/+24/+28` as the stack range — that is the TEB — and
  `MINIDUMP_LOCATION_DESCRIPTOR` as `{Rva; DataSize}` when it is
  `{DataSize; Rva}` (the §3 correction, re-made here). The result looked like a
  3.4 GB stack full of nonsense. `scratch/dump_trace.py` is the corrected
  parser: bounded walk from the real `RSP`, module+offset frames, `'20ES'`
  stowed-record scan for the inner HRESULT. It is what turned "same offset in 7
  dumps" into "same offset, same `E_FAIL`, same named frame."
- **Not claimed:** that any of this closes the fail-fast. It removes a
  per-launch stack overrun and two measured sources of off-thread native
  release; whether the death rate moves is a soak question, and the re-open
  rule in the feed postmortem (§16 A4) stays open until a soak says otherwise.
  Measured on dev85 as it landed: four idle launches with the feed loaded → one
  death, same offset, same stowed `E_FAIL` (`MostaqlK.exe.21716.dmp`); the
  `NullReferenceException` at `ToastAumidRegistrar.Windows.cs:148` that had
  appeared in every crashing session before it is gone from the dev85 log, and
  `finalizePending` still reached 2,810 two seconds into a surviving session,
  so the dominant fuel source is still unattributed.
- **Landing note:** the dev84 work below was built and measured but never
  committed on its own; it ships in this commit, and the version contract pins
  the tag the tree actually carries (dev85).

### Fixed (dev84 — the feed stopped rebuilding its whole item container set, and the probes stopped riding on the churn they were watching)

- **Minimal patch instead of reset.** `ProjectFeedViewModel.ApplySnapshot` used
  to `Clear()` and re-`Add()` the whole `ObservableCollection` whenever the
  incoming page differed structurally — a full teardown/rebuild of every item
  container and its MAUI handler, per patch. It now removes vanished rows,
  inserts arrivals at their target index, and updates survivors in place, and
  only falls back to the reset when the surviving ids are not already in the
  target order (`survivorsBefore.SequenceEqual(survivorsAfter)`). The
  `StructuralPatchApplied` signal fires on both paths, so the
  arrange-invalidation handoff from dev78 is unchanged. Measured on a live
  session after the change: **45 `content-only` + 17 `minimal` + 0 `reset`**,
  against the owner's dev83 session which logged 33 resets and 83 content-only
  patches.
- **Probe throttle.** `ContentSettle.Probe` walks the native visual tree and
  calls `ContainerFromIndex`, which can force realization — i.e. diagnostic
  work piled onto exactly the churn it was measuring, at up to nine calls a
  second during an enrichment burst. Now one sample per 1.5 s.
- **Dropped a full-tree walk from the probe path.** `CountHosts(platformRoot)`
  enumerated every descendant on each probe; its answer was already carried by
  the fields the probe reads.

### Fixed (dev83 — Sentry sees what was still hidden: domain failures, fast deaths, unaudited catches, and repeat throws)

- **DomainErrors join the funnel.** `InteractionLogger.Failure` (the
  `Result<T>` sink) now has its own `FailureObserver`, wired by `CrashReporter`
  to `ReportDomainFailure`: budgeted by `checkpoint | error.Code`, so the
  permanent 403-per-poll class is one signal with a suppressed count instead of
  local silence or an event storm. `HandledReportingPolicy` gained the
  discriminator-keyed `Decide`/`TakeSuppressedCount` form; the local ERROR line
  still writes first and unconditionally.
- **The pump flushes after draining** (`SentrySdk.Flush(5s)` on the background
  drain thread): the SDK's queue is memory-only, so a process that fail-fasts
  seconds after a caught fault no longer takes the unsent envelope with it.
  Bounded by the reporting ceiling — the flush cannot become a stall.
- **First-chance storms are visible without the diag flag.** New pure
  `Core/Diagnostics/FirstChanceStormPolicy` (25 repeats of the same
  type+message-prefix inside 60 s → promote once through the funnel as
  `FirstChance.Storm`; 512-key cap, no stack capture, no allocation beyond the
  key). The counting is always on — microseconds per throw; the full
  first-chance LOG stays opt-in. This is the net under the catch audit: a
  swallowed repeat-throw in a file nobody logged from still surfaces, which is
  exactly the IterationCount pattern.
- **Postmortem A2 closed for real.** Every remaining anonymous catch in
  `UI/PlatformComponents/**/*.Windows.cs` is audited: 13 in
  `SourceMorphTransition` (each names its fault through the funnel —
  `Morph.CacheRefresh`/`Morph.Reveal`/`Morph.Dispose`/…), 8 in `ContentSettle`
  (5 funnel-logged; 3 feed-hunt diagnostic probes carry explicit `swallow-ok:`
  markers — a detached mid-read IS the answer there, and the marker makes that
  judgment greppable instead of silent), plus `ChromeValueLabel.Tick`,
  `MotionPreferences.ResolveReducedMotion`, `SplitterHandle.CursorShape`.
  `TestNativeObjectCatchesAreBoundAndLogged` widened from the radar file to the
  whole directory: every catch must bind AND (name a sink within 12 lines OR
  carry `swallow-ok:`), floors catches ≥ 24 / files ≥ 7. Break-proved: an
  anonymous `catch (Exception)` in `SplitterHandle` made the gate FAIL with the
  exact file:line, restored → green.
- Gates at dev83: ParserTests **616/0** (+4 funnel invariants incl.
  FailureObserver/storm/flush wiring; widened catch gate break-proved),
  CrashPathTests all pass (+4 storm arithmetic: promote-once, fresh-window,
  512-key cap, key shape), Windows Debug canary **0 warnings / 0 errors** (the
  three `_ = _;` discards keep the swallow-ok probes CS0168-clean), format
  clean on the changed files.

### Fixed (dev83 follow-up — the Android crash-coverage truth, so "watchdog only exists on Windows" reads as a decision, not a hole)

- Established from the **installed** package (`sentry 6.9.0`,
  `lib/net10.0-android36.0/Sentry.xml`), not from memory:
  `SentryOptions.InitNativeSdks` defaults to **true**, so `UseSentry` on
  Android initializes the native Java/NDK SDK — which captures Java-layer
  unhandled exceptions, ANRs (`NativeOptions.AnrEnabled` default true), and
  native crashes (signal-handler chain,
  `Sentry.Android.SignalHandlerStrategy`), persists envelopes on the device,
  and resends them on the next launch. That is exactly the post-mortem delivery
  the Windows side needed a watchdog + WER forwarder to emulate, because WinUI
  fail-fasts give the SDK no chance to run; Android's native layer catches the
  death from outside the dying process.
- What therefore works on Android already: the dev73/dev83 funnel (registered
  in `MauiProgram.CreateMauiApp` for every TFM), the handled-exception budget,
  the first-chance storm probe, `ProcessHeartbeat` + the dev82 finalizer-flood
  alarm, and Sentry's own disk cache (`CacheDirectoryPath`). What remains
  Windows-only **by design**: the watchdog relaunch (a tray-app need; Android
  owns its process lifecycle) and the WER/minidump forwarder (there are no WER
  dumps; the native SDK is the forwarder).
- dev83's commit message said "Android untouched by this diff" — wrong in a way
  worth correcting: its new Core files compile into all four TFMs. The
  `-Android` gate has now been run over them: PASS (Android build 0 errors,
  full 4-step gate green).

### Fixed (dev82 — the finalizer-flood alarm's arithmetic moved into a tested policy, closing postmortem A3)

- `Core/Diagnostics/FinalizerFloodPolicy.cs` (pure, BCL-only, next to the other
  crash-path policies): `IsSustaining(previous, current)` and
  `EpisodeOver(current)` — the exact rule dev73 inlined into
  `ProcessHeartbeat.WatchFinalizerFlood`, now replayable against the incident's
  real beat numbers in CrashPathTests (+6 checks): the dev69 frozen 6,138
  sustains, the dev70 healthy drain 9,350→214 never alarms, a first spike above
  4,000 waits for its successor beat, and the hysteresis reset sits at half the
  threshold. `ProcessHeartbeat` keeps only the latch and the two reporting
  calls.
- Postmortem §16 action **A3 closed** with this evidence (the live-fire variant
  — watching the MARK appear during a real flood — needs an unhealthy build and
  is explicitly NOT manufactured; the rule's behavior is proven on the
  incident's own numbers). Android TFM proof run for the dev73 Core additions
  as part of this dev's gates.
- Gates at dev82: full quality gate — ParserTests **614/0** (version contract
  now pins dev82 both sides), CrashPathTests all pass (+6 flood-policy
  replays), repo-wide `dotnet format` clean (it had been left FAILING by the
  dev80/81 landing — four LF-drift lines in `MauiProgram.cs` normalized; the
  two pre-existing CS1734 doc warnings elsewhere are untouched baseline).
  Android build PASS (proves the dev73 + dev82 Core additions are BCL-only
  across TFMs); Windows Debug canary 0 warnings / 0 errors.

### Fixed (dev81 — the feed hunt diagnostics can no longer reach a published build)

The hunt instrumentation (dev74-dev80) writes project ids, navigation history,
scroll offsets and internal batch generations into the rolling plaintext
`interaction-log.txt`. Correct in development, wrong in a shipped build, and
until now `FeedTrace` was **on by default in every configuration**.

- **One door.** `Services/Diagnostics/FeedTrace.cs` is now the only emitter for
  `FeedDiag.*` / `FeedTrace.*` lines. `Enabled` is `#if DEBUG`-on-by-default
  (silenced by `MOSTAQLK_TRACE_FEED=0`) and **opt-in in Release**
  (`MOSTAQLK_TRACE_FEED=1`), so a support build that traces one user is a
  deliberate act rather than an accident of whichever branch got published.
- **Every call site routed through it**: the feed view-model, `MainWindowPage`,
  both feed layouts, the details layouts' back-trace, the store's injected
  `diag:` sink (wired in `MauiProgram` through the gated emitter) and
  `ContentSettle`'s native probes — which now also **skip the visual-tree walk
  entirely** when tracing is off, so the shipped build pays no diagnostic cost
  at all.
- **Enforced, not trusted.** `tools/ParserTests` gained
  `TestFeedDiagnosticsAreGatedOutOfRelease`: a source scan forbidding
  `InteractionLogger.Mark("FeedDiag…`/`"FeedTrace…` outside the gate (with an
  anti-vacuity floor that must see ≥10 gated emitters) plus a check that the
  gate keeps its `#if DEBUG` + `MOSTAQLK_TRACE_FEED` shape, so the default
  cannot be flipped quietly. Break-proved: injecting one ungated emitter failed
  the scan at that line, and reverting it returned the suite to green.
- Gates at dev81: ParserTests **614/0** (+3), CrashPathTests all pass, format
  clean, Windows canary Debug 0/0, Release canary 0/0. Postmortem:
  `docs/postmoterm/feed-vanishing-project-cards-2026-11-01.md`.

### Fixed (dev80 — the vanishing feed, at last: the items control had to be told to rebuild its containers, and the feed stopped re-ranking under the reader)

**Reproduced, isolated and verified by the agent, 2026-11-01.** The repro is
the owner's: open the app, open a project, press back. Measured with a UIA
harness (`scratch/uia_feed_check.ps1`, real mouse clicks, counting only cards
that have a rectangle inside the feed's own bounds): **before the fix, 11 of 12
observations were bad** — one card rendered, the rest stacked at a single
position; **after the fix, 0 of 12 bad across six full open → back cycles**,
re-run after cleanup, plus a source-morph and a 30-step scroll stress that both
stayed healthy (`realized: 9, distinctY: 9, inViewport: 2, stuck: false`).

#### Two defects, both real

1. **The list re-ranked itself under the reader.** `GetRecentAsync` orders by
   enrichment completion (`(enriched_at IS NULL), enriched_at DESC`), so every
   finished worker moved rows across the whole page — which is exactly what the
   owner spotted by eye ("the first project was Nasser Elsayd, then it was
   Mohamed Ahmed"). A background batch now keeps the reader's order: existing
   rows hold their rank, vanished rows drop out, new arrivals land on top. A
   full re-sort happens only when the user asked for the page — cold open,
   source morph, refresh, search (`ProjectFeedViewModel._reorderPending`).
   Verified: background batches report
   `reorder: False, moved: 0, topBefore == topAfter`.
2. **The items control kept stale item containers after the page came back.**
   The view-model correctly held all 45 rows while the list reported every
   realized container at the same position, so the screen showed one card over
   a blank field. The repair that works is handing the `CollectionView` a
   **fresh collection of the same card instances** when the feed page appears
   (`ProjectFeedViewModel.RebuildItemsContainer`, called from
   `MainWindowPage.OnAppearing`): the control rebuilds its container set, the
   bindings the page owns are untouched, and card identity survives so nothing
   re-animates.

**What did NOT work, recorded so nobody retries it:** re-attaching
`ItemsSource` by nulling it (fixed the stacking, then permanently lost the feed
a few cycles later); `InvalidateMeasure`/`InvalidateArrange`/synchronous
`UpdateLayout` on the native host (no effect); a sub-pixel
`ScrollViewer.ChangeView` nudge (no effect); a `HeightRequest` nudge (no
effect); `LinearItemsLayout` to disable virtualization (still stacked — the
virtualizer was never the culprit); and pop-instead-of-absolute back navigation
(still stacked — reverted, since the repo's contract deliberately chose
absolute routes). The native host the probes were reading is not even the
control that lays these cards out: the feed's subtree is `ItemsRepeater`-based
(17 `ItemsPresenter`s, zero `ListViewBase`), which is why so many
plausible-looking repairs did nothing.

**Crash status:** no new crash dumps during any fixed-build run. The six
`0xC000027B` dumps at `Microsoft.UI.Xaml.dll+0x39CDE5` and three `E_INVALIDARG`
(`0x80070057`) dumps all came from builds in the broken state, so the corrupted
container set is the prime suspect; **not yet proven fixed** — it needs the
owner's real usage (and their larger 198-project database) to confirm.

##### Temporary instrumentation still in, to be removed once the owner confirms

`Services/Diagnostics/FeedTrace.cs` (whole-page lifecycle trace, on by default,
`MOSTAQLK_TRACE_FEED=0` silences it), the `FeedDiag.*` marks in
`SourceFeedStore` / `ProjectFeedViewModel` / the feed layouts,
`ContentSettle.Probe`/`WatchContainers`/`CountHosts`, and `scratch/` probes.
They are loud by design and must not ship as permanent noise.

**Separate bug, found and NOT fixed:** the pipeline dashboard renders clipped
off the window's right edge (the `0%` strip in the owner's screenshot) — an RTL
track-ordering issue in `MainWindowWindowsLayout.SyncShellColumns`. Recorded in
`.iwts/state.md` findings.

### Fixed (dev77 — the probe caught the real shape of the bug: every card container at the same y)

Owner screenshot + the dev76 geometry answered what "the projects disappeared"
actually is: the feed renders **one card with a tall blank viewport below it**,
and the log says why — `FeedDiag.NativeList` at `t300` shows the correct pitch
(`0:y=0, 1:y=322`), but by `t12000` the panel holds **12 containers all
reporting `y=0, x=0`** — stacked on one another. One visible card, 75 hidden
behind it, and a panel claiming 23,918 px of extent whose children are all at
the origin: the same inconsistency that answers a scroll with `E_INVALIDARG`
and the `0xC000027B` fail-fast. The dev75 patch fix was real (the `Move` storm
is gone: `17 content-only / 4 reset`) but it was not this bug.

- `FeedDiag.NativeList`/`Collapse` now record, per container: `IsLoaded`, the
  visual parent type, and the **root-relative** y (`root=`) — which separates a
  genuinely stacked panel from detached stale references (a disconnected
  element transforms as identity, so it also reads `y=0`).
- New verdict `stacked` (≥3 realized containers sharing ≤2 rounded y values)
  feeds `stuck`, so `FeedDiag.Collapse` now fires on the stacking case it
  previously called healthy.
- `MOSTAQLK_NO_SETTLE=1` (dev77 experiment): skips the `ContentSettle`
  compositor pass — the only code that touches every realized container's
  visual after each batch — so the A/B tells whether the settle pass is what
  stacks them.
- `scratch/live_feed_probe.py`: reads the **running** app through WinAppDriver
  (attach to the desktop, no restart): realized containers with screen
  rectangles and pitch, stacking detection, empty-state/footer state, plus the
  app's own recent `FeedDiag` marks.

### Fixed (dev76 — the probe was measuring existence, not position: cards that are realized and still not on screen)

Owner ran dev75 and the symptom stayed, which the dev75 log explains precisely:
the patch storm is gone (`FeedDiag.Patch`: **17 content-only, 4 reset**, no
`Move` left) and the list's numbers look healthy — 44 items, **12 containers
realized, every one `Visible`, opacity 1, 322 px tall, stable extent**. The
screen was still empty. So `realized`/`Visible` were the wrong question: a
container can be realized, visible and correctly sized and still be stacked on
its neighbour, parked outside the viewport, or clipped by its host.

- `FeedDiag.NativeList` now records each container's **position relative to the
  items host** (`y=…,x=…` via `TransformToVisual`), its `w×h`, and the size of
  the card's first inner visual (`in:`) — so "realized but painted empty" and
  "realized but stacked" are distinguishable from the log.
- New verdict field `inViewport` (containers whose y lands inside the scroll
  viewport) and `stuck` now also fires when the panel realizes plenty but the
  geometry shows at most one card. `FeedDiag.Collapse` carries the same
  payload.
- `scratch/live_feed_probe.py` (throwaway): reads the **running** app through
  WinAppDriver attached to the desktop session — realized card containers with
  their pixel rectangles, the card-name text, the pitch between consecutive
  cards (flags stacking), the empty-state label, the footer counts, and the
  app's own recent `FeedDiag` marks — so the screen and the log can be compared
  at the instant the owner sees the bug, without restarting anything.

### Fixed (dev75 — the feed stopped patching the Windows list with reorder notifications: the vanishing cards and the WinUI fail-fast were one fault)

**Symptom (owner-reported):** open a source → open a project → press back, and
the projects list loses its cards — first reported as "only one project left",
later as "all of them gone"; the same flow then killed the app when the feed
was scrolled. The dev74 instrumentation settled where the rows went: they never
left the data.

- **Evidence that cleared the data path** (`FeedDiag.*` marks, three captured
  sessions incl. the owner's exact flow): `QueryResult listCount=44` →
  `Publish items=44` → `Apply paintable=44` → `ApplyEnd rowsAfter=44`, one
  `vm=1`/`page=1`, `subs=1`, no `PassDropped`, no search query, no empty/error
  state. The store, the generation guard and source switching are innocent.
- **Evidence that named the renderer:** the list's own numbers were unstable
  while its item count was not — content extent `13614 → 10868 → 13506` px
  within 1.5 s (~9 items' worth of height appearing and disappearing) with
  realized containers swinging `2 ↔ 12` for a fixed 554 px viewport. Five crash
  dumps agree: `E_INVALIDARG` (`0x80070057`) surfacing out of
  `Microsoft.UI.Xaml.dll` (pids 25096, 15188, 14100) and the `0xC000027B` WinUI
  fail-fast at the *same instruction* `Microsoft.UI.Xaml.dll+0x39CDE5` (22068,
  27964, 3048, 9928). A virtualizing panel whose item map no longer matches its
  containers is both the missing cards and the fail-fast.
- **Root cause:** `ProjectFeedViewModel.ApplySnapshot` reconciled every publish
  with `RemoveAt` + `Insert` + **one `Move` per row whose rank changed**, and
  its guard dropped only *strictly older* generations — so the store's two
  legitimate same-generation re-publishes (the `DimToStale`
  stale-while-revalidate pass and the card-tap `ApplyOptimisticRead` overlay,
  both documented as same-generation) each ran a full structural patch again.
  Measured in one session: **31 patch passes, with `gen=2` patched 7 times.** A
  ~40-notification reorder storm per second is what corrupts the host.
- **Fix — two rules in the patch strategy, not a new abstraction.** Same ids in
  the same order → `UpdateFrom` in place with **zero** structural notifications
  (which is all a dim/overlay publish ever is). Otherwise → one `Clear` +
  in-order `Add`s reusing the existing card instances by id: a single Reset,
  which MAUI's Windows items-update coordinator coalesces, and **no `Move` is
  ever emitted again**. Card identity survives, so no state is lost and no
  settle animation replays.
- **New marks:** `FeedDiag.Patch` records which strategy took (`content-only` /
  `reset`) and how many cards were reused vs fresh, so the churn is directly
  countable in the log.
- **Regression coverage:**
  `MostaqlK.UITests/FeedBackNavigationRegressionTests.cs` — three tests that
  assert on **realized `ListViewItem` containers on screen**, not on the
  collection's item count (which was the trap: it would have passed while the
  list looked empty). `BackFromDetails_FeedKeepsItsCards`,
  `SwitchSource_ThenBackFromDetails_FeedKeepsItsCards` (the owner's second
  reproduction), and `ScrollFeed_AfterBackFromDetails_DoesNotTakeTheProcess`
  (the fail-fast). On failure they echo the session's own `FeedDiag.*` lines.
- Gates at dev75: Windows canary Debug build **0 warnings / 0 errors**; quality
  gate (`-Quick -FormatChanged`) — see the run below for the suite numbers. The
  dev74 diagnostics stay in until this is confirmed on the owner's machine,
  then come out.

### Added (dev74 — TEMPORARY: the feed records which layer loses the project rows)

**Hunting the owner-reported bug**: open a source → open a project → press
back, and the projects list collapses to a single card (reproduced after a
source morph too). This is instrumentation, not a fix, and it is meant to be
deleted once the cause is named. Every checkpoint is prefixed `FeedDiag.` and
lands in the channel's `interaction-log.txt`.

- **Store (`Services/SourceFeedStore.cs`)**: an optional `diag:` sink (null in
  headless hosts, so `ParserTests` stays silent) records every `Request` (who
  re-enqueued, with what query, against what generation), every `QueryResult`
  (what SQLite actually answered, incl. the first ids), every `Publish` (items,
  provisional/freshness, plus how many renderers are subscribed — the leak
  witness), every `PassDropped` (supersession), and the card-tap
  `OptimisticRead` overlay.
- **Renderer (`Features/Projects/ViewModels/ProjectFeedViewModel.cs`)**: a
  per-instance `vm=` id proves whether back-navigation rebuilt the view-model
  or reused it; `Apply` records the incoming batch (`items`, `paintable`,
  `stale`, `skipped`, `rowsBefore`) and `ApplyEnd` the list after the
  diff-apply, so a collapse is visible as `paintable` against a large
  `rowsBefore`. Plus
  `VM_Ctor`/`Load`/`Search`/`ReEnqueue`/`Repoint`/`SwitchSource`/`BatchSkipped`/`ApplyDropped`/`OpenProject`.
- **Navigation (`MainWindowPage`, `ProjectDetails*Layout`)**: page id +
  `navStack`/`isTop`/`modals` on ctor/appearing/disappearing, and which control
  actually drove the return with its route
  (`BackToFeed
  backButton|markAsReadAndReturn|railSourceSwitch|railNotifications|mobileBack`).
- **The discriminator (`ContentSettle.Probe` + `MainWindowWindowsLayout`)**:
  `VmList` (view-model rows) paired with `NativeList` (WinUI items, realized
  containers, per-container visibility/opacity/height, and the scroll
  viewport/extents) on a 300ms/1.5s/4s watch chain after every re-population,
  plus `VisibleWindowNarrow` from MAUI's own `VisibleItemsChanged`. Rows
  present in data but not realized ⇒ the renderer lost them; one item in
  `NativeList` ⇒ the collapse arrived from the store.
- **What the first captured run already ruled out** (dev74, pid 15188, the
  exact reported flow: nafezly → morph mostaql → open 1289842 → back): the data
  path never collapsed — 40 rows through `QueryResult` → `Publish` → `Apply`
  (`paintable=40`) → `ApplyEnd` (`rowsAfter=40`), one `vm=1`/`page=1`
  throughout, `subs=1` (no leaked view-model), no dropped pass. The suspect is
  the WinUI virtualizer: 42 items with **2** realized containers at t300, 40
  items with **3** after the morph. The collapse itself was not captured in
  that run, so the probe became a watch chain rather than a single lucky
  sample.
- Gates at dev74: Windows canary build 0/0; version invariant enforced
  (`ParserTests` requires the changelog to document the current dev tag — it
  does now).

### Fixed (dev73 — a caught exception is not an invisible one: every Fault reaches Sentry, and a crash loop arrives as one legible event)

- **The funnel.** `InteractionLogger.Fault` is now the single seam for CAUGHT
  exceptions: it writes the local line first (unconditional — the worst outcome
  of anything below is "not forwarded yet", never "invisible"), then hands the
  exception to an optional `FaultObserver`.
  `CrashReporter.RegisterGlobalHandlers` wires that observer to a new
  `ReportHandled` which samples through
  `Core/Diagnostics/HandledReportingPolicy.cs` (first 3 per checkpoint+type,
  re-report with the suppressed count after 10 quiet minutes, exempt list for
  the first-chance firehose and the unhandled paths, a 40-per-process ceiling
  because the SDK's bounded queue EVICTS on overflow) and forwards via
  `CaptureException(handled: true)` from a private background pump — never on
  the calling thread, because the composition callback that threw must not pay
  SDK work (animation-safety). `Report` and the observer dedupe per exception
  object (TickerGuard-style double-sinks produce exactly one event).
  `Failure(DomainError)` deliberately stays local-only: forwarding a
  403-per-poll as exceptions is a separate decision.
- **The forwarder no longer loses the loop.** Dev69's postmortem proved the old
  `NativeCrashForwarder` deleted every pending crash record whether or not it
  had been sent — 5 of 8 witnessed deaths vanished behind a launch cap. Now the
  intake decisions are pure and tested
  (`Core/Diagnostics/NativeCrashIntake.cs`, `CrashCauseDigest.cs`,
  `PendingCrashRecord.cs`): a burst of ≥3 deaths inside the watchdog's 30-min
  window becomes ONE grouped Fatal FIRST — small, attachment-free, so it lands
  even if this instance dies 48 s later — reading "Native fail-fast LOOP: 8
  deaths in 25 min, codes …, uptimes …"; then up to 3 gzipped WER dumps as
  individual events. A record is deleted only after a proven send, a duplicate
  ledger hit, or age-out past the 7-day log retention; a budget-deferred record
  survives to the next launch. Every decision emits a `SentryCrashForward` MARK
  (the old code had no proof of a send at all), and the reported ledger is
  saved after EVERY success, not once at the end.
- **The cause rides the event.** Each forwarded death now embeds
  `fault_digest`: the dead build's own last distinct `FAULT` lines for its pid
  within ±2 minutes of death, read from a bounded tail of THAT version's day
  log (the watchdog stamps `VersionTag` on the record; pre-dev73 records fall
  back to sibling version dirs, then skip the digest honestly — never faked).
  "ArgumentException: An invalid IterationCount is specified" would have been
  readable in the Sentry UI on day one instead of buried in a 12 MB attachment.
- **Radar A2 (its own file, its own rule).** `PipelineRadar.Windows.cs` starts
  rotation through `TryStartRotation`: ownership of every composition object is
  taken BEFORE the next risky call, the catch disposes on the UI thread and
  names the fault through the funnel, and the bool reaches `SyncRotations` so
  `_scannerRotating` only ever says true when the compositor really got the
  animation — the per-Wake retry storm behind the 9-day invisibility is
  structurally gone, with a hard 8-failures-per-process fuel cap.
  `MOSTAQLK_TEST_RADAR_FAULT=1` (DEBUG) injects one throw to prove the whole
  catch→FAULT→observer→Sentry chain end to end. The remaining ~20 anonymous
  catches in other `UI/PlatformComponents/*.Windows.cs` are the still-open half
  of postmortem action A2 (due 2026-11-14) — the new gate covers this
  incident's owner's file only, on purpose.
- **A3, the fuel meter.** `ProcessHeartbeat` watches `finalizePending` across
  beats and, once per episode (hysteresis at half the threshold), raises
  `Heartbeat.FinalizerFlood` through the funnel when a beat ≥4,000 has drained
  under 50% by the next — the exact signal that sat unread in heartbeat.log for
  nine days.
- **Gates (postmortem A1 closed).** ParserTests +15: negative/zero
  `.IterationCount =` banned repo-wide with an anti-vacuity floor that must SEE
  the legal `int.MaxValue` form; every catch in the radar's Windows file must
  bind its exception and name a sink within 12 lines (floor: 3 catches); the
  one-funnel wiring is itself an invariant (InteractionLogger references no
  Sentry SDK, exactly one observer invocation, CrashReporter assigns the
  observer and sends `handled: true`, dedupe guard on both paths); and the
  fault digest's parse tokens are pinned to the logger's write format across
  files, so a format change cannot rot the digest into silent emptiness.
- Steering: `.repertoire/.steering/v3/animation-safety.md` gains rule 7 (a
  catch that abandons a native/composition object is itself a crash class —
  take ownership before the risky call, dispose on failure, reset the caller's
  flag, log through the funnel); `docs/UNITS.md` rows for
  `HandledReportingPolicy`, `NativeCrashIntake`+`CrashCauseDigest`, and the
  updated `CrashReporter`/`InteractionLogger`/`PipelineRadar`; AGENTS.md
  env-var registry gains `MOSTAQLK_TEST_RADAR_FAULT`; postmortem §16 actions
  A1/A2(radar-scoped)/A3 closed with evidence, A4 awaits the owner's
  radar-sweep eye-test.
- Gates at dev73: quality gate `-FormatChanged` — ParserTests **611/0** (+15:
  iteration-count ban with its own anti-vacuity floor, radar bound-and-logged
  catches, one-funnel wiring invariant, digest↔sink format contract),
  CrashPathTests all pass (new: policy sampling/dedupe/ceiling, the REAL
  8-record Oct-31 backlog replay proving 3 send / 5 DEFER / 0 drop, digest
  pid+UTC-window parsing), format clean across the 17 changed `.cs` (the
  working diff includes another agent's uncommitted files; only this dev's
  files are in its commit). Both new source gates were **break-proved**:
  restoring `IterationCount = -1` and an anonymous `catch (Exception)` into the
  radar file each made the suite fail with the right line, then the file was
  restored. Windows Debug canary build 0 warnings / 0 errors. On-device proof
  of the funnel end-to-end (`MOSTAQLK_TEST_RADAR_FAULT=1` + grouped-loop
  observation on the real Sentry project) is the owner's single pass;
  `-Android` not re-run (new Core files are BCL-only but compile into all TFMs
  — Windows build proves the shared language surface).

### Fixed (dev70 — the radar's rejected `-1` was fueling the dispatcher fail-fast; one literal ends the crash loop)

- **The crash the owner saw was not the poll service.** dev69 builds
  crash-looped: every active instance died `0xC000027B` (stowed-exception
  fail-fast) 48–143 s into use, 8 WER dumps 20:49–21:13Z, and the watchdog's
  correct relaunch behavior (max 5/30 min) masked it as "it still gets up".
  Polls fired normally until each death (`MOSTAQLK_DIAG_NET` evidence).
- **Root cause:** `PipelineRadar.Windows.cs` set `loop.IterationCount = -1` —
  the dev30-era wrap idiom. The WinAppSDK 1.7 C# projection types it INT32 and
  validates > 0, so every radar build threw `ArgumentException` (E_INVALIDARG,
  "An invalid IterationCount is specified"); the local catch swallowed it but
  abandoned the half-built `KeyFrameAnimation` COM object, whose off-thread
  finalization is the documented fuel of the fail-fast class
  (`published-layout-dispatcher-failfast-2026-10-28.md` §10). dev69's filter
  chips made whole-feed replacement — hence radar rebuilds — routine, pushing
  `finalizePending` to 6,138–9,350 right before deaths. The throw had been
  silent since dev30; its only visible symptom was the backlogged "radar parks"
  item.
- **Fix:** `loop.IterationCount = int.MaxValue` (~273 years at sweep duration —
  infinite for the product, valid for the projection). Removes the throw and
  the abandoned object at the source; side effect: compositor rotation can
  finally start.
- **Proof:** post-fix canary Debug soak (pid 14676, `NO_WATCHDOG=1`, UIA-driven
  wizard + repeated filter changes) survived 30+ min of the exact flood —
  finalizePending spiked 9,350 then drained (214→28→322, never frozen), zero
  IterationCount faults, zero deaths; pre-fix MTBF under the same flow was ≤143
  s (rule-of-three bound post-fix MTBF ≥10 min).
- **Postmortem:**
  `docs/postmoterm/radar-iterationcount-stow-failfast-2026-10-31.md` — full
  evidence chain, dump parse, hypothesis log (incl. dead ends), soak
  arithmetic, and the five follow-up actions (A1 ParserTests scan for negative
  `IterationCount`; A2 audit swallowing catches in `*.Windows.cs` —
  `SyncRotations` leaves `_scannerRotating=true` after the failed build; A3
  heartbeat flood warning; A4 radar-spin eye-test; A5 catalog cross-ref).
- Gates at dev70: quality gate `-FormatChanged` — ParserTests **596/0**
  (version contract now proves csproj dev70 = changelog dev70), CrashPathTests
  all pass, format clean on the 1 changed `.cs` (42 s). Full
  `-Build`/`-Android` not re-run for a one-literal Windows-partial change —
  honest scope note.

### Changed (dev69 — the first-run wizard is multi-platform: choose the platforms you watch and the fields you care about)

- **The query field is gone; two named decisions replaced it.** Step 5 of the
  six-step wizard is now «أي المنصات تراقب؟» with two groups exactly as the
  approved mockup (`onboarding.html`): **platform switch-cards** (per-source
  identity from the descriptor — glyph, name, tagline, cadence, live state
  word) and **interest chips** (multi-select; none = كل المجالات). No theme
  control, no live preview, no "enable it later" comfort copy — the wizard
  states what runs now.
- **Mostaql grew a typed category vocabulary.**
  `Sources/Mostaql/MostaqlQueryVocabulary.cs` owns the nine site `category`
  slugs with Arabic labels and the canonical `category=a,b&sort=latest` shape;
  anything that is not that exact shape (free text, unknown slugs, duplicates,
  leading `?`) keeps the byte-identical legacy passthrough that was mostaql's
  spec — `TestB3MostaqlLegacyPassthrough` still pins all fourteen legacy
  strings. Side effect, intended: the shared FilterModal now renders category
  chips for mostaql too (it was nafezly-only).
- **Interests are the slugs EVERY site carries.**
  `Core/Sources/SharedFilterVocabulary.cs` intersects the registered
  descriptors' option-bearing MultiChoice facets at runtime — today exactly
  `business, development, design, marketing, writing-translation, training`
  (ParserTests golden). Onboarding lists no slugs itself, and a third source
  automatically narrows the picker (contract §10 growth-without-branches).
- **Completing the wizard writes every platform's own query, and the pipeline
  seeds it.** `OnboardingStateService.Complete(interests)` serializes the
  selection through each descriptor's `BuildQueryFromFacets` into that
  platform's container; `SourcePipelineOrchestrator.StartAll` now seeds
  `Poll.QueryParams` per pipeline (the same way it seeds cadence and the
  platform switch), so the first poll after onboarding already carries the
  filter — proven live: `mostaql.com/projects?category=development,design` and
  `nafezly.com/projects?specialize=development,design` in the NET diagnostic
  log.
- **Platform enable/disable from onboarding is the settings page's own path.**
  The cards' switches call `PlatformEnablement.TrySetEnabled` live; the last
  enabled platform renders its switch locked (same rule, same store, no new
  key). Full UIA walk passed: steps 1→6, chip selection, lock-when-last,
  unlock, completion, window swap, persistence verified in both containers.
- **Artwork brief for the owner.** `Resources/Images/Onboarding/PROMPT.txt`
  documents the series style and the mapping. The owner already delivered the
  two replacements this wave: `step4.png` (the old one carried the Mostaql "S"
  mark — now a magnifier over two unbranded blue/orange cards) and `step5.png`
  (the old giant "M" — now platform-neutral and reused for the final step, like
  the previous wizard did). The choice step ships no image: the picker itself
  is the illustration. All six steps are covered; nothing pending.
- **The query glue is one pure function.**
  `Core/Sources/OnboardingQueryComposer.cs` turns the shared selection into
  each platform's own string (subset of the descriptor's options →
  `BuildQueryFromFacets`); empty selection or no overlap = empty query = the
  unfiltered listing, and a mostaql-only slug can never leak into nafezly's URL
  — five new ParserTests pin exactly that.
- Gates at dev69: ParserTests **596/0** (+22 net: typed round-trips, vocabulary
  goldens vs the sites' own URLs, shared intersection, query-composer cases,
  mostaql facet list flipped from empty to nine), CrashPathTests all pass,
  Windows canary **0 warnings / 0 errors**, Windows stable **0/0**, Android **0
  errors** (2 pre-existing CS1734 doc-comment warnings), onboarding XAML
  token-clean (no hex, no `AppThemeBinding` — dev68 scans), format clean.
  On-device full walk (UIA): steps 1→6, chip selection, last-platform switch
  lock + unlock, completion, window swap; `preferences.dat` shows
  `category=development,design` in the mostaql container and
  `?specialize=development,design` in the nafezly one, and the
  `MOSTAQLK_DIAG_NET` log proves both platforms' FIRST polls carry exactly
  those queries (the per-pipeline seeding fix). Note: a final re-walk with a
  platform disabled was blocked on-device by the machine's antivirus
  quarantining freshly built exes (product-neutral); the disabled-platform
  silence itself is the untouched dev57 `PlatformEnablement` gate whose
  `Pipeline.PlatformGate` seeding ran in the verified walk.

### Changed (dev68 — colors have one authority, and XAML no longer carries values)

- **One semantic token table.** `UI/DesignSystem/Tokens/NeutralTokenSet.cs` now
  holds every color the UI paints (light/dark pairs copied verbatim from the
  pre-token rendering, so no pixel changes): neutrals, surfaces, borders, state
  colors, control chrome, shell chrome, data-visualisation hues, and the native
  title bar. `ThemeTokens` writes the table plus `SolidColorBrush` twins into
  the root `Application.Resources` at startup and rewrites it on every
  `RequestedThemeChanged` — the same proven mechanism as `BrandPalette`,
  theme-only.
- **XAML stopped carrying values.** 309 `AppThemeBinding Light=#hex Dark=#hex`
  pairs across 21 files became `{DynamicResource <Token>}`; every style
  dictionary (`Styles.xaml`, the four `App*Style.xaml` files) was re-pointed
  the same way. The migration was mechanical by design — identical pair →
  identical token — so the refactor is value-preserving by construction, and a
  screenshot matrix is the proof.
- **The legacy palette is retired.** `Resources/Styles/Colors.xaml` and its
  `App.xaml` merge are deleted; the theme-invariant `StaticResource` usages it
  still had (white/black, template grays, purple primary, paused-green chip,
  avatar blue) now resolve through `Fixed*` tokens that keep their exact single
  value in both themes. No implicit-style behaviour changed.
- **Adding a source still touches zero layout files** — and now a theme flip
  and a source morph are two writers of one dictionary: `BrandPalette` for the
  per-source brand keys, `ThemeTokens` for everything else.
- **Imperative painters repaint without a page rebuild.** `SettingsRow` (which
  cannot use DynamicResource) subscribes `ThemeTokens.TokensChanged` on
  `Loaded` and releases it on `Unloaded`, so rows re-read the token values on a
  live theme flip instead of waiting for navigation.
- **The palette is now guarded.** Six new ParserTests invariants fail the build
  on: a color `AppThemeBinding` in XAML, an inline hex/named color on a color
  attribute, an inline hex in shared C#, a retired palette key reference, a
  `DynamicResource` key that is not a token/brush twin/brand key, and a
  malformed token table. The pre-existing brand-hex scan now treats the token
  table as the brand owner (its shapes-gallery exemption is gone).
- Gates at dev68: ParserTests **574/0** (+21 net), CrashPathTests all pass,
  Windows canary **0/0**, Windows stable **0/0**, Android **0 errors** (2
  pre-existing CS1734 doc-comment warnings), format clean, quality gate 6/6.
  Pixel regression: the 20-state app-vs-app matrix (projects/details/settings ×
  both sources × both themes + panel-collapsed + filters-open + about + the
  shapes gallery) was captured at 1280×800 before and after — **0 differing
  pixels outside four documented transient regions** (live clock, DWM corner
  bleed, system focus visual, chrome-sheen phase) recorded in
  `tools/palette-masks.json`.

### Changed (dev67 — the band is authored artwork, and the app's own path is proven)

- **The top band is no longer generated.** Microsoft's spec fixes the hero area
  at **364x180 at 100%**, and the shell stretches whatever you put there to
  fill it — so a thin accent strip is not something the platform offers, and no
  aspect ratio the code picks will look intentional. Each source now ships its
  own artwork: `Resources/Images/banner_{source}.png`, cut to that exact ratio
  (the owner supplied both banners; they were trimmed and re-encoded at
  728x360, 2x the spec box, so 150%/200% DPI stays sharp without resampling
  artifacts). `BrandImageEncoder.EncodeGradient` and `ToastAssets`' hero
  generation are deleted rather than left behind unused.
- **`ISourceDescriptor.ToastBannerImageName` is required**, and
  `BrandIconContract` now fails the build unless every module names a
  `banner_{source}` and that PNG exists — the same treatment
  `RailIconImageName` got in dev65, for the same reason: an optional asset is
  one that silently stops existing.
- **A grouped toast names its source** (`NotificationCopy.GroupedHeader`) and
  carries `sourceId`, so clicking one morphs to that platform before showing
  the unread feed. The copy lives in one function; a ParserTests scan fails if
  either sender starts holding its own Arabic literal again.
- **Fixed: a grouped toast click did nothing on the Windows App SDK backend.**
  Its handler stopped at the `projectId` branch, so a payload with no project
  id restored no window, morphed nothing and navigated nowhere — while the
  classic WinRT path has always opened the projects feed for the same click.
  Both now agree, and the shared reveal/morph steps were extracted so they
  cannot drift again.
- **`--test-toast [source]`** (Debug-only, `Services/NotificationProbe.cs`)
  pushes one synthetic project through the real dispatcher, grouper and
  resolver, then forces the flush a developer should not wait a minute for. It
  exists because ToastLab *passes* its cache directory and content root as
  arguments and therefore cannot catch the app resolving them wrongly.
- **First in-app proof of the branding path, and it found a bug in new code.**
  The probe logged `NotificationGrouper.Flush` → `WinRtVariation.SendAsync`
  with no fault and the app generated `Cacheadge_nafezly_520c4b93a2dc6db7.png`
  itself — the identical hash ToastLab produced from the same code. It also
  surfaced two real defects on its first run: a `Result.Error?.ToString()` that
  throws on an **ok** result (a null-conditional cannot guard a property that
  throws), and a soak that was shorter than the end-of-minute flush, which had
  made two earlier runs look like the feature was broken when the probe was
  simply being impatient.
- Gates at dev67: ParserTests **553/0** (+13 net), CrashPathTests all pass,
  Windows canary **0/0**, Windows stable **0/0**, format clean, quality gate
  5/5.

### Changed (dev66 — a grouped toast may only carry one platform's projects)

- **`NotificationGrouper` buffers per source.** Its single
  `List<ProjectSummary>` became a `Dictionary<SourceId, List<ProjectSummary>>`,
  so every batch reaching `OnFlush` — and therefore every grouped toast — has
  exactly one producing platform. This is what makes dev65's branding true
  rather than decorative: a mixed batch could only wear one platform's colors
  and would have misreported the other. The accepted cost is more toasts when
  several platforms discover work in the same window.
- **`AfterCount` now means "N from one platform"**, not "N across the feed":
  hitting the threshold flushes only that source's bucket and leaves the others
  buffering toward their own toast. Draining one bucket no longer disposes the
  shared flush timer unless every bucket is empty — the test that pins this is
  the one that would otherwise pass while silently cancelling another
  platform's scheduled notification.
- Batches flush oldest-bucket-first, ties broken by source id, so the order
  toasts arrive in is the same every time.
- `tools/ParserTests` now drives the real `NotificationGrouper` (plus the
  `InteractionLogger` sink and the channel-rooted `AppPaths` it needs) rather
  than a copy of its logic: 10 new checks covering the split, no-loss,
  per-source threshold, surviving timer, stable order, and the
  grouping-disabled path.
- Gates at dev66: ParserTests **540/0** (+10), CrashPathTests all pass, Windows
  canary **0/0**, Windows stable **0/0**, repo-wide format clean, quality gate
  5/5.

### Added (dev65 — a toast now wears the platform that produced it)

- **The seam went live.**
  `Infrastructure/Notifications/ToastBrandingResolver.cs` resolves a source's
  art from the places only the running app knows (the registry,
  `AppPaths.CacheDirectory`, the content root), and **both** Windows backends
  now route their payload through `ToastBranding.ApplyToBindingXml`:
  `WinRtVariation` builds its XML directly, `WinAppSdkVariation` applies the
  same rewrite to `AppNotificationBuilder`'s payload next to the RTL `lang`
  injection it already did. The two hardcoded `file:///{logoPath}` splices and
  the two `SetAppLogoOverride` calls are gone.
- **`Core/Notifications/BrandImageDecoder.cs`** reads the PNGs the app already
  ships (8-bit, non-interlaced, grayscale/RGB/RGBA/palette, all five row
  filters) so their pixels can be recomposed. Integrity comes from
  `ZLibStream`'s Adler-32 over the whole pixel payload, which is what actually
  catches a truncated cache file.
- **`Core/Notifications/BrandBadge.cs`** composes the badge: the module's brand
  ramp as a rounded-square plate, the platform's own mark trimmed to its
  artwork and filling 80% of it, and MostaqlK's logo as a small secondary mark
  in the bottom-right. Trimming matters — the baked tiles carry their own
  transparent padding, and scaling the padded square rather than the art inside
  it is what made the first version read as a small ring on a big plate.
- **`BrandImageEncoder`** gained `EncodeRgba`/`FillVerticalRamp` and switched
  from hand-written stored deflate blocks to the BCL's `ZLibStream`: a cached
  hero band went from **242,183 bytes to 810**. `ParserTests` now decodes its
  output with the framework's own reader rather than a second hand-rolled
  inflater, and asserts the compression happened.
- **`ISourceDescriptor.RailIconImageName` is now required**, and
  `tools/ParserTests/BrandIconContract.cs` fails the build unless every
  registered module names an icon, follows `icon_{source}`, and actually ships
  `Resources/Images/{name}.svg` — with a scanned-modules floor so the check
  cannot pass by inspecting nothing. The toast and the rail tile are built from
  the same vector; there is no second, toast-sized copy of a module's mark to
  keep in sync.
- Two bugs found by running rather than reviewing, both silent: a **relative**
  `--out-dir` produced `file:///scratch/toastlab/hero.png`, which the shell
  cannot resolve, so the brand band vanished and nothing anywhere said why
  (`ToFileUri` now absolutizes, asserted); and the cache file name was keyed on
  the *inputs* only, so a build that changed the composition would have kept
  serving every user the badge the previous build wrote —
  `BrandBadge.ArtRecipeVersion` is now part of the key, and a test asserts a
  recipe change renames the file.
- One design limit stated rather than promised: Windows owns the toast's
  surface color, text color and fonts, and no attribute lets an app set them,
  so all of a source's palette reaches a notification as imagery. The badge is
  the part that survives into Action Center, where the hero band does not.
- `ToastLab` grew `--art-only`, which writes the badge and band to disk without
  sending anything — the loop that let the owner judge the composition at 3x
  instead of guessing at 48px. `--theme` is gone: there is one artwork per
  source, and the same file serves a light toast and a dark one.
- Gates at dev65: ParserTests **530/0** (+43), CrashPathTests all pass, Windows
  canary **0/0**, Windows stable **0/0**, repo-wide
  `dotnet format --verify-no-changes --severity warn` clean.

## [1.0.4] - 2026-09-02

### Added (1)

- Implemented dedicated thread-aware crash diagnostics service
  (`CrashReporter`) capturing thread telemetry (ManagedThreadId, IsThreadPool,
  IsBackground, Priority), environment metrics (WorkingSet, GC memory, process
  uptime), and complete inner exception hierarchy logging to
  `%LocalAppData%/MostaqlK/log/crash.log`.
- Added `-ResetDatabase` opt-in switch to all PowerShell release and deployment
  scripts (`release-windows.ps1`, `release-macos.ps1`, `release-mobile.ps1`,
  `deploy.ps1`, `github-release.ps1`), preserving local SQLite database state
  by default across release builds.
- Added dynamic runtime version binding to `AppSidebar` (`VersionLabel`) via
  `AppInfo.Current.VersionString` with design-time fallback.

### Changed (1 2)

- Decoupled background scraping and polling loops from startup window
  initialization with deferred execution (`EnsurePipelineStarted`), adding a
  non-blocking breathing delay after initial UI layout to prevent UI thread
  contention.
- Updated `version-bumping` skill to track and synchronize in-app navigation
  side-panel and about-page version elements.

### Fixed

- Fixed splash screen and main window startup delays caused by premature
  pipeline execution during XAML inflation and initial layout.
- Hardened long-running background workers (`EnrichmentWorker`, `WorkerPool`,
  `PollService`, `TokenBucketRateLimiter`, `MostaqlScraper`) against process
  crashes, unobserved task faults, and arithmetic/TimeSpan calculation
  overflows.

## [1.0.3] - 2026-08-26

### Fixed (1)

- Fixed Windows system tray icons to use high-DPI rounded-centroid brand logos
  with dynamic pipeline status badges (Idle = Orange, Polling = Blue,
  Processing = Green, Error = Red) instead of generic Win32 stock placeholder
  glyphs (`IDI_APPLICATION`, `IDI_WARNING`, `IDI_QUESTION`).

### Added (1 2)

- Added `tray-inspection` agent skill with Win32 memory scanning, tray item
  enumeration, live icon extraction routines, and tray diagnostics workflow.

## [1.0.2] - 2026-08-26

### Fixed (1 2)

- Fixed preferences persistence (onboarding completion status, window close
  behavior, and user settings) across application restarts and tray exits in
  portable/unpackaged mode by implementing `FilePreferences`.
- Fixed theme resolution inconsistency where unconfigured theme state switched
  to light mode instead of matching the system theme across application
  restarts.
- Fixed process locking errors during portable release builds when existing
  background instances held locks on the database and output executable.

## [1.0.1]

### Fixed (1 3)

- Fixed tray icon not visible after leaving the app in the background.

## [1.0.0]

### Added (1 3)

- Initial release of MostaqlK desktop application.
