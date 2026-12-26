---
name: Desktop Onboarding
url: desktop://onboarding
access: public
---

# Desktop Onboarding

First-run 6-step fixed dark-navy letterbox onboarding wizard
(`OnboardingPage.xaml`, bypassed in tests via `--skip-onboarding`).

**Status:** `shipped (main)` / `canary` · **Mockup:**
[`../../../design/surfaces/desktop/pages/onboarding.html`](../../../design/surfaces/desktop/pages/onboarding.html)

## Inside

- Step progress indicator (`<6-step wizard stepper>`)
- Steps 1–4 introducing `<monitoring, radar, enrichment, and desktop alerts>`
- Step 5 configuring `<multi-source switches>` (`PlatformEnablement`) and
  `<shared interest chips>` (`SharedFilterVocabulary` ->
  `OnboardingQueryComposer`)
- Step 6 completion trigger (`<start monitoring button>`)
