---
name: Mobile Projects Feed
url: mobile://projects
access: public
---

Streamlined touch project feed (`MainWindowPage.xaml` -> `Layouts/MainWindowMobileLayout.xaml`, `ProjectCardMobileLayout.xaml`) reading immutable snapshots from `SourceFeedStore`.

**Status:** `canary` · **Mockup:** [`../../../design/surfaces/mobile/pages/projects.html`](../../../design/surfaces/mobile/pages/projects.html) · [`../../../design/surfaces/mobile/pages/app.html`](../../../design/surfaces/mobile/pages/app.html)

## Inside

- Header with `<feed title>` (`المشاريع`) and `<horizontal filter chips>`
- Vertical card list (`<title>`, `<status pill>`, `<excerpt>`, `<wrapped skill chips>`, `<proposals / time / budget footer>`)
- Swipe actions (`<mark read>`, `<bookmark>`) and tap-to-open `project-details`
