# Desktop: Recent Notifications Flyout (`notifications-flyout`)

> System-tray and rail-bell recent unread notifications overlay (`NotificationCenterViewModel`).

- **Host:** `apps/maui/Features/Notifications/Views/RecentNotificationsFlyout.xaml`
- **Channel Status:** `shipped (main)` / `canary`
- **Behavior:** Lists recent unread discoveries scoped to the active source (`GlobalAppStatusService.Active`), displays source badges and timestamps, and triggers `SourceMorph.Apply` -> `AppRoutes.ProjectDetails(source, projectId)` on selection.
