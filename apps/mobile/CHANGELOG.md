# Changelog

All notable changes to the MostaqlK Mobile head app (`apps/mobile`) will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased — Mobile] — mobile development builds (`0.1.0.dev2`)

### Added (mobile-dev2)

- Real mobile confirmation dialogs — wave task **W0-B**, agent worktree `pewter-neumann`: `ModalPresenter`/`ConfirmationBox` render `DisplayAlertAsync` (or a modal `ContentPage` when `RememberCheckBoxText` is set) instead of no-op stubs; `TryGetActiveNativeWindow` returns the active `Page`, so the cookie-clear confirmation in Settings is no longer bypassed.
- Mobile source-switcher chrome — wave task **W1-A**, agent worktree `pewter-neumann`: `SourceChromeBar` pins an active-source badge (own-brand glyph + Arabic name) and a quick Dark/Light toggle above every `AppShell` tab; `SourceSwitcherPage` lists `SourceRegistry.All` and morphs through `SourceMorph.ApplyOptimistic`; `MobileChrome.AttachUnreadBadge` overlays the "9+"-capped unread badge on the feed's notifications bell.

## [Unreleased — Mobile] — mobile development builds (`0.1.0.dev1`)

### Added (mobile-dev1)

- Split dedicated mobile MAUI head project `apps/mobile/MostaqlK.Mobile.csproj` (`net10.0-android;net10.0-ios`, `RootNamespace=MostaqlK`, `AssemblyName=MostaqlK.Mobile`, `MobileVersion=0.1.0.dev1` build `1`) with side-by-side `stable` (`com.mostaqlk`) and `canary` (`com.mostaqlk.canary`) channel isolation.
- Added mobile host composition (`MauiProgram.cs`, `App.xaml`, `App.xaml.cs`), RTL `TabBar` navigation (`AppShell.xaml`, `AppShell.xaml.cs`), mobile-only `WelcomePage`, and honest mobile service implementations (`MobileNullStartupService`, `MobileNotificationSender`).
- Decoupled all six mobile page wrappers (`MainWindowPage`, `ProjectDetailsPage`, `ProjectCard`, `SettingsPanel`, `ProfilePage`, `AboutPage`) to instantiate `*MobileLayout` directly and updated cross-assembly XAML namespace declarations to target `MostaqlK.Maui.Shared` and `MostaqlK.Capabilities`.
