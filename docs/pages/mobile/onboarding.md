---
name: Mobile Onboarding
url: mobile://onboarding
access: public
---

# Mobile Onboarding

First-run 6-step onboarding wizard (`WelcomePage.xaml`, shown by `AppShell`
only while `OnboardingStateService.IsCompleted` is false; completion navigates
to `//MainWindowPage`). Shares the desktop flow's `OnboardingViewModel` —
platform enablement switches, shared interest chips, and the same
step-transition choreography — adapted to a full-bleed touch layout.

**Status:** `canary`

## Inside

- Step progress dots and directional slide/fade transitions (honouring
  `MotionPreferences.IsReducedMotionRequested`)
- Steps 1–4 introducing
  `<monitoring, notifications, local archive, and smart search>`
- Step 5 configuring `<multi-source switches>` (`PlatformEnablement` with
  last-enabled lock) and `<shared interest chips>` (`SharedFilterVocabulary` ->
  `OnboardingQueryComposer`)
- Step 6 completion trigger (`<start monitoring button>`) or top-corner
  `<skip>` that completes with current selections
