# Decision: Split Desktop and Mobile MAUI Hosts into Independent Projects

- **Status:** Accepted (Target Architecture — Documentation in Wave 1, Code
  Migration in Wave 2+)
- **Date:** 2026-12-17
- **Commit:** `3aa9709`
- **App-Version:**
  `Desktop 1.0.4.dev123 / Mobile 0.1.0.dev1 / Admin 1.0.11 / Web 1.0.0`
- **Related:** [`repository-topology.md`](repository-topology.md) ·
  [`adr/core/ADR-0024-unified-staged-flow-control.md`](adr/core/ADR-0024-unified-staged-flow-control.md)
  ·
  [`../architecture/cross-platform-architecture.md`](../architecture/cross-platform-architecture.md)
  ·
  [`../architecture/seams-architecture.md`](../architecture/seams-architecture.md)
  ·
  [`../architecture/gates-architecture.md`](../architecture/gates-architecture.md)

---

## Question

How should MostaqlK structure its `.NET 10` MAUI client hosts, mobile channel
isolation, and third-party seam enforcement so that:

1. Desktop (`Windows` / `MacCatalyst`) and Mobile (`Android` / `iOS`) operate
   as completely independent applications with their own shells, routes,
   databases, and optional unique screens while keeping feature parity;
2. Mobile `main` (`stable`) and `canary` channels can be installed and run
   side-by-side without data or identity collisions; and
3. Cross-platform `#if` sprawl and vendor/UI leakage are stopped cleanly
   without breaking the working branch?

---

## Context

Static audits across `apps/maui`, `runtime/`, `apps/admin`, `apps/web`, and
`apps/admin/tools/ParserTests` uncovered four structural blockers in the
current single-MAUI-project setup:

1. **Single coupled MAUI project (`apps/maui/MostaqlK.csproj`):** Both
   `*WindowsLayout.xaml` and `*MobileLayout.xaml` compile into every binary;
   Windows-only NuGet packages (`Microsoft.WindowsAppSDK`,
   `System.Security.Cryptography.ProtectedData`) and embedded tray `.ico`
   assets bleed into mobile builds; `App.xaml.cs`, `AppShell.xaml`,
   `MauiProgram.cs`, and `SettingsViewModel` assume desktop window sizing and
   desktop-only services (`CloseBehaviorService`, `TrayIconService`).
2. **Ad-hoc platform conditionals:** 23 in-body platform `#if` blocks exist
   across 7 files outside central seams, plus `DeviceInfo.Current.Platform` in
   `SettingsRow.cs:911`, mixed `OperatingSystem.Is*` in `AppPaths.cs`, and
   missing `INotificationSender` / `ITokenMint` registrations on Android/iOS.
3. **Missing mobile channel isolation:** `ApplicationId` is hardcoded to
   `com.mostaqlk` without a `.canary` suffix, and `AppPaths` on Android/iOS
   resolves directly to `FileSystem.AppDataDirectory` without
   `ChannelIdentity.AppName`.
4. **Unsealed vendor & authority leaks:** `IAuthorityBus` has 0 production
   subscribers (`SettingsViewModel` and Admin Razor components bypass it
   directly); `HtmlAgilityPack` (48 hits) and `CommunityToolkit.Mvvm` (22 hits)
   leak into `runtime/MostaqlK.Runtime`; `MudBlazor` raw tags leak across 6
   Admin Razor files; `PocketBase` DTOs leak into 14 `apps/web/src/features/`
   files; and `docs/architecture/` has 9 thin stubs (<45 lines) and 2 missing
   pillars (`accessibility-architecture.md`, `gates-architecture.md`).

---

## Options

### Option A — Keep Single `apps/maui` Project with MSBuild File Exclusions

- Retain one `.csproj` and filter `*WindowsLayout` / `*MobileLayout` and
  `Desktop/` / `Mobile/` folders via MSBuild `<Compile Remove>` /
  `<MauiXaml Remove>` conditions.
- **Rejected:** IDE tooling, XAML source generation, NuGet dependency graphs,
  and `AppShell` routing still tangle inside one project; accidental cross-host
  imports remain legal until a custom script catches them; separate
  `ApplicationId`, splash/icon assets, and optional unique screens (e.g.,
  Mobile Welcome) remain brittle.

### Option B — Three-Project MAUI Split (`apps/desktop`, `apps/mobile`, `packages/MostaqlK.Maui.Shared`)

> [!NOTE]
> **Same Framework, Not a Rewrite:** Both `apps/desktop` and `apps/mobile`
> remain **100% `.NET 10 MAUI`** (`<UseMaui>true</UseMaui>`). We are **not**
> adopting a different mobile framework or rewriting the mobile app as a
> separate codebase. Both apps are thin MAUI entry-point heads over the single
> shared MAUI library (`packages/MostaqlK.Maui.Shared`) and the shared
> `.NET 10` core tiers (`packages/`, `capabilities/`, `runtime/`, `sources/`).

- Split into:
  - `apps/desktop` (`net10.0-windows10.0.19041.0;net10.0-maccatalyst`) — thin
    MAUI desktop host (`MauiProgram`, `AppShell`, `AppRoutes`, `ApplicationId`,
    local SQLite DB, `DesktopVersion`), Windows/MacCatalyst-only
    packages/assets (`Microsoft.WindowsAppSDK`, `Tray/*.ico`), and
    desktop-specific layouts/screens.
  - `apps/mobile` (`net11.0-android;net11.0-ios`, originally split at `net10.0`)
    — thin MAUI mobile host (`MauiProgram`, `AppShell`, `AppRoutes`,
    `ApplicationId` `com.mostaqlk` / `com.mostaqlk.canary`, local SQLite DB,
    `MobileVersion`), Android/iOS-only notifications/token mints, full feature
    parity with Desktop plus optional mobile-specific screens (e.g., Welcome),
    operating in **Mobile Dual-Mode** (`LocalStandalone` zero-cloud scraping or
    `CloudPush` 24/7 Admin-backed delivery per
    [`ADR-0024`](adr/core/ADR-0024-unified-staged-flow-control.md) Decision Q1).
  - `packages/MostaqlK.Maui.Shared` (MAUI class library targeting all 4 TFMs) —
    the shared MAUI codebase holding ViewModels, `DesignTokens`, theme/morph
    mechanics, shared XAML/C# UI controls, and shared MAUI abstractions.
- **Why split thin MAUI heads instead of keeping one `.csproj`?** Even though
  `.NET MAUI` is cross-platform, keeping both hosts inside one `.csproj`
  allowed Windows SDK packages, tray `.ico` assets, desktop window sizing, and
  WinUI settings to bleed into mobile builds while forcing one shared
  `AppShell`. Splitting into thin MAUI heads over `MostaqlK.Maui.Shared` gives
  compile-time isolation and independent `ApplicationId`/routing/screens while
  preserving full cross-platform MAUI reuse.
- **Chosen:** Enforces host isolation at compile time via `.csproj` boundaries,
  eliminates cross-host NuGet/asset bleed, and lets each app evolve its own
  screens cleanly while sharing domain logic (`MostaqlK.Capabilities`), runtime
  (`MostaqlK.Runtime`), and MAUI ViewModels/tokens (`MostaqlK.Maui.Shared`).

---

## Choice

1. **Host Topology:** Adopt **Option B** — split `apps/maui` into
   `apps/desktop`, `apps/mobile`, and `packages/MostaqlK.Maui.Shared` (code
   migration executed in Wave 2 after Wave 1 architecture docs).
2. **Mobile Channel Isolation:** Isolate `apps/mobile` channels via
   `$(ChannelSuffixLower)` in `ApplicationId` (`com.mostaqlk` vs
   `com.mostaqlk.canary`), distinct Canary icon/title assets, and
   `ChannelIdentity`-scoped `AppPaths` so `stable` and `canary` run
   side-by-side on Android and iOS.
3. **Documentation-First Sequence:** Upgrade and complete all 12 architecture
   pillars under `docs/architecture/` first (Wave 1), then execute code
   migration, seam sealing, and gate hardening in Waves 2–5.
4. **Seam Enforcement Policy (Baseline + Ratchet):** Enforce Hard-Zero
   immediately on any *new* vendor/SDK/platform leakage, while freezing audited
   legacy leaks as explicit baselines in `ParserTests` to burn down in disjoint
   batches.
5. **Mobile Dual-Mode Amendment (2026-12-30, [`ADR-0024`](adr/core/ADR-0024-unified-staged-flow-control.md) Decision Q1):**
   `apps/mobile` officially supports two orthogonal runtime delivery modes
   governed by `MobileSyncMode` (`SettingsKeys.MobileSyncMode`) and
   `IMobileSyncModeCoordinator`, cleanly separated from OS distribution track
   (`DistributionTrack`: `Sideload` vs. `Store`):
   - **`LocalStandalone` (default, zero-cloud privacy preserved):** Direct
     on-device scraping within OS background limits (`SideloadPersistent`
     `specialUse` FGS on sideload APK; `StoreCompliant` `JobScheduler` 15m +
     Android 15 `dataSync` 6h awareness on Play Store; `BGAppRefreshTask` /
     `BGProcessingTask` on iOS). Uses `AllowedTransportTiers = Requests + Auto`
     backed strictly by native OS TLS handlers (`AndroidMessageHandler` /
     `NSUrlSessionHandler`, zero `Loxifi` binary).
   - **`CloudPush` (24/7 WhatsApp-style, gated by [`rel.mobile.cloud_push_mode.enabled`](../feature-flags/rel.mobile.cloud_push_mode.enabled/index.md)):**
     Delegates marketplace scraping to `apps/admin` and delivers alerts via
     FCM HTTP v1 / APNs HTTP/2 + Platform API v1 keyset delta sync
     (`ETag`/`304`), enforcing **`0 RPM` local scraping**
     (`SurfaceFlowEnvelope.MobileCloudPush`). Local SQLite acts as a frame-0
     read cache (`< 400ms` TTI) plus durable `mobile_offline_outbox` and
     `mobile_seen_push_events`. Cloud outages display a calm status banner with
     an explicit opt-in temporary local scan action — never silent battery
     drain. Desktop remains local-only with zero cross-app sync.

---

## Consequences

- **Positive:** Compile-time guarantee that `apps/mobile` never ships Windows
  SDK packages, WinUI workarounds, or Desktop-only settings/UI; independent
  release cadences and distinct screens (`Onboarding` vs mobile `Welcome`,
  Desktop `PipelineRadar` vs Mobile `TabBar`) without conditional soup;
  zero-sync local privacy preserved.
- **Costs / Trade-offs:** One additional `.csproj` (`MostaqlK.Maui.Shared`) in
  the solution and CI build matrix; `apps/desktop` and `apps/mobile` each
  maintain their own `MauiProgram.cs`, `AppShell.xaml`, and `Platforms/*`
  bootstrap; temporary baseline tracking in `ParserTests` until Wave 2–4
  burn-down completes.
- **Follow-on Updates Required (Wave 2):** Update
  [`repository-topology.md`](repository-topology.md), `MostaqlK.slnx`,
  `TopologyBoundaryGate.cs`, `VersionContract.cs`, `tools/quality-gate.ps1`,
  and `.github/workflows/build-and-release.yml` when the physical split lands.

---

## Reversal

Reversible prior to Wave 2 code execution by archiving this ADR; once
`apps/desktop`, `apps/mobile`, and `packages/MostaqlK.Maui.Shared` exist,
merging back into a single multi-targeted `.csproj` requires unifying
`MauiProgram.cs`, `AppShell.xaml`, and TFM conditions.
