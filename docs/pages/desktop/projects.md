---
name: Desktop Projects Feed
url: desktop://projects
access: public
---

# Desktop Projects Feed

Main Desktop feed (`MainWindowPage.xaml` ->
`Layouts/MainWindowWindowsLayout.xaml`) displaying live multi-source projects
with status-driven chrome and source rail.

**Status:** `shipped (main)` / `canary` · **Mockup:**
[`../../../design/surfaces/desktop/pages/projects.html`](../../../design/surfaces/desktop/pages/projects.html)

## Inside

- Header bar with `<app brand and connection status>`,
  `<manual refresh action>`, and `<recent notifications trigger>`
- Left source rail with `<active platform switcher>` (`RailAvatar`,
  `CompletenessRing`) and `<bottom settings / about links>`
- Filter bar with `<search input>`, `<source/skill/budget filter chips>`, and
  `<sort selector>`
- Scrollable feed list of `<project cards>` (`title`,
  `<enrichment status badge>`, `<budget/duration/proposals strip>`,
  `<skill chips>`, `<unread indicator>`)
- Empty, offline, and error states with `<retry / settings action>`
