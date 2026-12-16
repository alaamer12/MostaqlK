# Cross-Platform Architecture

> Isolability axes, Desktop vs Mobile separation in MAUI, and host isolation across Windows, Android/iOS, Admin, and Web.
> Related: [`seams-architecture.md`](seams-architecture.md) · [`../releases.md`](../releases.md) · [`../steering/tech/index.md`](../steering/tech/index.md).

## 1. Process Platform Identity

Shared `.NET 10` tier libraries (`packages/`, `capabilities/`, `runtime/`, `sources/`) compile strictly for plain `net10.0` with zero MAUI or OS SDK dependencies. Each executable calls `CurrentPlatform.Initialize(...)` once at startup:

- `apps/maui`: Initializes `Windows`, `Android`, `iOS`, or `MacCatalyst` via `#if` in [`MauiProgram.cs`](../../apps/maui/MauiProgram.cs) (one of the three permitted `#if` exemptions alongside `CurrentPlatform.cs` and `PlatformSelect.cs`).
- `apps/admin`: Initializes `AppPlatform.Headless` in [`Program.cs`](../../apps/admin/src/MostaqlK.Admin/Program.cs).
- `PlatformCapability<T>` resolves platform-specific answers declaratively (including explicit `null` for desktop-only features like the tray icon or watchdog on mobile/headless).

## 2. Three MAUI UI Cross-Platform Mechanisms

1. **`UI/PlatformComponents/` (same shape, per-OS tweaks):** Shared partial class `<Name>.cs` + per-TFM files `<Name>.Windows.cs`, `<Name>.Android.cs`, `<Name>.iOS.cs`, `<Name>.MacCatalyst.cs`, or family-shared `_<Name>.Mobile.cs` (portable C# only). Also houses WinUI bug workarounds so mobile binaries never ship desktop workarounds.
2. **`UI/PlatformConcepts/` (same conceptual role, different native widget):** Named strictly after conceptual role (`NavigationControl`, `ModalPresenter`, `Drawer`, `ActionMenu`, `StartupArguments`, `ShellDestinations`), never after one OS's widget. Resolved once via `PlatformSelect.For<T>()`.
3. **Block & Page Layout Barrels (`Features/*/Views/Layouts/`):** Host shells (`MainWindowPage`, `ProjectDetailsPage`, `ProjectCard`, `SettingsPanel`, `AboutPage`, `ProfilePage`) own the `BindingContext` and delegate distinct XAML visual trees (`*WindowsLayout` vs `*MobileLayout`) cleanly.

## 3. Desktop vs Mobile Separation

- **Desktop (`apps/maui`, `DesktopVersion`):** Multi-pane RTL layout (64px `SourceRail`, feed, resizable `SplitterHandle`, `PipelineRadar` panel), native Win32 splash, system tray (`TrayIconService`), Windows Toast notifications (`WindowsToastSender`), `AppWatchdog`, and WebView2 AWS WAF token mint.
- **Mobile (`apps/maui`, `MobileVersion`):** Touch-first 4-tab RTL `TabBar` (`Dashboard`, `Projects`, `Search`, `More`), hidden bottom navigation on `ProjectDetailsMobileLayout`, `AndroidWebViewTokenMint`, native Android input underline removal, and hardware-agnostic AES-GCM fallback (`_SecretProtector.Mobile.cs`).

## 4. Channel Isolation Axis

- Build-time `-p:Channel=canary|stable` selects `ChannelIdentity.Canary.cs` vs `ChannelIdentity.Stable.cs` via `<Compile Remove>` rules in `.csproj` — never inline `#if CHANNEL_CANARY` inside method bodies.
