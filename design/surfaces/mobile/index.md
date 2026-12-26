# Mobile Surface Prototypes (`apps/mobile` Android / iOS)

> Touch-first mobile mockups rendered as **playfile** screens
> (`design/surfaces/mobile/index.html` is the review dossier).
> Screen inventory:
> [`../../../docs/pages/mobile/index.md`](../../../docs/pages/mobile/index.md)
> · Parity playbook:
> [`../../../docs/steering/tech/mobile/mobile-parity-playbook.md`](../../../docs/steering/tech/mobile/mobile-parity-playbook.md).

## Format

- **One file = one screen.** Every page in `pages/` is a standalone HTML file
  whose body holds `<div id="app-root">`; `assets/device-studio.js` wraps it in
  the simulator chrome (device frame, status bar, toolbar, pan/zoom).
- **URL is the state.** `assets/states.js` holds the `window.PF_STATES`
  registry — the same table drives `?state=<id>` resolution inside each screen
  and the state chips in `index.html`. Never hand-write chip lists.
- **Two design axes, studio contract kept:** `?theme=light|dark` and
  `?source=mostaql|nafezly|upwork|harifa`, remembered in `mostaqlk-theme` /
  `mostaqlk-source` localStorage. Device-studio chrome params `?device=` /
  `?orientation=` also apply.
- **Shared assets** in `assets/`: `device-studio.*`, `states.*`, `feedback.*`
  (sheets/toast/confirm), plus `v4.css` + `v4-shell.js` shared by the v4
  screens.

## Screens (`pages/`)

| Screen              | File                                                       | Role                                                                                                                                                                                                                                    | Status                       |
| ------------------- | ---------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------- |
| **Home**            | [`pages/home.html`](pages/home.html)                       | Tab 1: greeting, source morph header, pipeline strip, project feed                                                                                                                                                                      | `canary` reference prototype |
| **Projects**        | [`pages/projects.html`](pages/projects.html)               | Tab 2: source-driven feed, filters sheet, `?q=`/`?min=` params                                                                                                                                                                          | `canary` reference prototype |
| **More**            | [`pages/more.html`](pages/more.html)                       | Tab 3: scan interval, alerts, platforms management, saved, score visibility, theme                                                                                                                                                      | `canary` reference prototype |
| **Search**          | [`pages/search.html`](pages/search.html)                   | Unlisted screen: advanced query form handing off to projects (`?q=`) — kept but not in the tab bar                                                                                                                                      | `canary` reference prototype |
| **Profile**         | [`pages/profile.html`](pages/profile.html)                 | Pushed screen from the header avatar: saved profile (honors `?me=photo\|initials\|none`) or guest empty state (`?state=guest` / `?guest=1`)                                                                                             | `canary` reference prototype |
| **Info**            | [`pages/info.html`](pages/info.html)                       | Pushed child screen for about / terms / privacy via `?doc=`                                                                                                                                                                             | `canary` reference prototype |
| **Notifications**   | [`pages/notifications.html`](pages/notifications.html)     | Pushed inbox from the header bell: notification list, tap-to-read, mark-all-read; `?state=empty`                                                                                                                                        | `canary` reference prototype |
| **Project Details** | [`pages/project-details.html`](pages/project-details.html) | Pushed screen from project cards (`?source=<platform>&p=<id>`): platform-scoped layouts — mostaql/nafezly/upwork/harifa facts strip, executor card (nafezly only), client block, sticky CTA; bookmark persists via `assets/v4-saved.js` | `canary` reference prototype |
| **Saved**           | [`pages/saved.html`](pages/saved.html)                     | Pushed "المحفوظات" screen from the More tab: bookmarked projects across all platforms, tap to open details, inline unsave; `?empty=1`                                                                                                   | `canary` reference prototype |
| **Onboarding**      | [`pages/onboarding.html`](pages/onboarding.html)           | First-run wizard (mobile port of the desktop 6-step flow): skip/dots/back/next, platform + interest picker on step 5, `?step=1..6`, `?done=1` → profile-edit → home                                                                     | `canary` reference prototype |
| **Profile Edit**    | [`pages/profile-edit.html`](pages/profile-edit.html)       | "اعمل ملفك الشخصي" creation/edit form: avatar (shared `mostaqlk-me-*` keys), name, profession, bio, skills, availability → `mostaqlk-profile`; profile.html renders it                                                                  | `canary` reference prototype |

## Mobile Layout Rules

1. **Viewport & Parity Spec:** Live Android parity screenshots run via
   `apps/desktop/tools/run_visual_parity_tests.py` against `360×735` dp
   (`1080×2206 px`); the device-studio default frame is `393×852` (iPhone 16
   Pro) and other devices via `?device=`.
2. **3-Tab Shell Navigation:** the tab bar shows Home / Projects / More; pushed
   screens (profile, notifications, project-details, saved, info) carry a back
   affordance and no tab bar. Screens navigate via real `<a href="*.html">`
   links — inside the gallery iframe a `postMessage({type:'NAVIGATE'})`
   retargets the preview; direct opens navigate normally.
3. **Search is unlisted:** `search.html` still works via direct URL / `?q=`
   handoff but has no tab-bar entry.
4. **Known Mobile Parity Gap:** Standalone `profile`/`about` parity captures in
   `run_visual_parity_tests.py` predate the v4 pushed screens and may need
   re-pointing.
