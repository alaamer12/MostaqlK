---
name: Desktop About
url: desktop://about
access: public
---

# Desktop About

App identity, version, channel diagnostics, and data-folder reveal screen
(`AboutPage.xaml` -> `Layouts/AboutPageWindowsLayout.xaml`).

**Status:** `shipped (main)` / `canary` · **Mockup:**
[`../../../design/surfaces/desktop/pages/about.html`](../../../design/surfaces/desktop/pages/about.html)

## Inside

- App identity header (`<ApplicationDisplayVersion>` and
  `<Stable / Canary channel badge>`)
- Diagnostics block (`<current schema DB path>` `mostaqlk.sv{N}.db` and
  `<source attribution>`)
- Action button (`<open log / data directory>` via `IFileRevealService`)
