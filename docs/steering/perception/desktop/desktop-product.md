# Desktop Product Scope (`Windows MAUI`)

> Target user experience for the Windows desktop watcher (versions & channels:
> [`../../../releases.md`](../../../releases.md)).
> Related specs:
> [`../../../features/multi-source-monitoring.md`](../../../features/multi-source-monitoring.md)
> ·
> [`../../../features/personalization-and-competitor-analysis.md`](../../../features/personalization-and-competitor-analysis.md).

## Target User & Workflow

Arabic-speaking freelancers and small agencies checking new listings in rapid
glances throughout the day while working in other windows. Closing the main
window hides to the system tray; **Quit** from the tray menu exits
intentionally.

## Core Workspace Architecture

- **Chrome Geometry (`D41`, `canary`):** 64px `SourceRail` anchored to
  physical-right (RTL reading-start) housing avatar entry (`D22`/`D61`), brand
  mark, per-source morph tiles, section links, notification bell, and theme
  toggle; `PipelineRadar` panel docked on physical-left (collapsible to 44px
  status rail); continuous feed column between them.
- **Continuous Page Pattern (`D11`):** Projects feed, Project Details,
  Settings, and Profile share one flat surface with hairline dividers and
  sticky section headers rather than floating cards.
- **Per-Source Isolation:** Search terms, `FilterModal` state, cadence caption,
  today counter, footer stats, poll pause/resume pill, and `Settings` platform
  section all switch atomically on source morph.

## V4 Intelligence Surfaces (`canary`)

1. **`profile` («عنّي»):** Per-source user acquisition (session probe + WAF
   crawl snapshots `ok=1` + manual fallback), canon completeness ring
   (`ProfileCompletenessEngine`), and read-back cards.
2. **`bidders` («عنّا»):** Per-project rival list resolved as one batch
   (`R4.13`) with 0–100 threat index (`D67`) on the brand scale (`D66`).
3. **`performer-profile` («عنه»):** Neutral competitor dossier — never
   personalized relative to the viewer (`R1`).
