# Desktop: Onboarding, About & Notifications Flyout

> Supporting Desktop screens: first-run onboarding wizard, app about/diagnostics page, and notifications flyout.

## 1. Onboarding (`onboarding`)
- **Host:** `apps/maui/Features/Onboarding/Views/OnboardingPage.xaml` · **Status:** `shipped (main)` / `canary`.
- **Mockup:** [`../../../design/surfaces/desktop/pages/onboarding.html`](../../../design/surfaces/desktop/pages/onboarding.html).
- **Behavior:** 6-step fixed dark-navy letterbox onboarding (`--skip-onboarding` bypasses in tests). Step 5 configures multi-source switches (`PlatformEnablement`) and shared interest chips (`SharedFilterVocabulary` -> `OnboardingQueryComposer`).

## 2. About (`about`)
- **Host:** `apps/maui/Features/Projects/Views/AboutPage.xaml` -> `Layouts/AboutPageWindowsLayout.xaml` · **Status:** `shipped (main)` / `canary`.
- **Mockup:** [`../../../design/surfaces/desktop/pages/about.html`](../../../design/surfaces/desktop/pages/about.html).
- **Behavior:** Displays current Desktop version (`DesktopVersion`), build channel (`Stable`/`Canary`), quick access to channel data/log folder (`FileRevealService`), and source attribution.

## 3. Recent Notifications Flyout (`notifications-flyout`)
- **Host:** `apps/maui/Features/Notifications/Views/RecentNotificationsFlyout.xaml` · **Status:** `shipped (main)` / `canary`.
- **Behavior:** Driven by `NotificationCenterViewModel`; filters dynamically to `GlobalAppStatusService.Active` source and opens `ProjectDetails` in the toast's source identity.
