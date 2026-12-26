---
name: Mobile User Profile
url: mobile://profile
access: public
---

# Mobile User Profile

Mobile touch form (`ProfilePage.xaml` -> `Layouts/ProfileMobileLayout.xaml`)
for v4 user profile entry, manual fallback fields, and completeness progress.

**Status:** `canary` · **Mockup:**
[`../../../design/surfaces/mobile/pages/profile.html`](../../../design/surfaces/mobile/pages/profile.html)

## Inside

- Completeness progress header (`<completeness gauge>`)
- Touch form fields (`<bio, skills, interests, usual_speed_days>`)
- Save / refresh trigger (`<persist profile snapshot>`)
