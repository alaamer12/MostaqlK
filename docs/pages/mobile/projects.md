---
name: Mobile Projects Feed
url: mobile://projects
access: public
---

Streamlined touch project feed (`MainWindowPage.xaml` -> `Layouts/MainWindowMobileLayout.xaml`, `ProjectCardMobileLayout.xaml`) reading immutable snapshots from `SourceFeedStore`.

**Status:** `canary` · **Mockup:** [`../../../design/surfaces/mobile/pages/projects.html`](../../../design/surfaces/mobile/pages/projects.html) · [`../../../design/surfaces/mobile/pages/app.html`](../../../design/surfaces/mobile/pages/app.html)

## Inside

- Header search bar (source-adaptive `SearchPlaceholder`) with `<filters button>` (`HasFilterFacets`-gated), `<polling toggle>`, `<notifications bell>`
- Vertical card list at desktop band parity (`<title + enrichment badge>`, `<2-line excerpt>`, `<wrapped skill chips>`, `<owner band: initials avatar, name, meta, publish time>`, `<facts strip: budget / delivery / proposals / state>`, `<unread wash + dot + "جديد" ribbon>`, lifecycle variants: provisional skeleton, broken retry row, stale dim)
- Tap-to-open `project-details`; unread→read flip fades the wash and dot over 260ms
- Footer: `<tracked / unread counts>`, `<mark all read>`, `<active query>` (`ActiveQueryText`) + `<تعديل>` shortcut opening the typed-facet `FilterModal`
