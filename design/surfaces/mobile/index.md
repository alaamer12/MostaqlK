# Mobile Surface Prototypes (`apps/maui` Android / iOS)

> Touch-first mobile mockups (`390×844` gallery viewport · `360×735` `@3x` parity capture baseline = `1080×2206 px`, RTL Arabic-first).
> Screen inventory: [`../../../docs/pages/mobile/index.md`](../../../docs/pages/mobile/index.md) · Parity playbook: [`../../../docs/steering/tech/mobile/mobile-parity-playbook.md`](../../../docs/steering/tech/mobile/mobile-parity-playbook.md).

## Prototypes (`pages/`)

| Screen | File | Role | Status |
|---|---|---|---|
| **Full Interactive v4 Mobile App** | [`pages/app.html`](pages/app.html) | Complete multi-platform interactive phone prototype (Dashboard, Search + drawer, Projects, Profile/Bidders v4, More) | `canary` reference prototype |
| **Dashboard Baseline** | [`pages/dashboard.html`](pages/dashboard.html) | Isolated screen baseline for `Dashboard` tab (`ScraperPowerButton`, daily stats, recent scans) | `canary` parity baseline |
| **Projects Feed Baseline** | [`pages/projects.html`](pages/projects.html) | Isolated touch card feed baseline (`ProjectCardMobileLayout`, filter chips) | `canary` parity baseline |
| **Search & Filter Drawer Baseline** | [`pages/search.html`](pages/search.html) | Sticky search input, keyword chips, RTL slide filter drawer, sort sheets | `canary` parity baseline |
| **More & Settings Baseline** | [`pages/more.html`](pages/more.html) | Grouped accordion settings cards, platform switches, purge confirmation sheet | `canary` parity baseline |

## Mobile Layout Rules

1. **Viewport & Parity Spec:** Live Android parity screenshots run via `apps/maui/tools/run_visual_parity_tests.py` against `360×735` dp (`1080×2206 px`), while the interactive Design Studio renders inside a `390×844` touch frame.
2. **4-Tab Shell Navigation:** Fixed bottom RTL `TabBar` across **الرئيسية (`dashboard.html`) · البحث (`search.html`) · المشاريع (`projects.html`) · المزيد (`more.html`)**. Deep routes (`ProjectDetails`, `Profile`, `Bidders`, `About`) push above the tab bar and hide it cleanly.
3. **Known Mobile Parity Gap:** Standalone `profile.html` / `about.html` baseline captures are not yet split out from `pages/app.html` (`ProfileMobileLayout` parity wired in `run_visual_parity_tests.py`).
