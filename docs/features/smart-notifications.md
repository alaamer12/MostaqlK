# Smart Notifications & Grouping

> Desktop toast delivery, per-source batch grouping, branded imagery, and morph-first deep-link activation.
> Runtime owners: `NotificationGrouper` (`runtime/MostaqlK.Runtime/Services/`) and `NotificationDispatcher` / `WindowsToastSender` (`packages/MostaqlK.Maui.Shared/Services/` + `apps/desktop/Infrastructure/Notifications/`).

## 1. Delivery & Grouping Rules

- **Channel Toggle & Mute:** `settings_enable_source_notifications` silences a specific source's toasts via `NotificationMute` without suppressing its feed unread count, badge, or tray totals.
- **Grouping (`NotificationGrouper`):** Enabled by default (`settings_notification_grouping_enabled = true`) with three trigger modes:
  - `EndOfMinute`: Flushes at the end of the current clock minute.
  - `AfterMinutes`: Rolling window of `N` minutes (`settings_grouping_threshold`).
  - `AfterCount`: Flushes immediately upon reaching `N` items.
- **Single-Item Fallback:** A batch flushing with exactly 1 pending project always emits an individual detailed toast rather than a `"1 new project"` grouped summary.
- **Per-Source Batch Isolation:** Grouped batches strictly hold projects from one `SourceId`, so `NotificationCopy.GroupedHeader(source, count)` names that single platform.

## 2. Branding & Deep-Link Safety

- Every individual and grouped toast stamps `sourceId` (and `filter=unread` for grouped toasts) and resolves source-branded imagery via `ToastBrandingResolver` (`banner_*.png`).
- **Morph-First Activation:** Clicking a toast runs `SourceMorph.Apply(...)` to switch theme/palette/projection to the toast's `sourceId` before navigating to `ProjectDetails` (or unread feed). Toast payloads missing a valid `sourceId` are ignored and logged (`Ignored-MissingSourceId`) rather than opening a colliding project ID on the default source.
