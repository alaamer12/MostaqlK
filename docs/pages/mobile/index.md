# Mobile Screens (`apps/maui` Android / iOS)

> Complete touch-screen inventory for the Mobile edition (`0.1.0.dev1` on `canary`), separate from Desktop (`desktop/`).
> Mobile playbook: [`../../steering/tech/mobile/mobile-parity-playbook.md`](../../steering/tech/mobile/mobile-parity-playbook.md) · Mockups: [`../../../design/surfaces/mobile/index.md`](../../../design/surfaces/mobile/index.md).

## Navigation Model

`_ShellDestinations.Mobile.cs` mounts a 4-tab RTL `TabBar`: **Dashboard (`الرئيسية`) · Projects (`المشاريع`) · Search (`البحث`) · More (`المزيد`)**, hiding `BottomNavigationView` automatically on pushed full-screen views.

## Screen Inventory

| Screen | XAML Shell + Mobile Layout | Status | Summary |
|---|---|---|---|
| [`dashboard.md`](dashboard.md) | Mobile `Dashboard` (`MainWindow` tab 1) | `canary` | `ScraperPowerButton`, 4-col `DashboardDailyStats`, `DashboardProjectCard`, `RecentScanRow` |
| [`projects.md`](projects.md) | `MainWindowPage` + `MainWindowMobileLayout` | `canary` | Touch card feed (`ProjectCardMobileLayout`), horizontal filter chips, swipe gestures |
| [`project-details.md`](project-details.md) | `ProjectDetailsPage` + `ProjectDetailsMobileLayout` | `canary` | 3-row sticky grid (nav bar / scrollable specs / sticky CTA + bookmark), TabBar hidden |
| [`search.md`](search.md) | Mobile `Search` (`SearchMobileLayout`) | `canary` | Sticky search bar, keyword chips, RTL right-slide filter drawer, sort/range bottom sheets |
| [`more.md`](more.md) | `SettingsPanel` + `SettingsPanelMobileLayout` | `canary` | Grouped accordion settings cards, platform switches, purge confirmation bottom sheet |
| [`profile.md`](profile.md) | `ProfilePage` + `ProfileMobileLayout` | `canary` | Mobile v4 user profile entry form & completeness gauge (parity baseline pending in `run_visual_parity_tests.py`) |
| [`settings.md`](settings.md) | Merged into [`more.md`](more.md) | `canary` | Hosted inside More accordion cards + `SettingsPanelMobileLayout` |
| [`about.md`](about.md) | `AboutPage` + `AboutPageMobileLayout` | `canary` | Mobile version (`MobileVersion`), build metadata, terms/privacy sub-routes |
