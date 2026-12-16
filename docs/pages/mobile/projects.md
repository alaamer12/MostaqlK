# Mobile: Projects Feed (`projects`)

> Streamlined touch project feed (`المشاريع`) with `ProjectCardMobileLayout`, horizontal chips, and swipe actions.
> Visual mockups: [`projects.html`](../../../design/surfaces/mobile/pages/projects.html) · [`app.html`](../../../design/surfaces/mobile/pages/app.html).

- **Host & Layout:** `MainWindowPage.xaml` -> `Layouts/MainWindowMobileLayout.xaml` · `ProjectCardMobileLayout.xaml`
- **Route / Flag:** `--default-page=projects` · **Status:** `canary`
- **Behavior:** Vertical card hierarchy (title, status pill, excerpt, wrapped skill chips, proposals/time/budget footer); reads immutable snapshots from `SourceFeedStore`. Multi-source mobile rail morphing remains `deferred` pending dedicated mobile multi-source UX approval (per `v3/backend-ui-contract` §10).
