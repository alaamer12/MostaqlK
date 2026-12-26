# MostaqlK Mobile (`apps/mobile`)

The native `.NET 11 MAUI` mobile client for MostaqlK targeting
`net11.0-android` and `net11.0-ios`. Shares ViewModels, design tokens,
platform-neutral services, and MAUI resources from
[`packages/MostaqlK.Maui.Shared`](../../packages/MostaqlK.Maui.Shared/)
alongside the 5-tier core libraries (`packages/MostaqlK.Types`,
`packages/MostaqlK.Foundation`, `capabilities/MostaqlK.Capabilities`,
`runtime/MostaqlK.Runtime`, and `sources/MostaqlK.Sources.*`), while
maintaining its own independent local SQLite database and channel-isolated app
identity.

**Version:** `Label="MobileVersion"` (`0.1.0.devN`, build `ApplicationVersion`)
in [`MostaqlK.Mobile.csproj`](MostaqlK.Mobile.csproj). Release history:
[`CHANGELOG.md`](CHANGELOG.md). Repository docs home:
[`../../docs/index.md`](../../docs/index.md).

## Channel Isolation

| Channel            | Build Flag          | `ApplicationTitle` | `ApplicationId`       |
| ------------------ | ------------------- | ------------------ | --------------------- |
| `stable` (default) | `-p:Channel=stable` | `MostaqlK`         | `com.mostaqlk`        |
| `canary`           | `-p:Channel=canary` | `MostaqlK.Canary`  | `com.mostaqlk.canary` |

Stable and canary builds install side by side on Android and iOS without
sharing application directories, preferences, or SQLite data.

## Directory Layout

- `MostaqlK.Mobile.csproj` — MAUI single-project mobile head
  (`net11.0-android;net11.0-ios`)
- `App.xaml` / `App.xaml.cs` — Mobile application lifecycle, theme/source
  palette initialization, and background pipeline coordination
- `AppShell.xaml` / `AppShell.xaml.cs` — RTL `TabBar` (`MainWindowPage`,
  `ProfilePage`, `SettingsPanel`, `AboutPage`) and detail/welcome route
  registration (`ProjectDetailsPage`, `WelcomePage`)
- `MauiProgram.cs` — Mobile DI composition root, isolated SQLite store, Sentry
  setup, Android `AndroidWebViewTokenMint`, and mobile no-op host adapters
- `Features/` — Mobile page wrappers (`*Page`), mobile-specific `WelcomePage`,
  and `*MobileLayout` views
- `Platforms/` — Android (`AndroidManifest.xml`, `MainActivity.cs`,
  `MainApplication.cs`, `AndroidWebViewTokenMint.cs`) and iOS
  (`AppDelegate.cs`, `Program.cs`, `Info.plist`, `PrivacyInfo.xcprivacy`) entry
  points
- `Services/` — Mobile host service adapters (`MobileNullStartupService`,
  `MobileNotificationSender`)

## Build & Verify

```powershell
## Android Debug (canary channel)
dotnet build apps\mobile\MostaqlK.Mobile.csproj -f net11.0-android -c Debug -p:Channel=canary

## iOS Debug (requires macOS / Xcode build host)
dotnet build apps\mobile\MostaqlK.Mobile.csproj -f net11.0-ios -c Debug -p:Channel=canary
```

## Codemagic CI (Android)

Root [`codemagic.yaml`](../../codemagic.yaml) defines two workflows on
`mac_mini_m2` instances,
both building `net11.0-android` with `-p:Channel=canary`:

| Workflow          | Output                                       | Notes                                                                                                                                                        |
| ----------------- | -------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `android-debug`   | Debug APK (`com.mostaqlk.canary-Signed.apk`) | Sideload/emulator testing. `-p:EmbedAssembliesIntoApk=true` is required — Debug defaults to fast deployment, so a raw APK aborts with "No assemblies found". |
| `android-release` | Signed Release AAB                           | Requires keystore `mostaqlk-android` uploaded in Codemagic → *Code signing identities*.                                                                      |

**Manual-only by design:** the file has no `triggering:` section, so builds
start only via the
Codemagic UI or `POST /api/v3/apps/{app_id}/builds`. Do not add push events or
a webhook unless
automatic builds are wanted.

Environment quirks baked into the workflows (each cost a failed build to
discover):

- **Full `maui` workload is required.** `dotnet restore` evaluates every
  `TargetFramework` in the
  graph — `apps/mobile` targets `net11.0-android;net11.0-ios` and
  `MostaqlK.Maui.Shared` adds
  `net11.0-maccatalyst` — so android-only builds still demand the
  ios/maccatalyst workloads
  (NETSDK1147). This also forces a macOS instance; Linux cannot install them.
- **Self-contained Android SDK at `$HOME/android-sdk`.** The Codemagic image
  lacks the
  `android-36` platform (XA5207), its bundled `sdkmanager` crashes on the
  provisioned JDK
  (JAXB removed), and `-t:InstallAndroidDependencies` needs root for
  `/Library/Java`. The
  workflow downloads current cmdline-tools, installs `platforms;android-36` +
  `build-tools;36.0.0` + `platform-tools`, and passes `-p:AndroidSdkDirectory`.
- **`-m:1` (serial MSBuild).** `MostaqlK.Runtime` is referenced through several
  project paths
  with different global properties, so parallel nodes race writing the same
  `deps.json`
  (MSB4018 IOException).
- **Forward slashes in `MostaqlK.Mobile.csproj`.** `MauiResizetizer` rejects
  `\` path
  separators on non-Windows hosts.
- **Caches** (`cache_paths`): `$CM_BUILD_DIR/dotnet` (SDK + workload packs),
  `$HOME/.nuget/packages`, `$HOME/.gradle/caches`, `$HOME/android-sdk` —
  restored before scripts
  run; the SDK/.NET install steps skip work on cache hits.
