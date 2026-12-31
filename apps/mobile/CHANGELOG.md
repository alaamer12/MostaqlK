# Changelog

All notable changes to the MostaqlK Mobile head app (`apps/mobile`) will be
documented in this file.

The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased — Mobile] — mobile development builds (`0.1.0.dev1` … `dev10`)

### Added

- Mobile Dual-Mode & unified flow control (ADR-0024 v2.1): orthogonal
  `MobileSyncMode` (`LocalStandalone` vs. `CloudPush` 24/7 with `0 RPM` local
  scraping), `IMobileSyncModeCoordinator`, `MobileOfflineOutboxStore`
  (`mobile_offline_outbox` + rolling 500-row `mobile_seen_push_events`),
  `DistributionTrack=sideload|store` (`AndroidManifest.Store.xml` stripping
  Play-prohibited declarations), `DeviceHealthProbe.{Android,iOS}.cs` (thermal,
  battery, LowPowerMode, metered network), `PushAdapter.{Android,iOS}.cs`,
  Android 15 `OnTimeout()` checkpointing, 3 partitioned localized notification
  channels (zero inline Arabic), 3-layer permission preflight, deterministic
  notification IDs, `SetGroupSummary(true)`, `TaskStackBuilder` back-stack, iOS
  `remote-notification` + `BGProcessingTask`, pooled `HandlerBackedCffiHttpEngine`,
  parallel warm-restart-safe `BoundedBackgroundCycle`, and `FlowRequestGate`
  replacing double-gating.

### Fixed (mobile-dev10)

- Master plans closure (Wave 7): `HomePage` dirty-bit UI coalescing (no more
  dropped `0/0/0` snapshots), `NotificationCenterViewModel.Dispose()` setting
  `_disposed = true`, forward `EnforcePerSourceCap` keeping newest 25 per
  source, `MainThread` marshaling across `SavedPage`/`MorePage`/`InfoPage`/
  `ProjectDetailsViewModel`/`NotificationCenterViewModel`, `IosNotificationSender`
  DI registration, `AllowAutoRedirect = false` on Android/iOS handlers,
  `TransportStateSchemaModule` registration, fail-closed background poll
  controllers, `SourcePipelineStatus.ProjectEnrichmentFinished`, `MorePage`
  dual-parent label fix, `PipelineRadarSheet` detach/marshal, `ProjectFiltersSheet`
  tap gesture & leak fix, `SavedPage` `KeyedCollectionSync` + optimistic read,
  `CookieStore` change events, and `OnboardingPage` skip navigation fix.

### Added (mobile-dev10)

- Access vessel wiring (ADR-0021): `AccessPipelineComposition` +
  `IAccessVerdictFacade` are registered; source-pipeline RPM/fetch clamps
  resolve through `EffectiveConfigResolver` (surface envelope + plan bounds);
  the shared `AccessGateView` + `ClampProvenanceBadge` render verdicts and
  bound provenance, with `IAccessUpgradeHandler` as the upgrade seam —
  `Hidden` verdicts render nothing (zero-leak) and only
  `RequiresUpgrade`/`QuotaExceeded` carry an upgrade affordance.
- Transport ladder (4-tier plugin architecture,
  `docs/decisions/transport-tiers-plugin-architecture.md`): source fetches now
  route through `SourceTransportPipeline` — `Requests`/`Cffi`/`Custom`/`Auto`
  tiers chosen by the audited pure decider, per-hop SSRF/redirect/WAF-cookie
  guards, `runtime.transport_state` rung persistence, and automatic
  Requests→Cffi escalation/de-escalation with hysteresis. Mobile registers
  `HandlerBackedCffiHttpEngine` adapters over the Android/iOS
  `HttpMessageHandler` stacks.

### Changed (mobile-dev10)

- Migrated the mobile head and the whole shared stack from .NET 10 to .NET 11:
  TFMs are now `net11.0-android` / `net11.0-ios` (shared library adds
  `net11.0-maccatalyst` / `net11.0-windows10.0.19041.0`), `global.json` pins
  SDK `11.0.101`, and `CommunityToolkit.Maui` 13→17, `Sentry.Maui` 6.9→7.1,
  `Plugin.Maui.BottomSheet` 10→11. .NET 11 minimums applied: Android API 24
  (was 21). iOS stays at 15.0.

### Added (mobile-dev9)

- Environment SSOT: `MauiProgram` establishes the canonical `MOSTAQLK_ENV` mode
  at boot via `EnvironmentHostMode.Initialize` (Debug ⇒ dev, Release ⇒
  production), gating all dev/test env hooks behind the capability matrix. ADR:
  `docs/decisions/environment-ssot.md`.

### Changed (mobile-dev8)

- Core SQLite schema v14 — 3NF normalization
  (`0014_core_3nf_normalization.sql`): per-user read state moved out of the
  shared `projects` entity into `project_read_state` (`is_unread` is now
  computed as the absence of a read-state row via `LEFT JOIN`),
  `project_skills` is keyed `(project_id, name)`,
  `project_bidders.display_name` and `user_bids.project_title`/`category`
  dropped in favour of `performers`/`projects` joins,
  `user_profile_missing_fields` replaces the `completeness_missing_json` blob,
  and `projects` gains `ix_projects_source_id_project_id`.
  `SchemaMigrationRunner` disables `PRAGMA foreign_keys` around rebuild steps
  and runs `PRAGMA foreign_key_check` before commit; existing v13 databases
  upgrade in place with zero data loss.

### Added (mobile-dev8)

- **Fully reactive mobile UI (`mobile-reactive-ui-plan` R0–R5):** the phone no
  longer needs manual pull-to-refresh — `PipelineStoreBridge` (app-lifetime
  singleton, eagerly resolved in `MauiProgram`) subscribes every
  `SourcePipeline` and pushes discovery/enrichment/scan events into
  `SourceFeedStore`, which now serves atomic `CountsSnapshot`
  (Tracked/Unread/Today/DiscoveredLast24h) per source with a 60 ms coalesce
  window. Home chrome badges, Projects cards (keyed in-place diff via
  `KeyedCollectionSync` — zero `CollectionView` resets), Project Details
  enrichment/badges, Saved rows, Notifications inbox summaries, More page
  badges, Profile snapshots, live Search result patching, and the
  source-switcher sheet badges all update automatically on pipeline and
  authority-bus events (`PollingStateChanged`, `SourceEnablementChanged`,
  `ProfileSnapshotRecorded`). Read flips propagate to the notification
  dispatcher through a single `SourceFeedStore` choke point. Verified headless
  by `MobileReactivePropagationTests` (RX-01…RX-11, Ring R3) +
  `MobileContractsGate` RX-12 static wiring gate.

### Changed & Fixed (mobile-dev8)

- **Full mobile backend wiring (`mobile-backend-wiring-plan` Phases 0–7):**
  every screen, sheet, chrome control, setting, storage surface, background
  worker, and notification flow now runs on the real backend — SQLite schema
  v13 adds `saved_projects` + `user_profile.{display_name,headline,bio}`;
  bookmarks, profile identity, and onboarding selections persist in the
  database (legacy `Preferences.Default` keys migrate once and are removed);
  `MorePage` settings flow through `SettingsViewModel`/`SettingsCatalog` with
  live `WorkerPool`/limiter/grouper reconfiguration, per-source clamping,
  platform enablement, contributed toggles, and the new `SessionCookieSheet`;
  polling lifecycle is unified under `MobilePollingController` with
  `BoundedBackgroundCycle` cold wakes (settings seed → bounded enrichment drain
  → `NotificationGrouper.FlushNow`), `POST_NOTIFICATIONS` runtime prompts,
  `ic_stat_mostaqlk` notification icons, and `OsNotificationActivation` deep
  links (`filter=unread`, mark-read on tap). Feed, details, search,
  notifications, saved, profile, onboarding, and info surfaces are wired to
  real repositories/services with optimistic read/unread overlays, per-source
  mark-all-read, Arabic-tag onboarding persistence, and live profile crawl
  (`Username` → `ProfileCrawlRunner`). `AndroidWebViewTokenMint` hardened
  (`DomStorageEnabled`, same-host `WebViewClient`, cookie expiry before flush).
  Mockups removed: fake score formula, hardcoded avatar/initials,
  `SourceChromeBar`, `SavedStore` JSON bypass, and 8 dead `mostaqlk-*`
  preference keys. Fixed real bugs found by the new suite: Arabic diacritic
  normalization in FTS (`fts_normalize` + rebuild backfill) and
  `SmoothToggleSwitch` row taps that flipped visuals without persisting.
  Verified by `MobileBackendWiringE2ETests` (E2E-01…E2E-14, Ring R3) + full
  `quality-gate.ps1 -Quick` green.
- **On-device sheet fixes (emulator verification):** `MobileSheetService` now
  caps `MobileSheetHost.BodyScroll.MaximumHeightRequest` to the sheet's native
  max height minus chrome — `FitToContent` + `GridLength.Auto` previously let
  the `ScrollView` measure at full content height so overflowing sheets (e.g.
  the pipeline radar's worker list) were clipped with zero scroll range.
  `PipelineRadarSheet` sets `BindingContext` explicitly on `BodyStack`/header
  accessory because `Border` (`TemplatedView`) does not reliably propagate it
  into template content — stat cards, queue telemetry, the rate-limit chip, and
  the source label previously rendered empty.
- **`/native` audit pass:** guarded `SourceRail.OnAvatarClicked` (`async void`
  → `GoToAsync` could fault the process on a navigation race); audited the
  19-area native checklist — confirmed haptics coverage on all
  primary/destructive actions, explicit RTL `FlowDirection` on every page,
  `AdjustResize` + scroll-dismiss keyboard handling, edge-to-edge `SheetInsets`
  on sheets, `CollectionView` virtualization on all long feeds, reduced-motion
  gating via `MotionPreferences`, and animation generation guards on recycled
  feed badges.

### Changed & Fixed (mobile-dev7)

- **Unified dynamic theme & brand tokens:** Retired `V4Theme.cs` and
  consolidated mobile palette tokens into `NeutralTokenSet` / `ThemeTokens` /
  `BrandPalette` (`SurfacePage`, `SurfaceCard`, `SurfaceElevated`, `Hairline`,
  `DangerSoft`, `WarningSoft`, `PositiveSoft`, `UnreadCardBg`,
  `UnreadCardBgActive`, dark-safe `ShimmerBase`/`ShimmerHighlight`, and brush
  twins) published via `ApplyToResources(...)` so Light/Dark and source morphs
  repaint every mounted screen live.
- **Native sheets, toasts, status bar & debug isolation:** Sealed
  `Plugin.Maui.BottomSheet` behind `IMobileSheetService` (`MobileSheetService`,
  `SourceSwitcherSheet`, `PipelineRadarSheet`, `ProjectFiltersSheet`) with
  non-destructive `SystemBars | Ime` bottom insets
  (`SheetInsets.{Android,iOS}.cs`), retired `SourceSwitcherPage.cs`, sealed
  `CommunityToolkit.Maui` `Snackbar` behind `IToastService` and
  `StatusBarBehavior` behind `StatusBarSync`, and isolated `--seed-design-data`
  to Debug-only `DebugSeedHook.Android.cs` (removed `--parity-state`,
  `MobileLaunchArgs`, `HideSystemBarsForParity`, and hardcoded parity
  fixtures).
- **Shared native input, button, toggle & motion primitives:** Added
  `AppEditor`, `AppInputField`, `SearchInputBox`, `AppActionButton`,
  `PressableRow`, and `IHapticService`/`HapticService`; upgraded `AppEntry`
  (unconditional Android underline removal + iOS `"تم"` Done toolbar +
  `NextFocusTarget`), `DebouncedEntry` (`Unloaded` cancel +
  `FlushImmediate()`), `AppButton` (variants, `IsLoading`, 48dp hit targets),
  `PressableEffect` (native Android `RippleDrawable` without
  `LayerType.Hardware`; iOS spring + haptic), `SmoothToggleSwitch` (fixed RTL
  thumb disappearance via `EffectiveFlowDirection`), `ShimmerBox` (clipped
  dynamic `Border`), and Android/iOS motion partials for `ChromeValueLabel`,
  `SourceMorphTransition`, and `ContentSettle`.
- **Icons, chrome & `FaGlyphCmapGate`:** Fixed/removed 35 broken FA6 glyph
  mappings in `UI/Controls/FaIcon.cs` (including `ArrowUpFromBracket`
  `0xE09A`), added permanent OpenType `cmap` verification in `ParserTests`
  (`FaGlyphCmapGate`), replaced `BoxView` dots with `CircleDot`, constrained
  `MobileAppBar` source pill and wired relative push routes with single-flight
  guards, and synced `MobileBottomNav` to both theme and brand palette changes.
- **Screen remediation & virtualized feeds:** Refactored `HomePage` (fixed
  inverted `TogglePolling()`, global `PollIntervalSeconds`,
  `OnAppearing`/`OnDisappearing` lifecycle, live `ActiveSource` reload,
  `TickerGuard` 2.4s pulse ring, live `PipelineDashboardViewModel` radar
  strip), virtualized `ProjectsPage`, `NotificationsPage`, `SavedPage`, and
  `SearchPage` with `CollectionView` + `RefreshView` + `SwipeView`, wired
  `ProjectDetailsV4Page`, `ProfileV4Page`, `ProfileEditPage` (focus chain,
  scroll-dismiss, dirty-form confirmation guard), and `OnboardingV4Page` to
  shared ViewModels, and fixed `MorePage` routes and `InfoPage`
  `[QueryProperty]` + typo.

### Added & Fixed (mobile-dev6)

- Reusable `SmoothToggleSwitch` (`MostaqlK.UI.PlatformComponents`) replaces the
  `BoxView`-based thumb inside `V4Switch`, fixing Android black square corner
  artifacts around switch thumbs and adding smooth `140ms` `CubicOut`
  RTL/LTR-aware sliding animation with a full `BindableProperty` API (`IsOn`,
  `OnColor`, `OffColor`, `ThumbColor`, `TrackWidth`, `TrackHeight`,
  `ThumbSize`).
- Fixed `MobileBottomNav` highlighting the wrong tab (`المشاريع`) on newly
  loaded pages like `MorePage` by syncing active route from
  `Shell.Current.CurrentState.Location` in `OnLoaded` and from
  `e.Current.Location` in `OnShellNavigated`.
- Settings parity polish (W3-B): the settings app bar relies on
  `SourceChromeBar` for active-source switching (duplicate read-only badge
  removed). The contributed `mostaql_waf_bootstrap_enabled` row is gated by
  `HasTokenMint` in `SettingsCatalog.EvaluateFlag`, returning `true` on
  Windows, Android, and iOS (`IosWebViewTokenMint` / `AndroidWebViewTokenMint`
  / `WebView2TokenMint`) and `false` on MacCatalyst/Headless
  (`UnavailableTokenMint`).
- Profile page binding parity (FR-08.3/FR-08.4): the numeric edit hint now
  binds `SubAr` instead of the hardcoded "أيام", each edit cell shows
  `SourceHintAr`, the gaps section carries the desktop subtitle and the
  `CompletenessLegendAr` arithmetic sentence.
- About page parity (FR-10.1): quick-facts rows gained their icons and the
  `المنصة`/`سياسة البيانات` rows, copy refreshed to current scope, version
  scope gained the `v3 — مستقبلي` item, and the disclaimer link carries
  `About_MostaqlLink`. New `AppIconGlyph.Smartphone` glyph (falls back to the
  info icon until dedicated art lands).
- `AppEntry` gained an Android partial stripping the Material `EditText`
  underline/box background — same chrome-ownership rule as the Windows partial.

### Added (mobile-dev5)

- Background polling dual-track architecture (W2-C):
  `IMobileBackgroundPollController`
  (`apps/mobile/Services/Background/MobileBackgroundContracts.cs`) implements
  both tracks while keeping Mobile's SQLite DB independent from Desktop —
  **Track A (active default on Android: `SideloadPersistent`)** uses a
  `specialUse` foreground service (`PollForegroundService`, replacing
  `dataSync` to avoid Android 15's 6-hour cap) with a low-importance
  channel-scoped ongoing notification, explicit `Stop` action button,
  `OnTimeout` defensive overrides, and contextual
  `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS` support
  (`AndroidBackgroundPollController`); **Track B (`StoreCompliant`)**
  implements Android `JobScheduler` periodic checks (`PollJobService`, 15-min
  floor), iOS `BGAppRefreshTask` (`BgAppRefresh`, registered from
  `AppDelegate.FinishedLaunching` and rescheduled on `DidEnterBackground`), and
  the `IPushWakeHandler` seam for future off-device FCM/APNs push wakes.
- Pipeline dashboard tab (FR-03.8, FR-06.1, FR-06.2): new "خط المعالجة"
  `ShellContent` tab hosting `PipelinePage` → `PipelineDashboardMobileLayout`,
  which mounts the shared `PipelineRadar` control and surfaces the same
  telemetry as the desktop `PipelineDashboardPanel` — today stats
  (`ProjectsAddedTodayText` + `RateLimitText`), discovery card
  (`LastScanStatus`, scan interval, error/fix surface via
  `LastScanErrorMessage`/`LastScanFixMessage`), queue card (count/capacity,
  utilisation bar, oldest/average wait via `PipelineTelemetryFormatter`), and
  per-worker rows (`عامل 1..3` with state dot, project title, canonical state
  label and elapsed time). New `PipelineDashboardViewModel` wraps
  `GlobalAppStatusService` and refreshes worker telemetry on a 500 ms
  dispatcher timer only while the page is visible.

### Added (mobile-dev4)

- Mounted the shared typed-facet `FilterModal` in `MainWindowMobileLayout`:
  `HasFilterFacets`-gated header filters button
  (`Projects_Mobile_FiltersButton`, Sliders glyph) and footer `تعديل` shortcut,
  both opening the descriptor-driven modal; Apply persists through
  `ProjectFeedViewModel.ApplyFilterSelection` with the same
  `FilterFacetKey`/`FilterFacetValue` brand minting as desktop.
- Feed footer now binds `FooterTrackedText` (source-adaptive "N مشروعًا من X" /
  "N نتيجة مطابقة") and gained the active-query row (`ActiveQueryText` +
  `تعديل`); search placeholder is now source-adaptive `SearchPlaceholder`
  instead of a hardcoded string.
- Project details parity (FR-05.2–FR-05.9): breadcrumb + source chip +
  discovered date in the title card, horizontal `DecisionFacts` strip,
  description expand/collapse (`ToggleDescriptionCommand`), dedicated owner
  card (avatar initials + stat cells), `SchemaSections` replacing the legacy
  `MetaSections` binding, source-adaptive `OpenOnSourceLabel`, attachment open
  action (`RevealCommand` → `OpenFileRequest`/`ShareFileRequest`), and footer
  copy-link / mark-as-read-and-return actions.

### Added & Fixed (mobile-dev3)

- Brought `ProjectCardMobileLayout` to desktop band parity: lifecycle variants
  (`IsProvisional` ShimmerBox skeleton, `IsBroken` red-ghost + `RetryCommand`,
  `IsStale` 55% dim), `HasSkills`-gated chips on brand tokens, the owner band
  (`ClientInitials`/`ClientName`/`ClientMeta` + publish time), and the full
  source-native facts strip (LTR-isolated `$` budget via
  `BoolToFlowDirectionConverter`, `ShowsDeliveryFact` delivery,
  `ProposalFactLabel`/`ProposalCountText`, `HasStatusText` state). Unread
  chrome now ports the desktop 260ms `FadeOutUnreadVisuals` for wash + dot,
  honoring `MotionPreferences.IsReducedMotionRequested`.
- Attachment reveal no longer crashes on Android API 24+ / fails on iOS
  (FR-05.8): `FileRevealService` now resolves a `MobileFileRevealService` that
  opens the file via `OpenFileRequest` and falls back to `ShareFileRequest`,
  replacing the `file://` launcher call that threw `FileUriExposedException`.
- Session-cookie secret protection is now keystore-backed on
  Android/iOS/MacCatalyst: `SecretProtector` writes AES-GCM blobs keyed by a
  random DEK held in `SecureStorage` (Android Keystore / iOS Keychain) behind a
  versioned envelope; pre-migration deterministic-HKDF blobs remain readable so
  existing installs keep their session.

### Added (mobile-dev2)

- Replaced the static `WelcomePage` with the full six-step onboarding wizard:
  shared `OnboardingViewModel` (registered in `MauiProgram.cs`), animated step
  dots and directional slide/fade transitions honoring
  `MotionPreferences.IsReducedMotionRequested`, platform enablement switches
  with the last-enabled lock, shared interest chips feeding
  `CompleteAsync(SelectedInterestValues())` (`user_profile_tags` + derived
  `QueryParams`), and completion navigating into `//MainWindowPage`. Same
  `onboarding-*` automation ids as Desktop for shared UI tests.
- Fixed catalog-driven settings rows on Mobile via the shared
  `MostaqlK.Maui.Shared` renderer: `save` command case mismatch,
  `session-cookie` expand/paste/upload wiring, dead `ReadOnlyStat` view links,
  and a working `open-archive` navigation command.
- Native OS notifications end-to-end (FR-07.2/FR-07.3):
  `AndroidNotificationSender` is now the registered `INotificationSender` on
  Android and gained the desktop-compatible activation payload
  (`projectId`/`sourceId`, `filter=unread`) as a launch-intent extra; new
  `IosNotificationSender` delivers local notifications via
  `UNUserNotificationCenter` with lazy authorization; `AppDelegate` installs
  the notification delegate; `MainActivity` dispatches cold-start and
  `SingleTop` tap intents. New shared `OsNotificationActivation` performs the
  same morph-first deep-link navigation as the Windows `ToastActivator` (source
  morph → `AppRoutes` navigation, bounded `Shell` readiness wait,
  corrupt-payload rejection).
- Real mobile confirmation dialogs (W0-B): `ModalPresenter`/`ConfirmationBox`
  render `DisplayAlertAsync` (or a modal `ContentPage` when
  `RememberCheckBoxText` is set) instead of no-op stubs;
  `TryGetActiveNativeWindow` returns the active `Page`, so the cookie-clear
  confirmation in Settings is no longer bypassed.
- Mobile source-switcher chrome (W1-A): `SourceChromeBar` pins an active-source
  badge (own-brand glyph + Arabic name) and a quick Dark/Light toggle above all
  five `AppShell` tabs (`MainWindowPage`, `PipelinePage`, `ProfilePage`,
  `SettingsPanel`, `AboutPage`); `SourceSwitcherPage` lists
  `SourceRegistry.All` and morphs through `SourceMorph.ApplyOptimistic`;
  `MobileChrome.AttachUnreadBadge` overlays the "9+"-capped unread badge on the
  feed's notifications bell.
- Mobile lifecycle & diagnostics hardening (W2-D): `App.OnSleep`/`OnResume`
  drive `AppLifecycleService.IsInBackground` (suspending ambient motion,
  stamping `ProcessHeartbeat`, adding Sentry breadcrumb);
  `CrashReporter.CheckAndReportPreviousCrashes()` runs at startup;
  `MotionPreferences.Android.cs` & `.iOS.cs` read OS reduced-motion settings;
  dead `StatusBarViewModel` removed.
- iOS AWS WAF token mint (W3-C): `IosWebViewTokenMint`
  (`apps/mobile/Platforms/iOS/`) runs the challenge in an off-screen
  `WKWebView` with non-persistent `WKWebsiteDataStore` and length-only logging,
  registered under `#if IOS` in `MauiProgram.cs`.

### Added (mobile-dev1)

- Split dedicated mobile MAUI head project `apps/mobile/MostaqlK.Mobile.csproj`
  (`net10.0-android;net10.0-ios`, `RootNamespace=MostaqlK`,
  `AssemblyName=MostaqlK.Mobile`, `MobileVersion=0.1.0.dev1` build `1`) with
  side-by-side `stable` (`com.mostaqlk`) and `canary` (`com.mostaqlk.canary`)
  channel isolation.
- Added mobile host composition (`MauiProgram.cs`, `App.xaml`, `App.xaml.cs`),
  RTL `TabBar` navigation (`AppShell.xaml`, `AppShell.xaml.cs`), mobile-only
  `WelcomePage`, and honest mobile service implementations
  (`MobileNullStartupService`, `MobileNotificationSender`).
- Decoupled all six mobile page wrappers (`MainWindowPage`,
  `ProjectDetailsPage`, `ProjectCard`, `SettingsPanel`, `ProfilePage`,
  `AboutPage`) to instantiate `*MobileLayout` directly and updated
  cross-assembly XAML namespace declarations to target `MostaqlK.Maui.Shared`
  and `MostaqlK.Capabilities`.
