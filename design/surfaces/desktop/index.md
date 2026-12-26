# Desktop Surface Prototypes (`apps/desktop` Windows)

> Unified Windows desktop HTML/CSS prototypes (`1280×800`, RTL Arabic-first).
> Implements the **source-morph identity** architecture and **D41 Chrome
> Geometry** (physical-right `SourceRail`, physical-left `PipelineRadar`).
> **Playfile layout** (`/design playfile`): [`index.html`](index.html) is the
> live review dossier — one card per screen with a scaled iframe preview,
> registry-built `?state=` chips, per-screen variant-param links, and a notes
> panel. Shared kits live in [`assets/`](assets/) (`states.js`/`states.css`
> registry + surfaces, `feedback.js`/`feedback.css` affordances); every screen
> in `pages/` links `../assets/` and resolves `?state=` through the same
> `window.PF_STATES` table the gallery reads. Variant/position params (`?me=`,
> `?step=`, `?reread=`, `?shape=`, `?profile=`, `?cookies=`…) are not `?state=`
> states — they stay on their own params and are listed as variant links on
> each card.
> Screen behavioral specs:
> [`../../../docs/pages/desktop/index.md`](../../../docs/pages/desktop/index.md)
> · V4 rules:
> [`../../../docs/features/personalization-and-competitor-analysis.md`](../../../docs/features/personalization-and-competitor-analysis.md) · Animation safety: [`../../../docs/contract/animation_safety.md`](../../../docs/contract/animation_safety.md). <!-- markdownlint-disable-line MD013 -->

## Screens (`pages/`)

| Screen                      | File                                                           | Scope & Interactive Params                                                                                                                             | Channel / Status                               |
| --------------------------- | -------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------ | ---------------------------------------------- |
| **Projects Feed + Radar**   | [`pages/projects.html`](pages/projects.html)                   | Source morph (`م` / `ن`), theme reveal, `PipelineRadar` collapse toggle, `?profile=true`, `?me=photo\|initials\|none`                                  | `shipped (main)` (v3) / `canary` (D41 + pills) |
| **Project Details**         | [`pages/project-details.html`](pages/project-details.html)     | Continuous scrolling surface, sticky headers, decision strip, gated executor/owner sections                                                            | `shipped (main)` / `canary`                    |
| **Settings (Two-Band)**     | [`pages/settings.html`](pages/settings.html)                   | Split into **النظام** (global + platform enable switches) and **المنصة** (per-source settings) + deferred **الإجراءات**                                | `shipped (main)` / `canary`                    |
| **Settings Shapes Gallery** | [`pages/settings-shapes.html`](pages/settings-shapes.html)     | All `SettingsShape` controls + states (`?shape=cookie&state=error&theme=dark&source=nafezly`); MAUI `SettingsShapesPage` twin (94.7–95.2% SSIM parity) | `canary`                                       |
| **Personal Profile**        | [`pages/profile.html`](pages/profile.html)                     | Six site-read cards + completeness dial, `?cookies=false` key-offer + live picker, `?reread=busy\|ok\|fail`, `?source=mostaql`                         | `canary`                                       |
| **Bidders Batch Matrix**    | [`pages/bidders.html`](pages/bidders.html)                     | Rival threat table, 0–100 band distribution, `?profile=true` toggle (R4.13 unanalyzed-count affordance removed)                                        | `planned` (design spec ready)                  |
| **Performer Dossier**       | [`pages/performer-profile.html`](pages/performer-profile.html) | Rival-centric analysis ("about him", never viewer-relative per R1; no `?profile=true` switch)                                                          | `planned` (design spec ready)                  |
| **Multi-Source Onboarding** | [`pages/onboarding.html`](pages/onboarding.html)               | 6-step letterbox wizard (`?step=1..6`, `?platforms=`, `?interests=`, `?theme=dark`, `?done=1`), at-least-one-platform lock                             | `shipped (main)` / `canary`                    |
| **About & Diagnostics**     | [`pages/about.html`](pages/about.html)                         | App metadata, version display, channel info, log shortcuts                                                                                             | `shipped (main)` / `canary`                    |

## Identity & Morph Mechanics

1. **Two-Axis Token Model:** `html[data-source="mostaql"|"nafezly"]` selects
   brand hue (`--brand: #2386C8 / #5CA8DE` for Mostaql;
   `--brand: #FFA200 / #FFB84D` for Nafezly), while `.dark` selects value
   polarity. Semantic state colors (green = healthy/enriched, amber = pending,
   red = failed) stay invariant across sources (**source color is identity,
   state color is truth**). Shared token file:
   [`../../shared/css/tokens.css`](../../shared/css/tokens.css).
2. **Circular View-Transition Morph:** `document.startViewTransition()` swaps
   `data-source` / `.dark`, driving a percentage-based `clip-path: circle()`
   WAAPI reveal from the clicked rail tile alongside a synced `.morph-ring`
   (`view-transition-name: ring`) orbital glow. Percentage coordinates avoid
   fractional Windows DPI scaling (`150%`) drift, `--morph-clip-from` prevents
   shatter flashes before snapshot capture, and `prefers-reduced-motion`
   bypasses animation immediately.
3. **Settings Band Parity Rule:** Global behavior + `PlatformEnablement` live
   under **النظام**; per-site rate budgets (`حد الطلبات`), query params,
   attachments, notifications, and cookies stay isolated under **المنصة**
   because each pipeline owns a private rate limiter. Visual parity verified at
   91.1–92.2% structural similarity (`SettingsPanel`) and 94.7–95.2%
   (`SettingsShapesPage`).
4. **D41 Chrome Geometry Ruling (2026-11-04):** Outer container runs
   `direction: rtl` so `SourceRail` (width `RailWidths.Standard`, 64px) anchors
   to physical **right** (`border-inline-end`) while CSS `order` places
   `.feed-col: 1`, `.splitter: 2`, `.pipeline-panel: 3` on physical **left**
   (`border-inline-start`). Note: `MainWindowWindowsLayout.xaml` still tracks
   an open parity gap before column-index re-indexing ships.
5. **Currency Directionality:** `$` budgets render inside `dir="ltr"`
   containers so RTL layout never reverses monetary symbols. Mockups use
   Tailwind/FontAwesome CDNs for review convenience; the live MAUI client
   renders exclusively from `DesignTokens` and native units in
   [`../../../docs/UNITS.md`](../../../docs/UNITS.md).
