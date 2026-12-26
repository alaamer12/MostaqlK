# Smart Notifications & Grouping

> Desktop toast delivery, per-source batch grouping, branded imagery, and
> morph-first deep-link activation.
> Runtime owners: `NotificationGrouper` (`runtime/MostaqlK.Runtime/Services/`)
> and `NotificationDispatcher` / `WindowsToastSender`
> (`packages/MostaqlK.Maui.Shared/Services/` +
> `apps/desktop/Infrastructure/Notifications/`).

## 1. Delivery & Grouping Rules

- **Channel Toggle & Mute:** `settings_enable_source_notifications` silences a
  specific source's toasts via `NotificationMute` without suppressing its feed
  unread count, badge, or tray totals.
- **Grouping (`NotificationGrouper`):** Enabled by default
  (`settings_notification_grouping_enabled = true`) with three trigger modes:
  - `EndOfMinute`: Flushes at the end of the current clock minute.
  - `AfterMinutes`: Rolling window of `N` minutes
    (`settings_grouping_threshold`).
  - `AfterCount`: Flushes immediately upon reaching `N` items.
- **Single-Item Fallback:** A batch flushing with exactly 1 pending project
  always emits an individual detailed toast rather than a `"1 new project"`
  grouped summary.
- **Per-Source Batch Isolation:** Grouped batches strictly hold projects from
  one `SourceId`, so `NotificationCopy.GroupedHeader(source, count)` names that
  single platform.

## 2. Branding & Deep-Link Safety

- Every individual and grouped toast stamps `sourceId` (and `filter=unread` for
  grouped toasts) and resolves source-branded imagery via
  `ToastBrandingResolver` (`banner_*.png`).
- **Morph-First Activation:** Clicking a toast runs `SourceMorph.Apply(...)` to
  switch theme/palette/projection to the toast's `sourceId` before navigating
  to `ProjectDetails` (or unread feed). Toast payloads missing a valid
  `sourceId` are ignored and logged (`Ignored-MissingSourceId`) rather than
  opening a colliding project ID on the default source.

## 3. Mobile Background Polling & Distribution Strategy (Standalone Local DB)

Mobile (`apps/mobile`) is completely independent from Desktop and owns its own
local SQLite database. Continuous 1-minute background scraping cannot run
unconditionally on modern Android or iOS due to hard OS quotas (`G1`) and store
policies (`G2`). Delivery strategy therefore splits cleanly by **distribution
channel**:

> **Channel Separation Rule:** A persistent foreground-service ("sticky")
> notification does **not** block new project alerts. It runs on a separate
> silent, low-importance channel (`NotificationImportance.Low`), while new
> project alerts publish on a distinct `Default`/`High` importance channel with
> sound and heads-up display.

### Strategy Matrix

| Track                                       | Android Mechanism                                                                                                                                  | iOS Mechanism                                                                          | Enforcement Gate                                                      | Real-Time (~1 min) Alerts?     |
| ------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------- | --------------------------------------------------------------------- | ------------------------------ |
| **Sideloaded Personal APK**                 | Typed Foreground Service **`specialUse`** (no OS 6h time cap, unlike `dataSync`) + explicit `Stop` action + `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS` | `BGAppRefreshTask` only (~30s, system-scheduled)                                       | `G2` (blocked on Play without strict proof; open locally on sideload) | **Yes on Android**; No on iOS  |
| **Store Release — Local Only (No Server)**  | **`WorkManager`** (`PeriodicWorkRequest`, 15-min minimum floor, deferred by Doze)                                                                  | `BGAppRefreshTask` (~30s, halts on swipe-away or Low Power Mode)                       | `G1` (OS floor)                                                       | **No** (periodic, OS-governed) |
| **Store Release — Real-Time (Recommended)** | Off-device watcher → **FCM HTTP v1** push wake                                                                                                     | Off-device watcher → **APNs HTTP/2** push wake (requires paid Apple Developer account) | Standard push contract (no polling cap)                               | **Yes on both Android & iOS**  |

### Track A — Sideloaded Personal Android APK

1. **Replace `dataSync` with `specialUse` FGS** (declaring
   `PROPERTY_SPECIAL_USE_FGS_SUBTYPE`) so Android 15+'s 6-hour / 24-hour
   `dataSync` cap (`G1`) never terminates monitoring. (If `dataSync` remains
   used for any build, `OnTimeout()` must call `StopSelf()` immediately.)
2. **Two Separate Notification Channels:**
   - **Monitoring Service Channel** (`NotificationImportance.Low`, silent,
     ongoing): states monitoring is active and provides a direct **Stop**
     action button via `PendingIntent` (`FLAG_IMMUTABLE`).
   - **New Projects Alert Channel** (`NotificationImportance.Default`/`High`,
     sound/banner enabled): delivers individual and grouped project alerts
     independently of the ongoing service card, with unique `PendingIntent`
     `requestCode` per notification ID.
3. **Battery Optimization Exemption & OEM Resilience:** Prompt contextually
   (never on cold launch) for `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS` and
   surface troubleshooting links for aggressive OEM battery daemons (Xiaomi
   `PowerKeeper`, Samsung `Sleeping` / `Deep Sleeping Apps`, OPPO/Realme
   `Athena`).
4. **Foreground Fast Loop:** Keep the in-process polling loop active while the
   user is actively viewing the app; allow toggling persistent background
   monitoring on/off from Settings.

### Track B — Google Play & iOS App Store Releases

1. **No-Server Baseline (`WorkManager` + `BGAppRefreshTask`):**
   - Android uses `WorkManager` with a 15-minute minimum interval
     (`PeriodicWorkRequest`).
   - iOS uses `BGAppRefreshTask` (rescheduled on each wake and
     `DidEnterBackground`).
   - UI copy must honestly inform the user that background checks are
     OS-scheduled and delayed (not every minute).
2. **Real-Time Architecture (External Watcher + Push):**
   - Keep **user state strictly local** on each phone (SQLite database,
     read/unread state, settings, saved filters, cookies, full details).
   - Run a lightweight **off-device watcher** solely to monitor public listing
     feeds and send compact **FCM HTTP v1** (Android) / **APNs HTTP/2** (iOS)
     push notifications when a new project appears.
   - Receiving the push alerts the user immediately with near-zero battery
     drain and bypasses Doze, Android Standby Buckets, FGS timeouts, and OEM
     task killers across both OSes.

### Implemented Dual-Track Owners (`apps/mobile`)

- **Contract & Mode Selector:**
  `apps/mobile/Services/Background/MobileBackgroundContracts.cs`
  (`MobileBackgroundMode`, `IMobileBackgroundPollController`,
  `IPushWakeHandler`,
  `MobileBackgroundDefaults.DefaultAndroidMode = SideloadPersistent`).
- **Track A — Active Default (`SideloadPersistent`, Android):**
  `PollForegroundService.cs` (`specialUse` FGS, silent `Low` channel +
  `"إيقاف"` Stop action), `AndroidManifest.xml`
  (`FOREGROUND_SERVICE_SPECIAL_USE`, `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`,
  `PROPERTY_SPECIAL_USE_FGS_SUBTYPE`), and `AndroidBackgroundPollController.cs`
  (exposes `IsBatteryOptimizationIgnored` and contextual
  `RequestBatteryOptimizationExemptionAsync()`).
- **Track B — Store-Compliant (`StoreCompliant`):** `PollJobService.cs`
  (Android `JobScheduler` 15-min periodic floor, zero extra NuGet deps),
  `BgAppRefresh.cs` + `IosBackgroundPollController.cs` (iOS
  `BGAppRefreshTask`), and the `IPushWakeHandler` seam for future off-device
  FCM/APNs real-time pushes.

### Verification & Red-Line Rules

- Never run unbounded `dataSync` FGS loops (6h/24h Android 15 hard cap) or
  expect `WorkManager` below 15 minutes.
- Never request `POST_NOTIFICATIONS` or battery-exemption dialogs on cold
  launch; prime contextually in Settings or after onboarding.
- Always use `PendingIntentFlags.Immutable` and a unique `requestCode` per
  notification (never hardcoded `0`).
