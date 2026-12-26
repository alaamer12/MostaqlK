---
name: Mobile About & Onboarding
url: mobile://about
access: public
---

# Mobile About & Onboarding

Supporting mobile views (`AboutPage.xaml` ->
`Layouts/AboutPageMobileLayout.xaml` and `OnboardingPage.xaml` ->
`Layouts/OnboardingMobileLayout.xaml`) covering diagnostics (`about`), legal
sub-views (`terms` / `privacy`), and the 6-step mobile onboarding wizard.

**Status:** `canary`

## Inside

- App identity header (`<MobileVersion>` and `<channel tag>`) with
  `<diagnostic summary>`
- Sub-view links (`--default-page=about|terms|privacy`)
- 6-step mobile onboarding wizard (`--default-page=onboarding`) with
  `<centered action button>` and `<dynamic next/check icon>`
