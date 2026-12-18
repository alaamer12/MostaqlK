# Changelog

All notable changes to the MostaqlK Mobile head app (`apps/mobile`) will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased — Mobile] — mobile development builds (`0.1.0.dev6`)

### Added (mobile-dev6)

- Settings parity polish (W3-B): the settings app bar now carries a read-only active-source badge (`Settings_Mobile_ActiveSourceBadge`) mirroring the desktop header's compact source tile + name, bound to `ActiveSourceName`/`ActiveSourceGlyph(Image)`/`ShowsSourceGlyphLetter`. The contributed `mostaql_waf_bootstrap_enabled` row is now hidden on iOS through a new `HasTokenMint` `VisibilityFlag` in `SettingsCatalog.EvaluateFlag` — iOS falls back to `UnavailableTokenMint`, so the switch could never mint a token there; Android and desktop surfaces keep the row.

### Added (mobile-dev5)

- Background polling persistence (W2-C): Android `dataSync` foreground service (`PollForegroundService`) keeps the process alive so the in-process `IPollService` loop survives OS suspension — manifest-declared with `FOREGROUND_SERVICE`/`FOREGROUND_SERVICE_DATA_SYNC` permissions, started once from `MainApplication.CreateMauiApp` only when the active pipeline is pollable, with a low-importance ongoing notification and one gated catch-up poll on start. iOS `BGAppRefreshTask` (`BgAppRefresh`) registers via module initializer before launch completes, reschedules on every fire, and runs one gated `PollOnceAsync` per system wake; `Info.plist` gained `UIBackgroundModes=fetch` and both channel-scoped `BGTaskSchedulerPermittedIdentifiers`.

### Added (mobile-dev4)

- Mounted the shared typed-facet `FilterModal` in `MainWindowMobileLayout`: `HasFilterFacets`-gated header filters button (`Projects_Mobile_FiltersButton`, Sliders glyph) and footer `تعديل` shortcut, both opening the descriptor-driven modal; Apply persists through `ProjectFeedViewModel.ApplyFilterSelection` with the same `FilterFacetKey`/`FilterFacetValue` brand minting as desktop.
- Feed footer now binds `FooterTrackedText` (source-adaptive "N مشروعًا من X" / "N نتيجة مطابقة") and gained the active-query row (`ActiveQueryText` + `تعديل`); search placeholder is now source-adaptive `SearchPlaceholder` instead of a hardcoded string.

### Added (mobile-dev3)

- Brought `ProjectCardMobileLayout` to desktop band parity: lifecycle variants (`IsProvisional` ShimmerBox skeleton, `IsBroken` red-ghost + `RetryCommand`, `IsStale` 55% dim), `HasSkills`-gated chips on brand tokens, the owner band (`ClientInitials`/`ClientName`/`ClientMeta` + publish time), and the full source-native facts strip (LTR-isolated `$` budget via `BoolToFlowDirectionConverter`, `ShowsDeliveryFact` delivery, `ProposalFactLabel`/`ProposalCountText`, `HasStatusText` state). Unread chrome now ports the desktop 260ms `FadeOutUnreadVisuals` for wash + dot, honoring `MotionPreferences.IsReducedMotionRequested`.

### Added (mobile-dev2)

- Replaced the static `WelcomePage` with the full six-step onboarding wizard: shared `OnboardingViewModel` (registered in `MauiProgram.cs`), animated step dots and directional slide/fade transitions honoring `MotionPreferences.IsReducedMotionRequested`, platform enablement switches with the last-enabled lock, shared interest chips feeding `CompleteAsync(SelectedInterestValues())` (`user_profile_tags` + derived `QueryParams`), and completion navigating into `//MainWindowPage`. Same `onboarding-*` automation ids as Desktop for shared UI tests.
- Fixed catalog-driven settings rows on Mobile via the shared `MostaqlK.Maui.Shared` renderer: `save` command case mismatch, `session-cookie` expand/paste/upload wiring, dead `ReadOnlyStat` view links, and a working `open-archive` navigation command.

### Added (mobile-dev1)

- Split dedicated mobile MAUI head project `apps/mobile/MostaqlK.Mobile.csproj` (`net10.0-android;net10.0-ios`, `RootNamespace=MostaqlK`, `AssemblyName=MostaqlK.Mobile`, `MobileVersion=0.1.0.dev1` build `1`) with side-by-side `stable` (`com.mostaqlk`) and `canary` (`com.mostaqlk.canary`) channel isolation.
- Added mobile host composition (`MauiProgram.cs`, `App.xaml`, `App.xaml.cs`), RTL `TabBar` navigation (`AppShell.xaml`, `AppShell.xaml.cs`), mobile-only `WelcomePage`, and honest mobile service implementations (`MobileNullStartupService`, `MobileNotificationSender`).
- Decoupled all six mobile page wrappers (`MainWindowPage`, `ProjectDetailsPage`, `ProjectCard`, `SettingsPanel`, `ProfilePage`, `AboutPage`) to instantiate `*MobileLayout` directly and updated cross-assembly XAML namespace declarations to target `MostaqlK.Maui.Shared` and `MostaqlK.Capabilities`.
