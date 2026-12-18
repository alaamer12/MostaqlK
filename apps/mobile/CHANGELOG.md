# Changelog

All notable changes to the MostaqlK Mobile head app (`apps/mobile`) will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased — Mobile] — mobile development builds (`0.1.0.dev1` … `dev6`)

### Added & Fixed (mobile-dev6)

- Settings parity polish (W3-B): the settings app bar relies on `SourceChromeBar` for active-source switching (duplicate read-only badge removed). The contributed `mostaql_waf_bootstrap_enabled` row is gated by `HasTokenMint` in `SettingsCatalog.EvaluateFlag`, returning `true` on Windows, Android, and iOS (`IosWebViewTokenMint` / `AndroidWebViewTokenMint` / `WebView2TokenMint`) and `false` on MacCatalyst/Headless (`UnavailableTokenMint`).
- Profile page binding parity (FR-08.3/FR-08.4): the numeric edit hint now binds `SubAr` instead of the hardcoded "أيام", each edit cell shows `SourceHintAr`, the gaps section carries the desktop subtitle and the `CompletenessLegendAr` arithmetic sentence.
- About page parity (FR-10.1): quick-facts rows gained their icons and the `المنصة`/`سياسة البيانات` rows, copy refreshed to current scope, version scope gained the `v3 — مستقبلي` item, and the disclaimer link carries `About_MostaqlLink`. New `AppIconGlyph.Smartphone` glyph (falls back to the info icon until dedicated art lands).
- `AppEntry` gained an Android partial stripping the Material `EditText` underline/box background — same chrome-ownership rule as the Windows partial.

### Added (mobile-dev5)

- Background polling persistence (W2-C): Android `dataSync` foreground service (`PollForegroundService`) keeps the process alive so the in-process `IPollService` loop survives OS suspension — manifest-declared with `FOREGROUND_SERVICE`/`FOREGROUND_SERVICE_DATA_SYNC` permissions, synced from `App.OnAfterPipelineStarted` when any pipeline is pollable, with `OnTimeout` support, a low-importance channel-scoped ongoing notification, and one gated catch-up poll on start. iOS `BGAppRefreshTask` (`BgAppRefresh`) registers from `AppDelegate.FinishedLaunching` (after `ChannelIdentity.SetHostChannel`), reschedules on `DidEnterBackground` and on every fire, and runs one gated `PollOnceAsync` per system wake across enabled pipelines; `Info.plist` gained `UIBackgroundModes=fetch` and both channel-scoped `BGTaskSchedulerPermittedIdentifiers`.
- Pipeline dashboard tab (FR-03.8, FR-06.1, FR-06.2): new "خط المعالجة" `ShellContent` tab hosting `PipelinePage` → `PipelineDashboardMobileLayout`, which mounts the shared `PipelineRadar` control and surfaces the same telemetry as the desktop `PipelineDashboardPanel` — today stats (`ProjectsAddedTodayText` + `RateLimitText`), discovery card (`LastScanStatus`, scan interval, error/fix surface via `LastScanErrorMessage`/`LastScanFixMessage`), queue card (count/capacity, utilisation bar, oldest/average wait via `PipelineTelemetryFormatter`), and per-worker rows (`عامل 1..3` with state dot, project title, canonical state label and elapsed time). New `PipelineDashboardViewModel` wraps `GlobalAppStatusService` and refreshes worker telemetry on a 500 ms dispatcher timer only while the page is visible.

### Added (mobile-dev4)

- Mounted the shared typed-facet `FilterModal` in `MainWindowMobileLayout`: `HasFilterFacets`-gated header filters button (`Projects_Mobile_FiltersButton`, Sliders glyph) and footer `تعديل` shortcut, both opening the descriptor-driven modal; Apply persists through `ProjectFeedViewModel.ApplyFilterSelection` with the same `FilterFacetKey`/`FilterFacetValue` brand minting as desktop.
- Feed footer now binds `FooterTrackedText` (source-adaptive "N مشروعًا من X" / "N نتيجة مطابقة") and gained the active-query row (`ActiveQueryText` + `تعديل`); search placeholder is now source-adaptive `SearchPlaceholder` instead of a hardcoded string.
- Project details parity (FR-05.2–FR-05.9): breadcrumb + source chip + discovered date in the title card, horizontal `DecisionFacts` strip, description expand/collapse (`ToggleDescriptionCommand`), dedicated owner card (avatar initials + stat cells), `SchemaSections` replacing the legacy `MetaSections` binding, source-adaptive `OpenOnSourceLabel`, attachment open action (`RevealCommand` → `OpenFileRequest`/`ShareFileRequest`), and footer copy-link / mark-as-read-and-return actions.

### Added & Fixed (mobile-dev3)

- Brought `ProjectCardMobileLayout` to desktop band parity: lifecycle variants (`IsProvisional` ShimmerBox skeleton, `IsBroken` red-ghost + `RetryCommand`, `IsStale` 55% dim), `HasSkills`-gated chips on brand tokens, the owner band (`ClientInitials`/`ClientName`/`ClientMeta` + publish time), and the full source-native facts strip (LTR-isolated `$` budget via `BoolToFlowDirectionConverter`, `ShowsDeliveryFact` delivery, `ProposalFactLabel`/`ProposalCountText`, `HasStatusText` state). Unread chrome now ports the desktop 260ms `FadeOutUnreadVisuals` for wash + dot, honoring `MotionPreferences.IsReducedMotionRequested`.
- Attachment reveal no longer crashes on Android API 24+ / fails on iOS (FR-05.8): `FileRevealService` now resolves a `MobileFileRevealService` that opens the file via `OpenFileRequest` and falls back to `ShareFileRequest`, replacing the `file://` launcher call that threw `FileUriExposedException`.
- Session-cookie secret protection is now keystore-backed on Android/iOS/MacCatalyst: `SecretProtector` writes AES-GCM blobs keyed by a random DEK held in `SecureStorage` (Android Keystore / iOS Keychain) behind a versioned envelope; pre-migration deterministic-HKDF blobs remain readable so existing installs keep their session.

### Added (mobile-dev2)

- Replaced the static `WelcomePage` with the full six-step onboarding wizard: shared `OnboardingViewModel` (registered in `MauiProgram.cs`), animated step dots and directional slide/fade transitions honoring `MotionPreferences.IsReducedMotionRequested`, platform enablement switches with the last-enabled lock, shared interest chips feeding `CompleteAsync(SelectedInterestValues())` (`user_profile_tags` + derived `QueryParams`), and completion navigating into `//MainWindowPage`. Same `onboarding-*` automation ids as Desktop for shared UI tests.
- Fixed catalog-driven settings rows on Mobile via the shared `MostaqlK.Maui.Shared` renderer: `save` command case mismatch, `session-cookie` expand/paste/upload wiring, dead `ReadOnlyStat` view links, and a working `open-archive` navigation command.
- Native OS notifications end-to-end (FR-07.2/FR-07.3): `AndroidNotificationSender` is now the registered `INotificationSender` on Android and gained the desktop-compatible activation payload (`projectId`/`sourceId`, `filter=unread`) as a launch-intent extra; new `IosNotificationSender` delivers local notifications via `UNUserNotificationCenter` with lazy authorization; `AppDelegate` installs the notification delegate; `MainActivity` dispatches cold-start and `SingleTop` tap intents. New shared `OsNotificationActivation` performs the same morph-first deep-link navigation as the Windows `ToastActivator` (source morph → `AppRoutes` navigation, bounded `Shell` readiness wait, corrupt-payload rejection).
- Real mobile confirmation dialogs (W0-B): `ModalPresenter`/`ConfirmationBox` render `DisplayAlertAsync` (or a modal `ContentPage` when `RememberCheckBoxText` is set) instead of no-op stubs; `TryGetActiveNativeWindow` returns the active `Page`, so the cookie-clear confirmation in Settings is no longer bypassed.
- Mobile source-switcher chrome (W1-A): `SourceChromeBar` pins an active-source badge (own-brand glyph + Arabic name) and a quick Dark/Light toggle above all five `AppShell` tabs (`MainWindowPage`, `PipelinePage`, `ProfilePage`, `SettingsPanel`, `AboutPage`); `SourceSwitcherPage` lists `SourceRegistry.All` and morphs through `SourceMorph.ApplyOptimistic`; `MobileChrome.AttachUnreadBadge` overlays the "9+"-capped unread badge on the feed's notifications bell.
- Mobile lifecycle & diagnostics hardening (W2-D): `App.OnSleep`/`OnResume` drive `AppLifecycleService.IsInBackground` (suspending ambient motion, stamping `ProcessHeartbeat`, adding Sentry breadcrumb); `CrashReporter.CheckAndReportPreviousCrashes()` runs at startup; `MotionPreferences.Android.cs` & `.iOS.cs` read OS reduced-motion settings; dead `StatusBarViewModel` removed.
- iOS AWS WAF token mint (W3-C): `IosWebViewTokenMint` (`apps/mobile/Platforms/iOS/`) runs the challenge in an off-screen `WKWebView` with non-persistent `WKWebsiteDataStore` and length-only logging, registered under `#if IOS` in `MauiProgram.cs`.

### Added (mobile-dev1)

- Split dedicated mobile MAUI head project `apps/mobile/MostaqlK.Mobile.csproj` (`net10.0-android;net10.0-ios`, `RootNamespace=MostaqlK`, `AssemblyName=MostaqlK.Mobile`, `MobileVersion=0.1.0.dev1` build `1`) with side-by-side `stable` (`com.mostaqlk`) and `canary` (`com.mostaqlk.canary`) channel isolation.
- Added mobile host composition (`MauiProgram.cs`, `App.xaml`, `App.xaml.cs`), RTL `TabBar` navigation (`AppShell.xaml`, `AppShell.xaml.cs`), mobile-only `WelcomePage`, and honest mobile service implementations (`MobileNullStartupService`, `MobileNotificationSender`).
- Decoupled all six mobile page wrappers (`MainWindowPage`, `ProjectDetailsPage`, `ProjectCard`, `SettingsPanel`, `ProfilePage`, `AboutPage`) to instantiate `*MobileLayout` directly and updated cross-assembly XAML namespace declarations to target `MostaqlK.Maui.Shared` and `MostaqlK.Capabilities`.
