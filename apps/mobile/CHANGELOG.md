# Changelog

All notable changes to the MostaqlK Mobile head app (`apps/mobile`) will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased — Mobile] — mobile development builds (`0.1.0.dev5`)

### Added (mobile-dev5)

- iOS AWS WAF token mint — wave task **W3-C**, agent worktree `pewter-neumann`: `IosWebViewTokenMint` (`apps/mobile/Platforms/iOS/`) runs the challenge in an off-screen `WKWebView` on the main thread, polls `WKHttpCookieStore.GetAllCookiesAsync()` for the token cookie within a 30 s budget, and returns `null` (the contract's honest "no token") on any failure — same shape, budget, and secret-handling (length-only logging) as the Android mint. Registered under `#if IOS` in `MauiProgram.cs`, replacing the `UnavailableTokenMint` fallback on iOS.

### Decisions recorded (W3-C)

- **Non-persistent `WKWebsiteDataStore`** chosen over the default store: the minted token is session secret material and is never written to the on-disk cookie jar — stricter than Android's persisted `CookieManager`, same contract.
- **`MauiProgram.cs` scope expansion approved by task owner** — the wave fence named only the platform file, but the `#if IOS` registration block is required for the mint to be reachable at all.
- **Compile-verified, device-unproven** — like the Android mint, this follows documented WebKit behavior but has not been observed solving a challenge on a device; the class doc states this plainly.

## [Unreleased — Mobile] — mobile development builds (`0.1.0.dev4`)

### Added (mobile-dev4)

- Mobile lifecycle & diagnostics hardening — wave task **W2-D**, agent worktree `pewter-neumann`: `App.OnSleep`/`OnResume` now drive `AppLifecycleService.IsInBackground`, whose `IsInBackgroundChanged` suspends ambient motion (`MotionPreferences.IsAmbientMotionSuspended`), stamps `ProcessHeartbeat` (`to-background`/`to-foreground` + `bg=` state provider) and adds a Sentry breadcrumb — mirroring the desktop `InstallBackgroundCrashHardening` wiring. `CrashReporter.CheckAndReportPreviousCrashes()` now runs once at `App` startup.
- OS reduced-motion lookups — `MotionPreferences.Android.cs` reads `Settings.Global` `animator_duration_scale` (the "Remove animations" setting; API-21-safe `GetFloat` overload with default, `ValueAnimator.AreAnimatorsEnabled` rejected — needs API 26) and `MotionPreferences.iOS.cs` reads `UIAccessibility.IsReduceMotionEnabled`.

### Removed (mobile-dev4)

- Dead `StatusBarViewModel` — registered transient in both `apps/mobile/MauiProgram.cs` and `apps/desktop/MauiProgram.cs` but never resolved anywhere; class deleted along with both registrations and a stale `<c>StatusBarViewModel</c>` doc mention in `TokenBucketRateLimiter`.

## [Unreleased — Mobile] — mobile development builds (`0.1.0.dev3`)

### Added (mobile-dev3)

- Project-details parity — wave task **W1-D**, agent worktree `pewter-neumann`: `ProjectDetailsMobileLayout` now renders the full desktop section set — breadcrumb + source-adaptive `OpenOnSourceLabel`, source chip + `DiscoveredAtText`, `DecisionFacts` strip, `SchemaSections` (replacing legacy `MetaSections`), dedicated owner card (initials avatar + `OwnerStats` cells), description expand/collapse (`ToggleDescriptionCommand`), attachment `RevealCommand` ("إظهار"), retry affordance, and footer actions (نسخ رابط المشروع + تحديد كمقروء والعودة via `OnCopyLinkClicked`/`OnMarkAsReadClicked`).

### Fixed (mobile-dev3)

- `FileRevealService` mobile fallback no longer hands `file://` URIs to `Launcher` (threw `FileUriExposedException` on Android API 24+, meaningless on iOS); it now opens the file through `OpenFileRequest`/`ReadOnlyFile` — the honest mobile equivalent of "reveal" — with an exists-check and logged no-op on failure.

### Decisions recorded (W1-D)

- **App-bar title kept static** (`"تفاصيل المشروع"`): the real `Details.Title` already renders in the content card; binding it into the 18px app-bar center label would duplicate a long title in truncated form. The app bar stays navigation chrome.
- **Reveal button labelled "إظهار"** (not desktop's "إظهار في المجلد"): mobile has no folder concept; the button opens the file via the OS handler.
- **Attachment action buttons stack vertically**: three buttons in one horizontal row overflow narrow screens.
- **Owner stats use `FlexLayout Wrap`** instead of the desktop's fixed `HorizontalStackLayout`: stat-cell count varies per source and narrow widths would clip.
- **Scope note:** `FileRevealService.cs` and a stale `ProjectDetailsViewModel` comment were fixed under the task owner's "fix all bugs" directive; they sit outside the wave's `ProjectDetailsMobileLayout.xaml*` fence — coordinator should watch for merge overlap with the W0-D agent on `FileRevealService.cs`.

## [Unreleased — Mobile] — mobile development builds (`0.1.0.dev2`)

### Added (mobile-dev2)

- Real mobile confirmation dialogs — wave task **W0-B**, agent worktree `pewter-neumann`: `ModalPresenter`/`ConfirmationBox` render `DisplayAlertAsync` (or a modal `ContentPage` when `RememberCheckBoxText` is set) instead of no-op stubs; `TryGetActiveNativeWindow` returns the active `Page`, so the cookie-clear confirmation in Settings is no longer bypassed.
- Mobile source-switcher chrome — wave task **W1-A**, agent worktree `pewter-neumann`: `SourceChromeBar` pins an active-source badge (own-brand glyph + Arabic name) and a quick Dark/Light toggle above every `AppShell` tab; `SourceSwitcherPage` lists `SourceRegistry.All` and morphs through `SourceMorph.ApplyOptimistic`; `MobileChrome.AttachUnreadBadge` overlays the "9+"-capped unread badge on the feed's notifications bell.

## [Unreleased — Mobile] — mobile development builds (`0.1.0.dev1`)

### Added (mobile-dev1)

- Split dedicated mobile MAUI head project `apps/mobile/MostaqlK.Mobile.csproj` (`net10.0-android;net10.0-ios`, `RootNamespace=MostaqlK`, `AssemblyName=MostaqlK.Mobile`, `MobileVersion=0.1.0.dev1` build `1`) with side-by-side `stable` (`com.mostaqlk`) and `canary` (`com.mostaqlk.canary`) channel isolation.
- Added mobile host composition (`MauiProgram.cs`, `App.xaml`, `App.xaml.cs`), RTL `TabBar` navigation (`AppShell.xaml`, `AppShell.xaml.cs`), mobile-only `WelcomePage`, and honest mobile service implementations (`MobileNullStartupService`, `MobileNotificationSender`).
- Decoupled all six mobile page wrappers (`MainWindowPage`, `ProjectDetailsPage`, `ProjectCard`, `SettingsPanel`, `ProfilePage`, `AboutPage`) to instantiate `*MobileLayout` directly and updated cross-assembly XAML namespace declarations to target `MostaqlK.Maui.Shared` and `MostaqlK.Capabilities`.
