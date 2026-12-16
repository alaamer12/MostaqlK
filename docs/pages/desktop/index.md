# Desktop Screens (`apps/maui` Windows)

> Every Windows desktop view under `apps/maui/Features/*/Views/`, independently tracked from Mobile.
> Prototype gallery: [`../../../design/surfaces/desktop/index.md`](../../../design/surfaces/desktop/index.md).

## Screen Inventory

| Screen | XAML Shell + Windows Layout | Status | Summary |
|---|---|---|---|
| [`projects.md`](projects.md) | `MainWindowPage` + `MainWindowWindowsLayout` | `shipped (main)` / `canary` (D41 + pills) | Source-morphed feed, 64px `SourceRail`, `PipelineRadar`, `FilterModal`, Today card, poll pill |
| [`project-details.md`](project-details.md) | `ProjectDetailsPage` + `ProjectDetailsWindowsLayout` | `shipped (main)` / `canary` | Decision strip, description + skills, gated executor & owner card, `SourceLinkButton` |
| [`settings.md`](settings.md) | `SettingsPanel` + `SettingsPanelWindowsLayout` | `shipped (main)` / `canary` | Two-band continuous settings (`النظام` + `المنصة` + contributed sections + `الإجراءات`) |
| [`settings-shapes.md`](settings-shapes.md) | `SettingsShapesPage` | `canary` | Parity shape gallery rendering every `SettingsShape` variant |
| [`profile.md`](profile.md) | `ProfilePage` + `ProfileWindowsLayout` | `canary` | Per-source user profile form, snapshot read-back cards, and canon completeness ring |
| [`bidders.md`](bidders.md) | *Planned Desktop View* | `planned` (design spec ready) | Project bidder batch table, 0–100 threat distribution, and `?profile=true` analysis |
| [`performer-profile.md`](performer-profile.md) | *Planned Desktop View* | `planned` (design spec ready) | Neutral rival dossier ("about him", never viewer-dependent) |
| [`onboarding.md`](onboarding.md) | `OnboardingPage` | `shipped (main)` / `canary` | 6-step letterbox onboarding + platform switches & shared interest chips |
| [`about.md`](about.md) | `AboutPage` + `AboutPageWindowsLayout` | `shipped (main)` / `canary` | Version, channel diagnostics, log folder link, and app info |
| [`notifications-flyout.md`](notifications-flyout.md) | `RecentNotificationsFlyout` | `shipped (main)` / `canary` | Tray/bell recent unread project flyout |
