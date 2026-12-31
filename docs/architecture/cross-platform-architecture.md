# Cross-Platform Architecture

> Isolability axes, Desktop vs. Mobile separation (`apps/desktop` vs.
> `apps/mobile` + `MostaqlK.Maui.Shared`), OS/channel dispatch, and `#if`
> elimination across Windows, MacCatalyst, Android, iOS, Admin, and Web.
> Related: [`seams-architecture.md`](seams-architecture.md) ·
> [`gates-architecture.md`](gates-architecture.md) ·
> [`../decisions/desktop-mobile-host-split.md`](../decisions/desktop-mobile-host-split.md)
> · [`../releases.md`](../releases.md).

---

## 1. Orthogonal Axes & Escalation Level

MostaqlK varies along five orthogonal architectural axes (plus per-source OCP
extension via `sources/MostaqlK.Sources.*` and `LayerResolver`). Every
divergence is modeled as an explicit axis rather than inline conditionals:

| Axis                         | Values                                                                                                              | Escalation Level                                      | Resolution Mechanism                                                                                                               |
| ---------------------------- | ------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------- |
| **1. Host / Form-Factor**    | `Admin` (`Headless`), `Desktop` (`Windows`, `MacCatalyst`), `Mobile` (`Android`, `iOS`), `Telegram` (`Headless`), `Web` (`SSR`) | **Level 2** (Separate Projects / Hosts)               | `apps/desktop`, `apps/mobile`, `apps/admin`, `apps/telegram`, `apps/web`, plus `packages/MostaqlK.Maui.Shared`                     |
| **2. OS / Runtime TFM**      | `Windows`, `MacCatalyst`, `Android`, `iOS`, `Headless`                                                              | **Level 1** (Single-Axis Suffixes & `Platforms/`)     | `<Name>.<Platform>.cs` (`PushAdapter.{Android,iOS}.cs`, `DeviceHealthProbe.{Android,iOS}.cs`), `Platforms/<OS>/`, `PlatformSelect` |
| **3. Distribution Channel**  | `stable` (`main`), `canary` (`canary`)                                                                              | **Level 1** (Build-Time `<Compile Remove>` + MSBuild) | `ChannelIdentity.{Stable,Canary}.cs` + `-p:Channel=canary\|stable` + Mobile `ApplicationId` suffix                                 |
| **4. Distribution Track**    | `Sideload`, `Store` (`DistributionTrack`, `ADR-0024`)                                                               | **Level 1** (Build-Time MSBuild Manifest Transform)   | `-p:DistributionTrack=sideload\|store`; Android `store` builds strip Play-prohibited `specialUse` / `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS` (`G2`) |
| **5. Mobile Sync Mode**      | `LocalStandalone`, `CloudPush` (`MobileSyncMode`, `ADR-0024` Q1)                                                    | **Level 2** (Runtime Strategy / Plugin)               | `IMobileSyncModeCoordinator` + `IMobileSyncTransportPlugin` (`LocalScrapingSyncPlugin` vs. `CloudPushSyncPlugin`) + `IAuthorityBus` |

### Single-Axis Filename Law

A filename expresses **at most ONE axis of variation**. Compounding two axes in
a filename (e.g., `Auth.Android.Canary.cs`, `Settings.Windows.Canary.cs`,
`Push.Android.Canary.cs`, or `Poll.Android.Store.cs`) is prohibited.
Family-shared files use an explicit prefix (`_ModalPresenter.Mobile.cs`,
`_SecretProtector.Mobile.cs`) inside a single-axis split.

---

## 2. Target Three-Project MAUI Topology (Wave 2 Migration)

Per
[`desktop-mobile-host-split.md`](../decisions/desktop-mobile-host-split.md),
the former `apps/maui` was split into three `.NET 11` projects to enforce
compile-time isolation between Desktop and Mobile:

> [!NOTE]
> **Same `.NET 11 MAUI` Framework on Both Hosts:** `apps/desktop` and
> `apps/mobile` are **both `.NET MAUI` applications**
> (`<UseMaui>true</UseMaui>`), not separate frameworks or a fresh mobile
> rewrite. All shared MAUI UI controls, `DesignTokens`, theme/morph mechanics,
> and ViewModels stay unified in `packages/MostaqlK.Maui.Shared`, alongside the
> shared `net11.0` core tiers (`packages/`, `capabilities/`, `runtime/`,
> `sources/`). Each host project holds only its thin app head
> (`MauiProgram.cs`, `AppShell.xaml`, `ApplicationId`, OS-only packages/assets,
> and host-unique screens).

| Project                         | Target Frameworks                                                             | Owns                                                                                                                                                                                                                                                                                                   | Prohibited                                                                                                                           |
| ------------------------------- | ----------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------ |
| `apps/desktop`                  | `net11.0-windows10.0.19041.0;net11.0-maccatalyst`                             | Desktop `MauiProgram.cs`, `App.xaml.cs`, `AppShell.xaml`, `AppRoutes`, `DesktopVersion`, `MainWindowWindowsLayout` (SourceRail + PipelineRadar + Splitter), `TrayIconService`, `AppWatchdog`, `StartupService`, `WebView2TokenMint`, `WindowsToastSender`, desktop-only screens (`SettingsShapesPage`) | Any Mobile XAML layouts, Android/iOS SDKs, cross-app sync with Mobile                                                                |
| `apps/mobile`                   | `net11.0-android;net11.0-ios`                                                 | Mobile `MauiProgram.cs`, `App.xaml.cs`, `AppShell.xaml` (RTL 4-tab `TabBar`: Dashboard, Projects, Search, More), `AppRoutes`, `MobileVersion`, `ChannelIdentity`-isolated `ApplicationId`, mobile-only screens (e.g. mobile Welcome), Android/iOS notifications & token mint                           | `Microsoft.WindowsAppSDK`, `System.Security.Cryptography.ProtectedData`, `Tray/*.ico`, `CloseBehaviorService`, desktop window sizing |
| `packages/MostaqlK.Maui.Shared` | `net11.0-windows10.0.19041.0;net11.0-maccatalyst;net11.0-android;net11.0-ios` | Shared ViewModels (`ProjectFeedViewModel`, `ProjectDetailsViewModel`, `ProfileViewModel`, `SettingsViewModel` sans desktop-only props), `DesignTokens`/`BrandTokens`/`ThemeTokens`, shared `UI/DesignSystem` & `UI/PlatformComponents`, `PlatformSelect`, `MotionPreferences`, `TickerGuard`           | Direct references to `apps/desktop` or `apps/mobile`; host-specific `Shell` routes; desktop-only services                            |

- **Full feature peer with independent data:** `apps/mobile` runs the exact
  same shared `MostaqlK.Capabilities` and `MostaqlK.Runtime` local SQLite
  pipeline as `apps/desktop`, with its own independent `mostaqlk.sv{N}.db` and
  `preferences.dat`. Zero live sync exists between Desktop and Mobile.
- **Independent screens allowed:** Either host may add or omit screens (e.g.,
  mobile Welcome screen; mobile Settings embedded inside `/more` vs. desktop
  `/settings`; desktop-only `SettingsShapesPage`) without forcing stub screens
  on its sibling.
- **Baseline audit gap — CLOSED by the Wave 2 split:** at baseline, the
  monolithic `apps/maui/MostaqlK.csproj` compiled both `*WindowsLayout` and
  `*MobileLayout` into every binary, embedded `Resources/Images/Tray/*.ico`
  into Android/iOS, referenced `Microsoft.WindowsAppSDK` and `ProtectedData`
  unconditionally, and lacked a mobile `TabBar`/navigation entry path in
  `MainWindowMobileLayout.xaml`. The host split resolved all four; the leftover
  orphan `apps/maui/MostaqlK.csproj` was deleted in the 2026-12-18
  pewter-neumann cleanup (see
  [`../decisions/maui-split-leftover-cleanup.md`](../decisions/maui-split-leftover-cleanup.md)).

---

## 3. Process Identity & Zero-`#if` / Zero-Idiom Laws

### 3.1 Process Platform Identity (`CurrentPlatform`)

Shared `.NET 11` tier libraries (`packages/MostaqlK.Types`,
`packages/MostaqlK.Foundation`, `capabilities/`, `runtime/`, `sources/`)
compile strictly for plain `net11.0` with zero MAUI or OS SDK references. Each
executable calls `CurrentPlatform.Initialize(...)` once at bootstrap:

- Desktop host: `AppPlatform.Windows` or `AppPlatform.MacCatalyst`
- Mobile host: `AppPlatform.Android` or `AppPlatform.iOS`
- Admin host (`apps/admin`): `AppPlatform.Headless`

### 3.2 Zero-`#if` and Zero-Runtime-Idiom Law

| Pattern                                  | Rule                                             | Permitted Locations (Allowlist)                                                   | Current Audited Debt (Baseline to Burn Down)                                                                                                                                                                                                                           |
| ---------------------------------------- | ------------------------------------------------ | --------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `#if WINDOWS\|ANDROID\|IOS\|MACCATALYST` | **Banned** in shared C# and ViewModels           | Host `MauiProgram.cs` bootstrap and `PlatformSelect.cs` only                      | **23 platform `#if` blocks across 7 files:** `App.xaml.cs` (7), `AppPaths.cs` (8), `CrashReporter.cs` (3), `NotificationUrlLauncher.cs` (1), `FileRevealService.cs` (1), `PipelineRadar.xaml.cs` (1), plus redundant `#if WINDOWS` in `PressableEffect.Windows.cs:177` |
| `#if CHANNEL_CANARY`                     | **Hard-Zero**                                    | None — use `<Compile Remove>` in `.csproj` (`ChannelIdentity.{Stable,Canary}.cs`) | `0` (clean)                                                                                                                                                                                                                                                            |
| `#if DEBUG`                              | Restricted to diagnostic sinks                   | `MauiProgram.cs`, `FeedTrace.cs`, `SqliteConnectionFactory.cs`, `CookieJar.cs`    | 8 blocks across 6 files (audit `NotificationProbe.cs`, `DetailSchemaRenderer.cs` in Wave 2)                                                                                                                                                                            |
| `DeviceInfo.Current.Platform` / `.Idiom` | **Hard-Zero** (banned in C# and XAML)            | None — use `CurrentPlatform`, `PlatformSelect`, or host-specific views            | **1 hit:** `SettingsRow.cs:911` (`DeviceInfo.Current.Platform == DevicePlatform.WinUI`)                                                                                                                                                                                |
| `<OnPlatform>` / `<OnIdiom>` in XAML     | **Hard-Zero**                                    | None — use View Barrels or host-specific XAML                                     | `0` (clean)                                                                                                                                                                                                                                                            |
| `OperatingSystem.Is*`                    | Restricted to `Program.cs` / low-level OS probes | `apps/admin/Program.cs`, `AnalyticsResourceProbe.cs`, `Platforms/<OS>/`           | **7 hits** inside shared `AppPaths.cs` (`L411–523`) — move to per-OS `AppPaths.<Platform>.cs` partials                                                                                                                                                                 |

---

## 4. PlatformComponents vs. PlatformConcepts & View Barrels

1. **`UI/PlatformComponents/` (Same conceptual widget, per-OS
   behavior/tweaks):**
   - Partial class `<Name>.cs` + per-TFM `<Name>.Windows.cs`,
     `<Name>.Android.cs`, `<Name>.iOS.cs`, `<Name>.MacCatalyst.cs` (or
     `_<Name>.Mobile.cs` when Android and iOS share identical portable MAUI
     logic).
   - **Invariant:** A `*.Windows.cs` file must never contain `#if WINDOWS`
     (already excluded by MSBuild), and all `.Windows.cs` catch blocks log via
     `InteractionLogger.Fault`/`CrashReporter.Report`.
2. **`UI/PlatformConcepts/` (Different native UX paradigm per platform):**
   - Named strictly after conceptual role (`ModalPresenter`,
     `ExitConfirmationBox`), never after one OS's widget.
   - **Audit Remediation (Wave 2):** Retire dead `PlatformConcepts` with zero
     callers (`ActionMenu.cs`, `Drawer.cs`, `NavigationControl.cs`) or replace
     them when mobile navigation (`TabBar` + modal sheets) is split into
     `apps/mobile`.
3. **View Barrels (`Features/*/Views/`):**
   - Shared ViewModels never cast or type-test concrete layout classes
     (`MainWindowPage.xaml.cs:66–73` casting
     `_activeLayout is MainWindowWindowsLayout` and calling WinUI
     `RebuildItemsContainer()`/`300ms` delay must move behind a host-specific
     `IFeedViewportAdapter` or into `apps/desktop` vs. `apps/mobile`).
4. **Naming Consistency Fixes (Wave 2):**
   - Add `FeatureSurface.MauiIos` to
     [`FeatureSurface.cs`](../../packages/MostaqlK.Types/Brands/FeatureSurface.cs)
     (currently iOS maps to `MauiAndroid`).
   - Rename `DesktopSecretProtector` → `PlatformSecretProtector` (delegates to
     `ISecretProtector` across both Desktop and Mobile).
   - Rename `MainWindowPage` in `MostaqlK.Maui.Shared` / `apps/mobile` so
     Mobile's home screen does not carry a Desktop window name, and fix
     `AboutPageMobileLayout.xaml.cs` reading Desktop fallback `"v1.0.4"`
     without `ChannelIdentity.Suffix`.

---

## 5. Asymmetric Capabilities (`PlatformCapability<T>`)

Features that exist on only a subset of hosts declare explicit
`PlatformCapability<T>` contracts and safe fallbacks rather than `try/catch` or
null-forgiving `!` hacks (`MauiProgram.cs:383`):

| Capability                                  | `apps/desktop` (`Windows` / `MacCatalyst`)                                    | `apps/mobile` (`Android` / `iOS`)                                                                               | `apps/admin` (`Headless`) |
| ------------------------------------------- | ----------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------- | ------------------------- |
| **Tray Icon (`ITrayIconService`)**          | Windows native tray; MacCatalyst menu bar / null                              | `null` (not registered in `apps/mobile`)                                                                        | `null`                    |
| **Start With OS (`IStartupService`)**       | Windows HKCU `Run`; MacCatalyst LaunchAgent/null                              | `null` (not registered in `apps/mobile`)                                                                        | `null`                    |
| **Close-to-Tray (`CloseBehaviorService`)**  | Desktop-only setting + `ExitConfirmationBox`                                  | **Absent** — must NOT appear in Mobile DI or `SettingsViewModel`                                                | `null`                    |
| **Notifications (`INotificationSender`)**   | `WindowsToastSender` (WinAppSDK / WinRT)                                      | **Wave 2 required:** `AndroidNotificationSender` + `IosNotificationSender` (contextual permission request only) | `null`                    |
| **WAF Token Mint (`ITokenMint`)**           | `WebView2TokenMint` (Windows); **Wave 2:** `WkWebViewTokenMint` (MacCatalyst) | `AndroidWebViewTokenMint` (Android); **Wave 2:** `WkWebViewTokenMint` (iOS)                                     | `UnavailableTokenMint`    |
| **File Reveal (`IFileRevealService`)**      | Windows Explorer / macOS Finder (via partial, no `#if`)                       | Share sheet / `UnavailableFileRevealService`                                                                    | `null`                    |
| **Interactive Effects (`PressableEffect`)** | `.Windows.cs` hover/cursor; **Wave 2:** `.MacCatalyst.cs`                     | `.Android.cs` ripple; `.iOS.cs` opacity/haptic                                                                  | N/A                       |
| **Mobile Sync & Health (`IMobileSyncModeCoordinator`, `IMobileDeviceHealthProbe`, `IPushRegistrationService`)** | `null` (Desktop scrapes locally via `FlowCoordinator`) | `LocalScrapingSyncPlugin` / `CloudPushSyncPlugin`, `DeviceHealthProbe.{Android,iOS}.cs`, `PushAdapter.{Android,iOS}.cs` (iOS reports `SupportsPersistentService = false` honestly) | `IPushChannelAdapter` (outbound FCM/APNs) |

---

## 6. Side-by-Side Channel Isolation (`stable` vs. `canary`)

Both channels must install and run simultaneously without touching each other's
databases, preferences, or OS identities:

- **Desktop (`apps/desktop`):** Single source
  [`ChannelIdentity.cs`](../../packages/MostaqlK.Foundation/Core/Platform/ChannelIdentity.cs)
  appends `.Canary` to `AppName`, `%LocalAppData%\MostaqlK[.Canary]`, mutexes,
  AUMID, toast COM CLSID, HKCU `Run` value, and `ApplicationTitle`
  (`MostaqlK.Canary`).
- **Mobile (`apps/mobile`) — Target Wave 2 Contract:**
  - `ApplicationId`: `com.mostaqlk` (`stable`) vs. `com.mostaqlk.canary`
    (`canary`) via MSBuild `$(ChannelSuffixLower)`.
  - `ApplicationTitle`: `MostaqlK` vs. `MostaqlK.Canary`, paired with a
    visually distinct Canary icon/badge so both icons coexist clearly on
    Android/iOS home screens.
  - `AppPaths` (`Android` / `iOS`): Sandbox root scoped explicitly with
    `ChannelIdentity.AppName` + `Data/` and `Settings/` subfolders (closing the
    current flat-sandbox collision).
  - `AndroidManifest.xml` authorities / FileProviders: use `${applicationId}`
    placeholders; iOS builds require distinct App ID / Provisioning Profiles
    per `ApplicationId`.

---

## 7. Cross-Pillar Boundary & Enforcement

- **Who may know a platform SDK** (WinUI, AndroidX, UIKit, WebView2, DPAPI) is
  governed by [`seams-architecture.md`](seams-architecture.md).
- **Static enforcement** (`PreprocessorDirectiveGate`,
  `RuntimePlatformCheckGate`, `TopologyBoundaryGate`, `VersionContract`) is
  registered in [`gates-architecture.md`](gates-architecture.md).
- **Testing lanes** per target host are defined in
  [`testing/testing-architecture.md`](testing/testing-architecture.md).
