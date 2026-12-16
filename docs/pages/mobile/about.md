# Mobile: About, Settings Alias & Onboarding (`about` / `settings`)

> Supporting mobile views: About diagnostics, Terms/Privacy sub-pages, and 6-step mobile onboarding (`OnboardingPage`).

- **About (`about.md`):** `AboutPage.xaml` -> `Layouts/AboutPageMobileLayout.xaml` (`--default-page=about|terms|privacy`, `canary`). Surfaces `MobileVersion` (`0.1.0.dev1`), channel tag, and diagnostic summary.
- **Settings (`settings`):** Hosted inside `SettingsPanelMobileLayout.xaml` under the `المزيد` tab (`more.md`).
- **Onboarding:** `OnboardingPage.xaml` -> `Layouts/OnboardingMobileLayout.xaml` (`--default-page=onboarding`, `canary`). 6-step mobile-sized wizard with centered action button and dynamic next/check icon.
