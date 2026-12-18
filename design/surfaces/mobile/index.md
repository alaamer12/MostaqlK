# Mobile Surface Prototypes (`apps/mobile` Android / iOS)

> Touch-first mobile mockups rendered as **playfile** screens (`design/surfaces/mobile/index.html` is the review dossier).
> Screen inventory: [`../../../docs/pages/mobile/index.md`](../../../docs/pages/mobile/index.md) · Parity playbook: [`../../../docs/steering/tech/mobile/mobile-parity-playbook.md`](../../../docs/steering/tech/mobile/mobile-parity-playbook.md).

## Format

- **One file = one screen.** Every page in `pages/` is a standalone HTML file whose body holds `<div id="app-root">`; `assets/device-studio.js` wraps it in the simulator chrome (device frame, status bar, toolbar, pan/zoom).
- **URL is the state.** `assets/states.js` holds the `window.PF_STATES` registry — the same table drives `?state=<id>` resolution inside each screen and the state chips in `index.html`. Never hand-write chip lists.
- **Two design axes, studio contract kept:** `?theme=light|dark` and `?source=mostaql|nafezly|upwork|harifa`, remembered in `mostaqlk-theme` / `mostaqlk-source` localStorage. Device-studio chrome params `?device=` / `?orientation=` also apply.
- **Shared assets** in `assets/`: `device-studio.*`, `states.*`, `feedback.*` (sheets/toast/confirm), plus `v4.css` + `v4-shell.js` shared by the v4 screens.

## Screens (`pages/`)

| Screen | File | Role | Status |
|---|---|---|---|
| **v4 Home** | [`pages/v4-home.html`](pages/v4-home.html) | Home tab: greeting, source morph header, pipeline strip, project feed | `canary` reference prototype |
| **v4 Projects** | [`pages/v4-projects.html`](pages/v4-projects.html) | Projects tab: source-driven feed, filters sheet, `?q=`/`?min=` params | `canary` reference prototype |
| **v4 Search** | [`pages/v4-search.html`](pages/v4-search.html) | Search tab: advanced query form handing off to v4-projects | `canary` reference prototype |
| **v4 More** | [`pages/v4-more.html`](pages/v4-more.html) | More tab: scan interval, alerts, score visibility, sources sheet, theme | `canary` reference prototype |
| **v4 Profile** | [`pages/v4-profile.html`](pages/v4-profile.html) | Pushed screen from the header avatar: saved profile (honors `?me=photo\|initials\|none`) or guest empty state (`?state=guest` / `?guest=1`) | `canary` reference prototype |
| **v4 Info** | [`pages/v4-info.html`](pages/v4-info.html) | Pushed child screen for about / terms / privacy via `?doc=` | `canary` reference prototype |
| **v4 Notifications** | [`pages/v4-notifications.html`](pages/v4-notifications.html) | Pushed inbox from the header bell: notification list, tap-to-read, mark-all-read; `?state=empty` | `canary` reference prototype |
| **v4 Project Details** | [`pages/v4-project-details.html`](pages/v4-project-details.html) | Pushed screen from project cards (`?source=<platform>&p=<id>`): platform-scoped layouts — mostaql/nafezly/upwork/harifa decision strips, executor section (nafezly only), client block, per-platform CTAs; bookmark persists via `assets/v4-saved.js` | `canary` reference prototype |
| **v4 Saved** | [`pages/v4-saved.html`](pages/v4-saved.html) | Pushed "المحفوظات" screen from the More tab: bookmarked projects across all platforms, tap to open details, inline unsave; `?empty=1` | `canary` reference prototype |
| **Dashboard Baseline** | [`pages/dashboard.html`](pages/dashboard.html) | Isolated screen baseline for `Dashboard` tab (`ScraperPowerButton`, daily stats, recent scans); `?state=stopped` | `canary` parity baseline |
| **Projects Feed Baseline** | [`pages/projects.html`](pages/projects.html) | Isolated touch card feed baseline (`ProjectCardMobileLayout`, filter chips); `?state=empty` | `canary` parity baseline |
| **Search & Filter Baseline** | [`pages/search.html`](pages/search.html) | Search input, keyword chips, demo results; `?q=`, `?state=results|empty` | `canary` parity baseline |
| **More & Settings Baseline** | [`pages/more.html`](pages/more.html) | Grouped settings cards, platform switches, purge rows | `canary` parity baseline |
| **Legacy composite** | [`pages/app.html`](pages/app.html) | Redirect stub — the old 4-tab `app.html` was split into the v4-* files; `?tab=` maps onto them, all other params carry over | `deprecated` |

## Mobile Layout Rules

1. **Viewport & Parity Spec:** Live Android parity screenshots run via `apps/desktop/tools/run_visual_parity_tests.py` against `360×735` dp (`1080×2206 px`); the device-studio default frame is `393×852` (iPhone 16 Pro) and other devices via `?device=`.
2. **4-Tab Shell Navigation:** v4 screens navigate via real `<a href="v4-*.html">` links — inside the gallery iframe a `postMessage({type:'NAVIGATE'})` retargets the preview; direct opens navigate normally. Baseline screens link to each other the same way.
3. **Deep routes** (`ProjectDetails`, `Profile`, `Bidders`, `About`) are not yet split into their own files — they remain part of the v4 flow inside `v4-home.html`'s sheets until they earn dedicated screens.
4. **Known Mobile Parity Gap:** Standalone `profile.html` / `about.html` baseline captures are not yet split out (`ProfileMobileLayout` parity wired in `run_visual_parity_tests.py`).
