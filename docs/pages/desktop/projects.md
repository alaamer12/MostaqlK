# Desktop: Projects Feed (`projects`)

> Primary Windows workspace: continuous source-morphed project feed, `SourceRail`, `PipelineRadar`, `TodayStatCard`, search/filters, and footer controls.
> Mockup: [`../../../design/surfaces/desktop/pages/projects.html`](../../../design/surfaces/desktop/pages/projects.html).

- **Host & Layout:** `apps/maui/Features/Projects/Views/MainWindowPage.xaml` -> `Layouts/MainWindowWindowsLayout.xaml`
- **Channel Status:** Core multi-source feed `shipped (main)` / `canary`; D41 reversed chrome (`rail` physical-right col 0, `pipeline` physical-left col 3) & `SourceFeedStore` in `canary`; score pills `planned` (awaiting ADR-0019 weights).
- **Capabilities & States:**
  - Feeds read strictly from `SourceFeedStore` (`Provisional` 5-row skeleton, `Confirmed`, `Stale` dim, `Broken` + retry).
  - Unread rows carry 4px inline-start brand bar, 6% brand wash, and `NewRibbonBadge`.
  - Header shows active source cadence caption (`SourceCadence.ClampPollInterval`), centered title, and chrome-sheen `TodayStatCard`.
  - Toolbar has full-width FTS5 search (`MaxSearchResults = 50`) + `FilterModal` trigger (`HasFilterFacets`).
  - Footer shows tracked count, unread count, "تحديد الكل كمقروء", active query edit link, last scan timestamp, and active-source poll pause/resume pill.
