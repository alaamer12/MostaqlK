---
name: Mobile Dashboard
url: mobile://dashboard
access: public
---

# Mobile Dashboard

Mobile dashboard tab (`DashboardPage.xaml` ->
`Layouts/DashboardMobileLayout.xaml`) displaying pipeline metrics, active
source summaries, and recent alerts.

**Status:** `canary` · **Mockup:**
[`../../../design/surfaces/mobile/pages/home.html`](../../../design/surfaces/mobile/pages/home.html)

## Inside

- Top summary header with `<active source status and last sync indicator>`
- Metric cards (`<today's discovered projects>`, `<unread count>`,
  `<enrichment health>`)
- Recent alerts list (`<latest notified project cards>`) with tap-to-open
  `project-details`
