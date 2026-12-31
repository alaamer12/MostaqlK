# Mobile Engineering & Visual Parity Playbook (`Android / iOS MAUI`)

> Engineering architecture, Dual-Mode data delivery (`ADR-0024` v2.1), native OS
> notification/lifecycle contracts, and automated pixel-parity workflow for the
> Mobile edition (versions & channels:
> [`../../../releases.md`](../../../releases.md); host split:
> [`../../../decisions/desktop-mobile-host-split.md`](../../../decisions/desktop-mobile-host-split.md);
> cross-platform axes:
> [`../../../architecture/cross-platform-architecture.md`](../../../architecture/cross-platform-architecture.md)).
> Design mockups & 390×844 gallery:
> [`../../../../design/surfaces/mobile/index.md`](../../../../design/surfaces/mobile/index.md).

## 1. Mobile Navigation & Layout Architecture

- **`ShellDestinations` (`_ShellDestinations.Mobile.cs`):** Resolves a 4-tab
  RTL `TabBar` (`الرئيسية`, `المشاريع`, `البحث`, `المزيد`) bound to pre-baked
  raster icons (`PlatformSelect.For<Func<ImageSource>>()` using
  `ImageSource.FromFile` inside APK/IPA bundles).
- **Layout Barrels (`Features/*/Views/Layouts/*MobileLayout.xaml`):** Host
  pages (`MainWindowPage`, `ProjectDetailsPage`, `SettingsPanel`, `AboutPage`,
  `OnboardingPage`, `ProfilePage`, `ProjectCard`) inject touch layouts
  inheriting the host `BindingContext`.
- **Android Platform Mappers
  (`Platforms/Android/PlatformServiceRegistration.cs`):**
  - `RemoveNativeInputUnderlines()` clears Material
    `EditText`/`Editor`/`SearchBar` underlines so custom capsule styling
    renders cleanly.
  - `SetBottomNavVisibility(...)` hides `BottomNavigationView` when
    `Shell.TabBarIsVisible="False"` on pushed detail screens
    (`ProjectDetailsMobileLayout` uses a pinned `82,*,76` grid for sticky CTA
    bar).
- **Android WAF & Crypto Posture:** `AndroidWebViewTokenMint` (`ADR-0018`)
  handles `/u/` WAF bootstrap (unverified on physical hardware; degrades
  honestly to `waf_challenge`); `_SecretProtector.Mobile.cs` provides AES-GCM
  software protection (`IsHardwareBacked = false`).

## 2. Mobile Dual-Mode Architecture (`LocalStandalone` vs. `CloudPush`, `ADR-0024`)

Mobile separates **data-delivery mode** (`MobileSyncMode`) from **distribution
track** (`DistributionTrack`) and **OS background strategy**
(`MobileBackgroundMode`) as orthogonal axes (Single-Axis Filename Law: never
compound two axes in one filename, e.g., `PushAdapter.Android.cs`,
`DeviceHealthProbe.iOS.cs`):

| Mode (`MobileSyncMode`) | Scraping & Transport Envelope | Background Execution & Sync | Feature Flag / Availability |
| --- | --- | --- | --- |
| **`LocalStandalone`** (Direct on-device, zero cloud dependency) | `SurfaceFlowEnvelope.MobileLocalStandalone`: `MaxGlobalInFlightIo = 2` (`1..4`), `AllowedTransportTiers = Requests + Auto` backed strictly by native OS TLS handlers (`AndroidMessageHandler` / `NSUrlSessionHandler`, pooled via `HandlerBackedCffiHttpEngine` — zero `Loxifi` binary, zero per-request `new HttpClient`). | Android Sideload: `PollForegroundService` (`specialUse`) with ongoing silent notification. Android Store: `PollJobService` (`JobScheduler`, 15m floor). iOS: `BGAppRefreshTask` + `BGProcessingTask`. `apps/mobile/Services/Background/BoundedBackgroundCycle.cs` fans out enabled source discovery concurrently via `Task.WhenAll` inside the 45s Android / 20s iOS budget (warm-process safe: `WorkerPool.StopAsync` never closes `_discoveryQueue`). | Default (`SettingsKeys.MobileSyncMode = LocalStandalone`). |
| **`CloudPush`** (24/7 WhatsApp-style cloud delivery) | `SurfaceFlowEnvelope.MobileCloudPush`: **`0 RPM` local scraping** (`AllowedTransportTiers = None`); Delta Sync `MaxGlobalInFlightIo = 2` (`1..2`) over Platform API v1 (`GET /api/v1/projects?after=<cursor>`) using `InternalApiHttpClientBuilder.AddMostaqlKInternalApiPipeline` (bounded RFC 9111 `ETag`/`304` + Polly v8 resilience, strictly isolated from scraping). | `apps/admin` scrapes 24/7 via `FlowExecutionKernel` and dispatches push wakes over **FCM HTTP v1** / **APNs HTTP/2**. Mobile wakes, pulls keyset delta, commits via `SqliteWriteBarrier`, and posts native notifications when backgrounded or off-screen. Completely bypasses Android 6h FGS limits, Doze throttling, and iOS 30s background caps. | Gated by `rel.mobile.cloud_push_mode.enabled` (safe default `false` until cloud credentials are provisioned). |

### Seamless Mode Switching (`IMobileSyncModeCoordinator`) & Non-Silent Fallback

- Publishes `MobileSyncModeChanged(Previous, Next, ChangedAtUtc)` on
  `IAuthorityBus`:
  - **`LocalStandalone → CloudPush`:** Stops `PollForegroundService` /
    `PollJobService` / `BGAppRefreshTask` local polling, switches envelope to
    `MobileCloudPush` (`0 RPM` local scraping), registers device push token,
    and runs initial Platform API v1 keyset delta sync.
  - **`CloudPush → LocalStandalone`:** Enqueues `revoke_push_token`
    (`DELETE /api/v1/devices/push-token`) into `mobile_offline_outbox`
    (executing immediately when online), cancels delivered notifications on
    account switch, restores `MobileLocalStandalone` (`Requests + Auto`), and
    calls `IMobileBackgroundPollController.EnsureSynced()`.
- **Non-Silent Cloud-Unreachable Rule:** If `CloudPush` cannot reach
  `apps/admin`, keep cached SQLite projects visible and show a calm inline
  Arabic status banner with an explicit user-tapped temporary local scan
  action. **Never** silently fall back to local scraping or drain battery
  without explicit user consent.

## 3. `DistributionTrack=sideload|store` (`G2` Play Compliance) & 4 OS Layers × `G1`–`G4` Gates

Android builds pass `-p:DistributionTrack=sideload` (default for direct APK) or
`-p:DistributionTrack=store` (Google Play). On `store` builds, MSBuild selects
`Platforms/Android/AndroidManifest.Store.xml` to strip Play-prohibited
declarations (`FOREGROUND_SERVICE_SPECIAL_USE`, `specialUse` service
`PollForegroundService`, and `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`), enforced
by the blocking `mobile/store-manifest-compliance` CI gate. If any short
foreground `dataSync` transfer runs on Android 15+, the service tracks the
cumulative 6-hour/24h quota and implements `OnTimeout(int startId, int fgsType)`
to checkpoint state via `SqliteWriteBarrier`, emit `FLW-009`, and call
`StopSelf()` within seconds.

| Mobile Surface | OS Layer | `G1` OS Runtime Hard Limit | `G2` Play / App Store Policy | `G3` OEM Battery Killers | `G4` Privacy / Redaction |
| --- | --- | --- | --- | --- | --- |
| **Ongoing Silent Monitoring Bar** (`LocalStandalone` Sideload) | `L3` FGS + `L1` `monitoring_status` (`IMPORTANCE_LOW`) | Android 12+ background FGS start restriction; Android 15 `dataSync` 6h/24h cap (avoided on sideload `specialUse`). | **Rejected on Play Store** — strictly `-p:DistributionTrack=sideload`. | Xiaomi/Samsung/Huawei/Oppo kill FGS → contextual battery-exemption & OEM guide (never requested on cold launch). | Zero sensitive project body on ongoing notification. |
| **Periodic Local Poll** (`LocalStandalone` Store) | `L3` `JobScheduler` / `WorkManager` (Android), `BGAppRefreshTask` + `BGProcessingTask` (iOS) | Android 15m hard minimum + Doze; iOS `~30s` `BGAppRefreshTask` (`20s` sub-budget) via `dasd`. | **Compliant** on Play & App Store. | Standby Buckets defer infrequent apps → honest UI notice. | TLS only; native OS handlers. |
| **New Project Alerts & Critical Matches** (Both Modes) | `L1` `NotificationManager` / `UNUserNotificationCenter` | `POST_NOTIFICATIONS` (API 33+ two-denial trap); `FLAG_IMMUTABLE`; zero Trampolines (API 31+); immutable channels (API 26+). | Compliant. | High-priority FCM wake delivers reliably through Doze. | Lock-screen safe; zero cookies/tokens. |
| **24/7 Push Wake + Delta Sync** (`CloudPush`) | `L3` FCM HTTP v1 / APNs HTTP/2 + `L4` SQLite cache/outbox | FCM 4 KB max, `data`-only trap; APNs `apns-push-type` (`alert` prio `10`, `background` prio `5`), `UNNotificationServiceExtension` 30s / 24 MB. | Compliant on Play & App Store. | Bypassed via OS push channels. | Redacted `DevicePushToken` (`[REDACTED]`); unique server owner rebind; atomic logout purge. |
| **Feed, Status Pill & Settings** | `L4` In-App MAUI UI | `< 1 MB` Android Binder `Bundle` cap; `< 400ms` frame-0 cache. | Compliant. | Respects `PowerSaveMode` / `LowPowerMode` / thermal state. | Redacted telemetry only. |

## 4. Native Notifications, 3 Android Channels & Push Wire Contracts

### Partitioned Immutable Android Channels (Day-1)

All three channels are grouped under a `NotificationChannelGroup`
(`ChannelIdentity.AppName` separating `Stable` and `Canary`), with **all**
user-facing strings resolved through `Core/Languages/` (zero inline Arabic
literals in `AndroidNotificationChannels.cs` or `PollForegroundService.cs`,
enforced by `mobile/no-inline-notification-arabic`; see
[`../../../architecture/display-architecture.md`](../../../architecture/display-architecture.md)):

1. **`projects_critical`** (`IMPORTANCE_HIGH`) — instant high-priority
   saved-query matches.
2. **`projects_updates`** (`IMPORTANCE_DEFAULT`) — general new project alerts.
3. **`monitoring_status`** (`IMPORTANCE_LOW`) — silent `LocalStandalone`
   ongoing monitoring bar with explicit Stop action (`ActionStopPoll`).

### Notification Delivery & Push Red-Line Contracts

- **FCM HTTP v1 (Android):** OAuth 2.0 short-lived Service Account token (no
  legacy server keys), max 4 KB payload, `android.collapse_key = sourceId`,
  finite `ttl` (e.g., `1800s`), and **`data`-only payloads** (avoiding the
  `notification` payload trap) so localization, `BigTextStyle`, group-summary
  stacking, and `PushEventId` deduplication execute in `onMessageReceived`.
  Use `priority: "high"` strictly for pushes that display a visible alert.
- **APNs HTTP/2 (iOS):** Token-based `.p8` JWT auth; `Platforms/iOS/Info.plist`
  declares `remote-notification` in `UIBackgroundModes` plus `BGProcessingTask`
  identifiers; mandatory `apns-push-type` (`alert` with `apns-priority: 10` for
  visible matches; `background` with `content-available: 1` and mandatory
  `apns-priority: 5` for silent delta wakes), `apns-collapse-id = sourceId`,
  `apns-expiration`, and `UNNotificationServiceExtension` capped at 30s / 24 MB.
- **Push Token State Machine & Seam (`FLW-W05`):** Vendor push SDKs are
  confined strictly to `PushAdapter.{Android,iOS}.cs` (enforced by
  `mobile/push-sdk-import-wall`). `DevicePushToken` is stored exclusively in
  Android Keystore / iOS Keychain (`ISecretProtector`), redacted in
  `ToString()` (`"[REDACTED]"`), bound uniquely to `current_user_id` on login,
  pruned immediately on FCM `UNREGISTERED` / APNs `410 Gone`, and revoked
  atomically on logout (with `mobile_offline_outbox` fallback + badge reset
  `0` + notification clear).
- **3-Layer Permission Preflight & Two-Denial Trap:** Verify
  `POST_NOTIFICATIONS` (API 33+) **AND** `manager.AreNotificationsEnabled()`
  **AND** `channel.Importance != NotificationImportance.None` **AND**
  `!group.IsBlocked`. Prime contextually post-onboarding (never on cold launch);
  after 2 denials, offer an `ACTION_APP_NOTIFICATION_SETTINGS` action and
  re-check on `OnResume`.
- **Zero Trampolines, Deterministic IDs, Grouping & Deduplication:** Launch
  `MainActivity` directly via `PendingIntent.GetActivity(..., FLAG_IMMUTABLE)`
  wrapped in `TaskStackBuilder` synthetic parent back-stack; derive
  deterministic persistent `notificationId`/`requestCode` from
  `(sourceId, projectExternalId)` (retiring volatile `_nextId = 1000` on both
  Android and iOS); post companion `SetGroupSummary(true)` per source group;
  deduplicate at-least-once deliveries against `mobile_seen_push_events`
  (rolling 500-row cap); suppress redundant banners in foreground active
  context (`WillPresentNotification` + scroll anchoring without yanking
  scrolled-up readers); reconcile badges authoritatively (`SetBadgeCount(0)` on
  iOS 16+).

## 5. Offline Resilience, `<400ms` Frame-0 Cache, `<1 MB` Binder & Loop B Health Probing

- **Frame-0 Cached Reads (`<400ms` TTI):** `Tier 0` initialization hydrates the
  visible tab from local SQLite before splash dismissal; `Tier 1` defers
  push-token registration, remote feature flags, and delta sync strictly
  post-first-paint. Failed pull-to-refresh retains existing populated rows and
  displays a calm inline banner.
- **Durable Offline Outbox (`mobile_offline_outbox`):** User mutations
  (`bookmark`, `mark_read`, `prefs_sync`, `revoke_push_token`) enqueue
  atomically via `SqliteWriteBarrier` with UUIDv7 `idempotency_key` (`pending`
  → `in_flight` → `dead_letter`) and replay idempotently on reconnect with
  `Idempotency-Key`.
- **Connectivity & Captive Portal Detection:** Observe
  `ConnectivityManager.NetworkCallback` (`NET_CAPABILITY_VALIDATED`) on Android
  and `NWPathMonitor` on iOS to detect captive portals cleanly without burning
  retry budgets.
- **Android `< 1 MB` Binder State Restoration:** Persist only compact route
  IDs, active `SourceId`, and scroll index (`< 4 KB`) in `Bundle` — never
  serialize project lists or HTML payloads (prevents
  `TransactionTooLargeException`).
- **Thermal / Battery / Metered Loop B Probing (`MobileDeviceHealthProbe`):**
  `Platforms/{Android,iOS}/DeviceHealthProbe.{Android,iOS}.cs` feeds Loop B of
  `FlowExecutionKernel` using RAM (`onTrimMemory` / `didReceiveMemoryWarning`),
  `PowerManager.IsPowerSaveMode` / `ProcessInfo.IsLowPowerModeEnabled`,
  `PowerManager.CurrentThermalStatus` / `ProcessInfo.ThermalState`, and
  `ConnectivityManager.IsActiveNetworkMetered`. `Soft` pressure cuts
  `FloatingCredits` to `50%`, clamps concurrency to `1`, and freezes `Cold`
  work; `Hard` pressure (`Severe`/`Critical` thermal or `RunningCritical` RAM)
  halts new dispatches, drains in-flight work, flushes `SqliteWriteBarrier`,
  and schedules a deterministic `5s` recovery probe.
- **Honest iOS Parity:** iOS runs `StoreCompliant` only (`BGAppRefreshTask` 20s
  inner budget inside ~30s `dasd` wall + `BGProcessingTask` for charging/idle
  catch-up). `MobileBackgroundCapabilities` reports honest OS truth
  (`SupportsPersistentService = false`, `SupportsBatteryExemption = false`,
  `SupportsModeSwitching = false`) — zero fake persistent-service toggles.

## 6. Intent Extra & Debug Launch Flags (`StartupArguments`)

Android `adb shell am start` intent extras (`-e <key> <val>`) project
identically to desktop `--key=value` CLI flags via
`_StartupArguments.Mobile.cs`:

- `--default-page=<dashboard|projects|search|more|project-details|onboarding|profile|about|terms|privacy>`
- `--theme=<light|dark>` · `--design-data=1` · `--project-id=<id>`
- Deep-state flags: `--more-opened`, `--more-closed`,
  `--more-bottomsheet-visible`, `--search-keyword-chosen`,
  `--search-manual-input`, `--search-sort-sheet`, `--search-drawer`,
  `--search-drawer-sheet`, `--search-no-results`.

## 7. Automated Visual Parity Pipeline (`apps/desktop/tools/`)

- **Baseline Capture:** Playwright renders mobile mockups under
  [`../../../../design/surfaces/mobile/pages/`](../../../../design/surfaces/mobile/pages/)
  at `360×735` (`device_scale_factor = 3.0` -> `1080×2206 px`).
- **Device Capture & Crop:** `run_visual_parity_tests.py` runs
  `adb exec-out screencap -p` and crops OS status/nav chrome
  `(0, 64, 1080, 2270)` to match the exact `1080×2206` canvas.
- **Scoring (`compare_images.py` / `image_similarity.py`):** Evaluates 11×11
  Gaussian SSIM, 4×4 regional grids (`270×551` cells), CIELAB K-means palette
  similarity (`>= 0.997`), and diff heatmaps.
- **Unicode Emoji Guard:** `find_unicode_icons.py` enforces zero raw Unicode
  emojis across XAML/C#; `manage_icons.py` generates pre-tinted vector/raster
  icon variants.
