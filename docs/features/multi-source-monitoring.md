# Multi-Source Monitoring & Source Morphing

> Product & UI contract for monitoring multiple Arabic freelance marketplaces
> (`Mostaql` + `Nafezly`) as distinct visual and data identities.
> Backend contract:
> [`../steering/tech/shared/backend-ui-contract.md`](../steering/tech/shared/backend-ui-contract.md)
> · Visual design:
> [`../../design/surfaces/desktop/index.md`](../../design/surfaces/desktop/index.md).

## 1. Core Concept

Each monitored marketplace is a full identity rather than a filter tab:

- **No unified feed (`D1`):** Clicking a source tile in `SourceRail` morphs
  brand palette, cadence caption, feed rows, active query/filters, pipeline
  radar, and Settings platform section into that platform.
- **Developer-defined modules (`D2`):** Users enable/disable sources in
  Settings (`PlatformEnablement`, keeping >= 1 active), never add/remove
  arbitrary sites in UI.
- **Two-axis design tokens:** `data-source` (`mostaql` `#2386C8` / `nafezly`
  `#FFA200`) selects hue; Light/Dark theme selects value; state green/amber/red
  remain invariant (`D6`).

## 2. Continuous Surface Patterns (`D11`)

- **Feed (`projects`):** Flat hairline-separated rows on one surface, 4px
  inline-start unread bar + 6% brand wash + `NewRibbonBadge`, chrome-sheen
  `TodayStatCard`, per-source `FilterModal`, and active-source poll pill.
- **Details (`project-details`):** Scraped title (`D10`), 5-fact decision strip
  (with `$` LTR isolation & `CurrencyPlacement`), collapsible description +
  skill chips, capability-gated executor block (`HasExecutorInfo`), owner
  stats, and `SourceLinkButton`.
- **Settings (`settings`):** Two-band layout (`النظام` global shared settings +
  `المنصة` per-platform settings + module-contributed sections + `الإجراءات`).
  Disabling the active source morphs immediately to the remaining enabled
  source.

## 3. Chrome Geometry Note

v4 Decision `D41` moved the 64px `SourceRail` to physical-right (RTL
reading-start) and the `PipelineRadar` panel to physical-left across desktop
layouts (`canary`); the full geometry contract lives in
[`../steering/perception/desktop/desktop-product.md`](../steering/perception/desktop/desktop-product.md).
