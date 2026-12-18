# Changelog

All notable changes to the MostaqlK Mobile head app (`apps/mobile`) will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased — Mobile] — mobile development builds (`0.1.0.dev1` … `dev6`)

### Fixed (mobile-dev6)

- Profile page binding parity (FR-08.3/FR-08.4): the numeric edit hint now binds `SubAr` instead of the hardcoded "أيام", each edit cell shows `SourceHintAr`, the gaps section carries the desktop subtitle and the `CompletenessLegendAr` arithmetic sentence.
- About page parity (FR-10.1): quick-facts rows gained their icons and the `المنصة`/`سياسة البيانات` rows, copy refreshed to current scope, version scope gained the `v3 — مستقبلي` item, and the disclaimer link carries `About_MostaqlLink`. New `AppIconGlyph.Smartphone` glyph (falls back to the info icon until dedicated art lands).
- `AppEntry` gained an Android partial stripping the Material `EditText` underline/box background — same chrome-ownership rule as the Windows partial.

### Added (mobile-dev5)

- Pipeline dashboard tab (FR-03.8, FR-06.1, FR-06.2): new "خط المعالجة" `ShellContent` tab hosting `PipelinePage` → `PipelineDashboardMobileLayout`, which mounts the shared `PipelineRadar` control and surfaces the same telemetry as the desktop `PipelineDashboardPanel` — today stats (`ProjectsAddedTodayText` + `RateLimitText`), discovery card (`LastScanStatus`, scan interval, error/fix surface via `LastScanErrorMessage`/`LastScanFixMessage`), queue card (count/capacity, utilisation bar, oldest/average wait via `PipelineTelemetryFormatter`), and per-worker rows (`عامل 1..3` with state dot, project title, canonical state label and elapsed time). New `PipelineDashboardViewModel` wraps `GlobalAppStatusService` and refreshes worker telemetry on a 500 ms dispatcher timer only while the page is visible.

### Added (mobile-dev4)

- Project details parity (FR-05.2–FR-05.9): breadcrumb + source chip + discovered date in the title card, horizontal `DecisionFacts` strip, description expand/collapse (`ToggleDescriptionCommand`), dedicated owner card (avatar initials + stat cells), `SchemaSections` replacing the legacy `MetaSections` binding, source-adaptive `OpenOnSourceLabel`, attachment open action (`RevealCommand` → `OpenFileRequest`/`ShareFileRequest`), and footer copy-link / mark-as-read-and-return actions.

### Fixed (mobile-dev3)

- Attachment reveal no longer crashes on Android API 24+ / fails on iOS (FR-05.8): `FileRevealService` now resolves a `MobileFileRevealService` that opens the file via `OpenFileRequest` and falls back to `ShareFileRequest`, replacing the `file://` launcher call that threw `FileUriExposedException`.
- Session-cookie secret protection is now keystore-backed on Android/iOS/MacCatalyst: `SecretProtector` writes AES-GCM blobs keyed by a random DEK held in `SecureStorage` (Android Keystore / iOS Keychain) behind a versioned envelope; pre-migration deterministic-HKDF blobs remain readable so existing installs keep their session.

### Added (mobile-dev2)

- Native OS notifications end-to-end (FR-07.2/FR-07.3): `AndroidNotificationSender` is now the registered `INotificationSender` on Android and gained the desktop-compatible activation payload (`projectId`/`sourceId`, `filter=unread`) as a launch-intent extra; new `IosNotificationSender` delivers local notifications via `UNUserNotificationCenter` with lazy authorization; `AppDelegate` installs the notification delegate; `MainActivity` dispatches cold-start and `SingleTop` tap intents. New shared `OsNotificationActivation` performs the same morph-first deep-link navigation as the Windows `ToastActivator` (source morph → `AppRoutes` navigation, bounded `Shell` readiness wait, corrupt-payload rejection).

### Added (mobile-dev1)

- Split dedicated mobile MAUI head project `apps/mobile/MostaqlK.Mobile.csproj` (`net10.0-android;net10.0-ios`, `RootNamespace=MostaqlK`, `AssemblyName=MostaqlK.Mobile`, `MobileVersion=0.1.0.dev1` build `1`) with side-by-side `stable` (`com.mostaqlk`) and `canary` (`com.mostaqlk.canary`) channel isolation.
- Added mobile host composition (`MauiProgram.cs`, `App.xaml`, `App.xaml.cs`), RTL `TabBar` navigation (`AppShell.xaml`, `AppShell.xaml.cs`), mobile-only `WelcomePage`, and honest mobile service implementations (`MobileNullStartupService`, `MobileNotificationSender`).
- Decoupled all six mobile page wrappers (`MainWindowPage`, `ProjectDetailsPage`, `ProjectCard`, `SettingsPanel`, `ProfilePage`, `AboutPage`) to instantiate `*MobileLayout` directly and updated cross-assembly XAML namespace declarations to target `MostaqlK.Maui.Shared` and `MostaqlK.Capabilities`.
