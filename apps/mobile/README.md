# MostaqlK Mobile (`apps/mobile`)

The native `.NET 10 MAUI` mobile client for MostaqlK targeting `net10.0-android` and `net10.0-ios`. Shares ViewModels, design tokens, platform-neutral services, and MAUI resources from [`packages/MostaqlK.Maui.Shared`](../../packages/MostaqlK.Maui.Shared/) alongside the 5-tier core libraries (`packages/MostaqlK.Types`, `packages/MostaqlK.Foundation`, `capabilities/MostaqlK.Capabilities`, `runtime/MostaqlK.Runtime`, and `sources/MostaqlK.Sources.*`), while maintaining its own independent local SQLite database and channel-isolated app identity.

**Version:** `Label="MobileVersion"` (`0.1.0.devN`, build `ApplicationVersion`) in [`MostaqlK.Mobile.csproj`](MostaqlK.Mobile.csproj). Release history: [`CHANGELOG.md`](CHANGELOG.md). Repository docs home: [`../../docs/index.md`](../../docs/index.md).

## Channel Isolation

| Channel | Build Flag | `ApplicationTitle` | `ApplicationId` |
|---|---|---|---|
| `stable` (default) | `-p:Channel=stable` | `MostaqlK` | `com.mostaqlk` |
| `canary` | `-p:Channel=canary` | `MostaqlK.Canary` | `com.mostaqlk.canary` |

Stable and canary builds install side by side on Android and iOS without sharing application directories, preferences, or SQLite data.

## Directory Layout

- `MostaqlK.Mobile.csproj` — MAUI single-project mobile head (`net10.0-android;net10.0-ios`)
- `App.xaml` / `App.xaml.cs` — Mobile application lifecycle, theme/source palette initialization, and background pipeline coordination
- `AppShell.xaml` / `AppShell.xaml.cs` — RTL `TabBar` (`MainWindowPage`, `ProfilePage`, `SettingsPanel`, `AboutPage`) and detail/welcome route registration (`ProjectDetailsPage`, `WelcomePage`)
- `MauiProgram.cs` — Mobile DI composition root, isolated SQLite store, Sentry setup, Android `AndroidWebViewTokenMint`, and mobile no-op host adapters
- `Features/` — Mobile page wrappers (`*Page`), mobile-specific `WelcomePage`, and `*MobileLayout` views
- `Platforms/` — Android (`AndroidManifest.xml`, `MainActivity.cs`, `MainApplication.cs`, `AndroidWebViewTokenMint.cs`) and iOS (`AppDelegate.cs`, `Program.cs`, `Info.plist`, `PrivacyInfo.xcprivacy`) entry points
- `Services/` — Mobile host service adapters (`MobileNullStartupService`, `MobileNotificationSender`)

## Build & Verify

```powershell
# Android Debug (canary channel)
dotnet build apps\mobile\MostaqlK.Mobile.csproj -f net10.0-android -c Debug -p:Channel=canary

# iOS Debug (requires macOS / Xcode build host)
dotnet build apps\mobile\MostaqlK.Mobile.csproj -f net10.0-ios -c Debug -p:Channel=canary
```
